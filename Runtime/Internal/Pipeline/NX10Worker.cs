using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using NX10.Contracts;
using NX10.Internal.Encoding;
using NX10.Internal.Network;
using NX10.Internal.Storage;
using NX10.Internal.Tracking;

namespace NX10.Internal.Pipeline
{
    public readonly struct PreparedUpload
    {
        public readonly QueuedBatchMetadata Metadata;
        public readonly byte[] Payload;
        public readonly bool IsEphemeral;

        public PreparedUpload(QueuedBatchMetadata metadata, byte[] payload, bool isEphemeral)
        {
            Metadata = metadata;
            Payload = payload;
            IsEphemeral = isEphemeral;
        }
    }

    /// <summary>
    /// Dedicated background worker thread (<see cref="AutoResetEvent"/>-driven, zero busy-spin)
    /// executing all Protobuf serialization, GZip compression, and <see cref="DiskBatchQueue"/>
    /// file I/O off Unity's main thread. Supports <c>runSynchronouslyForTests = true</c> for
    /// deterministic EditMode unit testing.
    /// </summary>
    public sealed class NX10Worker
    {
        private enum AckKind : byte
        {
            Success = 0,
            PermanentRefusal = 1,
            RetryableFailure = 2
        }

        private struct EncodeJob
        {
            public Batch Batch;
            public bool Compress;
            public long EnqueuedUtcMs;
        }

        private struct AckJob
        {
            public AckKind Kind;
            public QueuedBatchMetadata Metadata;
            public bool IsEphemeral;
        }

        private struct StartupLoadJob
        {
            public long NowUtcMs;
            public string ActiveOrg;
            public string ActiveDeployment;
            public string ActiveSource;
        }

        private struct ScopeFilterJob
        {
            public string ActiveOrg;
            public string ActiveDeployment;
            public string ActiveSource;
        }

        private struct WorkerDiagnostic
        {
            public string Code;
            public string Detail;
        }

        private struct ModelCacheLoadJob
        {
            public uint RequestId;
            public string Url;
        }

        private struct ModelCacheSaveJob
        {
            public string Url;
            public byte[] Bytes;
        }

        private struct LoadedCachedModelResult
        {
            public uint RequestId;
            public string Url;
            public byte[] Bytes;
        }

        private struct FlushUploadsJob
        {
            public string BatchEndpoint;
            public string BearerToken;
            public int PerRequestTimeoutMs;
            public int TotalBudgetMs;
            public long NowUtcMs;
        }

        private readonly DiskBatchQueue _diskQueue;
        private readonly CollectionHistoryStore _historyStore;
        private readonly AdPropensityFeatureStore _featureStore;
        private readonly AdPropensityModelCache _modelCache;
        private readonly IBatchFlushTransport _flushTransport;
        private readonly Action<long> _onWorkerUploadCompleted;
        private readonly bool _runSynchronouslyForTests;
        private readonly object _sync = new object();

        private readonly Queue<EncodeJob> _encodeQueue = new Queue<EncodeJob>(8);
        private readonly Queue<AckJob> _ackQueue = new Queue<AckJob>(8);
        private readonly Queue<StartupLoadJob> _startupLoadQueue = new Queue<StartupLoadJob>(2);
        private readonly Queue<ScopeFilterJob> _scopeFilterQueue = new Queue<ScopeFilterJob>(2);
        private readonly Queue<Batch> _recycledBatches = new Queue<Batch>(8);
        private readonly Queue<WorkerDiagnostic> _workerDiagnostics = new Queue<WorkerDiagnostic>(8);
        private readonly Queue<ModelCacheLoadJob> _modelCacheLoadQueue = new Queue<ModelCacheLoadJob>(2);
        private readonly Queue<ModelCacheSaveJob> _modelCacheSaveQueue = new Queue<ModelCacheSaveJob>(2);
        private readonly Queue<LoadedCachedModelResult> _loadedCachedModels = new Queue<LoadedCachedModelResult>(2);
        private readonly Queue<FlushUploadsJob> _flushQueue = new Queue<FlushUploadsJob>(4);
        private readonly Queue<PreparedUpload> _ephemeralFlushQueue = new Queue<PreparedUpload>(4);

        // Worker-owned reusable encode buffers (never accessed from main thread)
        private readonly ProtobufWireWriter _wireWriter = new ProtobufWireWriter(16384);
        private readonly MemoryStream _compressStream = new MemoryStream(8192);

        private bool _prepareUploadRequested;
        private long _prepareUploadNowUtcMs;
        private bool _hasPreparedUpload;
        private PreparedUpload _preparedUpload;
        private bool _uploadInFlight;
        private bool _canAcceptImmediateUpload;
        private bool _lifecycleFlushPending;

        // Off-main-thread startup load & coalesced environment-scoped CollectionHistory + ModelFeature persistence
        private bool _isStartupLoadComplete = true;
        private CollectionHistory _loadedStagingHistory;
        private CollectionHistory _loadedProductionHistory;
        private bool _hasPendingStagingHistorySave;
        private CollectionHistory _pendingStagingHistoryToSave;
        private bool _hasPendingProductionHistorySave;
        private CollectionHistory _pendingProductionHistoryToSave;

        private readonly AdPropensityFeatureSnapshot _loadedStagingFeatures = new AdPropensityFeatureSnapshot();
        private readonly AdPropensityFeatureSnapshot _loadedProductionFeatures = new AdPropensityFeatureSnapshot();
        private bool _hasPendingStagingFeaturesSave;
        private AdPropensityFeatureSnapshot _pendingStagingFeaturesToSave;
        private bool _hasPendingProductionFeaturesSave;
        private AdPropensityFeatureSnapshot _pendingProductionFeaturesToSave;

        private volatile bool _shutdownRequested;
        private readonly AutoResetEvent _wakeSignal;
        private readonly Thread _thread;

