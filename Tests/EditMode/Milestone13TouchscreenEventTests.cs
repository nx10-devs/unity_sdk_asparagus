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
#if ENABLE_INPUT_SYSTEM
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
#endif

namespace Asparagus.Sdk.Tests
{
    [TestFixture]
    public sealed class Milestone13TouchscreenEventTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "asparagus_m13_test_" + Guid.NewGuid().ToString("N"));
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

            public bool TryGetSensorTimeUs(out long sensorUs)
            {
                sensorUs = SteadyTimeUs;
                return true;
            }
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

        private sealed class DynamicModeTouchSource : ITouchCaptureSource
        {
            private readonly Queue<RawTouchSample> _queued = new Queue<RawTouchSample>();
            public TouchMode CurrentTouchMode { get; set; } = TouchMode.EventsMerged;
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
                    Platform = Platform.Android,
                    DeviceIdentifier = "m13-hw-id",
                    AppVersion = appVersionOverride ?? "1.2.1",
                    BuildNumber = buildNumberOverride ?? "121",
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

        private static string MakeSessionStartSuccessJson(string sessionId, string token, long serverUtcMs)
        {
            return @"{
                ""status"": ""success"",
                ""data"": {
                    ""id_org"": ""org-touch"",
                    ""id_deployment"": ""dep-touch"",
                    ""id_source"": ""src-touch"",
                    ""id_session"": """ + sessionId + @""",
                    ""token"": """ + token + @""",
                    ""token_expires_utc_ms"": """ + (serverUtcMs + 86400000L) + @""",
                    ""server_utc_ms"": """ + serverUtcMs + @""",
                    ""batch_endpoint"": ""https://intake.stage/batches"",
                    ""settings"": {
                        ""version"": ""v3-touch"",
                        ""batch_length_s"": 10,
                        ""touch_hz"": 60,
                        ""compress"": true
                    }
                }
            }";
        }

        // ====================================================================
        // Pure-C# Tests: Cumulative SessionTouchSamples & Live TouchMode Sync
        // ====================================================================

        [Test]
        public void TouchWindowAggregator_SessionTouchSampleCount_PersistsAcrossWindows_AndResetsOnNewSession()
        {
            TouchWindowAggregator agg = new TouchWindowAggregator();
            SessionSettings settings = SessionSettings.CreateDefaults();
            settings.TouchHz = 60u;
            settings.HoldRunLength = 0u;
            agg.Configure(settings, TouchMode.Events);

            agg.OnTouchSample(new RawTouchSample(1u, TouchPhaseKind.Began, 1000000L, 100f, 200f, 12f, 10f, 0.5f, true));
            agg.OnTouchSample(new RawTouchSample(1u, TouchPhaseKind.Moved, 1020000L, 120f, 210f, 12f, 10f, 0.5f, true));
            agg.OnTouchSample(new RawTouchSample(1u, TouchPhaseKind.Ended, 1040000L, 140f, 220f, 12f, 10f, 0.5f, true));

            Assert.AreEqual(3, agg.TotalTouchSampleCount);
            Assert.AreEqual(3L, agg.SessionTouchSampleCount);

            Asparagus.Sdk.Contracts.Touch window1 = new Asparagus.Sdk.Contracts.Touch();
            Assert.IsTrue(agg.FlushWindowTo(window1));
            Assert.AreEqual(0, agg.TotalTouchSampleCount, "Window touch count resets on FlushWindowTo");
            Assert.AreEqual(3L, agg.SessionTouchSampleCount, "Session touch count must persist across window flush");

            agg.OnTouchSample(new RawTouchSample(2u, TouchPhaseKind.Began, 2000000L, 300f, 400f, 14f, 14f, 0.7f, true));
            agg.OnTouchSample(new RawTouchSample(2u, TouchPhaseKind.Ended, 2020000L, 310f, 410f, 14f, 14f, 0.7f, true));
            Assert.AreEqual(2, agg.TotalTouchSampleCount);
            Assert.AreEqual(5L, agg.SessionTouchSampleCount);

            agg.ResetSession();
            Assert.AreEqual(0, agg.TotalTouchSampleCount);
            Assert.AreEqual(0L, agg.SessionTouchSampleCount, "ResetSession must clear cumulative session touch count");
        }

        [Test]
        public void Runtime_LiveTouchModeSync_UpdatesWindowTouchMode_AndTracksSessionTouchSamples()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            DynamicModeTouchSource touch = new DynamicModeTouchSource { CurrentTouchMode = TouchMode.EventsMerged };

            using (AsparagusRuntime rt = new AsparagusRuntime(new AsparagusRuntimeOptions
            {
                SdkVersion = new SdkVersion(1, 2, 1),
                StorageBaseDirectory = _tempDir,
                ClockSource = clock,
                HttpTransport = http,
                MotionSource = new FakeMotionSource(),
                TouchSource = touch,
                ScreenInfoProvider = new FakeScreenProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RetryPolicy = new RetryBackoffPolicy(() => 0.0),
                RunWorkerSynchronouslyForTests = true
            }))
            {
                http.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-tm-1", "tok-tm-1", clock.WallUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "stage-key"));

                // Window 1: TouchMode.EventsMerged with 2 samples
                touch.QueueSample(new RawTouchSample(1u, TouchPhaseKind.Began, 1000000L, 100f, 200f, 16f, 12f, 0.5f, true));
                touch.QueueSample(new RawTouchSample(1u, TouchPhaseKind.Ended, 1020000L, 110f, 210f, 16f, 12f, 0.5f, true));
                rt.Tick();

                AsparagusStatusSnapshot snap1 = rt.GetStatusSnapshot();
                Assert.AreEqual(2, snap1.WindowTouchSamples);
                Assert.AreEqual(2L, snap1.SessionTouchSamples);
                Assert.AreEqual(TouchMode.EventsMerged, snap1.ActiveTouchMode);

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch batch1, out _));
                Assert.AreEqual(TouchMode.EventsMerged, batch1.Touch.Mode);

                // Dynamically switch host TouchMode to TouchMode.Events mid-session (without restarting!)
                touch.CurrentTouchMode = TouchMode.Events;
                touch.QueueSample(new RawTouchSample(2u, TouchPhaseKind.Began, 2000000L, 200f, 300f, 18f, 14f, 0.6f, true));
                touch.QueueSample(new RawTouchSample(2u, TouchPhaseKind.Moved, 2020000L, 220f, 320f, 18f, 14f, 0.6f, true));
                touch.QueueSample(new RawTouchSample(2u, TouchPhaseKind.Ended, 2040000L, 240f, 340f, 18f, 14f, 0.6f, true));
                rt.Tick();

                AsparagusStatusSnapshot snap2 = rt.GetStatusSnapshot();
                Assert.AreEqual(3, snap2.WindowTouchSamples);
                Assert.AreEqual(5L, snap2.SessionTouchSamples);
                Assert.AreEqual(TouchMode.Events, snap2.ActiveTouchMode);

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[2].BodyCopy, 0, http.Calls[2].BodyCopy.Length, out Batch batch2, out _));
                Assert.AreEqual(TouchMode.Events, batch2.Touch.Mode, "Live TouchMode change must propagate into active window batch");
            }
        }

