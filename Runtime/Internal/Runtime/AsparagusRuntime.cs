using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Encoding;
using Asparagus.Sdk.Internal.Inference;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Pipeline;
using Asparagus.Sdk.Internal.Storage;
using Asparagus.Sdk.Internal.Time;
using Asparagus.Sdk.Internal.Tracking;

namespace Asparagus.Sdk.Internal.Runtime
{
    public sealed class AsparagusRuntimeOptions
    {
        public SdkVersion SdkVersion = new SdkVersion(1, 4, 0);
        public string StorageBaseDirectory;
        public IClockSource ClockSource;
        public IHttpTransport HttpTransport;
        public IMotionCaptureSource MotionSource;
        public ITouchCaptureSource TouchSource;
        public IScreenInfoProvider ScreenInfoProvider;
        public ISystemStateProvider SystemStateProvider;
        public IDeviceMetadataProvider DeviceMetadataProvider;
        public RetryBackoffPolicy RetryPolicy;
        public AsparagusConfiguration Configuration;
        public bool? IsEditorOrDevelopmentBuildOverride;
        public AsparagusBuildContext? BuildContextOverride;
        public IAsparagusLogger Logger;
        public bool RunWorkerSynchronouslyForTests;
        public bool AutoLoadDiskQueueOnStart = true;
        public IAdPropensityModelRunner ModelRunner;
    }

    /// <summary>
    /// Pure-C# end-to-end Asparagus runtime engine coordinating clocks, state, events/spans,
    /// native/Unity sensor capture, system state monitoring, batch windowing, background disk
    /// persistence, network transport, and lifecycle transitions.
    /// </summary>
    public sealed class AsparagusRuntime : IEventSink, IStateSink, IDisposable
    {
        private sealed class MotionDrainAdapter : IMotionSampleConsumer
        {
            private readonly AsparagusRuntime _owner;

            public MotionDrainAdapter(AsparagusRuntime owner)
            {
                _owner = owner;
            }

            public void OnMotionSample(in RawMotionSample sample)
            {
                _owner._pendingMotionDrain.Add(sample);
            }
        }

        private sealed class TouchDrainAdapter : ITouchSampleConsumer
        {
            private readonly AsparagusRuntime _owner;

            public TouchDrainAdapter(AsparagusRuntime owner)
            {
                _owner = owner;
            }

            public void OnTouchSample(in RawTouchSample sample)
            {
                _owner._pendingTouchDrain.Add(sample);
            }
        }

        private sealed class MotionSessionTimeComparer : IComparer<RawMotionSample>
        {
            private readonly BatchWindowCoordinator _coordinator;

            public MotionSessionTimeComparer(BatchWindowCoordinator coordinator)
            {
                _coordinator = coordinator;
            }

            public int Compare(RawMotionSample a, RawMotionSample b)
            {
                long aUs = _coordinator.TryMapSampleToSessionUs(a.Clock, a.TimeUs, out long mappedA) ? mappedA : long.MinValue;
                long bUs = _coordinator.TryMapSampleToSessionUs(b.Clock, b.TimeUs, out long mappedB) ? mappedB : long.MinValue;
                return aUs.CompareTo(bUs);
            }
        }

        private sealed class TouchSessionTimeComparer : IComparer<RawTouchSample>
        {
            private readonly BatchWindowCoordinator _coordinator;

            public TouchSessionTimeComparer(BatchWindowCoordinator coordinator)
            {
                _coordinator = coordinator;
            }

            public int Compare(RawTouchSample a, RawTouchSample b)
            {
                long aUs = _coordinator.TryMapSampleToSessionUs(Clock.Unity, a.TimeUs, out long mappedA) ? mappedA : long.MinValue;
                long bUs = _coordinator.TryMapSampleToSessionUs(Clock.Unity, b.TimeUs, out long mappedB) ? mappedB : long.MinValue;
                return aUs.CompareTo(bUs);
            }
        }

        private readonly SdkVersion _sdkVersion;
        private readonly IClockSource _clockSource;
        private readonly SessionClock _sessionClock;
        private readonly WindowCallOrder _callOrder;
        private readonly DiagnosticRecorder _diagnostics;
        private readonly StateTracker _stateTracker;
        private readonly EventAndSpanTracker _eventTracker;
        private readonly MotionWindowAggregator _motionAggregator;
        private readonly TouchWindowAggregator _touchAggregator;
        private readonly IScreenInfoProvider _screenInfoProvider;
        private readonly ScreenTracker _screenTracker;
        private readonly IMotionCaptureSource _motionSource;
        private readonly CompositeMotionCaptureCoordinator _motionCoordinator;
        private readonly ITouchCaptureSource _touchSource;
        private readonly SystemStateMonitor _systemStateMonitor;
        private readonly IDeviceMetadataProvider _deviceMetadataProvider;
        private readonly DiskBatchQueue _diskQueue;
        private readonly CollectionHistoryStore _historyStore;
        private readonly AdPropensityFeatureStore _featureStore;
        private readonly AdPropensityModelCache _modelCache;
        private readonly IAdPropensityModelRunner _modelRunner;
        private readonly RetryBackoffPolicy _retryPolicy;
        private readonly BatchWindowCoordinator _windowCoordinator;
        private readonly AsparagusWorker _worker;
        private readonly IHttpTransport _httpTransport;
        private readonly AsparagusTransportCoordinator _transport;
        private readonly CoreEventSender _coreEventSender;
        private readonly AsparagusStateApi _stateApi;

        // Pre-cached delegates, adapters, and reusable drain buffers -> 0 bytes allocated per frame in Tick()
        private readonly Action<Batch> _onBatchClosedAction;
        private readonly Action<Batch> _recycleBatchAction;
        private readonly MotionDrainAdapter _motionDrainAdapter;
        private readonly TouchDrainAdapter _touchDrainAdapter;
        private readonly List<RawMotionSample> _pendingMotionDrain = new List<RawMotionSample>(256);
        private readonly List<RawTouchSample> _pendingTouchDrain = new List<RawTouchSample>(64);
        private readonly MotionSessionTimeComparer _motionTimeComparer;
        private readonly TouchSessionTimeComparer _touchTimeComparer;

        // Reusable scratch dictionary for FireEvent legacy shim
        private readonly object _fireEventLock = new object();
        private readonly Dictionary<string, Value> _fireEventScratch = new Dictionary<string, Value>(8, StringComparer.Ordinal);
        private readonly Dictionary<string, Value> _lastSessionProperties = new Dictionary<string, Value>(8, StringComparer.Ordinal);

        private struct EnvironmentHistoryBaseline
        {
            public bool InitializedFromWorker;
            public uint SessionsBefore;
            public ulong CollectedSecondsBefore;
            public uint LongestSessionSecondsBefore;
        }

        private readonly object _configLock = new object();
        private AsparagusConfiguration _configuration;
        private readonly bool? _isEditorOrDevelopmentBuildOverride;
        private readonly AsparagusBuildContext? _buildContextOverride;
        private readonly IAsparagusLogger _logger;
        private string _localStatusDetail = string.Empty;

        private DeviceMetadataSnapshot _lastDeviceMetadata;
        private string _lastControlPlaneBaseUrl = string.Empty;
        private string _lastApiKey = string.Empty;
        private string _lastAppVersion;
        private string _lastBuildNumber;
        private bool _lastDemo;

        // Environment-scoped CollectionHistory & Decision 209 ModelFeature accounting
        private EnvironmentHistoryBaseline _stagingHistory;
        private EnvironmentHistoryBaseline _productionHistory;
        private bool _stagingFeaturesLoadedFromWorker;
        private bool _productionFeaturesLoadedFromWorker;
        private readonly AdPropensityFeatureSnapshot _stagingFeatures = new AdPropensityFeatureSnapshot();
        private readonly AdPropensityFeatureSnapshot _productionFeatures = new AdPropensityFeatureSnapshot();
        private AsparagusEnvironment _pendingControlPlaneEnvironment = AsparagusEnvironment.Staging;
        private AsparagusEnvironment _activeControlPlaneEnvironment = AsparagusEnvironment.Staging;
        private bool _hasActiveControlPlaneSession;
        private long _currentSessionCollectedUs;
        private CollectionHistory _activeSessionSentHistory;

        // Ad propensity inference & advance .sentis model lifecycle (Decision 189)
        private bool _isAdPropensityPermitted;
        private uint _modelGeneration;
        private string _targetModelUrl = string.Empty;
        private bool _modelCacheCheckInFlight;
        private bool _modelDownloadInFlight;
        private bool _modelBackendMissing;
        private int _modelFetchRetryAttempt;
        private long _nextModelFetchRetrySteadyMs;

        private bool _telemetryStoppedByGame;
        private bool _hasTelemetryStopSessionUs;
        private long _telemetryStopSessionUs;
        private bool _isPaused;
        private bool _pendingForegroundEventForNextSession;
        private bool _userTouchPaused;
#if UNITY_5_3_OR_NEWER
        private bool _keyboardTouchPaused;
#endif
        private bool _isShutdown;