        public NX10Worker(
            DiskBatchQueue diskQueue,
            bool runSynchronouslyForTests = false,
            CollectionHistoryStore historyStore = null,
            AdPropensityFeatureStore featureStore = null,
            AdPropensityModelCache modelCache = null,
            IBatchFlushTransport flushTransport = null,
            Action<long> onWorkerUploadCompleted = null)
        {
            _diskQueue = diskQueue ?? throw new ArgumentNullException(nameof(diskQueue));
            _historyStore = historyStore;
            _featureStore = featureStore;
            _modelCache = modelCache;
            _flushTransport = flushTransport;
            _onWorkerUploadCompleted = onWorkerUploadCompleted;
            _runSynchronouslyForTests = runSynchronouslyForTests;

            if (!_runSynchronouslyForTests)
            {
                _wakeSignal = new AutoResetEvent(false);
                _thread = new Thread(WorkerLoop)
                {
                    Name = "NX10Worker",
                    IsBackground = true
                };
                _thread.Start();
            }
        }

        public DiskBatchQueue DiskQueue
        {
            get { return _diskQueue; }
        }

        public bool IsRunningSynchronously
        {
            get { return _runSynchronouslyForTests; }
        }

        public bool IsStartupLoadComplete
        {
            get
            {
                lock (_sync)
                {
                    return _isStartupLoadComplete;
                }
            }
        }

        public CollectionHistory LoadedHistory
        {
            get { return GetLoadedHistory(NX10Environment.Production); }
        }

        public CollectionHistory GetLoadedHistory(NX10Environment environment)
        {
            lock (_sync)
            {
                return environment == NX10Environment.Staging
                    ? _loadedStagingHistory
                    : _loadedProductionHistory;
            }
        }

        public AdPropensityFeatureSnapshot GetLoadedModelFeatures(NX10Environment environment)
        {
            lock (_sync)
            {
                return environment == NX10Environment.Staging
                    ? _loadedStagingFeatures.Clone()
                    : _loadedProductionFeatures.Clone();
            }
        }

        public void EnqueueSaveModelFeatures(NX10Environment environment, AdPropensityFeatureSnapshot snapshot)
        {
            if (_shutdownRequested || _featureStore == null || snapshot == null) return;

            AdPropensityFeatureSnapshot copy = snapshot.Clone();
            lock (_sync)
            {
                if (environment == NX10Environment.Staging)
                {
                    _pendingStagingFeaturesToSave = copy;
                    _hasPendingStagingFeaturesSave = true;
                }
                else
                {
                    _pendingProductionFeaturesToSave = copy;
                    _hasPendingProductionFeaturesSave = true;
                }
            }

            SignalOrRun();
        }

        public void EnqueueLoadCachedModel(uint requestId, string url)
        {
            if (_shutdownRequested || string.IsNullOrEmpty(url)) return;

            lock (_sync)
            {
                _modelCacheLoadQueue.Enqueue(new ModelCacheLoadJob
                {
                    RequestId = requestId,
                    Url = url
                });
            }

            SignalOrRun();
        }

        public void EnqueueSaveCachedModel(string url, byte[] modelBytes)
        {
            if (_shutdownRequested || _modelCache == null || string.IsNullOrEmpty(url) || modelBytes == null || modelBytes.Length == 0)
            {
                return;
            }

            lock (_sync)
            {
                _modelCacheSaveQueue.Enqueue(new ModelCacheSaveJob
                {
                    Url = url,
                    Bytes = modelBytes
                });
            }

            SignalOrRun();
        }

        public bool TryDequeueLoadedCachedModel(out uint requestId, out string url, out byte[] modelBytes)
        {
            lock (_sync)
            {
                if (_loadedCachedModels.Count == 0)
                {
                    requestId = 0u;
                    url = string.Empty;
                    modelBytes = null;
                    return false;
                }

                LoadedCachedModelResult res = _loadedCachedModels.Dequeue();
                requestId = res.RequestId;
                url = res.Url ?? string.Empty;
                modelBytes = res.Bytes;
                return true;
            }
        }

        public bool CanAcceptImmediateUpload
        {
            get
            {
                lock (_sync)
                {
                    return _canAcceptImmediateUpload;
                }
            }
        }

        public bool HasPreparedUpload
        {
            get
            {
                lock (_sync)
                {
                    return _hasPreparedUpload;
                }
            }
        }

        public void SetCanAcceptImmediateUpload(bool canAccept)
        {
            QueuedBatchMetadata droppedMeta = default;
            bool dropEphemeral = false;

            lock (_sync)
            {
                _canAcceptImmediateUpload = canAccept;
                if (!canAccept && _hasPreparedUpload && _preparedUpload.IsEphemeral)
                {
                    droppedMeta = _preparedUpload.Metadata;
                    _preparedUpload = default;
                    _hasPreparedUpload = false;
                    dropEphemeral = true;
                }
            }

            if (dropEphemeral)
            {
                _diskQueue.RecordDroppedBatch(
                    droppedMeta.Sequence,
                    droppedMeta.WindowStartUs,
                    droppedMeta.ClosedUs,
                    droppedMeta.CarriedDroppedCount,
                    droppedMeta.CarriedFirstDroppedSequence,
                    droppedMeta.CarriedDropStartUs,
                    droppedMeta.CarriedDropEndUs);
            }
        }

        public void EnqueueStartupLoad(long nowUtcMs, string activeOrg = null, string activeDeployment = null, string activeSource = null)
        {
            if (_shutdownRequested) return;

            lock (_sync)
            {
                _isStartupLoadComplete = false;
                _startupLoadQueue.Enqueue(new StartupLoadJob
                {
                    NowUtcMs = nowUtcMs,
                    ActiveOrg = activeOrg,
                    ActiveDeployment = activeDeployment,
                    ActiveSource = activeSource
                });
            }

            SignalOrRun();
        }

        public void EnqueueSaveHistory(CollectionHistory historyForNextSession)
        {
            EnqueueSaveHistory(NX10Environment.Production, historyForNextSession);
        }

