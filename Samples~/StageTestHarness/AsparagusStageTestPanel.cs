#if UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Asparagus.Sdk.Samples
{
    /// <summary>
    /// Self-contained DPI-scaled IMGUI Test &amp; Diagnostics Panel backed by central
    /// <see cref="AsparagusConfig"/> (<c>Assets/Resources/AsparagusConfig.asset</c>).
    /// Open <b>Tools -&gt; Asparagus SDK -&gt; Edit Configuration</b> to configure Staging and Production keys,
    /// then drop this component onto any GameObject and press Play. Never commit real API keys.
    /// </summary>
    public sealed class AsparagusStageTestPanel : MonoBehaviour
    {
        private const int MaxLogLines = 12;

        [Header("Asparagus Session Configuration")]
        [Tooltip("Optional config asset override. When left empty, loads Assets/Resources/AsparagusConfig automatically.")]
        [SerializeField] private AsparagusConfig _configOverride = null;

        [Tooltip("Automatically call AsparagusSDK.StartSessionFromConfig when entering Play Mode.")]
        [SerializeField] private bool _autoStartSessionOnStart = false;

        [SerializeField] private string _appVersionOverride = string.Empty;
        [SerializeField] private string _buildNumberOverride = string.Empty;

        private AsparagusConfiguration _runtimeConfig = new AsparagusConfiguration();
        private string _configSourceLabel = string.Empty;
        private bool _demoModeOverride;
#if ENABLE_INPUT_SYSTEM
        private bool _hasSavedMergingSetting;
        private bool _originalDisableMerging;
#endif

        private bool _touchPaused;
        private bool _popupSpanOpen;
        private bool _bannerSpanOpen;
        private int _levelCounter = 1;
        private long _simTimestampUs = 1000000L;
        private string _lastExportSummary = string.Empty;

        private Vector2 _scrollPos;
        private readonly List<string> _logLines = new List<string>(MaxLogLines);
        private readonly Dictionary<string, Value> _bannerData = new Dictionary<string, Value>(2, StringComparer.Ordinal);

        private void Awake()
        {
            AsparagusConfig source = _configOverride != null
                ? _configOverride
                : AsparagusConfig.LoadFromResources();

            if (source != null)
            {
                _runtimeConfig = source.ToConfiguration();
                _configSourceLabel = _configOverride != null
                    ? "Inspector Override (" + source.name + ")"
                    : "Resources/AsparagusConfig (loaded)";
            }
            else
            {
                _runtimeConfig = new AsparagusConfiguration();
                _configSourceLabel = "Not found — open Tools -> Asparagus SDK -> Edit Configuration";
            }

            _demoModeOverride = _runtimeConfig.DemoMode;
            AsparagusSDK.Configure(_runtimeConfig);

#if ENABLE_INPUT_SYSTEM
            try
            {
                InputSettings inputSettings = InputSystem.settings;
                if (inputSettings != null)
                {
                    _originalDisableMerging = inputSettings.disableRedundantEventsMerging;
                    _hasSavedMergingSetting = true;
                }
            }
            catch
            {
            }
#endif

            AppendLog("Ready (" + _configSourceLabel + "). Click Start Session.");
        }

        private void OnDestroy()
        {
#if ENABLE_INPUT_SYSTEM
            try
            {
                if (_hasSavedMergingSetting && InputSystem.settings != null)
                {
                    InputSystem.settings.disableRedundantEventsMerging = _originalDisableMerging;
                }
            }
            catch
            {
            }
#endif
        }

        private void Start()
        {
            if (_autoStartSessionOnStart)
            {
                OnClickStartSession();
            }
        }

        private void OnGUI()
        {
            Matrix4x4 prevMatrix = GUI.matrix;
            try
            {
                float scale = ComputeUiScale();
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

                float virtualWidth = Screen.width / scale;
                float virtualHeight = Screen.height / scale;
                float pad = 12f;

                GUILayout.BeginArea(new Rect(pad, pad, virtualWidth - pad * 2f, virtualHeight - pad * 2f));
                _scrollPos = GUILayout.BeginScrollView(_scrollPos);

                GUILayout.Label("Asparagus Unity SDK — Test & Diagnostics Panel");

                DrawSessionControls();
                GUILayout.Space(8f);
                DrawEventsAndStateSection();
                GUILayout.Space(8f);
                DrawSimulatorAndExportSection();
                GUILayout.Space(8f);
                DrawStatusDashboard();
                GUILayout.Space(8f);
                DrawLogSection();

                GUILayout.EndScrollView();
                GUILayout.EndArea();
            }
            catch
            {
                // Demo UI never throws into Unity OnGUI loop.
            }
            finally
            {
                GUI.matrix = prevMatrix;
            }
        }

        private void DrawSessionControls()
        {
            bool isEditorOrDev = Application.isEditor || Debug.isDebugBuild;
            AsparagusEnvironment resolvedEnv = _runtimeConfig.ResolveEnvironment(isEditorOrDev);
            string resolvedEndpoint = AsparagusEndpoints.GetSessionStartUrl(resolvedEnv);
            string stagingKey = _runtimeConfig.ResolveApiKeyForEnvironment(AsparagusEnvironment.Staging);
            string prodKey = _runtimeConfig.ResolveApiKeyForEnvironment(AsparagusEnvironment.Production);

            GUILayout.BeginVertical("box");
            GUILayout.Label("1. Session & Telemetry Controls");
            GUILayout.Label("Config Asset: " + _configSourceLabel);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Environment Mode (runtime preview):", GUILayout.Width(220f));
            DrawEnvironmentModeButton(AsparagusEnvironmentMode.Automatic, "Automatic");
            DrawEnvironmentModeButton(AsparagusEnvironmentMode.Staging, "Staging");
            DrawEnvironmentModeButton(AsparagusEnvironmentMode.Production, "Production");
            GUILayout.EndHorizontal();

            GUILayout.Label("Resolved Environment: " + resolvedEnv + " (Editor/Dev=" + isEditorOrDev + ")");
            GUILayout.Label("Resolved Endpoint: " + resolvedEndpoint);
            GUILayout.Label("Staging API Key: " + FormatMaskedKey(stagingKey) + " | Production API Key: " + FormatMaskedKey(prodKey));

            bool nextDemo = GUILayout.Toggle(_demoModeOverride, "Demo Mode (verify key without collecting or uploading batches)");
            if (nextDemo != _demoModeOverride)
            {
                _demoModeOverride = nextDemo;
                _runtimeConfig.DemoMode = _demoModeOverride;
                AsparagusSDK.Configure(_runtimeConfig);
            }

#if ENABLE_INPUT_SYSTEM
            try
            {
                InputSettings inputSettings = InputSystem.settings;
                if (inputSettings != null)
                {
                    bool currentDisableMerging = inputSettings.disableRedundantEventsMerging;
                    bool nextDisableMerging = GUILayout.Toggle(
                        currentDisableMerging,
                        "Demo App Test Toggle: Disable InputSystem Event Merging (TOUCH_MODE_EVENTS — full hardware touch rate independent of FPS)");
                    if (nextDisableMerging != currentDisableMerging)
                    {
                        inputSettings.disableRedundantEventsMerging = nextDisableMerging;
                        AppendLog("InputSystem.settings.disableRedundantEventsMerging = " + nextDisableMerging + ".");
                    }
                }
            }
            catch
            {
            }
#endif

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start Session"))
            {
                OnClickStartSession();
            }
            if (GUILayout.Button("Stop Session"))
            {
                AsparagusSDK.StopSession();
                AppendLog("StopSession() called (final batch queued for upload).");
            }
            if (GUILayout.Button("Force Close Batch"))
            {
                bool closed = AsparagusSDK.ForceCloseCurrentWindow(CloseReason.WindowFull);
                AppendLog(closed ? "ForceCloseCurrentWindow() closed & queued batch." : "ForceCloseCurrentWindow() skipped (no active session).");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Stop Telemetry"))
            {
                AsparagusSDK.StopTelemetry();
                AppendLog("StopTelemetry() called (sensors off, batch closed).");
            }
            if (GUILayout.Button("Start Telemetry"))
            {
                AsparagusSDK.StartTelemetry();
                AppendLog("StartTelemetry() called (capture gap recorded, sensors restarted).");
            }
            if (GUILayout.Button(_touchPaused ? "Resume Touch" : "Pause Touch"))
            {
                _touchPaused = !_touchPaused;
                AsparagusSDK.SetTouchPaused(_touchPaused);
                AppendLog("SetTouchPaused(" + _touchPaused + ").");
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawEnvironmentModeButton(AsparagusEnvironmentMode mode, string label)
        {
            bool selected = _runtimeConfig.EnvironmentMode == mode;
            string caption = selected ? "[" + label + "]" : label;
            if (GUILayout.Button(caption))
            {
                _runtimeConfig.EnvironmentMode = mode;
                AsparagusSDK.Configure(_runtimeConfig);
                AppendLog("Runtime EnvironmentMode set to " + mode + " (asset on disk unchanged).");
            }
        }

        private void DrawEventsAndStateSection()
        {
            GUILayout.BeginVertical("box");
            GUILayout.Label("2. Core Events, Spans & State Exerciser");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("LevelStarted"))
            {
                AsparagusSDK.SendCoreEvent.LevelStarted(_levelCounter.ToString(), attemptNumber: 1, difficulty: 0.5);
                AppendLog("SendCoreEvent.LevelStarted(" + _levelCounter + ").");
            }
            if (GUILayout.Button("LevelSucceeded"))
            {
                AsparagusSDK.SendCoreEvent.LevelSucceeded(_levelCounter.ToString(), score: 1250, duration: 42.5, attemptNumber: 1);
                AppendLog("SendCoreEvent.LevelSucceeded(" + _levelCounter + ").");
                _levelCounter++;
            }
            if (GUILayout.Button("LevelFailed"))
            {
                AsparagusSDK.SendCoreEvent.LevelFailed(_levelCounter.ToString(), score: 300, duration: 18.0, attemptNumber: 1);
                AppendLog("SendCoreEvent.LevelFailed(" + _levelCounter + ").");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("AdStarted (rewarded)"))
            {
                AsparagusSDK.SendCoreEvent.AdStarted("rewarded", placement: "revive");
                AppendLog("SendCoreEvent.AdStarted(rewarded).");
            }
            if (GUILayout.Button("AdFinished (rewarded)"))
            {
                AsparagusSDK.SendCoreEvent.AdFinished("rewarded", placement: "revive", completed: true);
                AppendLog("SendCoreEvent.AdFinished(rewarded, completed=true).");
            }
            if (GUILayout.Button("AdRevenue"))
            {
                AsparagusSDK.SendCoreEvent.AdRevenue("rewarded", 0.015, "USD", Outcomes.Converted, network: "demo_net");
                AppendLog("SendCoreEvent.AdRevenue(0.015 USD).");
            }
            if (GUILayout.Button("Purchase"))
            {
                AsparagusSDK.SendCoreEvent.Purchase("starter_pack", 4.99, "USD", Outcomes.Converted, quantity: 1);
                AppendLog("SendCoreEvent.Purchase(starter_pack, 4.99 USD).");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_popupSpanOpen ? "Close CoreSpans.Popup" : "Open CoreSpans.Popup"))
            {
                _popupSpanOpen = !_popupSpanOpen;
                if (_popupSpanOpen)
                {
                    AsparagusSDK.SendCoreEvent.PopupShown("in_game_purchase", "demo_button");
                    AppendLog("SendCoreEvent.PopupShown(in_game_purchase, demo_button).");
                }
                else
                {
                    AsparagusSDK.SendCoreEvent.PopupClosed("in_game_purchase", "demo_button");
                    AppendLog("SendCoreEvent.PopupClosed(in_game_purchase, demo_button).");
                }
            }
            if (GUILayout.Button(_bannerSpanOpen ? "Close CoreSpans.Banner" : "Open CoreSpans.Banner"))
            {
                _bannerSpanOpen = !_bannerSpanOpen;
                _bannerData.Clear();
                _bannerData["placement"] = Value.FromText("hud_bottom");
                AsparagusSDK.SendEvent(_bannerSpanOpen ? "banner_shown" : "banner_hidden", _bannerData, CoreSpans.Banner);
                AppendLog("Toggled CoreSpans.Banner -> " + (_bannerSpanOpen ? "OPEN" : "CLOSED") + ".");
            }
            if (GUILayout.Button("SetAttribute(game_level=3)"))
            {
                AsparagusSDK.SetAttribute("game_level", "3");
                AppendLog("SetAttribute(\"game_level\", \"3\").");
            }
            if (GUILayout.Button("ClearAttributes()"))
            {
                AsparagusSDK.ClearAttributes();
                AppendLog("ClearAttributes() called.");
            }
            if (GUILayout.Button("Test Reserved nx10_ Key"))
            {
                AsparagusStatusSnapshot before = AsparagusSDK.GetStatusSnapshot();
                AsparagusSDK.SetAttribute("nx10_forbidden_test", "blocked");
                AsparagusStatusSnapshot after = AsparagusSDK.GetStatusSnapshot();
                AppendLog("nx10_ rejected: version unchanged (" + before.CurrentStateVersion + " -> " + after.CurrentStateVersion + ").");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("AdStarted (interstitial)"))
            {
                AsparagusSDK.SendCoreEvent.AdStarted("interstitial", id: "ad-int-1");
                AppendLog("SendCoreEvent.AdStarted(interstitial, id=ad-int-1).");
            }
            if (GUILayout.Button("AdFinished (interstitial)"))
            {
                AsparagusSDK.SendCoreEvent.AdFinished("interstitial", completed: true, id: "ad-int-1");
                AppendLog("SendCoreEvent.AdFinished(interstitial, completed=true, id=ad-int-1).");
            }
            if (GUILayout.Button("Evaluate Ad Propensity (GetAdPropensity())"))
            {
                AdPropensityResult res = AsparagusSDK.GetAdPropensity();
                AppendLog("GetAdPropensity(): Status=" + res.Status
                    + ", Score=" + res.Score.ToString("F4")
                    + ", Above0.5=" + res.IsAboveCutoff(0.5) + ".");
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawSimulatorAndExportSection()
        {
            GUILayout.BeginVertical("box");
            GUILayout.Label("3. Desktop Sensor/Touch Simulator & Step 5 Offline Exporter");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Simulate 1s Hand Motion + Swipe"))
            {
                SimulateOneSecondMotionAndSwipe();
            }
            if (GUILayout.Button("Export batch.binpb & batch.binpb.gz"))
            {
                bool ok = AsparagusSDK.TryExportCurrentBatch(
                    Application.persistentDataPath,
                    out string rawPath,
                    out string gzPath,
                    out string err);
                if (ok)
                {
                    _lastExportSummary = "Exported:\n  " + rawPath + "\n  " + gzPath;
                    AppendLog("Exported batch.binpb & batch.binpb.gz to persistentDataPath.");
                }
                else
                {
                    _lastExportSummary = "Export failed: " + (err ?? "unknown error");
                    AppendLog(_lastExportSummary);
                }
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_lastExportSummary))
            {
                GUILayout.Label(_lastExportSummary);
            }

            GUILayout.EndVertical();
        }

        private void DrawStatusDashboard()
        {
            AsparagusStatusSnapshot s = AsparagusSDK.GetStatusSnapshot();

            GUILayout.BeginVertical("box");
            GUILayout.Label("4. Live SDK Status Dashboard");
            GUILayout.Label(
                "Initialized: " + s.IsInitialized
                + " | Active: " + s.IsSessionActive
                + " | Collecting: " + s.IsCollecting
                + " | StoppedByGame: " + s.IsTelemetryStoppedByGame
                + " | Paused: " + s.IsPaused);
            GUILayout.Label(
                "Env: " + s.ActiveEnvironment
                + " | ControlPlane: " + (string.IsNullOrEmpty(s.ControlPlaneBaseUrl) ? "<none>" : s.ControlPlaneBaseUrl));
            GUILayout.Label(
                "SettingsLabel: " + (string.IsNullOrEmpty(s.SettingsLabel) ? "<none>" : s.SettingsLabel)
                + " | Refused: " + s.IsRefusedForAppRun
                + " | SessionId: " + (string.IsNullOrEmpty(s.ActiveSessionId) ? "<none>" : s.ActiveSessionId)
                + " | SettingsVer: " + (string.IsNullOrEmpty(s.SettingsVersion) ? "<default>" : s.SettingsVersion));
            GUILayout.Label(
                "History (Before): Sessions=" + s.HistorySessionsBefore
                + ", CollectedS=" + s.HistoryCollectedSecondsBefore
                + ", LongestS=" + s.HistoryLongestSessionSecondsBefore);
            GUILayout.Label(
                "NextSeq: " + s.NextSequence
                + " | MotionSrc: " + s.ActiveMotionSource
                + " | TouchMode: " + s.ActiveTouchMode);
            GUILayout.Label(
                "Window Motion (Bounded/Total): " + s.WindowBoundedMotionSamples + " / " + s.WindowTotalMotionSamples
                + " | Touch (Win Contacts/Samples | Sess Samples): " + s.WindowTouchContacts + " / " + s.WindowTouchSamples + " | " + s.SessionTouchSamples);
            GUILayout.Label(
                "Events: " + s.WindowEvents
                + " | StateVer: " + s.CurrentStateVersion
                + " | OpenSpans: " + s.OpenSpansCount
                + " | Gaps: " + s.WindowGapsCount
                + " | Diagnostics: " + s.ActiveDiagnosticsCount);
            GUILayout.Label(
                "Disk Queue: " + s.DiskQueuedBatches + " batch(es), " + s.DiskQueuedBytes + " bytes"
                + " | Retries (Sess/Up/401): " + s.SessionRetryAttempt + " / " + s.UploadRetryAttempt + " / " + s.Consecutive401Count);
            GUILayout.Label(
                "Ad Propensity: " + s.AdPropensityStatus
                + " | IntAds=" + s.InterstitialAdCount
                + ", IntQuits=" + s.InterstitialQuitCount
                + ", DoneSess=" + s.CompletedSessionCount
                + ", MedSec=" + (s.HasMedianActiveSeconds ? s.MedianActiveSeconds.ToString("F2") : "no value")
                + ", MedEv/m=" + (s.HasMedianEventAddPerMinute ? s.MedianEventAddPerMinute.ToString("F3") : "no value"));
            GUILayout.EndVertical();
        }

        private void DrawLogSection()
        {
            GUILayout.BeginVertical("box");
            GUILayout.Label("5. Recent Panel Activity");
            for (int i = 0; i < _logLines.Count; i++)
            {
                GUILayout.Label(_logLines[i]);
            }
            GUILayout.EndVertical();
        }

        private void OnClickStartSession()
        {
            _runtimeConfig.DemoMode = _demoModeOverride;
            AsparagusSDK.Configure(_runtimeConfig);

            bool ok = AsparagusSDK.StartSessionFromConfig(
                appVersion: NullIfEmpty(_appVersionOverride),
                buildNumber: NullIfEmpty(_buildNumberOverride),
                demo: _demoModeOverride);
            AppendLog(ok
                ? "SessionStart dispatched via AsparagusConfig."
                : "StartSession failed (configure API key via Tools -> Asparagus SDK -> Edit Configuration or env var).");
        }

        private void SimulateOneSecondMotionAndSwipe()
        {
            long baseUs = Math.Max(AsparagusSDK.GetCurrentUnityTimeUs(), _simTimestampUs);

            // 100 Hz Accelerometer (ValueUnit.G per Unity Input System W1-09) + Gyroscope (rad/s) over 1s
            for (int i = 0; i < 100; i++)
            {
                long tsUs = baseUs + i * 10000L;
                float t = i * 0.01f;
                float ax = 0.02f * Mathf.Sin(t * 6.283185f);
                float ay = 0.015f * Mathf.Cos(t * 6.283185f);
                float az = 1.0f + 0.005f * Mathf.Sin(t * 12.56637f);

                AsparagusSDK.InjectSimulatedMotionSample(new RawMotionSample(
                    Asparagus.Sdk.Contracts.Sensor.Accelerometer,
                    CaptureSource.UnityEvents,
                    FallbackReason.Unspecified,
                    Clock.Unity,
                    ValueUnit.G,
                    tsUs,
                    ax,
                    ay,
                    az));

                AsparagusSDK.InjectSimulatedMotionSample(new RawMotionSample(
                    Asparagus.Sdk.Contracts.Sensor.Gyroscope,
                    CaptureSource.UnityEvents,
                    FallbackReason.Unspecified,
                    Clock.Unity,
                    ValueUnit.RadiansPerSecond,
                    tsUs,
                    0.05f * Mathf.Cos(t * 3.14159f),
                    -0.04f * Mathf.Sin(t * 3.14159f),
                    0.02f));
            }

            // 10 Hz Gravity (ValueUnit.G per Unity Input System W1-09) + Magnetometer (microtesla) over 1s
            for (int i = 0; i < 10; i++)
            {
                long tsUs = baseUs + i * 100000L;
                AsparagusSDK.InjectSimulatedMotionSample(new RawMotionSample(
                    Asparagus.Sdk.Contracts.Sensor.Gravity,
                    CaptureSource.UnityEvents,
                    FallbackReason.Unspecified,
                    Clock.Unity,
                    ValueUnit.G,
                    tsUs,
                    0.005f,
                    0.002f,
                    1.0f));

                AsparagusSDK.InjectSimulatedMotionSample(new RawMotionSample(
                    Asparagus.Sdk.Contracts.Sensor.Magnetometer,
                    CaptureSource.UnityEvents,
                    FallbackReason.Unspecified,
                    Clock.Unity,
                    ValueUnit.Microtesla,
                    tsUs,
                    22.5f + i * 0.1f,
                    -4.2f,
                    -41.8f));
            }

            // 60 Hz Touch swipe across screen (60 samples over 1s)
            for (int i = 0; i < 60; i++)
            {
                long tsUs = baseUs + (long)Math.Round(i * (1000000.0 / 60.0));
                TouchPhaseKind phase = i == 0
                    ? TouchPhaseKind.Began
                    : (i == 59 ? TouchPhaseKind.Ended : TouchPhaseKind.Moved);

                float px = 120f + i * 8f;
                float py = 320f + Mathf.Sin(i * 0.1f) * 40f;
                AsparagusSDK.InjectSimulatedTouchSample(new RawTouchSample(
                    fingerId: 1u,
                    phase: phase,
                    timeUs: tsUs,
                    x: px,
                    y: py,
                    sizeMajor: 42f,
                    sizeMinor: 38f,
                    pressure: 0.45f,
                    hasPressure: true));
            }

            _simTimestampUs = baseUs + 1050000L;
            AppendLog("Injected 1s simulated motion (100Hz Acc/Gyro, 10Hz Grav/Mag) + 60Hz swipe.");
        }

        private void AppendLog(string message)
        {
            if (_logLines.Count >= MaxLogLines)
            {
                _logLines.RemoveAt(0);
            }
            _logLines.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);
        }

        private static string FormatMaskedKey(string key)
        {
            return string.IsNullOrEmpty(key)
                ? "<Not set>"
                : "Configured (••••, len " + key.Length + ")";
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static float ComputeUiScale()
        {
            float dpi = Screen.dpi;
            if (dpi > 160f)
            {
                return Mathf.Clamp(dpi / 160f, 1f, 3f);
            }
            return Screen.width >= 1600 ? 1.25f : 1f;
        }
    }
}
#endif