        public AsparagusRuntime(AsparagusRuntimeOptions options = null)
        {
            AsparagusRuntimeOptions opt = options ?? new AsparagusRuntimeOptions();
            _sdkVersion = opt.SdkVersion;
            _configuration = opt.Configuration != null ? opt.Configuration.Clone() : new AsparagusConfiguration();
            _isEditorOrDevelopmentBuildOverride = opt.IsEditorOrDevelopmentBuildOverride;
            _buildContextOverride = opt.BuildContextOverride;
            _logger = opt.Logger ?? new UnityDeveloperLogger();

            _clockSource = opt.ClockSource ?? new SystemClockSource();
            _sessionClock = new SessionClock(_clockSource);
            _callOrder = new WindowCallOrder();
            _diagnostics = new DiagnosticRecorder();
            _stateTracker = new StateTracker(_callOrder, null, _diagnostics);
            _eventTracker = new EventAndSpanTracker(_callOrder);
            _motionAggregator = new MotionWindowAggregator();
            _touchAggregator = new TouchWindowAggregator();
            _screenInfoProvider = opt.ScreenInfoProvider ?? new UnityScreenInfoProvider();
            _screenTracker = new ScreenTracker(_screenInfoProvider);

            INativeMotionBridge createdBridge = null;
            if (opt.MotionSource != null)
            {
                _motionSource = opt.MotionSource;
                _motionCoordinator = opt.MotionSource as CompositeMotionCaptureCoordinator;
            }
            else
            {
                createdBridge = UnityCaptureSourceFactory.CreatePlatformNativeBridge();
                _motionCoordinator = UnityCaptureSourceFactory.CreatePlatformMotionCoordinator(_clockSource, _diagnostics, createdBridge);
                _motionSource = _motionCoordinator;
            }

            if (_clockSource is SystemClockSource systemClock && _motionSource is ISensorClockProvider sensorClockProvider)
            {
                systemClock.SetSensorClockProvider(sensorClockProvider);
            }

            _touchSource = opt.TouchSource ?? UnityCaptureSourceFactory.CreateTouchSource(_clockSource);

            ISystemStateProvider sysStateProvider = opt.SystemStateProvider
                ?? UnityCaptureSourceFactory.CreatePlatformSystemStateProvider(createdBridge);
            _systemStateMonitor = new SystemStateMonitor(sysStateProvider, _stateTracker);
            _deviceMetadataProvider = opt.DeviceMetadataProvider ?? new UnityDeviceMetadataProvider();

            string storageRoot = ResolveStorageDirectory(opt.StorageBaseDirectory);
            _diskQueue = new DiskBatchQueue(storageRoot);
            _historyStore = new CollectionHistoryStore(storageRoot);
            _featureStore = new AdPropensityFeatureStore(storageRoot);
            _modelCache = new AdPropensityModelCache(storageRoot);
            _modelRunner = opt.ModelRunner ?? new SentisAdPropensityModelRunner();
            _retryPolicy = opt.RetryPolicy ?? new RetryBackoffPolicy();
            _windowCoordinator = new BatchWindowCoordinator(
                _clockSource,
                _sessionClock,
                _callOrder,
                _stateTracker,
                _eventTracker,
                _motionAggregator,
                _touchAggregator,
                _screenTracker,
                _diagnostics,
                _motionCoordinator,
                _diskQueue);

            _worker = new AsparagusWorker(
                _diskQueue,
                opt.RunWorkerSynchronouslyForTests,
                _historyStore,
                _featureStore,
                _modelCache);
            _httpTransport = opt.HttpTransport ?? new UnityWebRequestHttpTransport();
            _transport = new AsparagusTransportCoordinator(
                _httpTransport,
                _worker,
                _sessionClock,
                _clockSource,
                _retryPolicy,
                _diagnostics);

            _coreEventSender = new CoreEventSender(this, () => _clockSource.SteadyTimeUs);
            _stateApi = new AsparagusStateApi(this);

            _onBatchClosedAction = HandleBatchClosed;
            _recycleBatchAction = _windowCoordinator.RecycleBatch;
            _motionDrainAdapter = new MotionDrainAdapter(this);
            _touchDrainAdapter = new TouchDrainAdapter(this);
            _motionTimeComparer = new MotionSessionTimeComparer(_windowCoordinator);
            _touchTimeComparer = new TouchSessionTimeComparer(_windowCoordinator);

            _transport.HistoryProvider = GetHistoryForNextSessionStart;
            _transport.OnBeforeSessionActivated = HandleBeforeSessionActivated;
            _transport.OnSessionStarted = HandleSessionStarted;
            _transport.OnSessionStartRefused = HandleSessionStartRefused;

            if (opt.AutoLoadDiskQueueOnStart)
            {
                _worker.EnqueueStartupLoad(_clockSource.WallUtcMs);
            }
        }

        public CoreEventSender SendCoreEvent
        {
            get { return _coreEventSender; }
        }

        public AsparagusStateApi State
        {
            get { return _stateApi; }
        }

        public AsparagusAdHandle StartBannerAd(string placement = null, string customId = null)
        {
            return _coreEventSender.StartBannerAd(placement, customId);
        }

        public AsparagusAdHandle StartAd(
            AsparagusAdType type,
            string placement = null,
            int adsInSet = 1,
            int adNumber = 1,
            string groupId = null)
        {
            return _coreEventSender.StartAd(type, placement, adsInSet, adNumber, groupId);
        }

        public AsparagusOfferHandle ShowRewardedOffer(
            AsparagusOfferType type,
            double amount,
            AsparagusOfferTrigger trigger,
            string customId = null)
        {
            return _coreEventSender.ShowRewardedOffer(type, amount, trigger, customId);
        }

        public AsparagusLevelHandle StartLevel(
            string level,
            int? attemptNumber = null,
            double? difficulty = null)
        {
            return _coreEventSender.StartLevel(level, attemptNumber, difficulty);
        }

        public long CurrentSteadyTimeUs
        {
            get
            {
                try
                {
                    return _clockSource != null ? _clockSource.SteadyTimeUs : 0L;
                }
                catch
                {
                    return 0L;
                }
            }
        }

        public bool IsShutdown
        {
            get { return _isShutdown; }
        }

        public long CurrentUnityTimeUs
        {
            get
            {
                try
                {
                    return _clockSource != null ? _clockSource.UnityTimeUs : 0L;
                }
                catch
                {
                    return 0L;
                }
            }
        }

        public AsparagusTransportCoordinator Transport
        {
            get { return _transport; }
        }

        public BatchWindowCoordinator WindowCoordinator
        {
            get { return _windowCoordinator; }
        }

        public DiskBatchQueue DiskQueue
        {
            get { return _diskQueue; }
        }

        public AsparagusWorker Worker
        {
            get { return _worker; }
        }

        public void Configure(AsparagusConfiguration config)
        {
            try
            {
                lock (_configLock)
                {
                    _configuration = config != null ? config.Clone() : new AsparagusConfiguration();
                }
            }
            catch
            {
            }
        }

        public AsparagusConfiguration GetEffectiveConfiguration()
        {
            try
            {
                lock (_configLock)
                {
                    return _configuration != null ? _configuration.Clone() : new AsparagusConfiguration();
                }
            }
            catch
            {
                return new AsparagusConfiguration();
            }
        }

        public bool IsEditorOrDevelopmentBuild()
        {
            if (_isEditorOrDevelopmentBuildOverride.HasValue)
            {
                return _isEditorOrDevelopmentBuildOverride.Value;
            }

            if (_buildContextOverride.HasValue)
            {
                return _buildContextOverride.Value != AsparagusBuildContext.ReleaseBuild;
            }

            return DetectEditorOrDevelopmentBuild();
        }

        public AsparagusBuildContext GetBuildContext()
        {
            if (_buildContextOverride.HasValue)
            {
                return _buildContextOverride.Value;
            }

            if (_isEditorOrDevelopmentBuildOverride.HasValue)
            {
                return _isEditorOrDevelopmentBuildOverride.Value
                    ? AsparagusBuildContext.DevelopmentBuild
                    : AsparagusBuildContext.ReleaseBuild;
            }

            return DetectBuildContext();
        }

        internal static bool DetectEditorOrDevelopmentBuild()
        {
#if UNITY_5_3_OR_NEWER
            try
            {
                return UnityEngine.Application.isEditor || UnityEngine.Debug.isDebugBuild;
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }

        internal static AsparagusBuildContext DetectBuildContext()
        {
#if UNITY_5_3_OR_NEWER
            try
            {
                if (UnityEngine.Application.isEditor)
                {
                    return AsparagusBuildContext.UnityEditor;
                }

                if (UnityEngine.Debug.isDebugBuild)
                {
                    return AsparagusBuildContext.DevelopmentBuild;
                }

                return AsparagusBuildContext.ReleaseBuild;
            }
            catch
            {
                return AsparagusBuildContext.ReleaseBuild;
            }
#else
            return AsparagusBuildContext.ReleaseBuild;
#endif
        }

        public bool StartSession()
        {
            return StartSessionFromConfig();
        }

        public bool StartSession(Action<SessionStartResult> onCompleted)
        {
            return StartSessionFromConfig(onCompleted: onCompleted);
        }

        public bool StartSession(
            bool demo,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null)
        {
            return StartSessionFromConfig(sessionProperties, appVersion, buildNumber, demo);
        }

        public bool StartSessionFromConfig(
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool? demo = null,
            Action<SessionStartResult> onCompleted = null)
        {
            try
            {
                AsparagusConfiguration config = GetEffectiveConfiguration();
                AsparagusBuildContext buildContext = GetBuildContext();
                AsparagusEnvironment env = config.ResolveEnvironment(buildContext);

                if (_isShutdown)
                {
                    InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty, env, "SDK runtime is shut down."));
                    return false;
                }

                string baseUrl = AsparagusEndpoints.GetControlPlaneBaseUrl(env);
                string apiKey = config.ResolveApiKey(buildContext);
                bool effectiveDemo = demo.HasValue ? demo.Value : config.DemoMode;

                return StartSession(baseUrl, apiKey, sessionProperties, appVersion, buildNumber, effectiveDemo, onCompleted);
            }
            catch
            {
                InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                    false, false, 0L, string.Empty, string.Empty, AsparagusEnvironment.Staging, "Unexpected error starting session."));
                return false;
            }
        }

        public bool StartSession(
            AsparagusEnvironment environment,
            string apiKey,
            Action<SessionStartResult> onCompleted)
        {
            return StartSession(
                AsparagusEndpoints.GetControlPlaneBaseUrl(environment),
                apiKey,
                null,
                null,
                null,
                false,
                onCompleted);
        }

        public bool StartSession(
            AsparagusEnvironment environment,
            string apiKey,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool demo = false,
            Action<SessionStartResult> onCompleted = null)
        {
            return StartSession(
                AsparagusEndpoints.GetControlPlaneBaseUrl(environment),
                apiKey,
                sessionProperties,
                appVersion,
                buildNumber,
                demo,
                onCompleted);
        }

        public bool StartSession(
            string apiKey,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool demo = false)
        {
            return StartSession(
                AsparagusTransportCoordinator.DefaultControlPlaneBaseUrl,
                apiKey,
                sessionProperties,
                appVersion,
                buildNumber,
                demo);
        }

        public bool StartSession(
            string controlPlaneBaseUrl,
            string apiKey,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool demo = false,
            Action<SessionStartResult> onCompleted = null)
        {
            AsparagusEnvironment targetEnv = AsparagusEndpoints.ClassifyEnvironment(controlPlaneBaseUrl);
            try
            {
                if (_isShutdown)
                {
                    InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty, targetEnv, "SDK runtime is shut down."));
                    return false;
                }

                if (_transport.IsRefusedForAppRun)
                {
                    const string refusedMsg = "StartSession ignored: session start was already refused earlier in this app run.";
                    LogDeveloperWarning(refusedMsg);
                    InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty, targetEnv, refusedMsg));
                    return false;
                }

                if (string.IsNullOrWhiteSpace(controlPlaneBaseUrl))
                {
                    const string urlMsg = "StartSession skipped: Control Plane URL is empty.";
                    _localStatusDetail = "Missing Control Plane URL";
                    LogDeveloperWarning(urlMsg);
                    InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty, targetEnv, urlMsg));
                    return false;
                }

                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    string keyMsg = "StartSession skipped: no API key configured for " + targetEnv
                        + ". Open Tools -> Asparagus SDK -> Configuration.";
                    _localStatusDetail = "Missing API key (" + targetEnv + ")";
                    LogDeveloperWarning(keyMsg);
                    InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty, targetEnv, keyMsg));
                    return false;
                }

                _localStatusDetail = string.Empty;
                string trimmedUrl = controlPlaneBaseUrl.Trim();
                string trimmedKey = apiKey.Trim();

                _pendingControlPlaneEnvironment = AsparagusEndpoints.ClassifyEnvironment(trimmedUrl);
                _lastControlPlaneBaseUrl = trimmedUrl;
                _lastApiKey = trimmedKey;
                _lastAppVersion = appVersion;
                _lastBuildNumber = buildNumber;
                _lastDemo = demo;

                _lastSessionProperties.Clear();
                if (sessionProperties != null)
                {
                    foreach (KeyValuePair<string, Value> kv in sessionProperties)
                    {
                        if (!string.IsNullOrEmpty(kv.Key))
                        {
                            _lastSessionProperties[kv.Key] = kv.Value;
                        }
                    }
                }

                DeviceMetadataSnapshot meta = CollectDeviceMetadata(appVersion, buildNumber);
                _lastDeviceMetadata = meta;

                // Decision 162 (W7-10): app_version is required on every session start (including demo=true),
                // sent verbatim without trimming (1..1024 UTF-8 bytes).
                string resolvedAppVersion = !string.IsNullOrEmpty(appVersion)
                    ? appVersion
                    : (meta != null ? meta.AppVersion : string.Empty);