        public void EnqueueSaveHistory(NX10Environment environment, CollectionHistory historyForNextSession)
        {
            if (_shutdownRequested || _historyStore == null) return;

            lock (_sync)
            {
                if (environment == NX10Environment.Staging)
                {
                    _pendingStagingHistoryToSave = historyForNextSession;
                    _hasPendingStagingHistorySave = true;
                }
                else
                {
                    _pendingProductionHistoryToSave = historyForNextSession;
                    _hasPendingProductionHistorySave = true;
                }
            }

            SignalOrRun();
        }

        public void EnqueueDiscardMismatchedScope(string activeOrg, string activeDeployment, string activeSource)
        {
            if (_shutdownRequested) return;

            lock (_sync)
            {
                _scopeFilterQueue.Enqueue(new ScopeFilterJob
                {
                    ActiveOrg = activeOrg,
                    ActiveDeployment = activeDeployment,
                    ActiveSource = activeSource
                });
            }

            SignalOrRun();
        }

        public void EnqueueClosedBatch(Batch batch, bool compress, long enqueuedUtcMs)
        {
            if (batch == null || _shutdownRequested)
            {
                return;
            }

            lock (_sync)
            {
                _encodeQueue.Enqueue(new EncodeJob
                {
                    Batch = batch,
                    Compress = compress,
                    EnqueuedUtcMs = enqueuedUtcMs
                });
            }

            SignalOrRun();
        }

        public void RequestNextUploadPayload(long nowUtcMs)
        {
            if (_shutdownRequested) return;

            lock (_sync)
            {
                if (_hasPreparedUpload || _uploadInFlight)
                {
                    return;
                }

                _prepareUploadRequested = true;
                _prepareUploadNowUtcMs = nowUtcMs;
            }

            SignalOrRun();
        }

        public bool TryTakePreparedUpload(out PreparedUpload upload)
        {
            lock (_sync)
            {
                if (!_hasPreparedUpload)
                {
                    upload = default;
                    return false;
                }

                upload = _preparedUpload;
                _preparedUpload = default;
                _hasPreparedUpload = false;
                _uploadInFlight = true;
                return true;
            }
        }

        public void AcknowledgeSuccess(in PreparedUpload upload)
        {
            EnqueueAck(AckKind.Success, in upload);
        }

        public void AcknowledgePermanentRefusal(in PreparedUpload upload)
        {
            EnqueueAck(AckKind.PermanentRefusal, in upload);
        }

        public void AcknowledgeRetryableFailure(in PreparedUpload upload)
        {
            EnqueueAck(AckKind.RetryableFailure, in upload);
        }

        public void NotifyUpcomingLifecycleFlush()
        {
            if (_shutdownRequested || _flushTransport == null)
            {
                return;
            }

            lock (_sync)
            {
                _lifecycleFlushPending = true;
            }
        }

        public void EnqueueLifecycleFlush(
            string batchEndpoint,
            string bearerToken,
            long nowUtcMs,
            int perRequestTimeoutMs = 900,
            int totalBudgetMs = 1500)
        {
            if (_shutdownRequested
                || _flushTransport == null
                || string.IsNullOrEmpty(batchEndpoint)
                || string.IsNullOrEmpty(bearerToken))
            {
                lock (_sync)
                {
                    _lifecycleFlushPending = false;
                }
                return;
            }

            int safePerReq = perRequestTimeoutMs > 0 ? perRequestTimeoutMs : 900;
            int safeBudget = totalBudgetMs > 0 ? totalBudgetMs : 1500;

            lock (_sync)
            {
                _lifecycleFlushPending = false;
                _flushQueue.Enqueue(new FlushUploadsJob
                {
                    BatchEndpoint = batchEndpoint,
                    BearerToken = bearerToken,
                    PerRequestTimeoutMs = safePerReq,
                    TotalBudgetMs = safeBudget,
                    NowUtcMs = nowUtcMs
                });
            }

            SignalOrRun();
        }

        /// <summary>
        /// Releases any stalled main-thread upload claim after <c>_httpTransport.Dispose()</c> aborts
        /// in-flight <c>UnityWebRequest</c>s during application quit so <see cref="ProcessLifecycleFlush"/>
        /// can flush all remaining <c>.abq</c> batches cleanly in FIFO order.
        /// </summary>
        public void ReleaseAbortedInFlightUploadForShutdown()
        {
            lock (_sync)
            {
                _uploadInFlight = false;
                if (_hasPreparedUpload && !_preparedUpload.IsEphemeral)
                {
                    _preparedUpload = default;
                    _hasPreparedUpload = false;
                }
                else if (_hasPreparedUpload && _preparedUpload.IsEphemeral && _flushTransport != null && _ephemeralFlushQueue.Count < 8)
                {
                    _ephemeralFlushQueue.Enqueue(_preparedUpload);
                    _preparedUpload = default;
                    _hasPreparedUpload = false;
                }
            }
        }

        public void DrainRecycledBatches(Action<Batch> recycleAction)
        {
            if (recycleAction == null)
            {
                return;
            }

            while (true)
            {
                Batch b;
                lock (_sync)
                {
                    if (_recycledBatches.Count == 0)
                    {
                        break;
                    }
                    b = _recycledBatches.Dequeue();
                }

                try
                {
                    recycleAction(b);
                }
                catch
                {
                }
            }
        }

        public void DrainWorkerDiagnostics(DiagnosticRecorder recorder, long currentUnityTimeUs)
        {
            if (recorder == null)
            {
                return;
            }

            while (true)
            {
                WorkerDiagnostic diag;
                lock (_sync)
                {
                    if (_workerDiagnostics.Count == 0)
                    {
                        break;
                    }
                    diag = _workerDiagnostics.Dequeue();
                }

                recorder.RecordWarning(diag.Code, diag.Detail, currentUnityTimeUs);
            }
        }