#if ENABLE_INPUT_SYSTEM
        /// <summary>
        /// Exact 36-byte native Android/iOS 'TOUC' event layout (lacking TouchState's 20-byte managed tail).
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Size = 36)]
        private struct NativeTouchState36 : IInputStateTypeInfo
        {
            [FieldOffset(0)] public int touchId;
            [FieldOffset(4)] public Vector2 position;
            [FieldOffset(12)] public Vector2 delta;
            [FieldOffset(20)] public float pressure;
            [FieldOffset(24)] public Vector2 radius;
            [FieldOffset(32)] public byte phaseId;
            [FieldOffset(33)] public byte tapCount;
            [FieldOffset(34)] public byte displayIndex;
            [FieldOffset(35)] public byte flags;

            public FourCC format { get { return TouchState.Format; } }
        }

        private sealed class CollectingTouchConsumer : ITouchSampleConsumer
        {
            public readonly List<RawTouchSample> Samples = new List<RawTouchSample>();

            public void OnTouchSample(in RawTouchSample sample)
            {
                Samples.Add(sample);
            }
        }

        // ====================================================================
        // 1. Genuine 36-Byte Native Android/iOS 'TOUC' StateEvent Regression
        // ====================================================================

        [Test]
        public void UnityInputSystemTouchSource_ReadsGenuine36ByteNativeToucStateEvents()
        {
            FakeClock clock = new FakeClock { UnityTimeUs = 500000L };
            Touchscreen touchscreen = InputSystem.AddDevice<Touchscreen>();
            UnityInputSystemTouchSource source = new UnityInputSystemTouchSource(clock);
            CollectingTouchConsumer consumer = new CollectingTouchConsumer();

            try
            {
                SessionSettings settings = SessionSettings.CreateDefaults();
                settings.PauseTouchOnKeyboard = false;
                source.StartCapture(settings);

                double t0 = InputState.currentTime + 0.05;
                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 1,
                    position = new Vector2(240f, 520f),
                    pressure = 0.6f,
                    radius = new Vector2(18f, 14f),
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Began
                }, time: t0);
                InputSystem.Update();

                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 1,
                    position = new Vector2(280f, 560f),
                    pressure = 0.6f,
                    radius = new Vector2(18f, 14f),
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Moved
                }, time: t0 + 0.02);
                InputSystem.Update();

                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 1,
                    position = new Vector2(300f, 580f),
                    pressure = 0.6f,
                    radius = new Vector2(18f, 14f),
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Ended
                }, time: t0 + 0.04);
                InputSystem.Update();

                source.DrainSamples(consumer, clock.UnityTimeUs);

                Assert.AreEqual(3, consumer.Samples.Count, "All 3 native 36-byte TOUC events must be captured");

                Assert.AreEqual(1u, consumer.Samples[0].FingerId);
                Assert.AreEqual(TouchPhaseKind.Began, consumer.Samples[0].Phase);
                Assert.AreEqual(240f, consumer.Samples[0].X, 0.01f);
                Assert.AreEqual(520f, consumer.Samples[0].Y, 0.01f);
                Assert.AreEqual(18f, consumer.Samples[0].SizeMajor, 0.01f);
                Assert.AreEqual(14f, consumer.Samples[0].SizeMinor, 0.01f);
                Assert.IsTrue(consumer.Samples[0].HasPressure);
                Assert.AreEqual(0.6f, consumer.Samples[0].Pressure, 0.001f);

                Assert.AreEqual(1u, consumer.Samples[1].FingerId);
                Assert.AreEqual(TouchPhaseKind.Moved, consumer.Samples[1].Phase);
                Assert.AreEqual(280f, consumer.Samples[1].X, 0.01f);
                Assert.AreEqual(560f, consumer.Samples[1].Y, 0.01f);

                Assert.AreEqual(1u, consumer.Samples[2].FingerId);
                Assert.AreEqual(TouchPhaseKind.Ended, consumer.Samples[2].Phase);
                Assert.AreEqual(300f, consumer.Samples[2].X, 0.01f);
                Assert.AreEqual(580f, consumer.Samples[2].Y, 0.01f);
            }
            finally
            {
                source.StopCapture();
                if (touchscreen != null && touchscreen.added)
                {
                    InputSystem.RemoveDevice(touchscreen);
                }
            }
        }

        // ====================================================================
        // 2. Multi-Touch 36-Byte 'TOUC' Events (Fingers 1 & 2 Interleaved)
        // ====================================================================

        [Test]
        public void UnityInputSystemTouchSource_MultiTouch36ByteToucEvents_CreateDistinctContacts()
        {
            FakeClock clock = new FakeClock { UnityTimeUs = 1000000L };
            Touchscreen touchscreen = InputSystem.AddDevice<Touchscreen>();
            UnityInputSystemTouchSource source = new UnityInputSystemTouchSource(clock);
            TouchWindowAggregator aggregator = new TouchWindowAggregator();

            try
            {
                SessionSettings settings = SessionSettings.CreateDefaults();
                settings.PauseTouchOnKeyboard = false;
                settings.TouchHz = 60u;
                settings.HoldRunLength = 0u;

                aggregator.Configure(settings, source.CurrentTouchMode);
                source.StartCapture(settings);

                double t0 = InputState.currentTime + 0.05;
                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 1,
                    position = new Vector2(100f, 200f),
                    radius = new Vector2(16f, 16f),
                    pressure = 0.5f,
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Began
                }, time: t0);
                InputSystem.Update();

                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 2,
                    position = new Vector2(600f, 800f),
                    radius = new Vector2(20f, 18f),
                    pressure = 0.7f,
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Began
                }, time: t0 + 0.02);
                InputSystem.Update();

                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 1,
                    position = new Vector2(150f, 250f),
                    radius = new Vector2(16f, 16f),
                    pressure = 0.5f,
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Ended
                }, time: t0 + 0.04);
                InputSystem.Update();

                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 2,
                    position = new Vector2(650f, 850f),
                    radius = new Vector2(20f, 18f),
                    pressure = 0.7f,
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Ended
                }, time: t0 + 0.06);
                InputSystem.Update();

                source.DrainSamples(aggregator, clock.UnityTimeUs);

                Asparagus.Sdk.Contracts.Touch windowTouch = new Asparagus.Sdk.Contracts.Touch();
                Assert.IsTrue(aggregator.FlushWindowTo(windowTouch));
                Assert.AreEqual(2, windowTouch.Contacts.Count, "Interleaved fingers 1 and 2 must produce 2 distinct TouchContacts");
                Assert.AreEqual(4L, aggregator.SessionTouchSampleCount);

                bool sawFinger1 = false;
                bool sawFinger2 = false;
                for (int i = 0; i < windowTouch.Contacts.Count; i++)
                {
                    TouchContact c = windowTouch.Contacts[i];
                    if (c.FingerId == 1u)
                    {
                        sawFinger1 = true;
                        Assert.AreEqual(2, c.X.Count);
                        Assert.AreEqual(TouchEnd.Lifted, c.End);
                    }
                    else if (c.FingerId == 2u)
                    {
                        sawFinger2 = true;
                        Assert.AreEqual(2, c.X.Count);
                        Assert.AreEqual(TouchEnd.Lifted, c.End);
                    }
                }
                Assert.IsTrue(sawFinger1, "Finger 1 contact must be present");
                Assert.IsTrue(sawFinger2, "Finger 2 contact must be present");
            }
            finally
            {
                source.StopCapture();
                if (touchscreen != null && touchscreen.added)
                {
                    InputSystem.RemoveDevice(touchscreen);
                }
            }
        }

        // ====================================================================
        // 3. DeltaStateEvent Targeting touchscreen.touches[1] (Full 56B TouchState)
        // ====================================================================

        [Test]
        public void UnityInputSystemTouchSource_CapturesDeltaStateEventOnSecondaryTouchControl()
        {
            FakeClock clock = new FakeClock { UnityTimeUs = 2000000L };
            Touchscreen touchscreen = InputSystem.AddDevice<Touchscreen>();
            UnityInputSystemTouchSource source = new UnityInputSystemTouchSource(clock);
            CollectingTouchConsumer consumer = new CollectingTouchConsumer();

            try
            {
                SessionSettings settings = SessionSettings.CreateDefaults();
                settings.PauseTouchOnKeyboard = false;
                source.StartCapture(settings);

                double t0 = InputState.currentTime + 0.05;
                TouchState deltaState = new TouchState
                {
                    touchId = 7,
                    position = new Vector2(410f, 720f),
                    pressure = 0.85f,
                    radius = new Vector2(22f, 20f),
                    phase = UnityEngine.InputSystem.TouchPhase.Began
                };

                using (var buffer = DeltaStateEvent.From(touchscreen.touches[1], out InputEventPtr eventPtr))
                {
                    touchscreen.touches[1].WriteValueIntoEvent(deltaState, eventPtr);
                    eventPtr.time = t0;
                    InputSystem.QueueEvent(eventPtr);
                }
                InputSystem.Update();

                source.DrainSamples(consumer, clock.UnityTimeUs);

                Assert.AreEqual(1, consumer.Samples.Count, "DeltaStateEvent targeting touches[1] must be captured");
                Assert.AreEqual(7u, consumer.Samples[0].FingerId);
                Assert.AreEqual(TouchPhaseKind.Began, consumer.Samples[0].Phase);
                Assert.AreEqual(410f, consumer.Samples[0].X, 0.01f);
                Assert.AreEqual(720f, consumer.Samples[0].Y, 0.01f);
                Assert.AreEqual(22f, consumer.Samples[0].SizeMajor, 0.01f);
                Assert.AreEqual(20f, consumer.Samples[0].SizeMinor, 0.01f);
                Assert.IsTrue(consumer.Samples[0].HasPressure);
                Assert.AreEqual(0.85f, consumer.Samples[0].Pressure, 0.001f);
            }
            finally
            {
                source.StopCapture();
                if (touchscreen != null && touchscreen.added)
                {
                    InputSystem.RemoveDevice(touchscreen);
                }
            }
        }

        // ====================================================================
        // 4. Sub-Frame Rate Independence (disableRedundantEventsMerging = true)
        // ====================================================================

        [Test]
        public void UnityInputSystemTouchSource_SubFrameBurstInSingleUpdate_ThinsAccuratelyAt60HzInEventsMode()
        {
            FakeClock clock = new FakeClock { UnityTimeUs = 3000000L };
            Touchscreen touchscreen = InputSystem.AddDevice<Touchscreen>();
            UnityInputSystemTouchSource source = new UnityInputSystemTouchSource(clock);
            TouchWindowAggregator aggregator = new TouchWindowAggregator();

            bool hadSettings = InputSystem.settings != null;
            bool originalDisableMerging = hadSettings && InputSystem.settings.disableRedundantEventsMerging;

            try
            {
                if (hadSettings)
                {
                    InputSystem.settings.disableRedundantEventsMerging = true;
                }

                Assert.AreEqual(TouchMode.Events, source.CurrentTouchMode);

                SessionSettings settings = SessionSettings.CreateDefaults();
                settings.PauseTouchOnKeyboard = false;
                settings.TouchHz = 60u; // ~16667 us min step
                settings.HoldRunLength = 0u;
                aggregator.Configure(settings, source.CurrentTouchMode);
                source.StartCapture(settings);

                // Queue Began + 5 sub-frame Moved events (5ms apart = 200Hz) inside a SINGLE InputSystem.Update()
                double tBase = InputState.currentTime + 1.000;
                InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                {
                    touchId = 3,
                    position = new Vector2(100f, 100f),
                    phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Began
                }, time: tBase);

                double[] offsets = { 0.005, 0.010, 0.015, 0.020, 0.025 };
                for (int i = 0; i < offsets.Length; i++)
                {
                    InputSystem.QueueStateEvent(touchscreen, new NativeTouchState36
                    {
                        touchId = 3,
                        position = new Vector2(120f + i * 20f, 100f + i * 10f),
                        phaseId = (byte)UnityEngine.InputSystem.TouchPhase.Moved
                    }, time: tBase + offsets[i]);
                }

                // Single frame update!
                InputSystem.Update();

                CollectingTouchConsumer rawSpy = new CollectingTouchConsumer();
                source.DrainSamples(rawSpy, clock.UnityTimeUs);
                Assert.AreEqual(6, rawSpy.Samples.Count, "With disableRedundantEventsMerging=true all 6 sub-frame events must arrive in one Update()");

                for (int i = 0; i < rawSpy.Samples.Count; i++)
                {
                    RawTouchSample s = rawSpy.Samples[i];
                    aggregator.OnTouchSample(in s);
                }

                // At 60Hz (minStep = 16667us): t=0ms (Began, kept), 5ms/10ms/15ms dropped, 20ms (Moved, kept), 25ms dropped -> 2 samples!
                Assert.AreEqual(2, aggregator.TotalTouchSampleCount);
                Assert.AreEqual(2L, aggregator.SessionTouchSampleCount);

                Asparagus.Sdk.Contracts.Touch windowTouch = new Asparagus.Sdk.Contracts.Touch();
                Assert.IsTrue(aggregator.FlushWindowTo(windowTouch));
                Assert.AreEqual(TouchMode.Events, windowTouch.Mode);
                Assert.AreEqual(1, windowTouch.Contacts.Count);
                Assert.AreEqual(2, windowTouch.Contacts[0].X.Count);
                Assert.AreEqual(6u, windowTouch.Contacts[0].EventsSeen);
            }
            finally
            {
                source.StopCapture();
                if (hadSettings && InputSystem.settings != null)
                {
                    InputSystem.settings.disableRedundantEventsMerging = originalDisableMerging;
                }
                if (touchscreen != null && touchscreen.added)
                {
                    InputSystem.RemoveDevice(touchscreen);
                }
            }
        }
#endif
    }
}
