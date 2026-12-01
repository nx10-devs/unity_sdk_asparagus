using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NX10;
using NX10.Contracts;
using NX10.Internal.Capture;
using NX10.Internal.Network;
using NX10.Internal.Runtime;
using NX10.Internal.Time;
using NUnit.Framework;

namespace NX10.Tests.EditMode
{
    [TestFixture]
    public sealed class Milestone28SensorSnapshotTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "nx10_m28_" + Guid.NewGuid().ToString("N"));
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

        [Test]
        public void PreSession_GetSensorSnapshot_ReturnsZeroDefaultsWithoutThrowing()
        {
            NX10SensorSnapshot snap = NX10SDK.GetSensorSnapshot();
            Assert.IsFalse(snap.Accelerometer.HasSample);
            Assert.IsFalse(snap.Gyroscope.HasSample);
            Assert.IsFalse(snap.Gravity.HasSample);
            Assert.IsFalse(snap.Magnetometer.HasSample);
            Assert.IsFalse(snap.Touch.HasSample);
            Assert.AreEqual(0, snap.Accelerometer.WindowSamples);
            Assert.AreEqual(0L, snap.Accelerometer.SessionSamples);
            Assert.AreEqual(0, snap.Touch.WindowContacts);
            Assert.AreEqual(0, snap.Touch.WindowSamples);
            Assert.AreEqual(0L, snap.Touch.SessionSamples);
            Assert.AreEqual(0u, snap.SessionClosedBatches);
            Assert.AreEqual(0u, snap.SessionClosedSensorBlocks);
            Assert.AreEqual(0u, snap.SessionClosedTouchBatches);
            Assert.AreEqual(0u, snap.TotalUploadedBatches2xx);
            Assert.AreEqual(0L, snap.LastUploadStatusCode);
        }

        [Test]
        public void IngestSamples_WindowClose_And2xxUpload_UpdateSnapshotAndPreserveLastReading()
        {
            FakeClock clock = new FakeClock(1_000_000L, 1_700_000_000_000L);
            MockHttpTransport http = new MockHttpTransport();
            http.EnqueueJson(200L, MakeSessionJson("sess-m28-1", clock.WallUtcMs, accHz: 50, gyroHz: 50, gravHz: 10, magHz: 10, touchHz: 60));

            using (NX10Runtime rt = CreateRuntime(clock, http))
            {
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));
                rt.Tick();

                long ts = clock.UnityTimeUs + 20_000L;
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Accelerometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared,
                    ts, 0.12f, -0.34f, 9.81f));
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Gyroscope, CaptureSource.UnityEvents, FallbackReason.PluginMissing, Clock.Unity, ValueUnit.RadiansPerSecond,
                    ts + 1_000L, 0.5f, -0.25f, 0.75f));
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Gravity, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.MetresPerSecondSquared,
                    ts + 2_000L, 0.01f, 0.02f, 9.80f));
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Magnetometer, CaptureSource.NativeAndroid, FallbackReason.Unspecified, Clock.Sensor, ValueUnit.Microtesla,
                    ts + 3_000L, 22.5f, -15.0f, 40.25f));

                rt.InjectSimulatedTouchSample(new RawTouchSample(
                    fingerId: 7u,
                    phase: TouchPhaseKind.Began,
                    timeUs: ts + 4_000L,
                    x: 120.5f,
                    y: 340.25f,
                    sizeMajor: 18.0f,
                    sizeMinor: 14.0f,
                    pressure: 0.65f,
                    hasPressure: true));

                NX10SensorSnapshot live = rt.GetSensorSnapshot();
                Assert.IsTrue(live.Accelerometer.HasSample);
                Assert.AreEqual(Sensor.Accelerometer, live.Accelerometer.Sensor);
                Assert.AreEqual(CaptureSource.NativeAndroid, live.Accelerometer.Source);
                Assert.AreEqual(FallbackReason.Unspecified, live.Accelerometer.FallbackReason);
                Assert.AreEqual(ValueUnit.MetresPerSecondSquared, live.Accelerometer.Unit);
                Assert.AreEqual(0.12f, live.Accelerometer.X, 1e-4f);
                Assert.AreEqual(-0.34f, live.Accelerometer.Y, 1e-4f);
                Assert.AreEqual(9.81f, live.Accelerometer.Z, 1e-4f);
                Assert.AreEqual(1, live.Accelerometer.WindowSamples);
                Assert.AreEqual(1L, live.Accelerometer.SessionSamples);

                Assert.IsTrue(live.Gyroscope.HasSample);
                Assert.AreEqual(CaptureSource.UnityEvents, live.Gyroscope.Source);
                Assert.AreEqual(FallbackReason.PluginMissing, live.Gyroscope.FallbackReason);
                Assert.AreEqual(ValueUnit.RadiansPerSecond, live.Gyroscope.Unit);
                Assert.AreEqual(0.5f, live.Gyroscope.X, 1e-4f);

                Assert.IsTrue(live.Gravity.HasSample);
                Assert.AreEqual(9.80f, live.Gravity.Z, 1e-4f);

                Assert.IsTrue(live.Magnetometer.HasSample);
                Assert.AreEqual(ValueUnit.Microtesla, live.Magnetometer.Unit);
                Assert.AreEqual(40.25f, live.Magnetometer.Z, 1e-4f);

                Assert.IsTrue(live.Touch.HasSample);
                Assert.AreEqual(7u, live.Touch.FingerId);
                Assert.AreEqual(TouchPhaseKind.Began, live.Touch.Phase);
                Assert.AreEqual(120.5f, live.Touch.X, 1e-4f);
                Assert.AreEqual(340.25f, live.Touch.Y, 1e-4f);
                Assert.AreEqual(18.0f, live.Touch.SizeMajor, 1e-4f);
                Assert.AreEqual(14.0f, live.Touch.SizeMinor, 1e-4f);
                Assert.AreEqual(0.65f, live.Touch.Pressure, 1e-4f);
                Assert.IsTrue(live.Touch.HasPressure);
                Assert.AreEqual(1, live.Touch.WindowContacts);
                Assert.AreEqual(1, live.Touch.WindowSamples);
                Assert.AreEqual(1L, live.Touch.SessionSamples);

                // Close window and deliver HTTP 200 for upload
                http.EnqueueBytes(200L, Array.Empty<byte>());
                clock.AdvanceUs(1_000_000L);
                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                rt.Tick();

                NX10SensorSnapshot afterClose = rt.GetSensorSnapshot();
                // WindowSamples reset to 0 while last sample values & SessionSamples persist (zero flicker!)
                Assert.IsTrue(afterClose.Accelerometer.HasSample);
                Assert.AreEqual(9.81f, afterClose.Accelerometer.Z, 1e-4f);
                Assert.AreEqual(0, afterClose.Accelerometer.WindowSamples);
                Assert.AreEqual(1L, afterClose.Accelerometer.SessionSamples);

                Assert.IsTrue(afterClose.Touch.HasSample);
                Assert.AreEqual(7u, afterClose.Touch.FingerId);
                Assert.AreEqual(0, afterClose.Touch.WindowSamples);
                Assert.AreEqual(1L, afterClose.Touch.SessionSamples);

                Assert.AreEqual(1u, afterClose.SessionClosedBatches);
                Assert.AreEqual(4u, afterClose.SessionClosedSensorBlocks);
                Assert.AreEqual(1u, afterClose.SessionClosedTouchBatches);
                Assert.AreEqual(1u, afterClose.TotalUploadedBatches2xx);
                Assert.AreEqual(200L, afterClose.LastUploadStatusCode);
            }
        }

        [Test]
        public void DisabledSensors_IgnoreSamples_AndNewSession_ResetsSessionCounters()
        {
            FakeClock clock = new FakeClock(1_000_000L, 1_700_000_000_000L);
            MockHttpTransport http = new MockHttpTransport();
            // Session 1: Accelerometer enabled, Gyroscope & Magnetometer disabled (0 Hz)
            http.EnqueueJson(200L, MakeSessionJson("sess-m28-a", clock.WallUtcMs, accHz: 50, gyroHz: 0, gravHz: 10, magHz: 0, touchHz: 60));

            using (NX10Runtime rt = CreateRuntime(clock, http))
            {
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));
                rt.Tick();

                long ts = clock.UnityTimeUs + 20_000L;
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Accelerometer, CaptureSource.UnityEvents, FallbackReason.Unspecified, Clock.Unity, ValueUnit.G,
                    ts, 0.1f, 0.2f, 1.0f));
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Gyroscope, CaptureSource.UnityEvents, FallbackReason.Unspecified, Clock.Unity, ValueUnit.RadiansPerSecond,
                    ts + 1_000L, 1.0f, 2.0f, 3.0f));
                rt.InjectSimulatedMotionSample(new RawMotionSample(
                    Sensor.Magnetometer, CaptureSource.UnityEvents, FallbackReason.Unspecified, Clock.Unity, ValueUnit.Microtesla,
                    ts + 2_000L, 10.0f, 20.0f, 30.0f));

                NX10SensorSnapshot snap1 = rt.GetSensorSnapshot();
                Assert.IsTrue(snap1.Accelerometer.HasSample);
                Assert.AreEqual(1L, snap1.Accelerometer.SessionSamples);
                Assert.IsFalse(snap1.Gyroscope.HasSample);
                Assert.AreEqual(0L, snap1.Gyroscope.SessionSamples);
                Assert.IsFalse(snap1.Magnetometer.HasSample);
                Assert.AreEqual(0L, snap1.Magnetometer.SessionSamples);

                http.EnqueueBytes(200L, Array.Empty<byte>());
                clock.AdvanceUs(1_000_000L);
                rt.ForceCloseCurrentWindow(CloseReason.WindowFull);
                rt.Tick();
                Assert.AreEqual(1u, rt.GetSensorSnapshot().SessionClosedBatches);

                // Stop session -> counters remain visible until next session starts
                rt.StopSession();
                Assert.GreaterOrEqual(rt.GetSensorSnapshot().SessionClosedBatches, 1u);

                // Start a new session -> per-session readings & closed-batch counters reset cleanly
                http.EnqueueJson(200L, MakeSessionJson("sess-m28-b", clock.WallUtcMs + 5000L, accHz: 50, gyroHz: 50, gravHz: 10, magHz: 10, touchHz: 60));
                Assert.IsTrue(rt.StartSession("https://control-plane.affectstack-stage.com", "stage-key", appVersion: "1.0.0"));
                rt.Tick();

                NX10SensorSnapshot snap2 = rt.GetSensorSnapshot();
                Assert.IsFalse(snap2.Accelerometer.HasSample);
                Assert.AreEqual(0L, snap2.Accelerometer.SessionSamples);
                Assert.IsFalse(snap2.Touch.HasSample);
                Assert.AreEqual(0L, snap2.Touch.SessionSamples);
                Assert.AreEqual(0u, snap2.SessionClosedBatches);
                Assert.AreEqual(0u, snap2.SessionClosedSensorBlocks);
                Assert.AreEqual(0u, snap2.SessionClosedTouchBatches);
            }
        }

        private NX10Runtime CreateRuntime(FakeClock clock, MockHttpTransport http)
        {
            return new NX10Runtime(new NX10RuntimeOptions
            {
                SdkVersion = new SdkVersion(2, 1, 1),
                StorageBaseDirectory = _tempDir,
                ClockSource = clock,
                HttpTransport = http,
                MotionSource = new FakeMotionSource(),
                TouchSource = new FakeTouchSource(),
                ScreenInfoProvider = new FakeScreenProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RetryPolicy = new RetryBackoffPolicy(() => 0.0),
                Configuration = new NX10Configuration(),
                BuildContextOverride = NX10BuildContext.UnityEditor,
                RunWorkerSynchronouslyForTests = true,
                AutoLoadDiskQueueOnStart = false
            });
        }

        private static string MakeSessionJson(
            string sessionId,
            long serverUtcMs,
            uint accHz,
            uint gyroHz,
            uint gravHz,
            uint magHz,
            uint touchHz)
        {
            return "{"
                + "\"status\":\"success\","
                + "\"data\":{"
                + "\"id_org\":\"org-m28\","
                + "\"id_deployment\":\"dep-m28\","
                + "\"id_source\":\"src-m28\","
                + "\"id_session\":\"" + sessionId + "\","
                + "\"token\":\"tok-" + sessionId + "\","
                + "\"token_expires_utc_ms\":\"" + (serverUtcMs + 86400000L).ToString(CultureInfo.InvariantCulture) + "\","
                + "\"server_utc_ms\":\"" + serverUtcMs.ToString(CultureInfo.InvariantCulture) + "\","
                + "\"batch_endpoint\":\"https://intake.stage/batches\","
                + "\"settings_label\":\"m28-test\","
                + "\"settings\":{"
                + "\"version\":\"v9\","
                + "\"batch_length_s\":60,"
                + "\"compress\":false,"
                + "\"accelerometer_hz\":" + accHz.ToString(CultureInfo.InvariantCulture) + ","
                + "\"gyroscope_hz\":" + gyroHz.ToString(CultureInfo.InvariantCulture) + ","
                + "\"gravity_hz\":" + gravHz.ToString(CultureInfo.InvariantCulture) + ","
                + "\"magnetometer_hz\":" + magHz.ToString(CultureInfo.InvariantCulture) + ","
                + "\"touch_hz\":" + touchHz.ToString(CultureInfo.InvariantCulture)
                + "}"
                + "}"
                + "}";
        }

        private sealed class FakeClock : IClockSource
        {
            public long UnityTimeUs { get; private set; }
            public long SteadyTimeUs { get; private set; }
            public long WallUtcMs { get; private set; }
            public int UtcOffsetMinutes { get; set; }

            public FakeClock(long startUs, long startWallMs)
            {
                UnityTimeUs = startUs;
                SteadyTimeUs = startUs;
                WallUtcMs = startWallMs;
            }

            public void AdvanceUs(long deltaUs)
            {
                UnityTimeUs += deltaUs;
                SteadyTimeUs += deltaUs;
                WallUtcMs += deltaUs / 1000L;
            }

            public bool TryGetSensorTimeUs(out long sensorTimeUs)
            {
                sensorTimeUs = SteadyTimeUs;
                return true;
            }
        }

        private sealed class MockHttpTransport : IHttpTransport
        {
            private readonly Queue<HttpResponseResult> _responses = new Queue<HttpResponseResult>();

            public void EnqueueJson(long status, string json)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json ?? string.Empty);
                _responses.Enqueue(new HttpResponseResult(status, bytes, bytes.Length, 10u, null));
            }

            public void EnqueueBytes(long status, byte[] bytes)
            {
                byte[] safe = bytes ?? Array.Empty<byte>();
                _responses.Enqueue(new HttpResponseResult(status, safe, safe.Length, 10u, null));
            }

            public void StartPost(in HttpRequestSpec spec, Action<HttpResponseResult> onCompleted)
            {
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

        private sealed class FakeScreenProvider : IScreenInfoProvider
        {
            public ScreenRecord ReadCurrentScreen()
            {
                return new ScreenRecord
                {
                    TimeUs = 0L,
                    WidthPx = 1080u,
                    HeightPx = 1920u,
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
                    DeviceIdentifier = "dev-m28",
                    Platform = Platform.Editor,
                    AppVersion = string.IsNullOrEmpty(appVersionOverride) ? "1.0.0" : appVersionOverride,
                    BuildNumber = buildNumberOverride ?? "1",
                    DeviceProperties = new DeviceProperties { Model = "TestPhone", OsVersion = "14", HasGyroscope = hasGyroscope }
                };
            }
        }
    }
}