        /// <summary>
        /// In synchronous test mode, executes all queued worker jobs inline deterministically.
        /// </summary>
        public void FlushPendingWork()
        {
            if (_runSynchronouslyForTests)
            {
                ProcessAllPendingJobs();
            }
        }

        public void Shutdown(int timeoutMs = 250)
        {
            if (_shutdownRequested)
            {
                return;
            }

            _shutdownRequested = true;

            if (_runSynchronouslyForTests)
            {
                ProcessAllPendingJobs();
                DropUnsentEphemeralUpload();
                return;
            }

            try
            {
                if (_wakeSignal != null)
                {
                    _wakeSignal.Set();
                }
            }
            catch
            {
            }

            bool exited = true;
            if (_thread != null && _thread.IsAlive)
            {
                try
                {
                    exited = _thread.Join(timeoutMs > 0 ? timeoutMs : 250);
                }
                catch
                {
                    exited = false;
                }
            }

            DropUnsentEphemeralUpload();

            if (exited && _wakeSignal != null)
            {
                try
                {
                    _wakeSignal.Dispose();
                }
                catch
                {
                }
            }
        }

        private void DropUnsentEphemeralUpload()
        {
            QueuedBatchMetadata droppedMeta = default;
            bool hadEphemeral = false;

            lock (_sync)
            {
                if (_hasPreparedUpload && _preparedUpload.IsEphemeral)
                {
                    droppedMeta = _preparedUpload.Metadata;
                    _preparedUpload = default;
                    _hasPreparedUpload = false;
                    hadEphemeral = true;
                }
            }

            if (hadEphemeral)
            {
                _diskQueue.RecordDroppedBatch(
                    droppedMeta.Sequence,
                    droppedMeta.WindowStartUs,
                    droppedMeta.ClosedUs,
                    droppedMeta.CarriedDroppedCount,
                    droppedMeta.CarriedFirstDroppedSequence,
                    droppedMeta.CarriedDropStartUs,
                    droppedMeta.CarriedDropEndUs);
            }

            DrainRemainingEphemeralFlushQueueAsDropped();
        }

        private void DrainRemainingEphemeralFlushQueueAsDropped()
        {
            while (true)
            {
                PreparedUpload item;
                lock (_sync)
                {
                    if (_ephemeralFlushQueue.Count == 0)
                    {
                        return;
                    }

                    item = _ephemeralFlushQueue.Dequeue();
                }

                QueuedBatchMetadata m = item.Metadata;
                _diskQueue.RecordDroppedBatch(
                    m.Sequence,
                    m.WindowStartUs,
                    m.ClosedUs,
                    m.CarriedDroppedCount,
                    m.CarriedFirstDroppedSequence,
                    m.CarriedDropStartUs,
                    m.CarriedDropEndUs);
            }
        }

        private void EnqueueAck(AckKind kind, in PreparedUpload upload)
        {
            lock (_sync)
            {
                _ackQueue.Enqueue(new AckJob
                {
                    Kind = kind,
                    Metadata = upload.Metadata,
                    IsEphemeral = upload.IsEphemeral
                });
            }

            SignalOrRun();
        }

        private void SignalOrRun()
        {
            if (_runSynchronouslyForTests)
            {
                ProcessAllPendingJobs();
                return;
            }

            try
            {
                if (_wakeSignal != null && !_shutdownRequested)
                {
                    _wakeSignal.Set();
                }
            }
            catch
            {
            }
        }

        private void WorkerLoop()
        {
            while (true)
            {
                try
                {
                    ProcessAllPendingJobs();
                }
                catch
                {
                    // Total fault containment: worker loop never terminates unexpectedly on transient errors.
                }

                if (_shutdownRequested)
                {
                    // Drain any final batches queued right before shutdown.
                    try { ProcessAllPendingJobs(); } catch { }
                    return;
                }

                try
                {
                    _wakeSignal.WaitOne(500);
                }
                catch
                {
                    if (_shutdownRequested) return;
                }
            }
        }

