using System;
using System.Collections.Generic;
using System.IO;
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Encoding;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Runtime;
using Asparagus.Sdk.Internal.Time;
using NUnit.Framework;

namespace Asparagus.Sdk.Tests
{
    [TestFixture]
    public sealed class Milestone15WindowRulesTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "asparagus_m15_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            AsparagusSDK.Shutdown();
        }

        [TearDown]
        public void TearDown()
        {
            AsparagusSDK.Shutdown();
            try
            {
                if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, true);
                }
            }
            catch
            {
            }
        }

        private sealed class FakeClock : IClockSource
        {
            public long SteadyTimeUs { get; set; }
            public long UnityTimeUs { get; set; } = 100000L;
            public long WallUtcMs { get; set; } = 1794736860000L;
            public int UtcOffsetMinutes { get; set; } = 0;
            public bool HasSensor { get; set; } = true;
            public long SensorUs { get; set; } = 5000000L;
            public ISensorClockProvider SensorClockProvider { get; set; }

            public bool TryGetSensorTimeUs(out long sensorUs)
            {
                if (SensorClockProvider != null)
                {
                    return SensorClockProvider.TryGetSensorTimeUs(out sensorUs);
                }

                if (HasSensor)
                {
                    sensorUs = SensorUs;
                    return true;
                }

                sensorUs = 0L;
                return false;
            }
        }

        private sealed class FakeMotionSource : IMotionCaptureSource
        {
            private readonly Queue<RawMotionSample> _queued = new Queue<RawMotionSample>();
            public CaptureSource SourceKind { get { return CaptureSource.NativeAndroid; } }
            public bool IsRunning { get; private set; }
            public bool HasGyroscope { get { return true; } }

            public void QueueSample(in RawMotionSample sample) { _queued.Enqueue(sample); }
            public void StartCapture(SessionSettings settings, FallbackReason fallbackReason = FallbackReason.Unspecified) { IsRunning = true; }
            public void StopCapture() { IsRunning = false; }

            public void DrainSamples(IMotionSampleConsumer consumer, long currentUnityTimeUs)
            {
                if (!IsRunning || consumer == null) return;
                while (_queued.Count > 0)
                {
                    RawMotionSample s = _queued.Dequeue();
                    consumer.OnMotionSample(in s);
                }
            }

            public bool TryConsumeOverflowGap(out GapRecord gap) { gap = default; return false; }
        }

        private sealed class FakeTouchSource : ITouchCaptureSource
        {
            private readonly Queue<RawTouchSample> _queued = new Queue<RawTouchSample>();
            public TouchMode CurrentTouchMode { get; set; } = TouchMode.Events;
            public bool IsRunning { get; private set; }
            public bool IsTouchPaused { get; private set; }

            public void QueueSample(in RawTouchSample sample) { _queued.Enqueue(sample); }
            public void StartCapture(SessionSettings settings) { IsRunning = true; }
            public void StopCapture() { IsRunning = false; }
            public void SetTouchPaused(bool paused) { IsTouchPaused = paused; }

            public void DrainSamples(ITouchSampleConsumer consumer, long currentUnityTimeUs)
            {
                if (!IsRunning || IsTouchPaused || consumer == null) return;
                while (_queued.Count > 0)
                {
                    RawTouchSample s = _queued.Dequeue();
                    consumer.OnTouchSample(in s);
                }
            }

            public bool TryConsumeOverflowGap(out GapRecord gap) { gap = default; return false; }
        }

        private sealed class FakeNativeBridge : INativeMotionBridge
        {
            private readonly Queue<long[]> _packed = new Queue<long[]>();
            public Platform NativePlatform { get { return Platform.Android; } }
            public CaptureSource SourceKind { get { return CaptureSource.NativeAndroid; } }
            public bool IsPluginAvailable { get; set; } = true;
            public long SensorClockUs { get; set; } = 5000000L;

            public void EnqueueNativeAccel(long sensorTsUs, float x, float y, float z)
            {
                long[] buf = new long[PackedMotionRecord.LongsPerSample];
                PackedMotionRecord.Pack(buf, 0, Sensor.Accelerometer, sensorTsUs, x, y, z);
                _packed.Enqueue(buf);
            }

            public bool HasSensor(Sensor sensor) { return IsPluginAvailable && sensor == Sensor.Accelerometer; }
            public ValueUnit GetSensorUnit(Sensor sensor) { return ValueUnit.MetresPerSecondSquared; }
            public NativeSensorStartResult StartSensor(Sensor sensor, uint requestedHz, uint nativeBufferS)
            {
                return IsPluginAvailable ? NativeSensorStartResult.Started : NativeSensorStartResult.MissingOrRefused;
            }
            public void StopSensor(Sensor sensor) { }
            public void StopAll() { }
            public void SetUnityPaused(bool paused, uint nativeBufferS) { }

            public bool TryGetSensorClockUs(out long sensorUs)
            {
                if (!IsPluginAvailable)
                {
                    sensorUs = 0L;
                    return false;
                }
                sensorUs = SensorClockUs;
                return true;
            }

            public int DrainPackedSamples(long[] destination, int maxSamples)
            {
                int count = 0;
                while (count < maxSamples && _packed.Count > 0)
                {
                    long[] item = _packed.Dequeue();
                    Array.Copy(item, 0, destination, count * PackedMotionRecord.LongsPerSample, PackedMotionRecord.LongsPerSample);
                    count++;
                }
                return count;
            }

            public bool TryConsumeOverflow(Sensor sensor, out long startUs, out long endUs)
            {
                startUs = 0L;
                endUs = 0L;
                return false;
            }

            public int ConsumeErrorCount() { return 0; }
            public bool TryGetScreenBrightness(out double brightness01) { brightness01 = 0.5; return true; }
            public bool TryGetScreenLocked(out bool isLocked) { isLocked = false; return true; }
        }

        private sealed class FakeScreenProvider : IScreenInfoProvider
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

        private sealed class CustomDeviceMetadataProvider : IDeviceMetadataProvider
        {
            public string FixedAppVersion = "2.0.0";

            public DeviceMetadataSnapshot Collect(
                IScreenInfoProvider screenInfoProvider,
                bool hasGyroscope,
                string appVersionOverride = null,
                string buildNumberOverride = null)
            {
                return new DeviceMetadataSnapshot
                {
                    Platform = Platform.Android,
                    DeviceIdentifier = "m15-hw-id",
                    AppVersion = appVersionOverride != null ? appVersionOverride : FixedAppVersion,
                    BuildNumber = buildNumberOverride ?? "150",
                    DeviceProperties = new DeviceProperties
                    {
                        Maker = "Pixel",
                        Model = "Pixel 9",
                        OsVersion = "Android 15",
                        DeviceType = "Handheld",
                        ScreenWidthPx = 1080u,
                        ScreenHeightPx = 2400u,
                        ScreenDensityDpi = 420f,
                        HasGyroscope = hasGyroscope,
                        Timezone = "UTC",
                        Locale = "en-US"
                    }
                };
            }
        }

        private sealed class RecordedHttpCall
        {
            public HttpRequestSpec Spec;
            public byte[] BodyCopy;
        }

        private sealed class MockHttpTransport : IHttpTransport
        {
            private readonly Queue<HttpResponseResult> _responses = new Queue<HttpResponseResult>();
            public readonly List<RecordedHttpCall> Calls = new List<RecordedHttpCall>();

            public void EnqueueResponse(long statusCode, byte[] body = null, uint rttMs = 15u)
            {
                _responses.Enqueue(new HttpResponseResult(statusCode, body, body != null ? body.Length : 0, rttMs));
            }

            public void EnqueueJson(long statusCode, string json, uint rttMs = 15u)
            {
                byte[] bytes = string.IsNullOrEmpty(json) ? Array.Empty<byte>() : System.Text.Encoding.UTF8.GetBytes(json);
                EnqueueResponse(statusCode, bytes, rttMs);
            }

            public void StartPost(in HttpRequestSpec spec, Action<HttpResponseResult> onCompleted)
            {
                byte[] copy = null;
                if (spec.Body != null && spec.BodyLength > 0)
                {
                    copy = new byte[spec.BodyLength];
                    Buffer.BlockCopy(spec.Body, 0, copy, 0, spec.BodyLength);
                }

                Calls.Add(new RecordedHttpCall { Spec = spec, BodyCopy = copy });

                if (_responses.Count > 0)
                {
                    onCompleted?.Invoke(_responses.Dequeue());
                }
            }

            public void Tick() { }
            public void Dispose() { }
        }

        private AsparagusRuntime CreateRuntime(
            FakeClock clock,
            MockHttpTransport http,
            IMotionCaptureSource motion,
            ITouchCaptureSource touch,
            IDeviceMetadataProvider deviceMetadataProvider = null,
            string subDir = null)
        {
            string dir = string.IsNullOrEmpty(subDir) ? _tempDir : Path.Combine(_tempDir, subDir);
            Directory.CreateDirectory(dir);
            return new AsparagusRuntime(new AsparagusRuntimeOptions
            {
                SdkVersion = new SdkVersion(1, 3, 0),
                StorageBaseDirectory = dir,
                ClockSource = clock,
                HttpTransport = http,
                MotionSource = motion,
                TouchSource = touch,
                ScreenInfoProvider = new FakeScreenProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = deviceMetadataProvider ?? new CustomDeviceMetadataProvider(),
                RetryPolicy = new RetryBackoffPolicy(() => 0.0),
                RunWorkerSynchronouslyForTests = true
            });
        }

        private static string MakeSessionStartJson(
            string sessionId,
            long serverUtcMs,
            uint batchLengthS = 10u,
            string extraSettings = "")
        {
            return @"{
                ""status"": ""success"",
                ""data"": {
                    ""id_org"": ""org-m15"",
                    ""id_deployment"": ""dep-m15"",
                    ""id_source"": ""src-m15"",
                    ""id_session"": """ + sessionId + @""",
                    ""token"": ""tok-" + sessionId + @""",
                    ""token_expires_utc_ms"": """ + (serverUtcMs + 86400000L) + @""",
                    ""server_utc_ms"": """ + serverUtcMs + @""",
                    ""batch_endpoint"": ""https://intake.stage/batches"",
                    ""settings"": {
                        ""version"": ""v9-test"",
                        ""batch_length_s"": " + batchLengthS + @",
                        ""hold_run_length"": 0,
                        ""compress"": true" + extraSettings + @"
                    }
                }
            }";
        }

        private static void AssertAllSamplesInsideWindow(Batch batch)
        {
            long winStart = batch.Header.WindowStartUs;
            long winEnd = winStart + (long)batch.Header.WindowLengthS * 1000000L;
            ClockReading clocks = batch.Header.Clocks;

            for (int i = 0; i < batch.SensorBlocks.Count; i++)
            {
                SensorBlock blk = batch.SensorBlocks[i];
                long t = blk.FirstTimeUs;
                for (int s = 0; s < blk.X.Count; s++)
                {
                    if (s > 0)
                    {
                        t += blk.TimeStepsUs[s - 1];
                    }

                    long sessionUs = blk.Clock == Clock.Sensor
                        ? clocks.SessionUs + (t - clocks.SensorUs)
                        : (blk.Clock == Clock.Unity ? clocks.SessionUs + (t - clocks.UnityUs) : t);

                    Assert.GreaterOrEqual(sessionUs, winStart, "Motion sample lies BEFORE window_start_us");
                    Assert.Less(sessionUs, winEnd, "Motion sample lies AT OR AFTER window_end_us");
                }
            }

            if (batch.Touch != null)
            {
                for (int i = 0; i < batch.Touch.Contacts.Count; i++)
                {
                    TouchContact c = batch.Touch.Contacts[i];
                    long t = c.FirstTimeUs;
                    for (int s = 0; s < c.X.Count; s++)
                    {
                        if (s > 0)
                        {
                            t += c.TimeStepsUs[s - 1];
                        }

                        long sessionUs = clocks.SessionUs + (t - clocks.UnityUs);
                        Assert.GreaterOrEqual(sessionUs, winStart, "Touch sample lies BEFORE window_start_us");
                        Assert.Less(sessionUs, winEnd, "Touch sample lies AT OR AFTER window_end_us");
                    }
                }
            }
        }

        // ====================================================================
        // Rule 1: Strict [window_start_us, window_end_us) Sample Partitioning
        // ====================================================================

        [Test]
        public void WindowRule1_LateTick_PartitionsMotionAndTouchSamplesAcrossWindowBoundary_AndDropsPreWindow()
        {
            long baseUtcMs = 1794736860000L;
            long baseUs = baseUtcMs * 1000L;
            FakeClock clock = new FakeClock
            {
                SteadyTimeUs = 0L,
                UnityTimeUs = 100000L,
                WallUtcMs = baseUtcMs,
                SensorUs = 5000000L
            };
            MockHttpTransport http = new MockHttpTransport();
            FakeMotionSource motion = new FakeMotionSource();
            FakeTouchSource touch = new FakeTouchSource();

            using (AsparagusRuntime rt = CreateRuntime(clock, http, motion, touch, subDir: "rule1"))
            {
                http.EnqueueJson(200L, MakeSessionStartJson("ses-r1", baseUtcMs, batchLengthS: 10u));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                // Stale pre-window samples (< window_start_us = baseUs + 0) must be dropped!
                motion.QueueSample(new RawMotionSample(Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared, 4900000L, 0.1f, 0.2f, 9.8f));
                touch.QueueSample(new RawTouchSample(9u, TouchPhaseKind.Began, 50000L, 10f, 10f, 10f, 10f, 0.5f, true));

                // Late Tick() at t = 10.25s drains motion & touch samples spanning 9.8s .. 10.2s
                motion.QueueSample(new RawMotionSample(Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared, 5000000L + 9800000L, 0.1f, 0.2f, 9.8f));
                motion.QueueSample(new RawMotionSample(Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared, 5000000L + 9900000L, 0.2f, 0.2f, 9.8f));
                motion.QueueSample(new RawMotionSample(Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared, 5000000L + 10000000L, 0.3f, 0.2f, 9.8f));
                motion.QueueSample(new RawMotionSample(Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared, 5000000L + 10100000L, 0.4f, 0.2f, 9.8f));
                motion.QueueSample(new RawMotionSample(Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared, 5000000L + 10200000L, 0.5f, 0.2f, 9.8f));

                touch.QueueSample(new RawTouchSample(1u, TouchPhaseKind.Began, 100000L + 9850000L, 100f, 200f, 14f, 14f, 0.5f, true));
                touch.QueueSample(new RawTouchSample(1u, TouchPhaseKind.Moved, 100000L + 9950000L, 110f, 210f, 14f, 14f, 0.5f, true));
                touch.QueueSample(new RawTouchSample(1u, TouchPhaseKind.Moved, 100000L + 10050000L, 120f, 220f, 14f, 14f, 0.5f, true));
                touch.QueueSample(new RawTouchSample(1u, TouchPhaseKind.Ended, 100000L + 10150000L, 130f, 230f, 14f, 14f, 0.5f, true));

                clock.SteadyTimeUs = 10250000L;
                clock.UnityTimeUs = 10350000L;
                clock.SensorUs = 15250000L;
                clock.WallUtcMs = baseUtcMs + 10250L;

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                // Batch 1 [0, 10) closed and uploaded on the late Tick()!
                Assert.AreEqual(2, http.Calls.Count);
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch b1, out _));
                Assert.AreEqual(baseUs, b1.Header.WindowStartUs);
                Assert.AreEqual(10u, b1.Header.WindowLengthS);
                Assert.AreEqual(baseUs + 10000000L, b1.Header.ClosedUs, "Full window closed_us must equal window_start_us + window_length_s");
                Assert.AreEqual(CloseReason.WindowFull, b1.Header.CloseReason);
                Assert.AreEqual(1, b1.SensorBlocks.Count);
                Assert.AreEqual(2u, b1.SensorBlocks[0].SampleCount, "Only 9.8s and 9.9s motion samples belong in Batch 1 (pre-window dropped, >=10.0s moved to Batch 2)");
                Assert.IsNotNull(b1.Touch);
                Assert.AreEqual(1, b1.Touch.Contacts.Count);
                Assert.AreEqual(1u, b1.Touch.Contacts[0].FingerId, "Stale finger 9 pre-window touch must be dropped");
                Assert.AreEqual(2, b1.Touch.Contacts[0].X.Count, "Only 9.85s and 9.95s touch samples belong in Batch 1");
                AssertAllSamplesInsideWindow(b1);

                // Close Batch 2 [10, 20) at t = 20.0s
                clock.SteadyTimeUs = 20000000L;
                clock.UnityTimeUs = 20100000L;
                clock.SensorUs = 25000000L;
                clock.WallUtcMs = baseUtcMs + 20000L;

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.AreEqual(3, http.Calls.Count);

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[2].BodyCopy, 0, http.Calls[2].BodyCopy.Length, out Batch b2, out _));
                Assert.AreEqual(baseUs + 10000000L, b2.Header.WindowStartUs);
                Assert.AreEqual(10u, b2.Header.WindowLengthS);
                Assert.AreEqual(baseUs + 20000000L, b2.Header.ClosedUs);
                Assert.AreEqual(1, b2.SensorBlocks.Count);
                Assert.AreEqual(3u, b2.SensorBlocks[0].SampleCount, "10.0s, 10.1s, 10.2s motion samples must land in Batch 2");
                Assert.IsNotNull(b2.Touch);
                Assert.AreEqual(1, b2.Touch.Contacts.Count);
                Assert.IsTrue(b2.Touch.Contacts[0].Continued, "Finger 1 continued cleanly across Batch 1 -> Batch 2");
                Assert.AreEqual(2, b2.Touch.Contacts[0].X.Count, "10.05s and 10.15s touch samples must land in Batch 2");
                AssertAllSamplesInsideWindow(b2);
            }
        }

        // ====================================================================
        // Rule 2: Non-Overlapping Whole-Second Windows After Early Close
        // ====================================================================

        [Test]
        public void WindowRule2_EarlyCloseAtMidSecond_NextBatchNeverSharesAWholeSecond()
        {
            long baseUtcMs = 1794736860000L;
            long baseUs = baseUtcMs * 1000L;
            FakeClock clock = new FakeClock
            {
                SteadyTimeUs = 0L,
                UnityTimeUs = 100000L,
                WallUtcMs = baseUtcMs,
                SensorUs = 5000000L
            };
            MockHttpTransport http = new MockHttpTransport();
            FakeMotionSource motion = new FakeMotionSource();
            FakeTouchSource touch = new FakeTouchSource();

            using (AsparagusRuntime rt = CreateRuntime(clock, http, motion, touch, subDir: "rule2"))
            {
                http.EnqueueJson(200L, MakeSessionStartJson("ses-r2", baseUtcMs, batchLengthS: 10u));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                // Early close #1: StopTelemetry() at t = 3.4s -> covers [0, 4), closed_us = 3.4s
                clock.SteadyTimeUs = 3400000L;
                clock.UnityTimeUs = 3500000L;
                clock.SensorUs = 8400000L;
                clock.WallUtcMs = baseUtcMs + 3400L;
                rt.StopTelemetry();

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch b1, out _));
                Assert.AreEqual(CloseReason.CaptureStopped, b1.Header.CloseReason);
                Assert.AreEqual(baseUs, b1.Header.WindowStartUs);
                Assert.AreEqual(4u, b1.Header.WindowLengthS);
                Assert.AreEqual(baseUs + 3400000L, b1.Header.ClosedUs);

                // Resume capture at t = 3.6s (still inside second 3!) -> Batch 2 MUST still start at 4.0s, NEVER 3.0s!
                clock.SteadyTimeUs = 3600000L;
                clock.UnityTimeUs = 3700000L;
                clock.SensorUs = 8600000L;
                clock.WallUtcMs = baseUtcMs + 3600L;
                rt.StartTelemetry();

                // Early close #2: OnApplicationPause(true) at t = 6.2s -> covers [4, 7), closed_us = 6.2s
                clock.SteadyTimeUs = 6200000L;
                clock.UnityTimeUs = 6300000L;
                clock.SensorUs = 11200000L;
                clock.WallUtcMs = baseUtcMs + 6200L;
                rt.OnApplicationPause(true);

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[2].BodyCopy, 0, http.Calls[2].BodyCopy.Length, out Batch b2, out _));
                Assert.AreEqual(CloseReason.Paused, b2.Header.CloseReason);
                Assert.AreEqual(baseUs + 4000000L, b2.Header.WindowStartUs, "Batch 2 must start at 4.0s (never overlapping [0, 4))");
                Assert.AreEqual(3u, b2.Header.WindowLengthS, "Batch 2 [4, 7) must cover 3 whole seconds");
                Assert.AreEqual(baseUs + 6200000L, b2.Header.ClosedUs);
                Assert.GreaterOrEqual(b2.Header.WindowStartUs, b1.Header.WindowStartUs + (long)b1.Header.WindowLengthS * 1000000L);

                // Resume at t = 6.5s (still inside second 6!) and StopSession() at t = 8.1s -> Batch 3 starts at 7.0s, covers [7, 9)
                clock.SteadyTimeUs = 6500000L;
                clock.UnityTimeUs = 6600000L;
                clock.SensorUs = 11500000L;
                clock.WallUtcMs = baseUtcMs + 6500L;
                rt.OnApplicationPause(false);

                clock.SteadyTimeUs = 8100000L;
                clock.UnityTimeUs = 8200000L;
                clock.SensorUs = 13100000L;
                clock.WallUtcMs = baseUtcMs + 8100L;
                rt.StopSession();

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[3].BodyCopy, 0, http.Calls[3].BodyCopy.Length, out Batch b3, out _));
                Assert.AreEqual(CloseReason.SessionEnded, b3.Header.CloseReason);
                Assert.AreEqual(baseUs + 7000000L, b3.Header.WindowStartUs, "Batch 3 must start at 7.0s (never overlapping [4, 7))");
                Assert.AreEqual(2u, b3.Header.WindowLengthS);
                Assert.AreEqual(baseUs + 8100000L, b3.Header.ClosedUs);
                Assert.GreaterOrEqual(b3.Header.WindowStartUs, b2.Header.WindowStartUs + (long)b2.Header.WindowLengthS * 1000000L);
            }
        }

        // ====================================================================
        // Rule 3: Batch.Touch Present Whenever Touch Captured (Even 0 Contacts)
        // ====================================================================

        [Test]
        public void WindowRule3_BatchTouchPresentWithZeroContactsWhenActive_AndOmittedWhenPausedOrUnavailable()
        {
            long baseUtcMs = 1794736860000L;
            FakeClock clock = new FakeClock { SteadyTimeUs = 0L, UnityTimeUs = 100000L, WallUtcMs = baseUtcMs };
            MockHttpTransport http = new MockHttpTransport();
            FakeMotionSource motion = new FakeMotionSource();
            FakeTouchSource touch = new FakeTouchSource { CurrentTouchMode = TouchMode.Events };

            using (AsparagusRuntime rt = CreateRuntime(clock, http, motion, touch, subDir: "rule3_active"))
            {
                http.EnqueueJson(200L, MakeSessionStartJson("ses-r3a", baseUtcMs, batchLengthS: 10u));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                // Window 1: Active touch capture, 0 finger touches -> Batch.Touch MUST be non-null with 0 contacts!
                clock.SteadyTimeUs = 10000000L;
                clock.UnityTimeUs = 10100000L;
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch w1, out _));
                Assert.IsNotNull(w1.Touch, "Active touch window with 0 finger touches MUST still emit Batch.Touch");
                Assert.AreEqual(TouchMode.Events, w1.Touch.Mode);
                Assert.AreEqual(60f, w1.Touch.RequestedHz, 0.01f);
                Assert.AreEqual(0, w1.Touch.Contacts.Count);

                // Pause touch mid-Window 2 -> Window 2 STILL had touch captured for part of the window, so Batch.Touch != null
                rt.SetTouchPaused(true);
                clock.SteadyTimeUs = 20000000L;
                clock.UnityTimeUs = 20100000L;
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[2].BodyCopy, 0, http.Calls[2].BodyCopy.Length, out Batch w2, out _));
                Assert.IsNotNull(w2.Touch, "Window where touch was active before mid-window pause MUST emit Batch.Touch");

                // Window 3: Touch paused for the ENTIRE window -> Batch.Touch MUST be null!
                clock.SteadyTimeUs = 30000000L;
                clock.UnityTimeUs = 30100000L;
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[3].BodyCopy, 0, http.Calls[3].BodyCopy.Length, out Batch w3, out _));
                Assert.IsNull(w3.Touch, "Window where touch was paused for the entire window MUST omit Batch.Touch");
            }

            // Platform without touch capture (TouchMode.Unspecified) -> Batch.Touch MUST be null!
            FakeClock clockNull = new FakeClock { SteadyTimeUs = 0L, UnityTimeUs = 100000L, WallUtcMs = baseUtcMs };
            MockHttpTransport httpNull = new MockHttpTransport();
            using (AsparagusRuntime rtNull = CreateRuntime(
                clockNull,
                httpNull,
                new FakeMotionSource(),
                new FakeTouchSource { CurrentTouchMode = TouchMode.Unspecified },
                subDir: "rule3_null"))
            {
                httpNull.EnqueueJson(200L, MakeSessionStartJson("ses-r3n", baseUtcMs, batchLengthS: 10u));
                Assert.IsTrue(rtNull.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                clockNull.SteadyTimeUs = 10000000L;
                clockNull.UnityTimeUs = 10100000L;
                httpNull.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rtNull.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(httpNull.Calls[1].BodyCopy, 0, httpNull.Calls[1].BodyCopy.Length, out Batch wNull, out _));
                Assert.IsNull(wNull.Touch, "Platform with NullTouchCaptureSource must omit Batch.Touch when no touches exist");
            }
        }

        // ====================================================================
        // Rule 4 (Decision 196): ClockReading.sensor_us Always Read at Window Open
        // ====================================================================

        [Test]
        public void WindowRule4_SensorClockAlwaysReadAtWindowOpen_EvenWhenStoppedOrUnitySource_OmittedWithoutBridge()
        {
            long baseUtcMs = 1794736860000L;
            FakeNativeBridge bridge = new FakeNativeBridge { IsPluginAvailable = true, SensorClockUs = 5000000L };
            FakeMotionSource unityFallback = new FakeMotionSource();
            FakeClock clock = new FakeClock { SteadyTimeUs = 0L, UnityTimeUs = 100000L, WallUtcMs = baseUtcMs };
            CompositeMotionCaptureCoordinator mobileCoord = new CompositeMotionCaptureCoordinator(
                Platform.Android,
                bridge,
                unityFallback,
                clockSource: clock);
            clock.SensorClockProvider = mobileCoord;
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http, mobileCoord, new FakeTouchSource(), subDir: "rule4_mobile"))
            {
                // Start with MotionSource.Unity (no native sensor running) -> Header.Clocks.HasSensorUs MUST still be true!
                http.EnqueueJson(200L, MakeSessionStartJson("ses-r4m", baseUtcMs, batchLengthS: 10u, extraSettings: @", ""motion_source"": ""MOTION_SOURCE_UNITY"""));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                clock.SteadyTimeUs = 10000000L;
                clock.UnityTimeUs = 10100000L;
                bridge.SensorClockUs = 15000000L;
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch bUnity, out _));
                Assert.IsTrue(bUnity.Header.Clocks.HasSensorUs, "sensor_us MUST be read at window open even with MotionSource.Unity");
                Assert.AreEqual(5000000L, bUnity.Header.Clocks.SensorUs);

                // StopTelemetry() -> StartTelemetry() mid-session: sensor_us still read while stopped!
                rt.StopTelemetry();
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(mobileCoord.TryGetSensorTimeUs(out long whileStoppedUs));
                Assert.AreEqual(15000000L, whileStoppedUs);
            }

            // Platform without native sensor clock (Editor / nativeBridge == null) -> omits sensor_us
            FakeClock desktopClock = new FakeClock { SteadyTimeUs = 0L, UnityTimeUs = 100000L, WallUtcMs = baseUtcMs };
            CompositeMotionCaptureCoordinator desktopCoord = new CompositeMotionCaptureCoordinator(
                Platform.Editor,
                nativeBridge: null,
                unityFallbackSource: new FakeMotionSource(),
                clockSource: desktopClock);
            desktopClock.SensorClockProvider = desktopCoord;
            MockHttpTransport desktopHttp = new MockHttpTransport();

            using (AsparagusRuntime rtDesktop = CreateRuntime(desktopClock, desktopHttp, desktopCoord, new FakeTouchSource(), subDir: "rule4_desktop"))
            {
                desktopHttp.EnqueueJson(200L, MakeSessionStartJson("ses-r4d", baseUtcMs, batchLengthS: 10u));
                Assert.IsTrue(rtDesktop.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                desktopClock.SteadyTimeUs = 10000000L;
                desktopClock.UnityTimeUs = 10100000L;
                desktopHttp.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rtDesktop.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(desktopHttp.Calls[1].BodyCopy, 0, desktopHttp.Calls[1].BodyCopy.Length, out Batch bDesktop, out _));
                Assert.IsFalse(bDesktop.Header.Clocks.HasSensorUs, "Desktop/Editor without native sensor clock must omit sensor_us");
            }
        }

        // ====================================================================
        // Decision 193 (DefaultNewSessionAfterS = 300) & Decision 162 (app_version)
        // ====================================================================

        [Test]
        public void Decision193_DefaultNewSessionAfterS300_AndDecision162_UntrimmedNonEmptyAppVersion()
        {
            Assert.AreEqual(300u, SessionSettings.DefaultNewSessionAfterS);

            // 1. Raw SessionJsonCodec rejects empty AppVersion (Decision 162)
            SessionStartRequest emptyVerReq = new SessionStartRequest
            {
                ApiKey = "test-key",
                DeviceIdentifier = "dev-1",
                AppVersion = string.Empty,
                Demo = true
            };
            Assert.IsFalse(SessionJsonCodec.TrySerializeSessionStartRequest(emptyVerReq, out _, out string err));
            StringAssert.Contains("AppVersion", err);

            // Whitespace app_version is valid and MUST NOT be trimmed byte-for-byte!
            SessionStartRequest whitespaceReq = new SessionStartRequest
            {
                ApiKey = "test-key",
                DeviceIdentifier = "dev-1",
                AppVersion = " 1.2.0-rc1 ",
                Demo = true
            };
            Assert.IsTrue(SessionJsonCodec.TrySerializeSessionStartRequest(whitespaceReq, out string wsJson, out string wsErr), wsErr);
            StringAssert.Contains("\"app_version\":\" 1.2.0-rc1 \"", wsJson);

            // 2. AsparagusRuntime preserves whitespace appVersion verbatim, falls back to "0.0.0" if provider returns "", even in demo=true
            long baseUtcMs = 1794736860000L;
            FakeClock clock = new FakeClock { SteadyTimeUs = 0L, UnityTimeUs = 100000L, WallUtcMs = baseUtcMs };
            MockHttpTransport http = new MockHttpTransport();
            CustomDeviceMetadataProvider metaProvider = new CustomDeviceMetadataProvider { FixedAppVersion = string.Empty };

            using (AsparagusRuntime rt = CreateRuntime(clock, http, new FakeMotionSource(), new FakeTouchSource(), metaProvider, subDir: "dec162_193"))
            {
                // Empty provider appVersion + demo=true -> auto-falls back to "0.0.0"
                http.EnqueueJson(200L, MakeSessionStartJson("ses-demo", baseUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key", demo: true));
                StringAssert.Contains("\"app_version\":\"0.0.0\"", System.Text.Encoding.UTF8.GetString(http.Calls[0].BodyCopy));

                // Explicit untrimmed whitespace appVersion -> preserved verbatim
                http.EnqueueJson(200L, MakeSessionStartJson("ses-300", baseUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key", appVersion: " 1.2.0-rc1 "));
                StringAssert.Contains("\"app_version\":\" 1.2.0-rc1 \"", System.Text.Encoding.UTF8.GetString(http.Calls[1].BodyCopy));

                // Pause 300s exact -> continues same session (default new_session_after_s = 300)
                rt.OnApplicationPause(true);
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                clock.WallUtcMs += 300000L;
                clock.SteadyTimeUs += 300000000L;
                clock.UnityTimeUs += 300000000L;
                rt.OnApplicationPause(false);
                Assert.AreEqual("ses-300", rt.GetStatusSnapshot().ActiveSessionId, "300s pause must continue session under default new_session_after_s = 300");

                // Pause 301s -> starts a NEW session under default new_session_after_s = 300!
                rt.OnApplicationPause(true);
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                clock.WallUtcMs += 301000L;
                clock.SteadyTimeUs += 301000000L;
                clock.UnityTimeUs += 301000000L;
                http.EnqueueJson(200L, MakeSessionStartJson("ses-301", clock.WallUtcMs));
                rt.OnApplicationPause(false);
                Assert.AreEqual("ses-301", rt.GetStatusSnapshot().ActiveSessionId, "301s pause must start a new session under default new_session_after_s = 300");
            }
        }
    }
}