#if UNITY_5_3_OR_NEWER
                if (string.IsNullOrEmpty(resolvedAppVersion))
                {
                    try
                    {
                        string unityVersion = UnityEngine.Application.version;
                        if (!string.IsNullOrEmpty(unityVersion))
                        {
                            resolvedAppVersion = unityVersion;
                        }
                    }
                    catch
                    {
                    }
                }
#endif
                if (string.IsNullOrEmpty(resolvedAppVersion))
                {
                    resolvedAppVersion = "0.0.0";
                }
                resolvedAppVersion = Utf8StringBounds.TruncateUtf8(resolvedAppVersion, BatchConstants.MaxHeaderStringBytes);

                SessionStartRequest req = new SessionStartRequest
                {
                    ApiKey = trimmedKey,
                    DeviceIdentifier = meta != null ? meta.DeviceIdentifier : string.Empty,
                    Platform = meta != null ? meta.Platform : Platform.Unspecified,
                    Device = meta != null ? meta.DeviceProperties : null,
                    AppVersion = resolvedAppVersion,
                    BuildNumber = meta != null ? meta.BuildNumber : string.Empty,
                    Demo = demo
                };
                req.SetSdkVersion(_sdkVersion);

                foreach (KeyValuePair<string, Value> kv in _lastSessionProperties)
                {
                    req.SessionProperties[kv.Key] = kv.Value;
                }

                return _transport.StartSessionViaControlPlane(trimmedUrl, req, onCompleted);
            }
            catch
            {
                InvokeSessionStartCallback(onCompleted, new SessionStartResult(
                    false, false, 0L, string.Empty, string.Empty, targetEnv, "Unexpected error starting session."));
                return false;
            }
        }

        public bool StartSessionWithStageOverride(StageBootstrapConfig stageConfig)
        {
            try
            {
                if (_isShutdown || stageConfig == null)
                {
                    return false;
                }

                _lastControlPlaneBaseUrl = string.Empty;
                _lastApiKey = string.Empty;
                _lastDemo = false;
                _lastDeviceMetadata = CollectDeviceMetadata(null, null);

                return _transport.StartSessionWithStageOverride(stageConfig);
            }
            catch
            {
                return false;
            }
        }

        public void UpdateStageToken(string newToken)
        {
            try
            {
                if (_isShutdown) return;
                _transport.UpdateStageToken(newToken);
            }
            catch
            {
            }
        }

        public void StopSession()
        {
            try
            {
                if (_isShutdown) return;

                if (_windowCoordinator.IsSessionActive)
                {
                    long unityUs = _clockSource.UnityTimeUs;
                    bool countInHistory = PrepareWindowBeforeTerminalClose(unityUs, allowPauseBufferedDrain: true);
                    StopCaptureSources();

                    if (_windowCoordinator.CloseCurrentWindow(CloseReason.SessionEnded, out Batch finalBatch))
                    {
                        bool shouldCount = countInHistory && (!_isPaused || finalBatch.SensorBlocks.Count > 0);
                        HandleBatchClosedInternal(finalBatch, shouldCount);
                    }
                    _windowCoordinator.EndSession();
                }
                else
                {
                    StopCaptureSources();
                }

                _hasTelemetryStopSessionUs = false;
                _pendingForegroundEventForNextSession = false;
                _localStatusDetail = string.Empty;
                ResetAdPropensitySessionState();
                FoldCompletedControlPlaneSession(persistToDisk: true);
                _transport.StopSession();
            }
            catch
            {
            }
        }

        public void StopTelemetry()
        {
            try
            {
                if (_isShutdown || _telemetryStoppedByGame)
                {
                    return;
                }

                _telemetryStoppedByGame = true;

                if (_windowCoordinator.IsSessionActive && _transport.IsCollectingEnabled)
                {
                    long unityUs = _clockSource.UnityTimeUs;
                    bool countInHistory;
                    if (_isPaused)
                    {
                        DrainCaptureSourcesIfRunning(unityUs);
                        if (_motionAggregator.TotalMotionSampleCount == 0 && _windowCoordinator.TotalWindowGapCount == 0)
                        {
                            _sessionClock.SnapWindowStartToCurrentSecond();
                            _windowCoordinator.RefreshWindowOpenSnapshots();
                            countInHistory = false;
                        }
                        else
                        {
                            countInHistory = _motionAggregator.TotalMotionSampleCount > 0;
                        }
                    }
                    else
                    {
                        DrainCaptureSourcesIfRunning(unityUs);
                        countInHistory = true;
                    }

                    StopCaptureSources();

                    _hasTelemetryStopSessionUs = true;
                    _telemetryStopSessionUs = _sessionClock.CurrentSessionUs;

                    _windowCoordinator.RecordLifecycle(new LifecycleRecord(unityUs, LifecycleKind.CaptureStoppedByGame));
                    if (_windowCoordinator.CloseCurrentWindow(CloseReason.CaptureStopped, out Batch closed))
                    {
                        bool shouldCount = countInHistory && (!_isPaused || closed.SensorBlocks.Count > 0);
                        HandleBatchClosedInternal(closed, shouldCount);
                    }
                }
                else
                {
                    StopCaptureSources();
                }
            }
            catch
            {
            }
        }

        public void StartTelemetry()
        {
            try
            {
                if (_isShutdown || !_telemetryStoppedByGame)
                {
                    return;
                }

                _telemetryStoppedByGame = false;

                if (_windowCoordinator.IsSessionActive && _transport.IsCollectingEnabled)
                {
                    // Snap window start & open snapshots before recording the CaptureStopped gap so
                    // stopped-telemetry silence never emits catch-up batches or inflates CollectionHistory.
                    _sessionClock.SnapWindowStartToCurrentSecond();
                    _windowCoordinator.RefreshWindowOpenSnapshots();

                    long nowUnityUs = _clockSource.UnityTimeUs;
                    FlushPendingTelemetryStoppedGap();

                    _windowCoordinator.RecordLifecycle(new LifecycleRecord(nowUnityUs, LifecycleKind.CaptureStartedByGame));

                    if (!_isPaused)
                    {
                        StartCaptureSources(_transport.ActiveSettings);
                    }
                }
            }
            catch
            {
            }
        }

        public void SetTouchPaused(bool paused)
        {
            try
            {
                if (_isShutdown) return;

                _userTouchPaused = paused;
                ApplyEffectiveTouchPaused();
            }
            catch
            {
            }
        }

        public void SendEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
        {
            try
            {
                if (_isShutdown || string.IsNullOrEmpty(eventName))
                {
                    return;
                }

                if (_hasActiveControlPlaneSession)
                {
                    RecordGameEventForAdPropensity(eventName, eventData);
                }

                if (!CanRecordGameData())
                {
                    return;
                }

                _windowCoordinator.RecordEvent(eventName, eventData, false, null, span, _onBatchClosedAction);
            }
            catch
            {
            }
        }

        public void SendOutcomeEvent(string eventName, string outcome, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
        {
            try
            {
                if (_isShutdown || string.IsNullOrEmpty(eventName))
                {
                    return;
                }

                if (_hasActiveControlPlaneSession)
                {
                    RecordGameEventForAdPropensity(eventName, eventData);
                }

                if (!CanRecordGameData())
                {
                    return;
                }

                _windowCoordinator.RecordEvent(eventName, eventData, true, outcome ?? string.Empty, span, _onBatchClosedAction);
            }
            catch
            {
            }
        }

        public void SetAttributes(Action<AsparagusAttributesBatchBuilder> configure)
        {
            _stateApi.Batch(configure);
        }

        public void SetAttributes(IReadOnlyDictionary<string, Value> attributes)
        {
            try
            {
                if (!CanRecordGameData())
                {
                    return;
                }

                if (attributes != null)
                {
                    foreach (KeyValuePair<string, Value> kv in attributes)
                    {
                        if (SdkStateKeys.IsReservedKey(kv.Key))
                        {
                            LogDeveloperWarning("Declined game state key '" + kv.Key + "': keys starting with 'nx10_' are reserved by the SDK.");
                        }
                    }
                }

                if (_stateTracker.SetAttributes(attributes, _clockSource.UnityTimeUs))
                {
                    _windowCoordinator.NoteEstimatedStateBytes(attributes != null ? attributes.Count * 48 : 32);
                    if (_windowCoordinator.EstimatedUnzippedBytes >= BatchWindowCoordinator.ProactiveMaxEstimatedUnzippedBytes)
                    {
                        ForceCloseCurrentWindow(CloseReason.WindowFull);
                    }
                }
            }
            catch
            {
            }
        }

        public void SetAttribute(string key, Value value)
        {
            try
            {
                if (!CanRecordGameData() || string.IsNullOrEmpty(key))
                {
                    return;
                }

                if (SdkStateKeys.IsReservedKey(key))
                {
                    LogDeveloperWarning("Declined game state key '" + key + "': keys starting with 'nx10_' are reserved by the SDK.");
                }

                if (_stateTracker.SetAttribute(key, value, _clockSource.UnityTimeUs))
                {
                    int extra = key.Length + (value.Kind == ValueKind.Text ? value.TextValue.Length * 2 : 16);
                    _windowCoordinator.NoteEstimatedStateBytes(extra);
                    if (_windowCoordinator.EstimatedUnzippedBytes >= BatchWindowCoordinator.ProactiveMaxEstimatedUnzippedBytes)
                    {
                        ForceCloseCurrentWindow(CloseReason.WindowFull);
                    }
                }
            }
            catch
            {
            }
        }

        public void RemoveAttribute(string key)
        {
            try
            {
                if (!CanRecordGameData() || string.IsNullOrEmpty(key))
                {
                    return;
                }

                _stateTracker.RemoveAttribute(key, _clockSource.UnityTimeUs);
            }
            catch
            {
            }
        }

        public void ClearAttributes()
        {
            try
            {
                if (!CanRecordGameData())
                {
                    return;
                }

                _stateTracker.ClearAttributes(_clockSource.UnityTimeUs);
            }
            catch
            {
            }
        }

        public void PersonalDataRequested(string jsonBody, Action<bool, long> callback)
        {
            try
            {
                if (_isShutdown)
                {
                    SafeInvokeCompliance(callback, false, 0L);
                    return;
                }

                _transport.SendPersonalDataAccessRequest(jsonBody, callback);
            }
            catch
            {
                SafeInvokeCompliance(callback, false, 0L);
            }
        }

        public void PersonalDataRequested(bool dryRun, Action<bool, long, string> callback)
        {
            try
            {
                if (_isShutdown)
                {
                    SafeInvokeComplianceWithUrl(callback, false, 0L, string.Empty);
                    return;
                }

                long utcMs = GetCurrentUtcMsForCompliance();
                string jsonBody = SessionJsonCodec.SerializeComplianceRequest(utcMs, dryRun);
                _transport.SendPersonalDataAccessRequest(jsonBody, callback);
            }
            catch
            {
                SafeInvokeComplianceWithUrl(callback, false, 0L, string.Empty);
            }
        }

        public void PersonalDataDeletionRequested(string jsonBody, Action<bool, long> callback)
        {
            try
            {
                if (_isShutdown)
                {
                    SafeInvokeCompliance(callback, false, 0L);
                    return;
                }

                _transport.SendPersonalDataForgetRequest(jsonBody, callback);
            }
            catch
            {
                SafeInvokeCompliance(callback, false, 0L);
            }
        }

        public void PersonalDataDeletionRequested(bool dryRun, Action<bool, long> callback)
        {
            try
            {
                if (_isShutdown)
                {
                    SafeInvokeCompliance(callback, false, 0L);
                    return;
                }

                long utcMs = GetCurrentUtcMsForCompliance();
                string jsonBody = SessionJsonCodec.SerializeComplianceRequest(utcMs, dryRun);
                _transport.SendPersonalDataForgetRequest(jsonBody, callback);
            }
            catch
            {
                SafeInvokeCompliance(callback, false, 0L);
            }
        }

        [Obsolete("Turnip activity prediction is not supported in Asparagus v3. Always returns not available with zero network calls.")]
        public void RequestActivity(Action<bool, string> callback = null)
        {
            if (callback == null) return;
            try
            {
                callback(false, "not available");
            }
            catch
            {
            }
        }

        [Obsolete("Turnip affect prediction is not supported in Asparagus v3. Always returns not available with zero network calls.")]
        public void RequestAffect(Action<bool, float, string> callback = null)
        {
            if (callback == null) return;
            try
            {
                callback(false, 0f, "not available");
            }
            catch
            {
            }
        }

        [Obsolete("Use SendEvent or SendCoreEvent instead. Forwards directly into the Asparagus event pipeline with zero Turnip network calls.")]
        public void FireEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string source = null)
        {
            try
            {
                if (string.IsNullOrEmpty(eventName))
                {
                    return;
                }

                if (string.IsNullOrEmpty(source))
                {
                    SendEvent(eventName, eventData, null);
                    return;
                }

                lock (_fireEventLock)
                {
                    _fireEventScratch.Clear();
                    if (eventData != null)
                    {
                        foreach (KeyValuePair<string, Value> kv in eventData)
                        {
                            if (!string.IsNullOrEmpty(kv.Key))
                            {
                                _fireEventScratch[kv.Key] = kv.Value;
                            }
                        }
                    }

                    if (!_fireEventScratch.ContainsKey("source"))
                    {
                        _fireEventScratch["source"] = Value.FromText(source);
                    }

                    SendEvent(eventName, _fireEventScratch, null);
                    _fireEventScratch.Clear();
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Main-thread per-frame pump. Allocates zero closure objects.
        /// </summary>
        public void Tick()
        {
            try
            {
                if (_isShutdown)
                {
                    return;
                }

                long unityUs = _clockSource.UnityTimeUs;
                _worker.DrainRecycledBatches(_recycleBatchAction);
                _worker.DrainWorkerDiagnostics(_diagnostics, unityUs);

                if (_windowCoordinator.IsSessionActive
                    && _transport.IsCollectingEnabled
                    && !_telemetryStoppedByGame
                    && !_isPaused)
                {
                    UpdateKeyboardTouchPause();
                    DrainCaptureSourcesIfRunning(unityUs);
                    _systemStateMonitor.Poll(unityUs);
                    _windowCoordinator.Tick(_onBatchClosedAction);
                }

                long nowSteadyMs = _clockSource.SteadyTimeUs / 1000L;
                PumpAdPropensityModelLifecycle(nowSteadyMs);
                _transport.Tick(nowSteadyMs);
            }
            catch
            {
                // Total fault containment: Tick never throws into Unity Update loop.
            }
        }

        public void OnApplicationPause(bool paused)
        {
            try
            {
                if (_isShutdown || paused == _isPaused)
                {
                    return;
                }

                long unityUs = _clockSource.UnityTimeUs;

                if (paused)
                {
                    _isPaused = true;
                    _pendingForegroundEventForNextSession = false;

                    if (_motionCoordinator != null)
                    {
                        _motionCoordinator.OnApplicationPause(true, unityUs);
                    }

                    if (_windowCoordinator.IsSessionActive)
                    {
                        bool countInHistory;
                        if (_telemetryStoppedByGame)
                        {
                            _sessionClock.SnapWindowStartToCurrentSecond();
                            _windowCoordinator.RefreshWindowOpenSnapshots();
                            FlushPendingTelemetryStoppedGap();
                            countInHistory = false;
                        }
                        else
                        {
                            if (_transport.IsCollectingEnabled)
                            {
                                DrainCaptureSourcesIfRunning(unityUs);
                            }
                            countInHistory = true;
                        }

                        ApplyEffectiveTouchPaused();
                        _touchAggregator.CancelActiveTouches();

                        // Rule 19: SDK automatically emits app_backgrounded (opens "backgrounded" span).
                        if (_transport.IsCollectingEnabled && !_telemetryStoppedByGame)
                        {
                            RecordSdkLifecycleEvent(CoreEventNames.AppBackgrounded);
                        }

                        _windowCoordinator.RecordLifecycle(new LifecycleRecord(unityUs, LifecycleKind.Paused));
                        if (_windowCoordinator.CloseCurrentWindow(CloseReason.Paused, out Batch pausedBatch))
                        {
                            HandleBatchClosedInternal(pausedBatch, countInHistory);
                        }

                        if (_telemetryStoppedByGame)
                        {
                            // Keep tracking remaining stopped-telemetry silence across the pause.
                            _hasTelemetryStopSessionUs = true;
                            _telemetryStopSessionUs = _sessionClock.CurrentSessionUs;
                        }
                    }
                    else
                    {
                        ApplyEffectiveTouchPaused();
                    }

                    _sessionClock.OnPause();
                }
                else
                {
                    _isPaused = false;

                    if (_motionCoordinator != null)
                    {
                        _motionCoordinator.OnApplicationPause(false, unityUs);
                    }

                    if (_windowCoordinator.IsSessionActive)
                    {
                        SessionResumeResult resume = _sessionClock.OnResume(
                            _transport.ActiveSettings.NewSessionAfterS,
                            out LifecycleRecord? steppedRecord);

                        if (resume == SessionResumeResult.StartNewSession)
                        {
                            ApplyEffectiveTouchPaused();
                            StopCaptureSources();
                            _windowCoordinator.EndSession();
                            _hasTelemetryStopSessionUs = false;
                            FoldCompletedControlPlaneSession(persistToDisk: true);

                            if (!_transport.IsStageOverrideMode
                                && !string.IsNullOrEmpty(_lastControlPlaneBaseUrl)
                                && !string.IsNullOrEmpty(_lastApiKey))
                            {
                                // Rule 19 & Rule 11: Old session leaves "backgrounded" open;
                                // the new session emits app_foregrounded as an orphan close (span_number = 0).
                                _pendingForegroundEventForNextSession = true;
                                if (!StartSession(
                                    _lastControlPlaneBaseUrl,
                                    _lastApiKey,
                                    _lastSessionProperties,
                                    _lastAppVersion,
                                    _lastBuildNumber,
                                    _lastDemo))
                                {
                                    _pendingForegroundEventForNextSession = false;
                                }
                            }
                            else
                            {
                                _pendingForegroundEventForNextSession = false;
                                _transport.StopSession();
                            }
                        }
                        else
                        {
                            // 1. Drain any samples/gaps buffered by native sensors during a short pause (e.g. full-screen ad)
                            //    and close that pause-buffered window BEFORE re-enabling foreground touch capture so
                            //    background pause batches accurately omit Batch.Touch (Window Rule 3).
                            if (_transport.IsCollectingEnabled && !_telemetryStoppedByGame)
                            {
                                DrainCaptureSourcesIfRunning(unityUs);
                                if (_motionAggregator.TotalMotionSampleCount > 0 || _windowCoordinator.TotalWindowGapCount > 0)
                                {
                                    if (_windowCoordinator.CloseCurrentWindow(CloseReason.WindowFull, out Batch pauseBufferedBatch))
                                    {
                                        HandleBatchClosedInternal(pauseBufferedBatch, pauseBufferedBatch.SensorBlocks.Count > 0);
                                    }
                                }
                            }

                            // 2. Snap foreground window start to current whole second & refresh window-open snapshots.
                            _sessionClock.SnapWindowStartToCurrentSecond();
                            _windowCoordinator.RefreshWindowOpenSnapshots();

                            if (steppedRecord.HasValue)
                            {
                                _windowCoordinator.RecordLifecycle(steppedRecord.Value);
                            }

                            _windowCoordinator.RecordLifecycle(new LifecycleRecord(unityUs, LifecycleKind.Resumed));

                            // Rule 19: SDK automatically emits app_foregrounded (closes "backgrounded" span).
                            if (_transport.IsCollectingEnabled && !_telemetryStoppedByGame)
                            {
                                RecordSdkLifecycleEvent(CoreEventNames.AppForegrounded);
                            }

                            ApplyEffectiveTouchPaused();

                            if (_transport.IsCollectingEnabled && !_telemetryStoppedByGame && !_motionSource.IsRunning)
                            {
                                StartCaptureSources(_transport.ActiveSettings);
                            }
                        }
                    }
                    else
                    {
                        ApplyEffectiveTouchPaused();
                    }
                }
            }
            catch
            {
            }
        }

        public void OnApplicationFocus(bool hasFocus)
        {
            try
            {
                if (_isShutdown || !_windowCoordinator.IsSessionActive)
                {
                    return;
                }

                _windowCoordinator.RecordLifecycle(new LifecycleRecord(
                    _clockSource.UnityTimeUs,
                    hasFocus ? LifecycleKind.FocusGained : LifecycleKind.FocusLost));
            }
            catch
            {
            }
        }

        public void OnApplicationQuit()
        {
            ShutdownInternal(emitAppQuitEvent: true);
        }

        public void Dispose()
        {
            ShutdownInternal(emitAppQuitEvent: false);
        }

        public void Shutdown()
        {
            ShutdownInternal(emitAppQuitEvent: false);
        }

        private void ShutdownInternal(bool emitAppQuitEvent)
        {
            try
            {
                if (_isShutdown)
                {
                    return;
                }

                _isShutdown = true;
                _pendingForegroundEventForNextSession = false;

                if (_windowCoordinator.IsSessionActive)
                {
                    long unityUs = _clockSource.UnityTimeUs;
                    bool countInHistory = PrepareWindowBeforeTerminalClose(unityUs, allowPauseBufferedDrain: true);
                    StopCaptureSources();

                    // Rule 19: SDK automatically emits app_quit on application quit (not programmatic Dispose/Shutdown).
                    if (emitAppQuitEvent && _transport.IsCollectingEnabled && !_telemetryStoppedByGame)
                    {
                        RecordSdkLifecycleEvent(CoreEventNames.AppQuit);
                    }

                    _windowCoordinator.RecordLifecycle(new LifecycleRecord(unityUs, LifecycleKind.Quitting));
                    if (_windowCoordinator.CloseCurrentWindow(CloseReason.Quit, out Batch quitBatch))
                    {
                        bool shouldCount = countInHistory && (!_isPaused || quitBatch.SensorBlocks.Count > 0);
                        HandleBatchClosedInternal(quitBatch, shouldCount);
                    }
                    _windowCoordinator.EndSession();
                }
                else
                {
                    StopCaptureSources();
                }

                _hasTelemetryStopSessionUs = false;
                ResetAdPropensitySessionState();
                FoldCompletedControlPlaneSession(persistToDisk: true);
                _transport.StopSession();
                _worker.Shutdown(250);
                _worker.DrainRecycledBatches(_recycleBatchAction);
                try { _modelRunner.Dispose(); } catch { }
                _httpTransport.Dispose();
            }
            catch
            {
            }
        }

        public bool ForceCloseCurrentWindow(CloseReason reason = CloseReason.WindowFull)
        {
            try
            {
                if (_isShutdown || !_windowCoordinator.IsSessionActive)
                {
                    return false;
                }

                bool countInHistory;
                if (_telemetryStoppedByGame || _isPaused)
                {
                    _sessionClock.SnapWindowStartToCurrentSecond();
                    _windowCoordinator.RefreshWindowOpenSnapshots();
                    countInHistory = false;
                }
                else
                {
                    if (_transport.IsCollectingEnabled)
                    {
                        DrainCaptureSourcesIfRunning();
                    }
                    countInHistory = true;
                }

                if (_windowCoordinator.CloseCurrentWindow(reason, out Batch closed))
                {
                    HandleBatchClosedInternal(closed, countInHistory);
                    return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Closes the active window, writes <c>batch.binpb</c> (uncompressed Protobuf) and
        /// <c>batch.binpb.gz</c> (GZip <c>1f 8b</c>) to <paramref name="outputDirectory"/> for
        /// <c>BUILDING_AN_SDK.md</c> Step 5 offline validation, and queues/recycles the batch cleanly.
        /// </summary>
        public bool TryExportClosedBatchFiles(
            string outputDirectory,
            out string rawFilePath,
            out string gzipFilePath,
            out string error)
        {
            rawFilePath = string.Empty;
            gzipFilePath = string.Empty;
            error = null;

            try
            {
                if (_isShutdown)
                {
                    error = "SDK runtime is shut down.";
                    return false;
                }

                if (!_windowCoordinator.IsSessionActive)
                {
                    error = "No active session; start a session before exporting a batch.";
                    return false;
                }

                if (_transport.IsCollectingEnabled && !_telemetryStoppedByGame && !_isPaused)
                {
                    DrainCaptureSourcesIfRunning();
                }

                if (!_windowCoordinator.CloseCurrentWindow(CloseReason.WindowFull, out Batch closed) || closed == null)
                {
                    error = "Failed to close active batch window.";
                    return false;
                }

                try
                {
                    ProtobufWireWriter writer = new ProtobufWireWriter(8192);
                    if (!BatchProtobufCodec.TryEncodeBatch(closed, writer, out string encodeErr))
                    {
                        error = encodeErr ?? "Failed to encode batch.";
                        return false;
                    }

                    string dir = string.IsNullOrEmpty(outputDirectory) ? Path.GetTempPath() : outputDirectory;
                    if (!Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    rawFilePath = Path.Combine(dir, "batch.binpb");
                    gzipFilePath = Path.Combine(dir, "batch.binpb.gz");

                    using (FileStream rawFs = new FileStream(rawFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        if (writer.Length > 0)
                        {
                            rawFs.Write(writer.Buffer, 0, writer.Length);
                        }
                    }

                    using (FileStream gzFs = new FileStream(gzipFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (GZipStream gz = new GZipStream(gzFs, CompressionLevel.Fastest, false))
                    {
                        if (writer.Length > 0)
                        {
                            gz.Write(writer.Buffer, 0, writer.Length);
                        }
                    }

                    return true;
                }
                finally
                {
                    // Hand closed batch to worker (which persists & recycles it) so sequence numbers remain contiguous
                    // and pooled Batch/child records never leak.
                    HandleBatchClosed(closed);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public void InjectSimulatedMotionSample(in RawMotionSample sample)
        {
            try
            {
                if (!CanRecordGameData() || _isPaused)
                {
                    return;
                }

                _windowCoordinator.IngestMotionSample(in sample, _onBatchClosedAction);
            }
            catch
            {
            }
        }

        public void InjectSimulatedTouchSample(in RawTouchSample sample)
        {
            try
            {
                if (!CanRecordGameData() || _isPaused)
                {
                    return;
                }

                _windowCoordinator.IngestTouchSample(in sample, _onBatchClosedAction);
            }
            catch
            {
            }
        }

        public AdPropensityResult GetAdPropensity()
        {
            try
            {
                if (_isShutdown || !_isAdPropensityPermitted)
                {
                    return AdPropensityResult.NotPermitted();
                }

                if (string.IsNullOrEmpty(_targetModelUrl)
                    || _modelRunner == null
                    || !_modelRunner.IsModelLoaded
                    || !string.Equals(_modelRunner.LoadedModelUrl, _targetModelUrl, StringComparison.Ordinal))
                {
                    return AdPropensityResult.NotYetDownloaded();
                }

                AdPropensityFeatures features = GetAdPropensityFeatures();
                if (_modelRunner.TryEvaluate(in features, out double score, out string evalErr))
                {
                    return AdPropensityResult.FromScore(score);
                }

                _diagnostics.RecordWarning(
                    "ad_propensity_eval_failed",
                    evalErr ?? "Ad propensity model evaluation failed.",
                    _clockSource.UnityTimeUs);
                return AdPropensityResult.NotYetDownloaded();
            }
            catch
            {
                return _isAdPropensityPermitted
                    ? AdPropensityResult.NotYetDownloaded()
                    : AdPropensityResult.NotPermitted();
            }
        }

        public bool ShouldShowAd(double cutoff = 0.5)
        {
            return GetAdPropensity().IsAboveCutoff(cutoff);
        }

        public bool ShouldShowAd(double cutoff, out AdPropensityResult result)
        {
            result = GetAdPropensity();
            return result.IsAboveCutoff(cutoff);
        }

        public AdPropensityFeatures GetAdPropensityFeatures()
        {
            try
            {
                AsparagusEnvironment env = ResolveDisplayEnvironment();
                EnsureModelFeaturesLoaded(env);
                return GetFeaturesSnapshot(env).ComputeFeatures();
            }
            catch
            {
                return default;
            }
        }

        public AsparagusStatusSnapshot GetStatusSnapshot()
        {
            try
            {
                SessionStartResponse resp = _transport.ActiveSessionResponse;
                SessionSettings settings = _transport.ActiveSettings;

                AsparagusEnvironment activeEnv;
                string controlPlaneUrl;
                CollectionHistory displayHistory;

                if (_hasActiveControlPlaneSession)
                {
                    activeEnv = _activeControlPlaneEnvironment;
                    controlPlaneUrl = _transport.ControlPlaneBaseUrl;
                    displayHistory = _activeSessionSentHistory;
                }
                else if (!string.IsNullOrEmpty(_transport.ControlPlaneBaseUrl))
                {
                    activeEnv = AsparagusEndpoints.ClassifyEnvironment(_transport.ControlPlaneBaseUrl);
                    controlPlaneUrl = _transport.ControlPlaneBaseUrl;
                    displayHistory = GetHistoryForEnvironmentNextStart(activeEnv);
                }
                else
                {
                    AsparagusConfiguration cfg = GetEffectiveConfiguration();
                    activeEnv = cfg.ResolveEnvironment(GetBuildContext());
                    controlPlaneUrl = _transport.IsStageOverrideMode
                        ? string.Empty
                        : AsparagusEndpoints.GetControlPlaneBaseUrl(activeEnv);
                    displayHistory = GetHistoryForEnvironmentNextStart(activeEnv);
                }

                EnsureModelFeaturesLoaded(activeEnv);
                AdPropensityFeatures features = GetFeaturesSnapshot(activeEnv).ComputeFeatures();
                AdPropensityStatus adStatus;
                if (!_isAdPropensityPermitted)
                {
                    adStatus = AdPropensityStatus.NotPermitted;
                }
                else if (!string.IsNullOrEmpty(_targetModelUrl)
                    && _modelRunner != null
                    && _modelRunner.IsModelLoaded
                    && string.Equals(_modelRunner.LoadedModelUrl, _targetModelUrl, StringComparison.Ordinal))
                {
                    adStatus = AdPropensityStatus.Ready;
                }
                else
                {
                    adStatus = AdPropensityStatus.NotYetDownloaded;
                }

                string statusDetail = !string.IsNullOrEmpty(_transport.LastStatusDetail)
                    ? _transport.LastStatusDetail
                    : _localStatusDetail;

                return new AsparagusStatusSnapshot(
                    isInitialized: !_isShutdown,
                    isSessionActive: _windowCoordinator.IsSessionActive,
                    isCollecting: _transport.IsCollectingEnabled && _windowCoordinator.IsSessionActive && !_telemetryStoppedByGame && !_isPaused,
                    isTelemetryStoppedByGame: _telemetryStoppedByGame,
                    isPaused: _isPaused,
                    isStageOverrideMode: _transport.IsStageOverrideMode,
                    isRefusedForAppRun: _transport.IsRefusedForAppRun,
                    activeSessionId: resp != null ? resp.IdSession : string.Empty,
                    settingsVersion: settings != null ? settings.Version : string.Empty,
                    nextSequence: _windowCoordinator.NextSequence,
                    activeMotionSource: _motionSource != null ? _motionSource.SourceKind : CaptureSource.Unspecified,
                    activeTouchMode: _touchSource != null ? _touchSource.CurrentTouchMode : TouchMode.Unspecified,
                    windowBoundedMotionSamples: _motionAggregator.BoundedMotionSampleCount,
                    windowTotalMotionSamples: _motionAggregator.TotalMotionSampleCount,
                    windowTouchContacts: _touchAggregator.ContactCount,
                    windowTouchSamples: _touchAggregator.TotalTouchSampleCount,
                    windowEvents: _eventTracker.CurrentWindowEventCount,
                    currentStateVersion: _stateTracker.CurrentVersion,
                    openSpansCount: _eventTracker.OpenSpanCount,
                    windowGapsCount: _windowCoordinator.TotalWindowGapCount,
                    activeDiagnosticsCount: _diagnostics.ActiveCount,
                    diskQueuedBatches: _diskQueue.QueuedCount,
                    diskQueuedBytes: _diskQueue.TotalQueuedBytes,
                    sessionRetryAttempt: _transport.SessionRetryAttempt,
                    uploadRetryAttempt: _transport.UploadRetryAttempt,
                    consecutive401Count: _transport.Consecutive401Count,
                    settingsLabel: resp != null ? resp.SettingsLabel : string.Empty,
                    historySessionsBefore: displayHistory.SessionsBefore,
                    historyCollectedSecondsBefore: displayHistory.CollectedSecondsBefore,
                    historyLongestSessionSecondsBefore: displayHistory.LongestSessionSecondsBefore,
                    activeEnvironment: activeEnv,
                    controlPlaneBaseUrl: controlPlaneUrl,
                    sessionTouchSamples: _touchAggregator.SessionTouchSampleCount,
                    adPropensityStatus: adStatus,
                    interstitialAdCount: features.InterstitialAdCount,
                    interstitialQuitCount: features.InterstitialQuitCount,
                    completedSessionCount: features.CompletedSessionCount,
                    hasMedianActiveSeconds: features.HasMedianActiveSeconds,
                    medianActiveSeconds: features.HistoricalMedianActiveSeconds,
                    hasMedianEventAddPerMinute: features.HasMedianEventAddPerMinute,
                    medianEventAddPerMinute: features.HistoricalMedianEventAddPerMinute,
                    hasActiveSession: _hasActiveControlPlaneSession || _windowCoordinator.IsSessionActive,
                    hasBatchEndpoint: resp != null && !string.IsNullOrEmpty(resp.BatchEndpoint),
                    lastStatusDetail: statusDetail);
            }
            catch
            {
                return default;
            }
        }

        private void HandleBeforeSessionActivated()
        {
            try
            {
                if (_windowCoordinator.IsSessionActive)
                {
                    long unityUs = _clockSource.UnityTimeUs;
                    bool countInHistory = PrepareWindowBeforeTerminalClose(unityUs, allowPauseBufferedDrain: true);
                    StopCaptureSources();

                    if (_windowCoordinator.CloseCurrentWindow(CloseReason.SessionEnded, out Batch outgoingBatch))
                    {
                        bool shouldCount = countInHistory && (!_isPaused || outgoingBatch.SensorBlocks.Count > 0);
                        HandleBatchClosedInternal(outgoingBatch, shouldCount);
                    }

                    _windowCoordinator.EndSession();
                }

                _hasTelemetryStopSessionUs = false;
                FoldCompletedControlPlaneSession(persistToDisk: true);
            }
            catch
            {
            }
        }

        private void HandleSessionStarted(SessionStartResponse response, uint roundTripMs)
        {
            try
            {
                if (response == null)
                {
                    return;
                }

                // Count every Control Plane session start (even non-collecting / demo) per session.proto lines 70-82,
                // strictly scoped to the session's target environment (Staging vs Production).
                if (!_transport.IsStageOverrideMode)
                {
                    AsparagusEnvironment sessionEnv = !string.IsNullOrEmpty(_transport.ControlPlaneBaseUrl)
                        ? AsparagusEndpoints.ClassifyEnvironment(_transport.ControlPlaneBaseUrl)
                        : _pendingControlPlaneEnvironment;

                    EnsureHistoryBaselineLoaded(sessionEnv);
                    EnsureModelFeaturesLoaded(sessionEnv);
                    FoldCompletedControlPlaneSession(persistToDisk: true);
                    EnvironmentHistoryBaseline baseline = GetHistoryBaseline(sessionEnv);
                    _activeControlPlaneEnvironment = sessionEnv;
                    _activeSessionSentHistory = new CollectionHistory(
                        baseline.SessionsBefore,
                        baseline.CollectedSecondsBefore,
                        baseline.LongestSessionSecondsBefore);
                    _hasActiveControlPlaneSession = true;
                    _currentSessionCollectedUs = 0L;
                    _worker.EnqueueSaveHistory(
                        _activeControlPlaneEnvironment,
                        ComputeNextLaunchHistory(_activeControlPlaneEnvironment));

                    // Decision 209: mark running session active in persistent model feature store from session 1 on
                    // (even when inference_ad_propensity is false or batch_endpoint is empty).
                    AdPropensityFeatureSnapshot featSnap = GetFeaturesSnapshot(sessionEnv);
                    featSnap.HasUnfinishedSession = true;
                    featSnap.RunningCollectedSeconds = 0UL;
                    featSnap.RunningGameEventCount = 0UL;
                    _worker.EnqueueSaveModelFeatures(sessionEnv, featSnap);
                }

                // Decision 189: configure ad propensity permission and trigger advance .sentis fetch/cache check
                // BEFORE checking IsCollectingEnabled (inference may be enabled even without batch collection).
                ConfigureAdPropensityForSession(response);

                AsparagusEnvironment logEnv = _hasActiveControlPlaneSession
                    ? _activeControlPlaneEnvironment
                    : _pendingControlPlaneEnvironment;
                string labelText = string.IsNullOrEmpty(response.SettingsLabel) ? "<none>" : response.SettingsLabel;

                if (!_transport.IsCollectingEnabled)
                {
                    LogDeveloperWarning(
                        "Session started (env=" + logEnv
                        + ", id=" + response.IdSession
                        + ", label=" + labelText
                        + "), but batch_endpoint is empty ("
                        + (_lastDemo ? "DemoMode=true" : "collection switch is off on Control Plane")
                        + "). SDK will collect nothing.");
                    _pendingForegroundEventForNextSession = false;
                    StopCaptureSources();
                    _windowCoordinator.EndSession();
                    return;
                }

                LogDeveloperVerbose(
                    "Session started and collecting (env=" + logEnv
                    + ", id=" + response.IdSession
                    + ", label=" + labelText + ").");

                DeviceMetadataSnapshot meta = _lastDeviceMetadata ?? CollectDeviceMetadata(_lastAppVersion, _lastBuildNumber);
                SessionSettings settings = response.Settings != null ? response.Settings : SessionSettings.CreateDefaults();

                _systemStateMonitor.Reset();
                _hasTelemetryStopSessionUs = false;

                if (!_telemetryStoppedByGame && !_isPaused)
                {
                    StartCaptureSources(settings);
                }

                SessionIdentity identity = new SessionIdentity
                {
                    IdOrg = response.IdOrg,
                    IdDeployment = response.IdDeployment,
                    IdSource = response.IdSource,
                    IdSession = response.IdSession,
                    SdkVersion = _sdkVersion,
                    Platform = meta.Platform,
                    OsVersion = meta.DeviceProperties != null ? meta.DeviceProperties.OsVersion : string.Empty,
                    DeviceModel = meta.DeviceProperties != null ? meta.DeviceProperties.Model : string.Empty,
                    HasGyroscope = meta.DeviceProperties != null && meta.DeviceProperties.HasGyroscope,
                    Settings = settings
                };

                _windowCoordinator.StartNewSession(
                    identity,
                    response.ServerUtcMs,
                    roundTripMs,
                    _touchSource != null ? _touchSource.CurrentTouchMode : TouchMode.Unspecified);
                SyncTouchAggregatorCaptureState();

                bool emitForegrounded = _pendingForegroundEventForNextSession;
                _pendingForegroundEventForNextSession = false;
                if (emitForegrounded && !_isPaused && !_telemetryStoppedByGame)
                {
                    RecordSdkLifecycleEvent(CoreEventNames.AppForegrounded);
                }
            }
            catch
            {
            }
        }

        private void RecordSdkLifecycleEvent(string sdkEventName)
        {
            if (string.IsNullOrEmpty(sdkEventName) || !_windowCoordinator.IsSessionActive)
            {
                return;
            }

            _windowCoordinator.RecordEvent(
                sdkEventName,
                null,
                false,
                null,
                null,
                _onBatchClosedAction);
        }

        private void HandleBatchClosed(Batch closedBatch)
        {
            HandleBatchClosedInternal(closedBatch, countTowardsCollectionHistory: !_telemetryStoppedByGame && !_isPaused);
        }

        private void HandleBatchClosedInternal(Batch closedBatch, bool countTowardsCollectionHistory)
        {
            if (closedBatch == null)
            {
                return;
            }

            try
            {
                if (countTowardsCollectionHistory && _hasActiveControlPlaneSession && closedBatch.Header != null)
                {
                    long deltaUs = closedBatch.Header.ClosedUs - closedBatch.Header.WindowStartUs;
                    if (deltaUs > 0L)
                    {
                        _currentSessionCollectedUs += deltaUs;
                        _worker.EnqueueSaveHistory(
                            _activeControlPlaneEnvironment,
                            ComputeNextLaunchHistory(_activeControlPlaneEnvironment));

                        EnsureModelFeaturesLoaded(_activeControlPlaneEnvironment);
                        AdPropensityFeatureSnapshot featSnap = GetFeaturesSnapshot(_activeControlPlaneEnvironment);
                        featSnap.RunningCollectedSeconds = (ulong)(_currentSessionCollectedUs / 1000000L);
                        _worker.EnqueueSaveModelFeatures(_activeControlPlaneEnvironment, featSnap);
                    }
                }

                bool compress = _transport.ActiveSettings != null && _transport.ActiveSettings.Compress;
                _worker.EnqueueClosedBatch(closedBatch, compress, _clockSource.WallUtcMs);
            }
            catch
            {
                _windowCoordinator.RecycleBatch(closedBatch);
            }
        }

        private bool PrepareWindowBeforeTerminalClose(long unityUs, bool allowPauseBufferedDrain)
        {
            if (_telemetryStoppedByGame)
            {
                _sessionClock.SnapWindowStartToCurrentSecond();
                _windowCoordinator.RefreshWindowOpenSnapshots();
                FlushPendingTelemetryStoppedGap();
                return false;
            }

            if (_isPaused)
            {
                if (allowPauseBufferedDrain && _transport.IsCollectingEnabled)
                {
                    DrainCaptureSourcesIfRunning(unityUs);
                }

                if (_motionAggregator.TotalMotionSampleCount == 0 && _windowCoordinator.TotalWindowGapCount == 0)
                {
                    _sessionClock.SnapWindowStartToCurrentSecond();
                    _windowCoordinator.RefreshWindowOpenSnapshots();
                    return false;
                }

                return _motionAggregator.TotalMotionSampleCount > 0;
            }

            if (_transport.IsCollectingEnabled)
            {
                DrainCaptureSourcesIfRunning(unityUs);
            }

            return true;
        }

        private void FlushPendingTelemetryStoppedGap()
        {
            if (!_hasTelemetryStopSessionUs)
            {
                return;
            }

            long nowSessionUs = _sessionClock.CurrentSessionUs;
            long startUs = _telemetryStopSessionUs;
            long endUs = nowSessionUs >= startUs ? nowSessionUs : startUs;
            _windowCoordinator.RecordGap(new GapRecord
            {
                Signal = GapSignal.Everything,
                Clock = Clock.Session,
                StartTimeUs = startUs,
                EndTimeUs = endUs,
                Cause = GapCause.CaptureStopped
            }, _onBatchClosedAction);
            _hasTelemetryStopSessionUs = false;
        }

        private EnvironmentHistoryBaseline GetHistoryBaseline(AsparagusEnvironment environment)
        {
            return environment == AsparagusEnvironment.Staging ? _stagingHistory : _productionHistory;
        }

        private void SetHistoryBaseline(AsparagusEnvironment environment, EnvironmentHistoryBaseline baseline)
        {
            if (environment == AsparagusEnvironment.Staging)
            {
                _stagingHistory = baseline;
            }
            else
            {
                _productionHistory = baseline;
            }
        }

        private void EnsureHistoryBaselineLoaded(AsparagusEnvironment environment)
        {
            EnvironmentHistoryBaseline baseline = GetHistoryBaseline(environment);
            if (!baseline.InitializedFromWorker && _worker.IsStartupLoadComplete)
            {
                CollectionHistory loaded = _worker.GetLoadedHistory(environment);
                baseline.SessionsBefore = loaded.SessionsBefore;
                baseline.CollectedSecondsBefore = loaded.CollectedSecondsBefore;
                baseline.LongestSessionSecondsBefore = loaded.LongestSessionSecondsBefore;
                baseline.InitializedFromWorker = true;
                SetHistoryBaseline(environment, baseline);
            }
        }

        private CollectionHistory GetHistoryForNextSessionStart()
        {
            return GetHistoryForEnvironmentNextStart(_pendingControlPlaneEnvironment);
        }

        private CollectionHistory GetHistoryForEnvironmentNextStart(AsparagusEnvironment environment)
        {
            EnsureHistoryBaselineLoaded(environment);
            if (_hasActiveControlPlaneSession && _activeControlPlaneEnvironment == environment)
            {
                return ComputeNextLaunchHistory(environment);
            }

            EnvironmentHistoryBaseline baseline = GetHistoryBaseline(environment);
            return new CollectionHistory(
                baseline.SessionsBefore,
                baseline.CollectedSecondsBefore,
                baseline.LongestSessionSecondsBefore);
        }

        private CollectionHistory ComputeNextLaunchHistory(AsparagusEnvironment environment)
        {
            EnvironmentHistoryBaseline baseline = GetHistoryBaseline(environment);
            uint nextSessions = baseline.SessionsBefore < uint.MaxValue
                ? baseline.SessionsBefore + 1u
                : uint.MaxValue;
            ulong currentSec = _currentSessionCollectedUs > 0L
                ? (ulong)(_currentSessionCollectedUs / 1000000L)
                : 0UL;
            ulong nextCollected = SaturatingAdd(baseline.CollectedSecondsBefore, currentSec);
            uint currentClamped = ClampToUInt32(currentSec);
            uint nextLongest = currentClamped > baseline.LongestSessionSecondsBefore
                ? currentClamped
                : baseline.LongestSessionSecondsBefore;

            return new CollectionHistory(nextSessions, nextCollected, nextLongest);
        }

        private void FoldCompletedControlPlaneSession(bool persistToDisk)
        {
            if (!_hasActiveControlPlaneSession)
            {
                return;
            }

            AsparagusEnvironment env = _activeControlPlaneEnvironment;
            EnsureHistoryBaselineLoaded(env);
            EnvironmentHistoryBaseline baseline = GetHistoryBaseline(env);

            ulong sessionSec = _currentSessionCollectedUs > 0L
                ? (ulong)(_currentSessionCollectedUs / 1000000L)
                : 0UL;
            if (baseline.SessionsBefore < uint.MaxValue)
            {
                baseline.SessionsBefore++;
            }
            baseline.CollectedSecondsBefore = SaturatingAdd(baseline.CollectedSecondsBefore, sessionSec);
            uint clampedSec = ClampToUInt32(sessionSec);
            if (clampedSec > baseline.LongestSessionSecondsBefore)
            {
                baseline.LongestSessionSecondsBefore = clampedSec;
            }

            SetHistoryBaseline(env, baseline);
            _hasActiveControlPlaneSession = false;
            _currentSessionCollectedUs = 0L;

            EnsureModelFeaturesLoaded(env);
            AdPropensityFeatureSnapshot featSnap = GetFeaturesSnapshot(env);
            featSnap.FoldSession(sessionSec, featSnap.RunningGameEventCount);

            if (persistToDisk)
            {
                _worker.EnqueueSaveHistory(env, new CollectionHistory(
                    baseline.SessionsBefore,
                    baseline.CollectedSecondsBefore,
                    baseline.LongestSessionSecondsBefore));
                _worker.EnqueueSaveModelFeatures(env, featSnap);
            }
        }

        private AsparagusEnvironment ResolveDisplayEnvironment()
        {
            if (_hasActiveControlPlaneSession)
            {
                return _activeControlPlaneEnvironment;
            }
            if (!string.IsNullOrEmpty(_transport.ControlPlaneBaseUrl))
            {
                return AsparagusEndpoints.ClassifyEnvironment(_transport.ControlPlaneBaseUrl);
            }
            AsparagusConfiguration cfg = GetEffectiveConfiguration();
            return cfg.ResolveEnvironment(GetBuildContext());
        }

        private void HandleSessionStartRefused(long statusCode, string detail)
        {
            string reason = string.IsNullOrEmpty(detail) ? "request rejected" : detail;
            LogDeveloperWarning("Session start refused (HTTP " + statusCode + "): " + reason + ". Will not retry in this app run.");
        }

        private void LogDeveloperWarning(string message)
        {
            if (string.IsNullOrEmpty(message) || _logger == null)
            {
                return;
            }

            try
            {
                AsparagusConfiguration cfg = GetEffectiveConfiguration();
                if (cfg.DeveloperLogLevel < AsparagusLogLevel.Warnings)
                {
                    return;
                }

                if (GetBuildContext() == AsparagusBuildContext.ReleaseBuild && !cfg.LogInReleaseBuilds)
                {
                    return;
                }

                _logger.LogWarning(message);
            }
            catch
            {
            }
        }

        private void LogDeveloperVerbose(string message)
        {
            if (string.IsNullOrEmpty(message) || _logger == null)
            {
                return;
            }

            try
            {
                AsparagusConfiguration cfg = GetEffectiveConfiguration();
                if (cfg.DeveloperLogLevel < AsparagusLogLevel.Verbose)
                {
                    return;
                }

                if (GetBuildContext() == AsparagusBuildContext.ReleaseBuild && !cfg.LogInReleaseBuilds)
                {
                    return;
                }

                _logger.LogInfo(message);
            }
            catch
            {
            }
        }

        private long GetCurrentUtcMsForCompliance()
        {
            if (_sessionClock != null && _sessionClock.IsSessionActive)
            {
                return _sessionClock.CurrentSessionUs / 1000L;
            }

            return _clockSource != null ? _clockSource.WallUtcMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private static void InvokeSessionStartCallback(Action<SessionStartResult> callback, in SessionStartResult result)
        {
            if (callback == null)
            {
                return;
            }

            try
            {
                callback(result);
            }
            catch
            {
            }
        }

        private AdPropensityFeatureSnapshot GetFeaturesSnapshot(AsparagusEnvironment environment)
        {
            return environment == AsparagusEnvironment.Staging ? _stagingFeatures : _productionFeatures;
        }

        private void EnsureModelFeaturesLoaded(AsparagusEnvironment environment)
        {
            if (!_worker.IsStartupLoadComplete)
            {
                return;
            }

            if (environment == AsparagusEnvironment.Staging)
            {
                if (!_stagingFeaturesLoadedFromWorker)
                {
                    _stagingFeatures.CopyFrom(_worker.GetLoadedModelFeatures(AsparagusEnvironment.Staging));
                    _stagingFeaturesLoadedFromWorker = true;
                }
            }
            else
            {
                if (!_productionFeaturesLoadedFromWorker)
                {
                    _productionFeatures.CopyFrom(_worker.GetLoadedModelFeatures(AsparagusEnvironment.Production));
                    _productionFeaturesLoadedFromWorker = true;
                }
            }
        }

        private void RecordGameEventForAdPropensity(string eventName, IReadOnlyDictionary<string, Value> eventData)
        {
            EnsureModelFeaturesLoaded(_activeControlPlaneEnvironment);
            AdPropensityFeatureSnapshot snap = GetFeaturesSnapshot(_activeControlPlaneEnvironment);
            snap.OnGameEvent(eventName, eventData);
            _worker.EnqueueSaveModelFeatures(_activeControlPlaneEnvironment, snap);
        }

        private void ResetAdPropensitySessionState()
        {
            _isAdPropensityPermitted = false;
            _modelGeneration++;
            _targetModelUrl = string.Empty;
            _modelCacheCheckInFlight = false;
            _modelDownloadInFlight = false;
            _modelFetchRetryAttempt = 0;
            _nextModelFetchRetrySteadyMs = 0L;
        }

        private void ConfigureAdPropensityForSession(SessionStartResponse response)
        {
            bool permitted = response != null
                && response.Settings != null
                && response.Settings.InferenceAdPropensity;

            _isAdPropensityPermitted = permitted;
            _modelGeneration++;
            _modelCacheCheckInFlight = false;
            _modelDownloadInFlight = false;
            _modelFetchRetryAttempt = 0;
            _nextModelFetchRetrySteadyMs = 0L;

            if (!permitted)
            {
                _targetModelUrl = string.Empty;
                return;
            }

            if (!response.TryGetEndpointUrl(NamedEndpoint.AdPropensityModelName, NamedEndpoint.Version1, out string modelUrl)
                || string.IsNullOrEmpty(modelUrl))
            {
                _targetModelUrl = string.Empty;
                return;
            }

            _targetModelUrl = modelUrl;

            if (_modelRunner != null
                && _modelRunner.IsModelLoaded
                && string.Equals(_modelRunner.LoadedModelUrl, modelUrl, StringComparison.Ordinal))
            {
                return;
            }

            if (_modelRunner != null && _modelRunner.IsModelLoaded)
            {
                _modelRunner.Unload();
            }

            if (_modelBackendMissing)
            {
                return;
            }

            _modelCacheCheckInFlight = true;
            _worker.EnqueueLoadCachedModel(_modelGeneration, modelUrl);

            // In synchronous test mode (or if cache responds immediately), complete cache check & advance fetch right away.
            PumpAdPropensityModelLifecycle(_clockSource.SteadyTimeUs / 1000L);
        }

        private void PumpAdPropensityModelLifecycle(long nowSteadyMs)
        {
            while (_worker.TryDequeueLoadedCachedModel(out uint reqId, out string cachedUrl, out byte[] cachedBytes))
            {
                if (reqId != _modelGeneration || !_isAdPropensityPermitted)
                {
                    continue;
                }

                _modelCacheCheckInFlight = false;

                if (cachedBytes != null && cachedBytes.Length > 0 && _modelRunner != null)
                {
                    if (_modelRunner.TryLoadModel(cachedUrl, cachedBytes, out bool backendMissing, out string loadErr))
                    {
                        _modelFetchRetryAttempt = 0;
                        _nextModelFetchRetrySteadyMs = 0L;
                    }
                    else if (backendMissing)
                    {
                        _modelBackendMissing = true;
                        _diagnostics.RecordWarning(
                            "sentis_package_missing",
                            loadErr ?? "Unity.InferenceEngine / Unity.Sentis package is not installed.",
                            _clockSource.UnityTimeUs);
                    }
                }
            }

            if (!_isAdPropensityPermitted
                || string.IsNullOrEmpty(_targetModelUrl)
                || _modelCacheCheckInFlight
                || _modelDownloadInFlight
                || _modelBackendMissing
                || nowSteadyMs < _nextModelFetchRetrySteadyMs)
            {
                return;
            }

            if (_modelRunner != null
                && _modelRunner.IsModelLoaded
                && string.Equals(_modelRunner.LoadedModelUrl, _targetModelUrl, StringComparison.Ordinal))
            {
                return;
            }

            uint gen = _modelGeneration;
            string url = _targetModelUrl;
            _modelDownloadInFlight = true;
            HttpRequestSpec spec = HttpRequestSpec.CreateGet(url);
            _httpTransport.StartPost(in spec, result => HandleModelDownloadCompleted(gen, url, result));
        }

        private void HandleModelDownloadCompleted(uint generation, string url, HttpResponseResult result)
        {
            try
            {
                if (_isShutdown || generation != _modelGeneration || !_isAdPropensityPermitted)
                {
                    return;
                }

                _modelDownloadInFlight = false;

                if (result.StatusCode == 200L
                    && result.Body != null
                    && result.BodyLength > 0
                    && result.BodyLength <= AdPropensityModelCache.MaxModelBytes)
                {
                    byte[] exactBytes;
                    if (result.BodyLength == result.Body.Length)
                    {
                        exactBytes = result.Body;
                    }
                    else
                    {
                        exactBytes = new byte[result.BodyLength];
                        Buffer.BlockCopy(result.Body, 0, exactBytes, 0, result.BodyLength);
                    }

                    _worker.EnqueueSaveCachedModel(url, exactBytes);

                    if (_modelRunner != null)
                    {
                        if (_modelRunner.TryLoadModel(url, exactBytes, out bool backendMissing, out string loadErr))
                        {
                            _modelFetchRetryAttempt = 0;
                            _nextModelFetchRetrySteadyMs = 0L;
                            return;
                        }

                        if (backendMissing)
                        {
                            _modelBackendMissing = true;
                            _diagnostics.RecordWarning(
                                "sentis_package_missing",
                                loadErr ?? "Unity.InferenceEngine / Unity.Sentis package is not installed.",
                                _clockSource.UnityTimeUs);
                            return;
                        }
                    }
                }

                SessionSettings settings = _transport.ActiveSettings ?? SessionSettings.CreateDefaults();
                long delayMs = _retryPolicy.ComputeDelayMs(
                    _modelFetchRetryAttempt,
                    settings.EffectiveRetryFirstWaitMs,
                    settings.RetryLongestWaitMs);
                _modelFetchRetryAttempt++;
                _nextModelFetchRetrySteadyMs = (_clockSource.SteadyTimeUs / 1000L) + delayMs;
            }
            catch
            {
                _modelDownloadInFlight = false;
            }
        }

        private static ulong SaturatingAdd(ulong a, ulong b)
        {
            ulong sum = a + b;
            return sum < a ? ulong.MaxValue : sum;
        }

        private static uint ClampToUInt32(ulong value)
        {
            return value > uint.MaxValue ? uint.MaxValue : (uint)value;
        }

        private void StartCaptureSources(SessionSettings settings)
        {
            try
            {
                if (_motionSource != null)
                {
                    _motionSource.StartCapture(settings);
                }
            }
            catch
            {
            }

            try
            {
                if (_touchSource != null)
                {
                    _touchSource.StartCapture(settings);
                    ApplyEffectiveTouchPaused();
                }
            }
            catch
            {
            }
        }

        private void StopCaptureSources()
        {
            try
            {
                if (_motionSource != null)
                {
                    _motionSource.StopCapture();
                }
            }
            catch
            {
            }

            try
            {
                if (_touchSource != null)
                {
                    _touchSource.StopCapture();
                }
            }
            catch
            {
            }

            SyncTouchAggregatorCaptureState();
        }

        private void DrainCaptureSourcesIfRunning()
        {
            DrainCaptureSourcesIfRunning(_clockSource.UnityTimeUs);
        }

        private void DrainCaptureSourcesIfRunning(long unityUs)
        {
            _pendingMotionDrain.Clear();
            _pendingTouchDrain.Clear();

            if (_motionSource != null && _motionSource.IsRunning)
            {
                _motionSource.DrainSamples(_motionDrainAdapter, unityUs);
            }

            if (_touchSource != null && _touchSource.IsRunning)
            {
                TouchMode currentTouchMode = _touchSource.CurrentTouchMode;
                if (currentTouchMode != TouchMode.Unspecified)
                {
                    _touchAggregator.TouchMode = currentTouchMode;
                }

                _touchSource.DrainSamples(_touchDrainAdapter, unityUs);
            }

            // Merge motion and touch samples chronologically so a boundary-crossing sample from one
            // source never closes the active window before in-window samples from another source are ingested.
            int motionCount = _pendingMotionDrain.Count;
            int touchCount = _pendingTouchDrain.Count;
            if (motionCount > 1 && IsMotionOutOfOrder())
            {
                _pendingMotionDrain.Sort(_motionTimeComparer);
            }
            if (touchCount > 1 && IsTouchOutOfOrder())
            {
                _pendingTouchDrain.Sort(_touchTimeComparer);
            }

            int mi = 0;
            int ti = 0;
            while (mi < motionCount && ti < touchCount)
            {
                RawMotionSample m = _pendingMotionDrain[mi];
                RawTouchSample t = _pendingTouchDrain[ti];
                long mUs = _windowCoordinator.TryMapSampleToSessionUs(m.Clock, m.TimeUs, out long mappedM) ? mappedM : long.MinValue;
                long tUs = _windowCoordinator.TryMapSampleToSessionUs(Clock.Unity, t.TimeUs, out long mappedT) ? mappedT : long.MinValue;

                if (mUs <= tUs)
                {
                    _windowCoordinator.IngestMotionSample(in m, _onBatchClosedAction);
                    mi++;
                }
                else
                {
                    _windowCoordinator.IngestTouchSample(in t, _onBatchClosedAction);
                    ti++;
                }
            }

            while (mi < motionCount)
            {
                RawMotionSample m = _pendingMotionDrain[mi++];
                _windowCoordinator.IngestMotionSample(in m, _onBatchClosedAction);
            }

            while (ti < touchCount)
            {
                RawTouchSample t = _pendingTouchDrain[ti++];
                _windowCoordinator.IngestTouchSample(in t, _onBatchClosedAction);
            }

            _pendingMotionDrain.Clear();
            _pendingTouchDrain.Clear();

            if (_motionSource != null && _motionSource.IsRunning)
            {
                while (_motionSource.TryConsumeOverflowGap(out GapRecord motionGap))
                {
                    _windowCoordinator.RecordGap(motionGap, _onBatchClosedAction);
                }
            }

            if (_touchSource != null && _touchSource.IsRunning)
            {
                while (_touchSource.TryConsumeOverflowGap(out GapRecord touchGap))
                {
                    _windowCoordinator.RecordGap(touchGap, _onBatchClosedAction);
                }
            }
        }

        private bool IsMotionOutOfOrder()
        {
            long prev = long.MinValue;
            for (int i = 0; i < _pendingMotionDrain.Count; i++)
            {
                RawMotionSample s = _pendingMotionDrain[i];
                long cur = _windowCoordinator.TryMapSampleToSessionUs(s.Clock, s.TimeUs, out long mapped) ? mapped : long.MinValue;
                if (cur < prev)
                {
                    return true;
                }
                prev = cur;
            }
            return false;
        }

        private bool IsTouchOutOfOrder()
        {
            long prev = long.MinValue;
            for (int i = 0; i < _pendingTouchDrain.Count; i++)
            {
                RawTouchSample s = _pendingTouchDrain[i];
                long cur = _windowCoordinator.TryMapSampleToSessionUs(Clock.Unity, s.TimeUs, out long mapped) ? mapped : long.MinValue;
                if (cur < prev)
                {
                    return true;
                }
                prev = cur;
            }
            return false;
        }

        private void ApplyEffectiveTouchPaused()
        {
            if (_touchSource == null)
            {
                _touchAggregator.SetTouchCaptureActive(false);
                return;
            }
            bool paused = IsEffectiveTouchPaused();
            _touchSource.SetTouchPaused(paused);
            if (paused)
            {
                _touchAggregator.CancelActiveTouches();
            }
            SyncTouchAggregatorCaptureState();
        }

        private bool IsEffectiveTouchPaused()
        {
#if UNITY_5_3_OR_NEWER
            return _isPaused || _userTouchPaused || _keyboardTouchPaused;
#else
            return _isPaused || _userTouchPaused;
#endif
        }

        private void SyncTouchAggregatorCaptureState()
        {
            if (_touchSource == null)
            {
                _touchAggregator.SetTouchCaptureActive(false);
                return;
            }

            TouchMode currentMode = _touchSource.CurrentTouchMode;
            if (currentMode != TouchMode.Unspecified)
            {
                _touchAggregator.TouchMode = currentMode;
            }

            bool isActive = _touchSource.IsRunning
                && currentMode != TouchMode.Unspecified
                && !IsEffectiveTouchPaused();
            _touchAggregator.SetTouchCaptureActive(isActive);
        }

        private void UpdateKeyboardTouchPause()
        {
#if UNITY_5_3_OR_NEWER
            bool shouldPause = false;
            if (_transport.ActiveSettings != null && _transport.ActiveSettings.PauseTouchOnKeyboard)
            {
                try
                {
                    shouldPause = UnityEngine.TouchScreenKeyboard.visible;
                }
                catch
                {
                    shouldPause = false;
                }
            }

            if (shouldPause != _keyboardTouchPaused)
            {
                _keyboardTouchPaused = shouldPause;
                ApplyEffectiveTouchPaused();
            }
#endif
        }

        private bool CanRecordGameData()
        {
            return !_isShutdown
                && _windowCoordinator.IsSessionActive
                && _transport.IsCollectingEnabled
                && !_telemetryStoppedByGame;
        }

        private DeviceMetadataSnapshot CollectDeviceMetadata(string appVersionOverride, string buildNumberOverride)
        {
            bool hasGyro = false;
            try
            {
                hasGyro = _motionSource != null && _motionSource.HasGyroscope;
            }
            catch
            {
            }

            return _deviceMetadataProvider.Collect(_screenInfoProvider, hasGyro, appVersionOverride, buildNumberOverride);
        }

        private static string ResolveStorageDirectory(string overrideDir)
        {
            if (!string.IsNullOrEmpty(overrideDir))
            {
                return overrideDir;
            }

#if UNITY_5_3_OR_NEWER
            try
            {
                if (!string.IsNullOrEmpty(UnityEngine.Application.persistentDataPath))
                {
                    return UnityEngine.Application.persistentDataPath;
                }
            }
            catch
            {
            }
#endif
            return Path.GetTempPath();
        }

        private static void SafeInvokeCompliance(Action<bool, long> callback, bool ok, long statusCode)
        {
            if (callback == null) return;
            try { callback(ok, statusCode); } catch { }
        }

        private static void SafeInvokeComplianceWithUrl(Action<bool, long, string> callback, bool ok, long statusCode, string requestUrl)
        {
            if (callback == null) return;
            try { callback(ok, statusCode, requestUrl ?? string.Empty); } catch { }
        }
    }
}