        private void ProcessAllPendingJobs()
        {
            // 1. Startup disk loads (disk batch queue + Staging/Production CollectionHistory + Decision 209 feature store off main thread)
            while (TryDequeueStartupLoad(out StartupLoadJob loadJob))
            {
                _diskQueue.LoadFromDisk(loadJob.NowUtcMs, loadJob.ActiveOrg, loadJob.ActiveDeployment, loadJob.ActiveSource);
                CollectionHistory loadedStaging = _historyStore != null
                    ? _historyStore.LoadFromDisk(NX10Environment.Staging)
                    : default;
                CollectionHistory loadedProduction = _historyStore != null
                    ? _historyStore.LoadFromDisk(NX10Environment.Production)
                    : default;

                AdPropensityFeatureSnapshot loadedStagingFeat = null;
                AdPropensityFeatureSnapshot loadedProductionFeat = null;
                if (_featureStore != null)
                {
                    loadedStagingFeat = _featureStore.LoadFromDisk(NX10Environment.Staging, out bool recoveredStaging);
                    if (recoveredStaging)
                    {
                        _featureStore.SaveToDisk(NX10Environment.Staging, loadedStagingFeat);
                    }

                    loadedProductionFeat = _featureStore.LoadFromDisk(NX10Environment.Production, out bool recoveredProd);
                    if (recoveredProd)
                    {
                        _featureStore.SaveToDisk(NX10Environment.Production, loadedProductionFeat);
                    }
                }

                lock (_sync)
                {
                    _loadedStagingHistory = loadedStaging;
                    _loadedProductionHistory = loadedProduction;
                    _loadedStagingFeatures.CopyFrom(loadedStagingFeat);
                    _loadedProductionFeatures.CopyFrom(loadedProductionFeat);
                    if (_startupLoadQueue.Count == 0)
                    {
                        _isStartupLoadComplete = true;
                    }
                }
            }

            // 2. Scope filtering (org/deployment/source)
            while (TryDequeueScopeFilter(out ScopeFilterJob scopeJob))
            {
                _diskQueue.DiscardMismatchedScope(scopeJob.ActiveOrg, scopeJob.ActiveDeployment, scopeJob.ActiveSource);
            }

            // 3. Upload acknowledgements (delete or keep on disk)
            while (TryDequeueAck(out AckJob ack))
            {
                ProcessAck(in ack);
            }

            // 4. Encode & persist closed batches
            while (TryDequeueEncode(out EncodeJob job))
            {
                ProcessEncodeJob(in job);
            }

            // 5. Coalesced per-environment CollectionHistory saves (at most one tiny atomic write per env per cycle)
            if (TryClaimHistorySave(NX10Environment.Staging, out CollectionHistory stagingHistoryToSave))
            {
                if (_historyStore != null)
                {
                    _historyStore.SaveToDisk(NX10Environment.Staging, stagingHistoryToSave);
                }
            }

            if (TryClaimHistorySave(NX10Environment.Production, out CollectionHistory productionHistoryToSave))
            {
                if (_historyStore != null)
                {
                    _historyStore.SaveToDisk(NX10Environment.Production, productionHistoryToSave);
                }
            }

            // 5b. Coalesced per-environment Decision 209 feature store saves
            if (TryClaimFeaturesSave(NX10Environment.Staging, out AdPropensityFeatureSnapshot stagingFeaturesToSave))
            {
                if (_featureStore != null)
                {
                    _featureStore.SaveToDisk(NX10Environment.Staging, stagingFeaturesToSave);
                }
            }

            if (TryClaimFeaturesSave(NX10Environment.Production, out AdPropensityFeatureSnapshot productionFeaturesToSave))
            {
                if (_featureStore != null)
                {
                    _featureStore.SaveToDisk(NX10Environment.Production, productionFeaturesToSave);
                }
            }

            // 5c. Off-main-thread .sentis model cache saves & loads
            while (TryDequeueModelCacheSave(out ModelCacheSaveJob saveJob))
            {
                if (_modelCache != null)
                {
                    _modelCache.SaveModelToCache(saveJob.Url, saveJob.Bytes);
                }
            }

            while (TryDequeueModelCacheLoad(out ModelCacheLoadJob cacheLoadJob))
            {
                byte[] cachedBytes = null;
                if (_modelCache != null)
                {
                    _modelCache.TryLoadCachedModel(cacheLoadJob.Url, out cachedBytes);
                }

                lock (_sync)
                {
                    _loadedCachedModels.Enqueue(new LoadedCachedModelResult
                    {
                        RequestId = cacheLoadJob.RequestId,
                        Url = cacheLoadJob.Url,
                        Bytes = cachedBytes
                    });
                }
            }

            // 6. Immediate off-main-thread lifecycle batch flushes (after Step 4 encode & Step 5 history/feature saves)
            while (TryDequeueFlushJob(out FlushUploadsJob flushJob))
            {
                ProcessLifecycleFlush(in flushJob);
            }

            // 7. Prepare next upload payload off disk if requested
            if (TryClaimPrepareRequest(out long nowUtcMs))
            {
                ProcessPrepareUpload(nowUtcMs);
            }
        }

        private bool TryClaimHistorySave(NX10Environment environment, out CollectionHistory snapshot)
        {
            lock (_sync)
            {
                if (environment == NX10Environment.Staging)
                {
                    if (!_hasPendingStagingHistorySave)
                    {
                        snapshot = default;
                        return false;
                    }

                    snapshot = _pendingStagingHistoryToSave;
                    _hasPendingStagingHistorySave = false;
                    return true;
                }

                if (!_hasPendingProductionHistorySave)
                {
                    snapshot = default;
                    return false;
                }

                snapshot = _pendingProductionHistoryToSave;
                _hasPendingProductionHistorySave = false;
                return true;
            }
        }

        private bool TryClaimFeaturesSave(NX10Environment environment, out AdPropensityFeatureSnapshot snapshot)
        {
            lock (_sync)
            {
                if (environment == NX10Environment.Staging)
                {
                    if (!_hasPendingStagingFeaturesSave)
                    {
                        snapshot = null;
                        return false;
                    }

                    snapshot = _pendingStagingFeaturesToSave;
                    _pendingStagingFeaturesToSave = null;
                    _hasPendingStagingFeaturesSave = false;
                    return true;
                }

                if (!_hasPendingProductionFeaturesSave)
                {
                    snapshot = null;
                    return false;
                }

                snapshot = _pendingProductionFeaturesToSave;
                _pendingProductionFeaturesToSave = null;
                _hasPendingProductionFeaturesSave = false;
                return true;
            }
        }

        private bool TryDequeueModelCacheLoad(out ModelCacheLoadJob job)
        {
            lock (_sync)
            {
                if (_modelCacheLoadQueue.Count == 0)
                {
                    job = default;
                    return false;
                }
                job = _modelCacheLoadQueue.Dequeue();
                return true;
            }
        }

        private bool TryDequeueModelCacheSave(out ModelCacheSaveJob job)
        {
            lock (_sync)
            {
                if (_modelCacheSaveQueue.Count == 0)
                {
                    job = default;
                    return false;
                }
                job = _modelCacheSaveQueue.Dequeue();
                return true;
            }
        }

