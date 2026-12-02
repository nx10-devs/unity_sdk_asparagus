using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NX10;
using NX10.Contracts;
using NX10.Internal.Capture;
using NX10.Internal.Encoding;
using NX10.Internal.Network;
using NX10.Internal.Runtime;
using NX10.Internal.Storage;
using NX10.Internal.Time;
using NX10.Internal.Tracking;
using NUnit.Framework;

namespace NX10.Tests.EditMode
{
    [TestFixture]
    public sealed class Milestone30LifecycleFlushTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "nx10_m30_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            NX10SDK.Shutdown();
        }

        [TearDown]
        public void TearDown()
        {
            NX10SDK.Shutdown();
            try
            {
                if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch
            {
            }
        }

        // ====================================================================
        // 1. OnApplicationQuit Immediate Upload (app_quit + CLOSE_REASON_QUIT)
        // ====================================================================

        [Test]
        public void OnApplicationQuit_FlushesQuitBatchImmediately_WithZeroTicks()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            MockBatchFlushTransport flush = new MockBatchFlushTransport();
            flush.EnqueueStatus(200L);

            NX10Runtime rt = CreateRuntime(clock, http, flush);
            try
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-m30-quit", "tok-quit-1", clock.WallUtcMs, compress: false));
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                clock.AdvanceUs(1_500_000L);
                rt.SendCoreEvent.LevelStarted("lvl-1", attemptNumber: 1);

                // Zero rt.Tick() calls! OnApplicationQuit must encode, write .abq, POST via LifecycleFlushTransport, and delete .abq.
                rt.OnApplicationQuit();

                Assert.AreEqual(1, http.Calls.Count, "Only SessionStart should have used main-thread IHttpTransport.");
                Assert.AreEqual(1, flush.Calls.Count, "Quit batch must be flushed immediately via LifecycleFlushTransport.");

                RecordedFlushCall call = flush.Calls[0];
                Assert.AreEqual("https://intake.stage/batches", call.Spec.Url);
                Assert.AreEqual("tok-quit-1", call.Spec.BearerToken);
                Assert.AreEqual("application/x-protobuf", call.Spec.ContentType);
                Assert.IsNull(call.Spec.ContentEncoding, "Uncompressed batch must omit Content-Encoding.");

                Batch quitBatch = DecodeBatch(call.BodyCopy, compressed: false);
                Assert.AreEqual("ses-m30-quit", quitBatch.Header.IdSession);
                Assert.AreEqual(1UL, quitBatch.Header.Sequence);
                Assert.AreEqual(CloseReason.Quit, quitBatch.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(quitBatch, CoreEventNames.GameLevelStarted));
                Assert.IsTrue(ContainsEvent(quitBatch, CoreEventNames.AppQuit));
                Assert.IsTrue(ContainsLifecycle(quitBatch, LifecycleKind.Quitting));

                NX10SensorSnapshot snap = rt.GetSensorSnapshot();
                Assert.AreEqual(1u, snap.SessionClosedBatches);
                Assert.AreEqual(1u, snap.TotalUploadedBatches2xx);
                Assert.AreEqual(200L, snap.LastUploadStatusCode);
                Assert.AreEqual(0, rt.DiskQueue.QueuedCount);
            }
            finally
            {
                rt.Dispose();
            }
        }

        // ====================================================================
        // 2. Programmatic Shutdown() / Dispose() Does NOT Flush or Emit app_quit
        // ====================================================================

        [Test]
        public void ProgrammaticShutdownAndDispose_DoNotEmitAppQuit_AndDoNotFlush()
        {
            // Case A: Shutdown()
            string shutdownDir = Path.Combine(_tempDir, "shutdown_case");
            Directory.CreateDirectory(shutdownDir);
            FakeClock clockA = new FakeClock();
            MockHttpTransport httpA = new MockHttpTransport();
            MockBatchFlushTransport flushA = new MockBatchFlushTransport();

            using (NX10Runtime rtA = CreateRuntime(clockA, httpA, flushA, shutdownDir))
            {
                httpA.EnqueueJson(200L, MakeSessionJson("ses-m30-sd", "tok-sd", clockA.WallUtcMs, compress: false));
                Assert.IsTrue(rtA.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));
                clockA.AdvanceUs(1_000_000L);
                rtA.Shutdown();

                Assert.AreEqual(0, flushA.Calls.Count, "Programmatic Shutdown() must NOT invoke LifecycleFlushTransport.");
                Assert.AreEqual(1, rtA.DiskQueue.QueuedCount, "Batch closed on programmatic Shutdown() stays safely queued on disk.");
            }

            Batch sdBatch = ReadAllQueuedBatchesFromDisk(shutdownDir, clockA.WallUtcMs)[0];
            Assert.AreEqual(CloseReason.Quit, sdBatch.Header.CloseReason);
            Assert.IsFalse(ContainsEvent(sdBatch, CoreEventNames.AppQuit), "Programmatic Shutdown() must NOT emit app_quit.");

            // Case B: Dispose()
            string disposeDir = Path.Combine(_tempDir, "dispose_case");
            Directory.CreateDirectory(disposeDir);
            FakeClock clockB = new FakeClock();
            MockHttpTransport httpB = new MockHttpTransport();
            MockBatchFlushTransport flushB = new MockBatchFlushTransport();

            NX10Runtime rtB = CreateRuntime(clockB, httpB, flushB, disposeDir);
            httpB.EnqueueJson(200L, MakeSessionJson("ses-m30-disp", "tok-disp", clockB.WallUtcMs, compress: false));
            Assert.IsTrue(rtB.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));
            clockB.AdvanceUs(1_000_000L);
            rtB.Dispose();

            Assert.AreEqual(0, flushB.Calls.Count, "Programmatic Dispose() must NOT invoke LifecycleFlushTransport.");
            Batch dispBatch = ReadAllQueuedBatchesFromDisk(disposeDir, clockB.WallUtcMs)[0];
            Assert.AreEqual(CloseReason.Quit, dispBatch.Header.CloseReason);
            Assert.IsFalse(ContainsEvent(dispBatch, CoreEventNames.AppQuit), "Programmatic Dispose() must NOT emit app_quit.");
        }

        // ====================================================================
        // 3. OnApplicationPause(true) Immediate Upload (app_backgrounded + CLOSE_REASON_PAUSED)
        // ====================================================================

        [Test]
        public void OnApplicationPauseTrue_FlushesPausedBatchImmediately_WithZeroTicks()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            MockBatchFlushTransport flush = new MockBatchFlushTransport();
            flush.EnqueueStatus(200L);

            using (NX10Runtime rt = CreateRuntime(clock, http, flush))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-m30-pause", "tok-pause-1", clock.WallUtcMs, compress: true));
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                clock.AdvanceUs(2_000_000L);
                rt.OnApplicationPause(true);

                Assert.AreEqual(1, flush.Calls.Count, "OnApplicationPause(true) must immediately flush pausedBatch with zero Tick() calls.");
                RecordedFlushCall call = flush.Calls[0];
                Assert.AreEqual("gzip", call.Spec.ContentEncoding);
                Assert.GreaterOrEqual(call.BodyCopy.Length, 2);
                Assert.AreEqual(0x1F, call.BodyCopy[0]);
                Assert.AreEqual(0x8B, call.BodyCopy[1]);

                Batch pausedBatch = DecodeBatch(call.BodyCopy, compressed: true);
                Assert.AreEqual(CloseReason.Paused, pausedBatch.Header.CloseReason);
                Assert.AreEqual(1, pausedBatch.Events.Count);
                Assert.AreEqual(CoreEventNames.AppBackgrounded, pausedBatch.Events[0].Name);
                Assert.AreEqual(CoreSpans.Backgrounded, pausedBatch.Events[0].SpanName);
                Assert.AreEqual(SpanMarker.Open, pausedBatch.Events[0].SpanMarker);
                Assert.AreEqual(1u, pausedBatch.Events[0].SpanNumber);
                Assert.IsTrue(ContainsLifecycle(pausedBatch, LifecycleKind.Paused));

                Assert.AreEqual(0, rt.DiskQueue.QueuedCount);
                Assert.AreEqual(1u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.AreEqual(200L, rt.GetSensorSnapshot().LastUploadStatusCode);
            }
        }

        // ====================================================================
        // 4. Pause Offline Followed By Quit Online -> Strict FIFO Flush of Both
        // ====================================================================

        [Test]
        public void PauseOfflineFollowedByQuitOnline_FlushesBothBatchesInStrictFifoOrder()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            MockBatchFlushTransport flush = new MockBatchFlushTransport();

            NX10Runtime rt = CreateRuntime(clock, http, flush);
            try
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-m30-pq", "tok-pq", clock.WallUtcMs, compress: false));
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                // 1. Pause while offline (StatusCode = 0) -> seq 1 remains safely persisted on disk
                flush.EnqueueStatus(0L, "Offline");
                clock.AdvanceUs(1_000_000L);
                rt.OnApplicationPause(true);

                Assert.AreEqual(1, flush.Calls.Count);
                Assert.AreEqual(1, rt.DiskQueue.QueuedCount, "Offline pause flush must keep seq 1 on disk.");
                Assert.AreEqual(0u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.AreEqual(0L, rt.GetSensorSnapshot().LastUploadStatusCode);

                // 2. Connectivity returns as OnApplicationQuit() fires -> flushes seq 1 then seq 2 in FIFO order
                flush.EnqueueStatus(200L);
                flush.EnqueueStatus(200L);
                clock.AdvanceUs(3_000_000L);
                rt.OnApplicationQuit();

                Assert.AreEqual(3, flush.Calls.Count, "Expected 1 failed pause attempt + 2 successful FIFO quit flushes.");

                Batch firstSent = DecodeBatch(flush.Calls[1].BodyCopy, compressed: false);
                Batch secondSent = DecodeBatch(flush.Calls[2].BodyCopy, compressed: false);

                Assert.AreEqual(1UL, firstSent.Header.Sequence);
                Assert.AreEqual(CloseReason.Paused, firstSent.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(firstSent, CoreEventNames.AppBackgrounded));

                Assert.AreEqual(2UL, secondSent.Header.Sequence);
                Assert.AreEqual(CloseReason.Quit, secondSent.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(secondSent, CoreEventNames.AppQuit));

                Assert.AreEqual(0, rt.DiskQueue.QueuedCount);
                Assert.AreEqual(2u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.AreEqual(200L, rt.GetSensorSnapshot().LastUploadStatusCode);
            }
            finally
            {
                rt.Dispose();
            }
        }

        // ====================================================================
        // 5. StopSession() Immediate Worker Flush (CLOSE_REASON_SESSION_ENDED)
        // ====================================================================

        [Test]
        public void StopSession_FlushesSessionEndedBatchImmediately_WithZeroTicks()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            MockBatchFlushTransport flush = new MockBatchFlushTransport();
            flush.EnqueueStatus(200L);

            using (NX10Runtime rt = CreateRuntime(clock, http, flush))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-m30-stop", "tok-stop", clock.WallUtcMs, compress: false));
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                clock.AdvanceUs(1_000_000L);
                rt.SendEvent("match_finished");
                rt.StopSession();

                Assert.AreEqual(1, flush.Calls.Count, "StopSession() must immediately flush SessionEnded batch with zero Tick() calls.");
                Batch endedBatch = DecodeBatch(flush.Calls[0].BodyCopy, compressed: false);
                Assert.AreEqual(1UL, endedBatch.Header.Sequence);
                Assert.AreEqual(CloseReason.SessionEnded, endedBatch.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(endedBatch, "match_finished"));
                Assert.IsFalse(ContainsEvent(endedBatch, CoreEventNames.AppQuit));

                Assert.AreEqual(0, rt.DiskQueue.QueuedCount);
                Assert.AreEqual(1u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.AreEqual(200L, rt.GetSensorSnapshot().LastUploadStatusCode);
            }
        }

        // ====================================================================
        // 6. Aborted In-Flight Main-Thread Upload Recovery on OnApplicationQuit()
        // ====================================================================

        [Test]
        public void AbortedInFlightMainThreadUpload_OnApplicationQuit_ReleasesLockAndFlushesBothInFifoOrder()
        {
            FakeClock clock = new FakeClock();
            StallingBatchHttpTransport stallingHttp = new StallingBatchHttpTransport(
                MakeSessionJson("ses-m30-stall", "tok-stall", clock.WallUtcMs, compress: false));
            MockBatchFlushTransport flush = new MockBatchFlushTransport();
            flush.EnqueueStatus(200L);
            flush.EnqueueStatus(200L);

            NX10Runtime rt = CreateRuntime(clock, stallingHttp, flush);
            try
            {
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                // Close seq 1 and start main-thread upload via Tick() -> StallingBatchHttpTransport leaves it unanswered in flight
                clock.AdvanceUs(1_000_000L);
                rt.SendEvent("before_stall");
                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                rt.Tick();

                Assert.AreEqual(1, stallingHttp.StalledBatchCallbacks.Count, "Main-thread seq 1 upload must be in flight.");
                Assert.AreEqual(1, rt.DiskQueue.QueuedCount, "Write-before-upload must still hold seq 1 .abq on disk.");

                // Now OnApplicationQuit fires -> aborts main-thread transport, releases _uploadInFlight, and flushes seq 1 + seq 2 FIFO!
                clock.AdvanceUs(1_000_000L);
                rt.OnApplicationQuit();

                Assert.IsTrue(stallingHttp.WasDisposed, "OnApplicationQuit must dispose _httpTransport before shutdown flush.");
                Assert.AreEqual(2, flush.Calls.Count, "Both aborted seq 1 and quitBatch seq 2 must be flushed in FIFO order.");

                Batch b1 = DecodeBatch(flush.Calls[0].BodyCopy, compressed: false);
                Batch b2 = DecodeBatch(flush.Calls[1].BodyCopy, compressed: false);

                Assert.AreEqual(1UL, b1.Header.Sequence);
                Assert.AreEqual(CloseReason.WindowFull, b1.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(b1, "before_stall"));

                Assert.AreEqual(2UL, b2.Header.Sequence);
                Assert.AreEqual(CloseReason.Quit, b2.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(b2, CoreEventNames.AppQuit));

                Assert.AreEqual(0, rt.DiskQueue.QueuedCount);
                Assert.AreEqual(2u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
            }
            finally
            {
                rt.Dispose();
            }
        }

        // ====================================================================
        // 7. Mutual Exclusion During OnApplicationPause(true)
        // ====================================================================

        [Test]
        public void MutualExclusion_DuringOnApplicationPauseTrue_DoesNotDoubleSendInFlightMainThreadUpload()
        {
            FakeClock clock = new FakeClock();
            StallingBatchHttpTransport stallingHttp = new StallingBatchHttpTransport(
                MakeSessionJson("ses-m30-mutex", "tok-mutex", clock.WallUtcMs, compress: false));
            MockBatchFlushTransport flush = new MockBatchFlushTransport();
            flush.EnqueueStatus(200L);

            using (NX10Runtime rt = CreateRuntime(clock, stallingHttp, flush))
            {
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                // Close seq 1 and start main-thread upload via Tick() -> _uploadInFlight == true
                clock.AdvanceUs(1_000_000L);
                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                rt.Tick();
                Assert.AreEqual(1, stallingHttp.StalledBatchCallbacks.Count);

                // OnApplicationPause(true) closes seq 2 (pausedBatch), sees _uploadInFlight == true, and MUST NOT double-send seq 1!
                clock.AdvanceUs(1_000_000L);
                rt.OnApplicationPause(true);

                Assert.AreEqual(0, flush.Calls.Count, "LifecycleFlushTransport must NOT send while main-thread upload is actively in flight.");
                Assert.AreEqual(2, rt.DiskQueue.QueuedCount, "Both seq 1 and seq 2 remain safely persisted on disk.");

                // Complete the in-flight main-thread upload -> seq 1 is acknowledged & deleted once
                stallingHttp.CompleteNextStalledBatch(200L);
                Assert.AreEqual(1, rt.DiskQueue.QueuedCount, "After seq 1 main-thread 200 ACK, only seq 2 remains queued.");
                Assert.AreEqual(1u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
            }
        }

        // ====================================================================
        // 8. Retryable 503 Keeps .abq On Disk; Permanent 400 Deletes, Rolls Back Drops & Records Diagnostic
        // ====================================================================

        [Test]
        public void Retryable503LeavesQuitBatchOnDisk_AndPermanent400DeletesRollsBackDropsAndRecordsDiagnostic()
        {
            // Part A: 503 Service Unavailable -> keeps quitBatch.abq on disk for next launch
            string dir503 = Path.Combine(_tempDir, "case_503");
            Directory.CreateDirectory(dir503);
            FakeClock clock503 = new FakeClock();
            MockHttpTransport http503 = new MockHttpTransport();
            MockBatchFlushTransport flush503 = new MockBatchFlushTransport();
            flush503.EnqueueStatus(503L);

            NX10Runtime rt503 = CreateRuntime(clock503, http503, flush503, dir503);
            try
            {
                http503.EnqueueJson(200L, MakeSessionJson("ses-m30-503", "tok-503", clock503.WallUtcMs, compress: false));
                Assert.IsTrue(rt503.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));
                clock503.AdvanceUs(1_000_000L);
                rt503.OnApplicationQuit();

                Assert.AreEqual(1, flush503.Calls.Count);
                Assert.AreEqual(503L, rt503.GetSensorSnapshot().LastUploadStatusCode);
                Assert.AreEqual(0u, rt503.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.AreEqual(1, rt503.DiskQueue.QueuedCount, "503 retryable failure must preserve quitBatch.abq on disk.");
            }
            finally
            {
                rt503.Dispose();
            }

            List<Batch> persisted503 = ReadAllQueuedBatchesFromDisk(dir503, clock503.WallUtcMs);
            Assert.AreEqual(1, persisted503.Count);
            Assert.AreEqual(CloseReason.Quit, persisted503[0].Header.CloseReason);
            Assert.IsTrue(ContainsEvent(persisted503[0], CoreEventNames.AppQuit));

            // Part B: 400 Bad Request -> deletes .abq, rolls back carried BatchesDropped, and records upload_refused_400
            string dir400 = Path.Combine(_tempDir, "case_400");
            Directory.CreateDirectory(dir400);
            FakeClock clock400 = new FakeClock();
            MockHttpTransport http400 = new MockHttpTransport();
            MockBatchFlushTransport flush400 = new MockBatchFlushTransport();
            flush400.EnqueueStatus(400L);

            NX10Runtime rt400 = CreateRuntime(clock400, http400, flush400, dir400);
            try
            {
                http400.EnqueueJson(200L, MakeSessionJson("ses-m30-400", "tok-400", clock400.WallUtcMs, compress: false));
                Assert.IsTrue(rt400.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));

                // Seed a dropped batch report so quitBatch carries Header.BatchesDropped == 1
                rt400.DiskQueue.RecordDroppedBatch(99UL, 100_000L, 500_000L);
                Assert.AreEqual(1u, rt400.DiskQueue.PendingBatchesDroppedCount);

                clock400.AdvanceUs(1_000_000L);
                rt400.OnApplicationQuit();

                Assert.AreEqual(1, flush400.Calls.Count);
                Batch refusedBatch = DecodeBatch(flush400.Calls[0].BodyCopy, compressed: false);
                Assert.AreEqual(1u, refusedBatch.Header.BatchesDropped, "quitBatch must have claimed the pending drop report.");

                Assert.AreEqual(0, rt400.DiskQueue.QueuedCount, "400 permanent refusal must delete the refused .abq file.");
                Assert.AreEqual(1u, rt400.DiskQueue.PendingBatchesDroppedCount, "400 permanent refusal must roll back carried BatchesDropped.");
                Assert.AreEqual(400L, rt400.GetSensorSnapshot().LastUploadStatusCode);
                Assert.AreEqual(0u, rt400.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.IsTrue(ContainsDiagnostic(rt400.Diagnostics, "upload_refused_400"), "Expected upload_refused_400 diagnostic.");
            }
            finally
            {
                rt400.Dispose();
            }
        }

        // ====================================================================
        // 9. Real Loopback TCP Socket Test (HttpWebRequestBatchFlushTransport + Multi-Threaded NX10Worker)
        // ====================================================================

        [Test]
        public void RealLoopbackTcpSocket_MultiThreadedWorker_DefaultHttpWebRequestFlushTransport_UploadsGzippedQuitBatch()
        {
            string receivedMethod = null;
            string receivedAuth = null;
            string receivedContentType = null;
            string receivedContentEncoding = null;
            byte[] receivedBody = null;
            ManualResetEventSlim serverReceived = new ManualResetEventSlim(false);

            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string endpointUrl = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/batches/";

            string serverError = null;
            Thread serverThread = new Thread(() =>
            {
                try
                {
                    // Serve 1st request (200 OK for multi-threaded NX10Runtime OnApplicationQuit)
                    using (TcpClient client1 = listener.AcceptTcpClient())
                    using (NetworkStream ns1 = client1.GetStream())
                    {
                        client1.ReceiveTimeout = 3000;
                        client1.SendTimeout = 3000;
                        ReadHttpRequest(ns1, out receivedMethod, out Dictionary<string, string> headers1, out receivedBody);
                        headers1.TryGetValue("authorization", out receivedAuth);
                        headers1.TryGetValue("content-type", out receivedContentType);
                        headers1.TryGetValue("content-encoding", out receivedContentEncoding);

                        byte[] okBody = new byte[] { 0x08, 0x01 };
                        WriteHttpResponse(ns1, 200, "OK", okBody);
                        serverReceived.Set();
                    }

                    // Serve 2nd request (400 Bad Request to verify HttpWebRequestBatchFlushTransport WebException HTTP status classification)
                    using (TcpClient client2 = listener.AcceptTcpClient())
                    using (NetworkStream ns2 = client2.GetStream())
                    {
                        client2.ReceiveTimeout = 3000;
                        client2.SendTimeout = 3000;
                        ReadHttpRequest(ns2, out _, out _, out _);

                        byte[] errBody = Encoding.UTF8.GetBytes("bad_batch");
                        WriteHttpResponse(ns2, 400, "Bad Request", errBody);
                    }
                }
                catch (Exception ex)
                {
                    serverError = ex.ToString();
                }
            })
            {
                IsBackground = true,
                Name = "M30LoopbackTestServer"
            };
            serverThread.Start();

            FakeClock clock = new FakeClock();
            string multiThreadDir = Path.Combine(_tempDir, "loopback_mt");
            Directory.CreateDirectory(multiThreadDir);

            // HttpTransport = null and LifecycleFlushTransport = null -> wires default HttpWebRequestBatchFlushTransport automatically!
            // RunWorkerSynchronouslyForTests = false -> runs real dedicated NX10Worker background thread!
            NX10Runtime rt = new NX10Runtime(new NX10RuntimeOptions
            {
                StorageBaseDirectory = multiThreadDir,
                ClockSource = clock,
                HttpTransport = null,
                LifecycleFlushTransport = null,
                MotionSource = new FakeMotionSource(),
                TouchSource = new FakeTouchSource(),
                ScreenInfoProvider = new FakeScreenInfoProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RunWorkerSynchronouslyForTests = false,
                AutoLoadDiskQueueOnStart = false
            });

            try
            {
                SessionSettings settings = SessionSettings.CreateDefaults();
                settings.Compress = true;

                StageBootstrapConfig stageCfg = new StageBootstrapConfig
                {
                    IdOrg = "org-loopback",
                    IdDeployment = "dep-loopback",
                    IdSource = "src-loopback",
                    IdSession = "ses-loopback-mt",
                    Token = "loopback-jwt-token",
                    TokenExpiresUtcMs = clock.WallUtcMs + 3_600_000L,
                    ServerUtcMs = clock.WallUtcMs,
                    BatchEndpoint = endpointUrl,
                    Settings = settings
                };

                Assert.IsTrue(rt.StartSessionWithStageOverride(stageCfg));
                clock.AdvanceUs(1_500_000L);
                rt.SendEvent("before_real_socket_quit");

                rt.OnApplicationQuit();

                Assert.IsTrue(
                    serverReceived.Wait(2000),
                    "Loopback TCP HTTP server did not receive quit batch POST. Queued=" + rt.DiskQueue.QueuedCount
                    + " LastStatus=" + rt.GetSensorSnapshot().LastUploadStatusCode
                    + " ServerErr=" + (serverError ?? "none"));
                Assert.AreEqual("POST", receivedMethod);
                Assert.AreEqual("Bearer loopback-jwt-token", receivedAuth);
                Assert.AreEqual("application/x-protobuf", receivedContentType);
                Assert.AreEqual("gzip", receivedContentEncoding);
                Assert.IsNotNull(receivedBody);
                Assert.GreaterOrEqual(receivedBody.Length, 2);
                Assert.AreEqual(0x1F, receivedBody[0], "Expected GZip magic byte 0x1f.");
                Assert.AreEqual(0x8B, receivedBody[1], "Expected GZip magic byte 0x8b.");

                Batch decodedQuit = DecodeBatch(receivedBody, compressed: true);
                Assert.AreEqual("ses-loopback-mt", decodedQuit.Header.IdSession);
                Assert.AreEqual(CloseReason.Quit, decodedQuit.Header.CloseReason);
                Assert.IsTrue(ContainsEvent(decodedQuit, "before_real_socket_quit"));
                Assert.IsTrue(ContainsEvent(decodedQuit, CoreEventNames.AppQuit));
                Assert.IsTrue(ContainsLifecycle(decodedQuit, LifecycleKind.Quitting));

                Assert.AreEqual(0, rt.DiskQueue.QueuedCount, "DiskBatchQueue must have 0 leftover .abq files after 200 OK.");
                Assert.AreEqual(1u, rt.GetSensorSnapshot().TotalUploadedBatches2xx);
                Assert.AreEqual(200L, rt.GetSensorSnapshot().LastUploadStatusCode);

                // Direct check of WebException HTTP 400 status extraction on HttpWebRequestBatchFlushTransport
                HttpWebRequestBatchFlushTransport directFlush = new HttpWebRequestBatchFlushTransport();
                byte[] samplePayload = new byte[] { 0x0A, 0x00 };
                HttpRequestSpec badSpec = new HttpRequestSpec(
                    endpointUrl,
                    "loopback-jwt-token",
                    "application/x-protobuf",
                    null,
                    samplePayload,
                    samplePayload.Length,
                    5,
                    "POST");
                HttpResponseResult errRes = directFlush.SendPostBlocking(in badSpec, 2000);
                Assert.AreEqual(400L, errRes.StatusCode, "HttpWebRequestBatchFlushTransport must extract HTTP 400 from WebException.Response.");
            }
            finally
            {
                rt.Dispose();
                try { listener.Stop(); } catch { }
                serverThread.Join(1000);
            }
        }

        // ====================================================================
        // Helpers & Deterministic Test Doubles
        // ====================================================================

        private NX10Runtime CreateRuntime(
            FakeClock clock,
            IHttpTransport http,
            IBatchFlushTransport flush,
            string storageDir = null)
        {
            return new NX10Runtime(new NX10RuntimeOptions
            {
                StorageBaseDirectory = storageDir ?? _tempDir,
                ClockSource = clock,
                HttpTransport = http,
                LifecycleFlushTransport = flush,
                MotionSource = new FakeMotionSource(),
                TouchSource = new FakeTouchSource(),
                ScreenInfoProvider = new FakeScreenInfoProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RetryPolicy = new RetryBackoffPolicy(() => 0.0),
                Configuration = new NX10Configuration(),
                BuildContextOverride = NX10BuildContext.UnityEditor,
                RunWorkerSynchronouslyForTests = true,
                AutoLoadDiskQueueOnStart = false
            });
        }

        private static string MakeSessionJson(string sessionId, string token, long serverUtcMs, bool compress)
        {
            return "{"
                + "\"status\":\"success\","
                + "\"data\":{"
                + "\"id_org\":\"org-m30\","
                + "\"id_deployment\":\"dep-m30\","
                + "\"id_source\":\"src-m30\","
                + "\"id_session\":\"" + sessionId + "\","
                + "\"token\":\"" + token + "\","
                + "\"token_expires_utc_ms\":\"" + (serverUtcMs + 86_400_000L).ToString(CultureInfo.InvariantCulture) + "\","
                + "\"server_utc_ms\":\"" + serverUtcMs.ToString(CultureInfo.InvariantCulture) + "\","
                + "\"batch_endpoint\":\"https://intake.stage/batches\","
                + "\"settings_label\":\"m30-test\","
                + "\"settings\":{"
                + "\"version\":\"v9\","
                + "\"batch_length_s\":60,"
                + "\"compress\":" + (compress ? "true" : "false")
                + "}"
                + "}"
                + "}";
        }

        private static Batch DecodeBatch(byte[] wire, bool compressed)
        {
            Assert.IsNotNull(wire);
            byte[] raw = wire;
            if (compressed)
            {
                using (MemoryStream input = new MemoryStream(wire))
                using (GZipStream gz = new GZipStream(input, CompressionMode.Decompress))
                using (MemoryStream output = new MemoryStream())
                {
                    gz.CopyTo(output);
                    raw = output.ToArray();
                }
            }

            Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(raw, 0, raw.Length, out Batch batch, out string err), err);
            return batch;
        }

        private static List<Batch> ReadAllQueuedBatchesFromDisk(string storageDir, long nowUtcMs)
        {
            DiskBatchQueue q = new DiskBatchQueue(storageDir);
            q.LoadFromDisk(nowUtcMs);
            List<Batch> list = new List<Batch>();
            while (q.TryPeekOldest(nowUtcMs, out QueuedBatchMetadata meta))
            {
                Assert.IsTrue(q.TryReadPayload(in meta, out byte[] payload));
                list.Add(DecodeBatch(payload, meta.IsCompressed));
                q.Delete(in meta);
            }
            return list;
        }

        private static bool ContainsEvent(Batch batch, string eventName)
        {
            if (batch == null || batch.Events == null) return false;
            for (int i = 0; i < batch.Events.Count; i++)
            {
                if (string.Equals(batch.Events[i].Name, eventName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsLifecycle(Batch batch, LifecycleKind kind)
        {
            if (batch == null || batch.Lifecycle == null) return false;
            for (int i = 0; i < batch.Lifecycle.Count; i++)
            {
                if (batch.Lifecycle[i].Kind == kind)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsDiagnostic(DiagnosticRecorder recorder, string code)
        {
            if (recorder == null) return false;
            IReadOnlyList<Diagnostic> active = recorder.ActiveDiagnostics;
            for (int i = 0; i < active.Count; i++)
            {
                if (string.Equals(active[i].Code, code, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static void ReadHttpRequest(
            NetworkStream stream,
            out string method,
            out Dictionary<string, string> headers,
            out byte[] body)
        {
            method = string.Empty;
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            body = Array.Empty<byte>();

            using (MemoryStream raw = new MemoryStream())
            {
                byte[] buf = new byte[4096];
                int headerEnd = -1;
                while (headerEnd < 0)
                {
                    int n = stream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    raw.Write(buf, 0, n);
                    byte[] soFar = raw.GetBuffer();
                    int len = (int)raw.Length;
                    for (int i = 0; i <= len - 4; i++)
                    {
                        if (soFar[i] == '\r' && soFar[i + 1] == '\n' && soFar[i + 2] == '\r' && soFar[i + 3] == '\n')
                        {
                            headerEnd = i + 4;
                            break;
                        }
                    }
                }

                if (headerEnd < 0)
                {
                    return;
                }

                string headerText = Encoding.ASCII.GetString(raw.GetBuffer(), 0, headerEnd - 4);
                string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length > 0)
                {
                    string[] reqParts = lines[0].Split(' ');
                    if (reqParts.Length > 0)
                    {
                        method = reqParts[0].Trim();
                    }
                }

                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon > 0)
                    {
                        string key = lines[i].Substring(0, colon).Trim().ToLowerInvariant();
                        string val = lines[i].Substring(colon + 1).Trim();
                        headers[key] = val;
                    }
                }

                int contentLength = 0;
                if (headers.TryGetValue("content-length", out string clStr))
                {
                    int.TryParse(clStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength);
                }

                if (contentLength > 0)
                {
                    body = new byte[contentLength];
                    int already = Math.Min(contentLength, (int)raw.Length - headerEnd);
                    if (already > 0)
                    {
                        Buffer.BlockCopy(raw.GetBuffer(), headerEnd, body, 0, already);
                    }

                    int offset = already;
                    while (offset < contentLength)
                    {
                        int n = stream.Read(body, offset, contentLength - offset);
                        if (n <= 0) break;
                        offset += n;
                    }
                }
            }
        }

        private static void WriteHttpResponse(NetworkStream stream, int statusCode, string reason, byte[] body)
        {
            int bodyLen = body != null ? body.Length : 0;
            string head = "HTTP/1.1 " + statusCode.ToString(CultureInfo.InvariantCulture) + " " + reason + "\r\n"
                + "Content-Length: " + bodyLen.ToString(CultureInfo.InvariantCulture) + "\r\n"
                + "Connection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            if (bodyLen > 0)
            {
                stream.Write(body, 0, bodyLen);
            }
            stream.Flush();
        }

        private sealed class RecordedFlushCall
        {
            public HttpRequestSpec Spec;
            public byte[] BodyCopy;
            public int TimeoutMs;
        }

        private sealed class MockBatchFlushTransport : IBatchFlushTransport
        {
            private readonly Queue<HttpResponseResult> _responses = new Queue<HttpResponseResult>();
            public readonly List<RecordedFlushCall> Calls = new List<RecordedFlushCall>();

            public void EnqueueStatus(long statusCode, string errorMessage = null)
            {
                _responses.Enqueue(new HttpResponseResult(statusCode, Array.Empty<byte>(), 0, 5u, errorMessage));
            }

            public HttpResponseResult SendPostBlocking(in HttpRequestSpec spec, int timeoutMs)
            {
                byte[] copy = Array.Empty<byte>();
                if (spec.Body != null && spec.BodyLength > 0)
                {
                    int len = Math.Min(spec.BodyLength, spec.Body.Length);
                    copy = new byte[len];
                    Buffer.BlockCopy(spec.Body, 0, copy, 0, len);
                }

                Calls.Add(new RecordedFlushCall
                {
                    Spec = spec,
                    BodyCopy = copy,
                    TimeoutMs = timeoutMs
                });

                return _responses.Count > 0
                    ? _responses.Dequeue()
                    : new HttpResponseResult(200L, Array.Empty<byte>(), 0, 5u, null);
            }
        }

        private sealed class StallingBatchHttpTransport : IHttpTransport
        {
            private readonly byte[] _sessionJsonBytes;
            public readonly List<Action<HttpResponseResult>> StalledBatchCallbacks = new List<Action<HttpResponseResult>>();
            public bool WasDisposed { get; private set; }

            public StallingBatchHttpTransport(string sessionStartJson)
            {
                _sessionJsonBytes = Encoding.UTF8.GetBytes(sessionStartJson ?? string.Empty);
            }

            public void StartPost(in HttpRequestSpec spec, Action<HttpResponseResult> onCompleted)
            {
                if (spec.Url.IndexOf("/sessions/start", StringComparison.Ordinal) >= 0)
                {
                    onCompleted?.Invoke(new HttpResponseResult(200L, _sessionJsonBytes, _sessionJsonBytes.Length, 10u, null));
                    return;
                }

                // Hold batch upload in flight without invoking callback (simulates slow/unanswered UnityWebRequest).
                StalledBatchCallbacks.Add(onCompleted);
            }

            public void CompleteNextStalledBatch(long statusCode)
            {
                if (StalledBatchCallbacks.Count == 0 || WasDisposed)
                {
                    return;
                }

                Action<HttpResponseResult> cb = StalledBatchCallbacks[0];
                StalledBatchCallbacks.RemoveAt(0);
                cb?.Invoke(new HttpResponseResult(statusCode, Array.Empty<byte>(), 0, 20u, null));
            }

            public void Tick() { }

            public void Dispose()
            {
                WasDisposed = true;
                StalledBatchCallbacks.Clear();
            }
        }

        private sealed class FakeClock : IClockSource
        {
            public long SteadyTimeUs { get; private set; } = 1_000_000L;
            public long UnityTimeUs { get; private set; } = 1_000_000L;
            public long WallUtcMs { get; private set; } = 1_795_000_000_000L;
            public int UtcOffsetMinutes { get; set; }

            public void AdvanceUs(long deltaUs)
            {
                SteadyTimeUs += deltaUs;
                UnityTimeUs += deltaUs;
                WallUtcMs += deltaUs / 1000L;
            }

            public bool TryGetSensorTimeUs(out long sensorUs)
            {
                sensorUs = SteadyTimeUs;
                return true;
            }
        }

        private sealed class MockHttpTransport : IHttpTransport
        {
            private readonly Queue<HttpResponseResult> _responses = new Queue<HttpResponseResult>();
            public readonly List<HttpRequestSpec> Calls = new List<HttpRequestSpec>();

            public void EnqueueJson(long statusCode, string json)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json ?? string.Empty);
                _responses.Enqueue(new HttpResponseResult(statusCode, bytes, bytes.Length, 10u, null));
            }

            public void StartPost(in HttpRequestSpec spec, Action<HttpResponseResult> onCompleted)
            {
                Calls.Add(spec);
                HttpResponseResult next = _responses.Count > 0
                    ? _responses.Dequeue()
                    : new HttpResponseResult(200L, Array.Empty<byte>(), 0, 5u, null);
                onCompleted?.Invoke(next);
            }

            public void Tick() { }
            public void Dispose() { }
        }

        private sealed class FakeMotionSource : IMotionCaptureSource
        {
            public CaptureSource SourceKind { get { return CaptureSource.UnityEvents; } }
            public bool IsRunning { get; private set; }
            public bool HasGyroscope { get { return true; } }
            public void StartCapture(SessionSettings settings, FallbackReason fallbackReason = FallbackReason.Unspecified) { IsRunning = true; }
            public void StopCapture() { IsRunning = false; }
            public void DrainSamples(IMotionSampleConsumer consumer, long currentUnityTimeUs) { }
            public bool TryConsumeOverflowGap(out GapRecord gap) { gap = default; return false; }
        }

        private sealed class FakeTouchSource : ITouchCaptureSource
        {
            public TouchMode CurrentTouchMode { get { return TouchMode.Events; } }
            public bool IsRunning { get; private set; }
            public void StartCapture(SessionSettings settings) { IsRunning = true; }
            public void StopCapture() { IsRunning = false; }
            public void SetTouchPaused(bool paused) { }
            public void DrainSamples(ITouchSampleConsumer consumer, long currentUnityTimeUs) { }
            public bool TryConsumeOverflowGap(out GapRecord gap) { gap = default; return false; }
        }

        private sealed class FakeScreenInfoProvider : IScreenInfoProvider
        {
            public ScreenRecord ReadCurrentScreen()
            {
                return new ScreenRecord
                {
                    TimeUs = 0L,
                    WidthPx = 1080u,
                    HeightPx = 2400u,
                    DensityDpi = 420f,
                    Orientation = Orientation.Portrait,
                    Origin = CoordinateOrigin.BottomLeft
                };
            }
        }

        private sealed class FakeSystemStateProvider : ISystemStateProvider
        {
            public bool TryGetScreenBrightness(out double brightness01) { brightness01 = 0.5; return true; }
            public bool TryGetScreenLocked(out bool isLocked) { isLocked = false; return true; }
        }

        private sealed class FakeDeviceMetadataProvider : IDeviceMetadataProvider
        {
            public DeviceMetadataSnapshot Collect(
                IScreenInfoProvider screenInfoProvider,
                bool hasGyroscope,
                string appVersionOverride = null,
                string buildNumberOverride = null)
            {
                return new DeviceMetadataSnapshot
                {
                    DeviceIdentifier = "dev-m30",
                    Platform = Platform.Android,
                    AppVersion = string.IsNullOrEmpty(appVersionOverride) ? "1.0.0" : appVersionOverride,
                    BuildNumber = buildNumberOverride ?? "1",
                    DeviceProperties = new DeviceProperties { Model = "TestPhone", OsVersion = "Android 15", HasGyroscope = hasGyroscope }
                };
            }
        }
    }
}