        private void ProcessAck(in AckJob ack)
        {
            try
            {
                if (ack.Kind == AckKind.Success)
                {
                    if (!ack.IsEphemeral)
                    {
                        _diskQueue.Delete(in ack.Metadata);
                    }
                    _diskQueue.NotifyUploadSucceeded();
                }
                else if (ack.Kind == AckKind.PermanentRefusal)
                {
                    if (!ack.IsEphemeral)
                    {
                        _diskQueue.Delete(in ack.Metadata);
                    }

                    // Roll back any dropped-batch report carried by a permanently refused batch
                    // so the next batch that succeeds delivers the cumulative drop accounting.
                    if (ack.Metadata.CarriedDroppedCount > 0u)
                    {
                        _diskQueue.RestoreCarriedDropReport(
                            ack.Metadata.CarriedDroppedCount,
                            ack.Metadata.CarriedFirstDroppedSequence,
                            ack.Metadata.CarriedDropStartUs,
                            ack.Metadata.CarriedDropEndUs);
                    }
                }
                else if (ack.Kind == AckKind.RetryableFailure)
                {
                    if (ack.IsEphemeral)
                    {
                        // Disk queue disabled (queue_max_bytes == 0 || queue_max_age_s == 0):
                        // failed immediate send cannot be queued, so drop and count it (session.proto line 208).
                        _diskQueue.RecordDroppedBatch(
                            ack.Metadata.Sequence,
                            ack.Metadata.WindowStartUs,
                            ack.Metadata.ClosedUs,
                            ack.Metadata.CarriedDroppedCount,
                            ack.Metadata.CarriedFirstDroppedSequence,
                            ack.Metadata.CarriedDropStartUs,
                            ack.Metadata.CarriedDropEndUs);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                lock (_sync)
                {
                    _uploadInFlight = false;
                }
            }
        }

        private void ProcessEncodeJob(in EncodeJob job)
        {
            Batch batch = job.Batch;
            if (batch == null)
            {
                return;
            }

            ulong seq = batch.Header != null ? batch.Header.Sequence : 0UL;
            long windowStartUs = batch.Header != null ? batch.Header.WindowStartUs : 0L;
            long closedUs = batch.Header != null ? batch.Header.ClosedUs : 0L;
            string idOrg = batch.Header != null ? batch.Header.IdOrg : string.Empty;
            string idDep = batch.Header != null ? batch.Header.IdDeployment : string.Empty;
            string idSrc = batch.Header != null ? batch.Header.IdSource : string.Empty;
            string idSes = batch.Header != null ? batch.Header.IdSession : string.Empty;

            // Extract carried drop-report metadata before batch is recycled so eviction/failure can roll it back.
            uint carriedDropCount = 0u;
            ulong carriedFirstSeq = 0UL;
            long carriedDropStartUs = 0L;
            long carriedDropEndUs = 0L;
            if (batch.Header != null && batch.Header.BatchesDropped > 0u)
            {
                carriedDropCount = batch.Header.BatchesDropped;
                for (int i = 0; i < batch.Gaps.Count; i++)
                {
                    GapRecord g = batch.Gaps[i];
                    if (g.Cause == GapCause.BatchesDropped)
                    {
                        if (g.BatchesDropped > 0u)
                        {
                            carriedDropCount = g.BatchesDropped;
                        }
                        carriedFirstSeq = g.FirstDroppedSequence;
                        carriedDropStartUs = g.StartTimeUs;
                        carriedDropEndUs = g.EndTimeUs;
                        break;
                    }
                }
            }

            try
            {
                if (!BatchProtobufCodec.TryEncodeBatch(batch, _wireWriter, out string encodeErr))
                {
                    _diskQueue.RecordDroppedBatch(
                        seq, windowStartUs, closedUs,
                        carriedDropCount, carriedFirstSeq, carriedDropStartUs, carriedDropEndUs);
                    RecordWorkerDiagnostic("batch_encode_failed", encodeErr ?? "Protobuf encoding failed.");
                    return;
                }

                int unzippedBytes = _wireWriter.Length;
                if (unzippedBytes > BatchConstants.MaxUnzippedBytes)
                {
                    _diskQueue.RecordDroppedBatch(
                        seq, windowStartUs, closedUs,
                        carriedDropCount, carriedFirstSeq, carriedDropStartUs, carriedDropEndUs);
                    RecordWorkerDiagnostic(
                        "batch_too_large_unzipped",
                        "Encoded batch (" + unzippedBytes + " bytes) exceeds W8-26 262144-byte unzipped limit; dropped.");
                    return;
                }

                byte[] payloadBuf;
                int payloadLen;

                if (job.Compress)
                {
                    _compressStream.SetLength(0);
                    _compressStream.Position = 0;
                    using (GZipStream gzip = new GZipStream(_compressStream, CompressionLevel.Fastest, true))
                    {
                        if (unzippedBytes > 0)
                        {
                            gzip.Write(_wireWriter.Buffer, 0, unzippedBytes);
                        }
                    }

                    payloadBuf = _compressStream.GetBuffer();
                    payloadLen = (int)_compressStream.Length;
                }
                else
                {
                    payloadBuf = _wireWriter.Buffer;
                    payloadLen = unzippedBytes;
                }

                if (payloadLen > BatchConstants.MaxUploadBytes)
                {
                    _diskQueue.RecordDroppedBatch(
                        seq, windowStartUs, closedUs,
                        carriedDropCount, carriedFirstSeq, carriedDropStartUs, carriedDropEndUs);
                    RecordWorkerDiagnostic(
                        "batch_too_large_upload",
                        "Upload payload (" + payloadLen + " bytes) exceeds W8-26 262144-byte upload limit; dropped.");
                    return;
                }

                if (_diskQueue.IsDiskQueueDisabled)
                {
                    // Zero queue limit (session.proto line 208): only hand off if transport can send immediately
                    // right now (or via an active/pending lifecycle flush). Otherwise drop immediately without
                    // allocating or holding closed batch bytes in RAM.
                    bool handedOff = false;
                    lock (_sync)
                    {
                        if (_flushTransport != null
                            && (_flushQueue.Count > 0 || _lifecycleFlushPending)
                            && !_uploadInFlight
                            && !_hasPreparedUpload
                            && _ephemeralFlushQueue.Count < 8)
                        {
                            byte[] copy = new byte[payloadLen];
                            Buffer.BlockCopy(payloadBuf, 0, copy, 0, payloadLen);
                            QueuedBatchMetadata ephemeralMeta = new QueuedBatchMetadata(
                                null,
                                seq,
                                idOrg,
                                idDep,
                                idSrc,
                                idSes,
                                windowStartUs,
                                closedUs,
                                job.EnqueuedUtcMs,
                                payloadLen,
                                payloadLen,
                                job.Compress,
                                carriedDropCount,
                                carriedFirstSeq,
                                carriedDropStartUs,
                                carriedDropEndUs);
                            _ephemeralFlushQueue.Enqueue(new PreparedUpload(ephemeralMeta, copy, true));
                            handedOff = true;
                        }
                        else if (_canAcceptImmediateUpload && !_uploadInFlight && !_hasPreparedUpload)
                        {
                            byte[] copy = new byte[payloadLen];
                            Buffer.BlockCopy(payloadBuf, 0, copy, 0, payloadLen);
                            QueuedBatchMetadata ephemeralMeta = new QueuedBatchMetadata(
                                null,
                                seq,
                                idOrg,
                                idDep,
                                idSrc,
                                idSes,
                                windowStartUs,
                                closedUs,
                                job.EnqueuedUtcMs,
                                payloadLen,
                                payloadLen,
                                job.Compress,
                                carriedDropCount,
                                carriedFirstSeq,
                                carriedDropStartUs,
                                carriedDropEndUs);
                            _preparedUpload = new PreparedUpload(ephemeralMeta, copy, true);
                            _hasPreparedUpload = true;
                            _prepareUploadRequested = false;
                            handedOff = true;
                        }
                    }

                    if (!handedOff)
                    {
                        _diskQueue.RecordDroppedBatch(
                            seq, windowStartUs, closedUs,
                            carriedDropCount, carriedFirstSeq, carriedDropStartUs, carriedDropEndUs);
                    }
                    return;
                }

                _diskQueue.Enqueue(
                    seq,
                    idOrg,
                    idDep,
                    idSrc,
                    idSes,
                    windowStartUs,
                    closedUs,
                    job.EnqueuedUtcMs,
                    job.Compress,
                    payloadBuf,
                    0,
                    payloadLen,
                    out _,
                    carriedDropCount,
                    carriedFirstSeq,
                    carriedDropStartUs,
                    carriedDropEndUs);
            }
            catch (Exception ex)
            {
                _diskQueue.RecordDroppedBatch(
                    seq, windowStartUs, closedUs,
                    carriedDropCount, carriedFirstSeq, carriedDropStartUs, carriedDropEndUs);
                RecordWorkerDiagnostic("worker_encode_exception", ex.Message);
            }
            finally
            {
                // Closed batch is immediately released from worker back to main-thread pool!
                lock (_sync)
                {
                    _recycledBatches.Enqueue(batch);
                }
            }
        }

        private void ProcessPrepareUpload(long nowUtcMs)
        {
            string lastFailedPath = null;
            while (_diskQueue.TryPeekOldest(nowUtcMs, out QueuedBatchMetadata meta))
            {
                if (_diskQueue.TryReadPayload(in meta, out byte[] payload))
                {
                    lock (_sync)
                    {
                        if (!_hasPreparedUpload && !_uploadInFlight)
                        {
                            _preparedUpload = new PreparedUpload(meta, payload, false);
                            _hasPreparedUpload = true;
                        }
                    }
                    return;
                }

                // Guard against spinning if a transient I/O error leaves the same file at queue head.
                if (string.Equals(meta.FilePath, lastFailedPath, StringComparison.Ordinal))
                {
                    return;
                }
                lastFailedPath = meta.FilePath;
            }
        }

        private void ProcessLifecycleFlush(in FlushUploadsJob job)
        {
            if (_flushTransport == null
                || string.IsNullOrEmpty(job.BatchEndpoint)
                || string.IsNullOrEmpty(job.BearerToken))
            {
                DrainRemainingEphemeralFlushQueueAsDropped();
                return;
            }

            long startTicks = Stopwatch.GetTimestamp();

            while (true)
            {
                int elapsedMs = ComputeElapsedMsInt(startTicks);
                if (elapsedMs >= job.TotalBudgetMs)
                {
                    DrainRemainingEphemeralFlushQueueAsDropped();
                    break;
                }

                PreparedUpload ephemeralItem = default;
                bool hasEphemeral = false;

                lock (_sync)
                {
                    if (_uploadInFlight || _hasPreparedUpload)
                    {
                        // Main-thread UnityWebRequest owns an active or prepared upload; never double-send.
                        break;
                    }

                    if (_ephemeralFlushQueue.Count > 0)
                    {
                        ephemeralItem = _ephemeralFlushQueue.Dequeue();
                        hasEphemeral = true;
                    }

                    _uploadInFlight = true;
                }

                try
                {
                    QueuedBatchMetadata meta = default;
                    byte[] payload = null;
                    bool isEphemeral = false;

                    if (hasEphemeral)
                    {
                        meta = ephemeralItem.Metadata;
                        payload = ephemeralItem.Payload;
                        isEphemeral = true;
                    }
                    else
                    {
                        bool foundDiskBatch = false;
                        string lastFailedPath = null;
                        while (_diskQueue.TryPeekOldest(job.NowUtcMs, out QueuedBatchMetadata candidateMeta))
                        {
                            if (_diskQueue.TryReadPayload(in candidateMeta, out byte[] candidatePayload))
                            {
                                meta = candidateMeta;
                                payload = candidatePayload;
                                isEphemeral = false;
                                foundDiskBatch = true;
                                break;
                            }

                            if (string.Equals(candidateMeta.FilePath, lastFailedPath, StringComparison.Ordinal))
                            {
                                break;
                            }
                            lastFailedPath = candidateMeta.FilePath;
                        }

                        if (!foundDiskBatch)
                        {
                            break;
                        }
                    }

                    int nowElapsedMs = ComputeElapsedMsInt(startTicks);
                    int remMs = Math.Max(150, Math.Min(job.PerRequestTimeoutMs, job.TotalBudgetMs - nowElapsedMs));
                    int payloadLen = payload != null ? payload.Length : 0;
                    int timeoutSec = Math.Max(1, (remMs + 999) / 1000);

                    HttpRequestSpec spec = new HttpRequestSpec(
                        job.BatchEndpoint,
                        job.BearerToken,
                        "application/x-protobuf",
                        meta.IsCompressed ? "gzip" : null,
                        payload,
                        payloadLen,
                        timeoutSec,
                        "POST");

                    HttpResponseResult result;
                    try
                    {
                        result = _flushTransport.SendPostBlocking(in spec, remMs);
                    }
                    catch (Exception ex)
                    {
                        result = new HttpResponseResult(0L, null, 0, 0u, ex.Message);
                    }

                    if (_onWorkerUploadCompleted != null)
                    {
                        try
                        {
                            _onWorkerUploadCompleted(result.StatusCode);
                        }
                        catch
                        {
                        }
                    }

                    // 2xx: intake holds the batch -> delete local .abq copy and continue flushing next batch.
                    if (result.StatusCode >= 200L && result.StatusCode < 300L)
                    {
                        if (result.Body != null && result.BodyLength > 0)
                        {
                            BatchProtobufCodec.TryDecodeUploadResponse(result.Body, 0, result.BodyLength, out _);
                        }

                        if (!isEphemeral)
                        {
                            _diskQueue.Delete(in meta);
                        }
                        _diskQueue.NotifyUploadSucceeded();
                        continue;
                    }

                    // 401, 408, 429, 5xx, or <= 0 (offline/timeout): keep disk batch untouched and stop flush loop.
                    if (result.StatusCode == 401L
                        || result.StatusCode == 408L
                        || result.StatusCode == 429L
                        || result.StatusCode >= 500L
                        || result.StatusCode <= 0L)
                    {
                        if (isEphemeral)
                        {
                            _diskQueue.RecordDroppedBatch(
                                meta.Sequence,
                                meta.WindowStartUs,
                                meta.ClosedUs,
                                meta.CarriedDroppedCount,
                                meta.CarriedFirstDroppedSequence,
                                meta.CarriedDropStartUs,
                                meta.CarriedDropEndUs);
                            DrainRemainingEphemeralFlushQueueAsDropped();
                        }
                        break;
                    }

                    // Any other status (400, 403, 413, etc.): permanent refusal -> delete & roll back carried drop report.
                    if (!isEphemeral)
                    {
                        _diskQueue.Delete(in meta);
                    }

                    if (meta.CarriedDroppedCount > 0u)
                    {
                        _diskQueue.RestoreCarriedDropReport(
                            meta.CarriedDroppedCount,
                            meta.CarriedFirstDroppedSequence,
                            meta.CarriedDropStartUs,
                            meta.CarriedDropEndUs);
                    }

                    RecordWorkerDiagnostic(
                        "upload_refused_" + result.StatusCode,
                        "Batch permanently refused with HTTP " + result.StatusCode);
                }
                catch (Exception ex)
                {
                    RecordWorkerDiagnostic("worker_flush_exception", ex.Message);
                    break;
                }
                finally
                {
                    lock (_sync)
                    {
                        _uploadInFlight = false;
                    }
                }
            }

            DrainRemainingEphemeralFlushQueueAsDropped();
        }

        private bool TryDequeueFlushJob(out FlushUploadsJob job)
        {
            lock (_sync)
            {
                if (_flushQueue.Count == 0)
                {
                    job = default;
                    return false;
                }

                job = _flushQueue.Dequeue();
                return true;
            }
        }

        private static int ComputeElapsedMsInt(long startTicks)
        {
            long delta = Stopwatch.GetTimestamp() - startTicks;
            if (delta <= 0L || Stopwatch.Frequency <= 0L)
            {
                return 0;
            }

            long ms = (delta * 1000L) / Stopwatch.Frequency;
            if (ms <= 0L) return 0;
            if (ms >= int.MaxValue) return int.MaxValue;
            return (int)ms;
        }

        private bool TryDequeueStartupLoad(out StartupLoadJob job)
        {
            lock (_sync)
            {
                if (_startupLoadQueue.Count == 0)
                {
                    job = default;
                    return false;
                }
                job = _startupLoadQueue.Dequeue();
                return true;
            }
        }

        private bool TryDequeueScopeFilter(out ScopeFilterJob job)
        {
            lock (_sync)
            {
                if (_scopeFilterQueue.Count == 0)
                {
                    job = default;
                    return false;
                }
                job = _scopeFilterQueue.Dequeue();
                return true;
            }
        }

        private bool TryDequeueAck(out AckJob job)
        {
            lock (_sync)
            {
                if (_ackQueue.Count == 0)
                {
                    job = default;
                    return false;
                }
                job = _ackQueue.Dequeue();
                return true;
            }
        }

        private bool TryDequeueEncode(out EncodeJob job)
        {
            lock (_sync)
            {
                if (_encodeQueue.Count == 0)
                {
                    job = default;
                    return false;
                }
                job = _encodeQueue.Dequeue();
                return true;
            }
        }

        private bool TryClaimPrepareRequest(out long nowUtcMs)
        {
            lock (_sync)
            {
                if (!_prepareUploadRequested || _hasPreparedUpload || _uploadInFlight)
                {
                    nowUtcMs = 0L;
                    return false;
                }

                _prepareUploadRequested = false;
                nowUtcMs = _prepareUploadNowUtcMs;
                return true;
            }
        }

        private void RecordWorkerDiagnostic(string code, string detail)
        {
            lock (_sync)
            {
                if (_workerDiagnostics.Count < 32)
                {
                    _workerDiagnostics.Enqueue(new WorkerDiagnostic { Code = code, Detail = detail });
                }
            }
        }
    }
}
