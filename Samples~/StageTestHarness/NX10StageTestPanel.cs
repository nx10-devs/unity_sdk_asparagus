#if UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using NX10;
using NX10.Contracts;
using NX10.Internal.Capture;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace NX10.Samples
{
    /// <summary>
    /// Portrait-phone-friendly, safe-area-inset, high-contrast IMGUI Test &amp; Diagnostics Panel backed by central
    /// <see cref="NX10Config"/> (<c>Assets/NX10/Resources/NX10Config.asset</c>).
    /// Exposes all 55 game-sent Core Events (plus Rule 19 automatic SDK lifecycle event info = all 58 contract events),
    /// v1.4.0 stateful lifecycle handles, fluent state batching, Decision 209 on-device Ad Propensity evaluation, and offline batch export.
    /// Open <b>Tools -&gt; NX10 SDK -&gt; Configuration</b> to configure Staging and Production keys.
    /// </summary>
    public sealed class NX10StageTestPanel : MonoBehaviour
    {
        private const int MaxLogLines = 18;
        private const float PortraitVirtualWidth = 390f;

        private enum EventCategory
        {
            Levels = 0,
            Ads = 1,
            IapEcon = 2,
            UiMap = 3,
            Combat = 4,
            StoryHints = 5,
            Gambling = 6,
            All = 7
        }

        private readonly struct CoreEventButtonDef
        {
            public readonly EventCategory Category;
            public readonly string Label;
            public readonly Action Invoke;

            public CoreEventButtonDef(EventCategory category, string label, Action invoke)
            {
                Category = category;
                Label = label;
                Invoke = invoke;
            }
        }

        private static readonly string[] CategoryTabLabels =
        {
            "Levels (10)",
            "Ads (5)",
            "IAP & Econ (7)",
            "UI & Map (11)",
            "Combat (8)",
            "Story & Hints (9)",
            "Gambling (5)",
            "All (55 + 3 SDK)"
        };

        [Header("NX10 Session Configuration")]
        [Tooltip("Optional config asset override. When left empty, loads Assets/NX10/Resources/NX10Config automatically.")]
        [SerializeField] private NX10Config _configOverride = null;

        [Tooltip("Automatically call NX10SDK.StartSessionFromConfig when entering Play Mode.")]
        [SerializeField] private bool _autoStartSessionOnStart = false;

        [SerializeField] private string _appVersionOverride = string.Empty;
        [SerializeField] private string _buildNumberOverride = string.Empty;

        private NX10Configuration _runtimeConfig = new NX10Configuration();
        private string _configSourceLabel = string.Empty;
        private bool _demoModeOverride;
#if ENABLE_INPUT_SYSTEM
        private bool _hasSavedMergingSetting;
        private bool _originalDisableMerging;
#endif

        private bool _touchPaused;
        private bool _bannerSpanOpen;
        private int _levelCounter = 1;
        private int _playerLevelCounter = 2;
        private long _simTimestampUs = 1000000L;
        private string _lastExportSummary = string.Empty;

        // v1.4.0 stateful lifecycle handles
        private NX10LevelHandle _activeLevelHandle;
        private NX10AdHandle _activeAdHandle;
        private NX10OfferHandle _activeOfferHandle;

        // Section collapse toggles (1, 2, 3, 5, 7 expanded by default for portrait phone usability)
        private bool _expandSession = true;
        private bool _expandSensors = true;
        private bool _expandCoreEvents = true;
        private bool _expandState = false;
        private bool _expandAdPropensityAndDiagnostics = true;
        private bool _expandSimulator = false;
        private bool _expandLogs = true;

        private EventCategory _selectedCategory = EventCategory.Levels;
        private CoreEventButtonDef[] _coreEventButtons = Array.Empty<CoreEventButtonDef>();
        private readonly List<CoreEventButtonDef> _visibleButtonsScratch = new List<CoreEventButtonDef>(64);

        private Vector2 _scrollPos;
        private readonly List<string> _logLines = new List<string>(MaxLogLines);
        private readonly Dictionary<string, Value> _bannerData = new Dictionary<string, Value>(2, StringComparer.Ordinal);

        // Lazily-built high-contrast IMGUI styles and 1x1 textures (destroyed in OnDestroy)
        private bool _stylesInitialized;
        private Texture2D _texBackdrop;
        private Texture2D _texCard;
        private Texture2D _texSummaryCard;
        private Texture2D _texNoteBox;
        private Texture2D _texHeader;
        private Texture2D _texButtonNormal;
        private Texture2D _texButtonHover;
        private Texture2D _texButtonActive;
        private Texture2D _texAccentNormal;
        private Texture2D _texAccentHover;

        private GUIStyle _backdropStyle;
        private GUIStyle _cardStyle;
        private GUIStyle _summaryCardStyle;
        private GUIStyle _noteBoxStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _summaryLineStyle;
        private GUIStyle _headerButtonStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _mutedLabelStyle;
        private GUIStyle _buttonStyle;
        private GUIStyle _activeTabButtonStyle;
        private GUIStyle _toggleStyle;

        private void Awake()
        {
            NX10Config source = _configOverride != null
                ? _configOverride
                : NX10Config.LoadFromResources();

            if (source != null)
            {
                _runtimeConfig = source.ToConfiguration();
                _configSourceLabel = _configOverride != null
                    ? "Inspector Override (" + source.name + ")"
                    : "NX10/Resources/NX10Config (loaded)";
            }
            else
            {
                _runtimeConfig = new NX10Configuration();
                _configSourceLabel = "Not found - Tools -> NX10 SDK -> Configuration";
            }

            _demoModeOverride = _runtimeConfig.DemoMode;
            NX10SDK.Configure(_runtimeConfig);

            BuildCoreEventDefinitions();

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

            AppendLog("Ready (" + _configSourceLabel + "). Tap Start Session.");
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

            DestroyStyleTexture(ref _texBackdrop);
            DestroyStyleTexture(ref _texCard);
            DestroyStyleTexture(ref _texSummaryCard);
            DestroyStyleTexture(ref _texNoteBox);
            DestroyStyleTexture(ref _texHeader);
            DestroyStyleTexture(ref _texButtonNormal);
            DestroyStyleTexture(ref _texButtonHover);
            DestroyStyleTexture(ref _texButtonActive);
            DestroyStyleTexture(ref _texAccentNormal);
            DestroyStyleTexture(ref _texAccentHover);
            _stylesInitialized = false;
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
            GUIStyle vScroll = GUI.skin != null ? GUI.skin.verticalScrollbar : null;
            GUIStyle vScrollThumb = GUI.skin != null ? GUI.skin.verticalScrollbarThumb : null;
            float prevScrollWidth = vScroll != null ? vScroll.fixedWidth : 0f;
            float prevThumbWidth = vScrollThumb != null ? vScrollThumb.fixedWidth : 0f;

            try
            {
                EnsureStyles();

                if (vScroll != null) vScroll.fixedWidth = 18f;
                if (vScrollThumb != null) vScrollThumb.fixedWidth = 18f;

                Rect safe = Screen.safeArea;
                if (safe.width <= 0f || safe.height <= 0f)
                {
                    safe = new Rect(0f, 0f, Screen.width, Screen.height);
                }

                // Convert bottom-left Screen.safeArea into top-left IMGUI coordinates.
                float leftPx = safe.xMin;
                float topPx = Screen.height - safe.yMax;
                float widthPx = safe.width;
                float heightPx = safe.height;

                bool isPortrait = heightPx >= widthPx;
                float scale = ComputeUiScale(widthPx, isPortrait);
                float virtualWidth = widthPx / scale;
                float virtualHeight = heightPx / scale;
                int cols = virtualWidth < 560f ? 2 : 4;

                GUI.matrix = Matrix4x4.TRS(
                    new Vector3(leftPx, topPx, 0f),
                    Quaternion.identity,
                    new Vector3(scale, scale, 1f));

                GUI.Box(new Rect(0f, 0f, virtualWidth, virtualHeight), GUIContent.none, _backdropStyle);

                float pad = 8f;
                Rect innerRect = new Rect(pad, pad, Mathf.Max(100f, virtualWidth - pad * 2f), Mathf.Max(100f, virtualHeight - pad * 2f));
                NX10StatusSnapshot status = NX10SDK.GetStatusSnapshot();

                GUILayout.BeginArea(innerRect);

                // Pinned title + compact 3-line status summary card always visible above the scroll view
                GUILayout.Label("NX10 SDK v" + NX10SDK.SdkVersion + " — Test Panel", _titleStyle);
                DrawPinnedSummaryCard(status);
                GUILayout.Space(6f);

                _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));

                DrawSessionControlsSection(cols);
                GUILayout.Space(6f);
                DrawLiveSdkSensorReadingsSection();
                GUILayout.Space(6f);
                DrawCoreEventsSection(cols);
                GUILayout.Space(6f);
                DrawStateSection(cols);
                GUILayout.Space(6f);
                DrawAdPropensityAndDiagnosticsSection(status);
                GUILayout.Space(6f);
                DrawSimulatorAndExportSection(cols);
                GUILayout.Space(6f);
                DrawLogSection();
                GUILayout.Space(12f);

                GUILayout.EndScrollView();
                GUILayout.EndArea();
            }
            catch
            {
                // Fault containment: Demo UI never throws into Unity OnGUI loop.
            }
            finally
            {
                if (vScroll != null) vScroll.fixedWidth = prevScrollWidth;
                if (vScrollThumb != null) vScrollThumb.fixedWidth = prevThumbWidth;
                GUI.matrix = prevMatrix;
            }
        }

        private static string FormatSessionStateLabel(in NX10StatusSnapshot s)
        {
            if (s.IsRefusedForAppRun) return "REFUSED";
            if (s.IsSessionActive) return "ACTIVE";
            if (s.HasActiveSession) return "STARTED (No Upload URL)";
            return "IDLE";
        }

        private void DrawPinnedSummaryCard(in NX10StatusSnapshot s)
        {
            GUILayout.BeginVertical(_summaryCardStyle);
            GUILayout.Label(
                "Session: " + FormatSessionStateLabel(in s)
                + " | Collecting: " + s.IsCollecting
                + " | Env: " + s.ActiveEnvironment
                + " | Seq #" + s.NextSequence,
                _summaryLineStyle);
            if (!string.IsNullOrEmpty(s.LastStatusDetail))
            {
                GUILayout.Label("Status: " + s.LastStatusDetail, _summaryLineStyle);
            }
            GUILayout.Label(
                "Motion: " + s.WindowTotalMotionSamples + " (" + s.ActiveMotionSource + ")"
                + " | Touch: " + s.WindowTouchContacts + " / " + s.WindowTouchSamples
                + " [Sess: " + s.SessionTouchSamples + "] (" + s.ActiveTouchMode + ")",
                _summaryLineStyle);
            GUILayout.Label(
                "Events: " + s.WindowEvents
                + " | Spans: " + s.OpenSpansCount
                + " | State v" + s.CurrentStateVersion
                + " | Queue: " + s.DiskQueuedBatches
                + " | AdProp: " + s.AdPropensityStatus,
                _summaryLineStyle);
            GUILayout.EndVertical();
        }

        private void DrawSessionControlsSection(int cols)
        {
            if (!DrawSectionHeader("1. Session & Controls", ref _expandSession))
            {
                return;
            }

            NX10Environment resolvedEnv = _runtimeConfig.ResolveEnvironment(Application.isEditor, Debug.isDebugBuild);
            string resolvedUrl = NX10Endpoints.GetControlPlaneBaseUrl(resolvedEnv);
            string stagingKey = _runtimeConfig.ResolveApiKeyForEnvironment(NX10Environment.Staging);
            string prodKey = _runtimeConfig.ResolveApiKeyForEnvironment(NX10Environment.Production);

            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label("Config: " + _configSourceLabel, _labelStyle);
            GUILayout.Label("Resolved: " + resolvedEnv + " -> " + resolvedUrl, _mutedLabelStyle);
            if (_runtimeConfig.EnvironmentMode == NX10EnvironmentMode.Automatic)
            {
                GUILayout.Label(
                    "Auto Routing: Editor=" + _runtimeConfig.EditorEnvironment
                    + ", Dev=" + _runtimeConfig.DevelopmentBuildEnvironment
                    + ", Rel=" + _runtimeConfig.ReleaseBuildEnvironment,
                    _mutedLabelStyle);
            }
            GUILayout.Label("Staging Key: " + FormatMaskedKey(stagingKey) + " | Prod Key: " + FormatMaskedKey(prodKey), _mutedLabelStyle);
            GUILayout.Space(4f);

            // Environment Mode selector (3 buttons in 1 compact row)
            GUILayout.Label("Environment Mode (runtime preview):", _mutedLabelStyle);
            GUILayout.BeginHorizontal();
            DrawModeChoiceButton("Auto", NX10EnvironmentMode.Automatic);
            DrawModeChoiceButton("Staging", NX10EnvironmentMode.Staging);
            DrawModeChoiceButton("Prod", NX10EnvironmentMode.Production);
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);

            bool newDemo = GUILayout.Toggle(_demoModeOverride, " Demo Mode (sets session start demo=true)", _toggleStyle);
            if (newDemo != _demoModeOverride)
            {
                _demoModeOverride = newDemo;
                _runtimeConfig.DemoMode = _demoModeOverride;
                NX10SDK.Configure(_runtimeConfig);
                AppendLog("Demo Mode -> " + _demoModeOverride + ".");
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
                        " Disable Input System Event Merging (Demo Only; ON = TOUCH_MODE_EVENTS)",
                        _toggleStyle);
                    if (nextDisableMerging != currentDisableMerging)
                    {
                        inputSettings.disableRedundantEventsMerging = nextDisableMerging;
                        AppendLog("Demo toggled InputSystem.settings.disableRedundantEventsMerging -> " + nextDisableMerging + ".");
                    }
                }
            }
            catch
            {
            }
#endif

            GUILayout.Space(4f);

            // Session lifecycle buttons in adaptive portrait grid
            DrawGridRow(cols,
                "Start Session", OnClickStartSession, true,
                "Stop Session", () => { NX10SDK.StopSession(); AppendLog("StopSession() called."); }, false,
                "Start Telemetry", () => { NX10SDK.StartTelemetry(); AppendLog("StartTelemetry() called."); }, false,
                "Stop Telemetry", () => { NX10SDK.StopTelemetry(); AppendLog("StopTelemetry() called."); }, false);

            DrawGridRow(cols,
                _touchPaused ? "Resume Touch" : "Pause Touch", () =>
                {
                    _touchPaused = !_touchPaused;
                    NX10SDK.SetTouchPaused(_touchPaused);
                    AppendLog("SetTouchPaused(" + _touchPaused + ").");
                }, false,
                "Force Close Batch", () =>
                {
                    bool closed = NX10SDK.ForceCloseCurrentWindow(CloseReason.WindowFull);
                    AppendLog("ForceCloseCurrentWindow -> " + closed + ".");
                }, false,
                "Evaluate Ad Propensity", OnClickEvaluateAdPropensity, true,
                "Shutdown SDK", () => { NX10SDK.Shutdown(); AppendLog("Shutdown() called."); }, false);

            GUILayout.Space(4f);
            if (GUILayout.Button("Quit App (Triggers OnApplicationQuit -> app_quit)", _activeTabButtonStyle, GUILayout.MinHeight(40f)))
            {
                AppendLog("Requesting application quit (OnApplicationQuit -> app_quit)...");
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }

            GUILayout.EndVertical();
        }

        private void DrawLiveSdkSensorReadingsSection()
        {
            if (!DrawSectionHeader("2. Live SDK Sensor Readings", ref _expandSensors))
            {
                return;
            }

            GUILayout.BeginVertical(_cardStyle);
            try
            {
                NX10SensorSnapshot snap = NX10SDK.GetSensorSnapshot();

                GUILayout.Label(
                    "Closed Batches: " + snap.SessionClosedBatches
                    + " (SensorBlocks: " + snap.SessionClosedSensorBlocks
                    + ", TouchBatches: " + snap.SessionClosedTouchBatches + ")"
                    + " | Uploaded 2xx: " + snap.TotalUploadedBatches2xx
                    + " (Last HTTP: " + snap.LastUploadStatusCode + ")",
                    _labelStyle);

                GUILayout.Space(4f);
                GUILayout.Label(FormatSdkMotionLine("Accel", in snap.Accelerometer), _mutedLabelStyle);
                GUILayout.Label(FormatSdkMotionLine("Gyro", in snap.Gyroscope), _mutedLabelStyle);
                GUILayout.Label(FormatSdkMotionLine("Gravity", in snap.Gravity), _mutedLabelStyle);
                GUILayout.Label(FormatSdkMotionLine("Mag", in snap.Magnetometer), _mutedLabelStyle);
                GUILayout.Label(FormatSdkTouchLine(in snap.Touch), _mutedLabelStyle);
            }
            catch (Exception ex)
            {
                GUILayout.Label("SDK sensor snapshot error: " + ex.Message, _mutedLabelStyle);
            }

            GUILayout.EndVertical();
        }

        private static string FormatSdkMotionLine(string label, in NX10MotionChannelReading r)
        {
            if (!r.HasSample)
            {
                return label + ": <no SDK samples> (Win: " + r.WindowSamples + " | Sess: " + r.SessionSamples + ")";
            }

            string fallback = r.FallbackReason != FallbackReason.Unspecified
                ? " [" + r.FallbackReason + "]"
                : string.Empty;

            return label + ": ("
                + r.X.ToString("F3") + ", " + r.Y.ToString("F3") + ", " + r.Z.ToString("F3") + ") "
                + r.Unit + " | " + r.Source + fallback
                + " (Win: " + r.WindowSamples + " | Sess: " + r.SessionSamples + ")";
        }

        private static string FormatSdkTouchLine(in NX10TouchReading t)
        {
            string counts = " (Contacts: " + t.WindowContacts
                + " | Win: " + t.WindowSamples
                + " | Sess: " + t.SessionSamples + ")";

            if (!t.HasSample)
            {
                return "Touch (" + t.Mode + "): <no SDK touch samples>" + counts;
            }

            string pressure = t.HasPressure ? t.Pressure.ToString("F2") : "n/a";
            return "Touch (" + t.Mode + "): #" + t.FingerId + " " + t.Phase
                + " pos=(" + t.X.ToString("F1") + ", " + t.Y.ToString("F1") + ")"
                + " sz=(" + t.SizeMajor.ToString("F1") + ", " + t.SizeMinor.ToString("F1") + ")"
                + " p=" + pressure + counts;
        }

        private void DrawCoreEventsSection(int cols)
        {
            if (!DrawSectionHeader("3. Core Events (All 58)", ref _expandCoreEvents))
            {
                return;
            }

            GUILayout.BeginVertical(_cardStyle);

            // Category Filter Tabs (2 columns on portrait = 4 tidy rows; 4 columns on landscape = 2 rows)
            int tabCols = cols;
            for (int i = 0; i < CategoryTabLabels.Length; i += tabCols)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < tabCols; c++)
                {
                    int idx = i + c;
                    if (idx < CategoryTabLabels.Length)
                    {
                        bool active = (int)_selectedCategory == idx;
                        if (GUILayout.Button(CategoryTabLabels[idx], active ? _activeTabButtonStyle : _buttonStyle, GUILayout.MinHeight(36f)))
                        {
                            _selectedCategory = (EventCategory)idx;
                        }
                    }
                    else
                    {
                        GUILayout.FlexibleSpace();
                    }
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4f);
            if (GUILayout.Button("Fire All 55 Events (Smoke Test)", _activeTabButtonStyle, GUILayout.MinHeight(40f)))
            {
                FireAll55CoreEventsSmokeTest();
            }

            GUILayout.Space(6f);

            // Populate visible buttons without allocating a new List each frame
            _visibleButtonsScratch.Clear();
            for (int i = 0; i < _coreEventButtons.Length; i++)
            {
                if (_selectedCategory == EventCategory.All || _coreEventButtons[i].Category == _selectedCategory)
                {
                    _visibleButtonsScratch.Add(_coreEventButtons[i]);
                }
            }

            for (int i = 0; i < _visibleButtonsScratch.Count; i += cols)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < cols; c++)
                {
                    int idx = i + c;
                    if (idx < _visibleButtonsScratch.Count)
                    {
                        CoreEventButtonDef def = _visibleButtonsScratch[idx];
                        if (GUILayout.Button(def.Label, _buttonStyle, GUILayout.MinHeight(40f)))
                        {
                            def.Invoke();
                        }
                    }
                    else
                    {
                        GUILayout.FlexibleSpace();
                    }
                }
                GUILayout.EndHorizontal();
            }

            // v1.4.0 stateful LevelHandle helpers in the Levels tab
            if (_selectedCategory == EventCategory.Levels)
            {
                GUILayout.Space(6f);
                GUILayout.Label("v1.4.0 Handle Helpers:", _mutedLabelStyle);
                DrawGridRow(cols,
                    "Handle: StartLevel", () =>
                    {
                        _activeLevelHandle = NX10SDK.StartLevel("level_" + _levelCounter, attemptNumber: 1, difficulty: 0.6);
                        AppendLog("StartLevel(level_" + _levelCounter + ") handle opened.");
                    }, true,
                    "Handle: Level.Succeed()", () =>
                    {
                        bool ok = _activeLevelHandle.Succeed(score: 1500, trigger: NX10LevelSuccessTrigger.ObjectiveMet);
                        AppendLog(ok
                            ? "LevelHandle.Succeed() sent (level_" + _levelCounter + ")."
                            : "LevelHandle.Succeed() ignored (not started or already closed).");
                        if (ok)
                        {
                            _levelCounter++;
                        }
                    }, false,
                    "Handle: Level.Fail()", () =>
                    {
                        bool ok = _activeLevelHandle.Fail(score: 250, trigger: NX10LevelFailTrigger.TimeExpired);
                        AppendLog(ok
                            ? "LevelHandle.Fail() sent (level_" + _levelCounter + ")."
                            : "LevelHandle.Fail() ignored (not started or already closed).");
                    }, false,
                    null, null, false);
            }

            // Extra convenience controls in the Ads tab: v1.4.0 Handles, Rewarded Ad pair, Banner Span toggle & ShouldShowAd(0.5)
            if (_selectedCategory == EventCategory.Ads)
            {
                GUILayout.Space(6f);
                GUILayout.Label("Extra Ad Span, Handle & Inference Helpers:", _mutedLabelStyle);
                DrawGridRow(cols,
                    "Handle: StartAd (Int)", () =>
                    {
                        _activeAdHandle = NX10SDK.StartAd(NX10AdType.Interstitial, placement: "level_end");
                        AppendLog("StartAd(interstitial) id=" + _activeAdHandle.Id + ".");
                    }, true,
                    "Handle: Ad.Finish()", () =>
                    {
                        bool ok = _activeAdHandle.Finish(completed: true);
                        _activeAdHandle.RecordRevenue(0.02, "USD", network: "demo_net", reason: "impression");
                        AppendLog(ok
                            ? "AdHandle.Finish(completed=true) + RecordRevenue(0.02 USD)."
                            : "AdHandle.Finish() ignored (not started or already closed).");
                    }, false,
                    "Handle: ShowOffer", () =>
                    {
                        _activeOfferHandle = NX10SDK.ShowRewardedOffer(
                            NX10OfferType.Coins,
                            100,
                            NX10OfferTrigger.LowCoinsBalance);
                        AppendLog("ShowRewardedOffer(coins, 100) id=" + _activeOfferHandle.Id + ".");
                    }, false,
                    "Handle: Offer.Hide()", () =>
                    {
                        bool ok = _activeOfferHandle.Hide(NX10OfferHideReason.Accepted);
                        AppendLog(ok
                            ? "OfferHandle.Hide(Accepted) sent."
                            : "OfferHandle.Hide() ignored (not shown or already hidden).");
                    }, false);

                DrawGridRow(cols,
                    "AdStarted (rewarded)", () =>
                    {
                        NX10SDK.SendCoreEvent.AdStarted("rewarded", placement: "revive", adsInSet: 1, adNumber: 1, id: "ad-rew-1");
                        AppendLog("SendCoreEvent.AdStarted(rewarded, id=ad-rew-1).");
                    }, false,
                    "AdFinished (rewarded)", () =>
                    {
                        NX10SDK.SendCoreEvent.AdFinished("rewarded", placement: "revive", completed: true, adsInSet: 1, adNumber: 1, id: "ad-rew-1");
                        AppendLog("SendCoreEvent.AdFinished(rewarded, completed=true).");
                    }, false,
                    _bannerSpanOpen ? "Close CoreSpans.Banner" : "Open CoreSpans.Banner", () =>
                    {
                        _bannerSpanOpen = !_bannerSpanOpen;
                        _bannerData.Clear();
                        _bannerData["placement"] = Value.FromText("hud_bottom");
                        NX10SDK.SendEvent(_bannerSpanOpen ? "banner_shown" : "banner_hidden", _bannerData, CoreSpans.Banner);
                        AppendLog("Toggled CoreSpans.Banner -> " + (_bannerSpanOpen ? "OPEN" : "CLOSED") + ".");
                    }, false,
                    "ShouldShowAd(0.5)", () =>
                    {
                        bool show = NX10SDK.ShouldShowAd(0.5, out AdPropensityResult r);
                        AppendLog("ShouldShowAd(0.5) -> " + show + " (Status=" + r.Status + ", Score=" + r.Score.ToString("F4") + ").");
                    }, true);
            }

            // Rule 19 automatic SDK lifecycle events note (shown in All tab so all 58 contract events are accounted for)
            if (_selectedCategory == EventCategory.All)
            {
                GUILayout.Space(6f);
                GUILayout.BeginVertical(_noteBoxStyle);
                GUILayout.Label(
                    "Rule 19 Automatic SDK Lifecycle Events (3 of 58):\n"
                    + "• app_backgrounded (opens 'backgrounded' span on OnApplicationPause(true))\n"
                    + "• app_foregrounded (closes 'backgrounded' span on resume, or span_number=0 in new session)\n"
                    + "• app_quit (emitted automatically on OnApplicationQuit)\n"
                    + "Games never call these directly; background/resume or quit the app to observe them.",
                    _mutedLabelStyle);
                GUILayout.EndVertical();
            }

            GUILayout.EndVertical();
        }

        private void DrawStateSection(int cols)
        {
            if (!DrawSectionHeader("4. State & Attributes", ref _expandState))
            {
                return;
            }

            GUILayout.BeginVertical(_cardStyle);
            if (GUILayout.Button("Fluent Batch: SetAttributes(b => View + Level + Coins + HP)", _activeTabButtonStyle, GUILayout.MinHeight(40f)))
            {
                NX10StatusSnapshot before = NX10SDK.GetStatusSnapshot();
                NX10SDK.SetAttributes(b => b
                    .SetView(NX10View.Gameplay)
                    .SetGameLevel(_levelCounter)
                    .SetNoAds(false)
                    .SetBalance("coins", 500)
                    .SetPlayerHealth(95, 100));
                NX10StatusSnapshot after = NX10SDK.GetStatusSnapshot();
                AppendLog("Fluent SetAttributes batch (6 keys, 1 record): v" + before.CurrentStateVersion + " -> v" + after.CurrentStateVersion + ".");
            }

            if (GUILayout.Button("State.SetView(MainMenu)", _buttonStyle, GUILayout.MinHeight(38f)))
            {
                NX10SDK.State.SetView(NX10View.MainMenu);
                AppendLog("NX10SDK.State.SetView(NX10View.MainMenu).");
            }

            GUILayout.Space(4f);
            DrawGridRow(cols,
                "game_level = " + _levelCounter, () =>
                {
                    NX10SDK.SetAttribute(StandardAttributes.GameLevel, _levelCounter.ToString());
                    AppendLog("SetAttribute(game_level, " + _levelCounter + ").");
                }, false,
                "view = gameplay", () =>
                {
                    NX10SDK.SetAttribute(StandardAttributes.View, "gameplay");
                    AppendLog("SetAttribute(view, gameplay).");
                }, false,
                "balance_coins = 250", () =>
                {
                    NX10SDK.SetAttribute(StandardAttributes.BalanceKey("coins"), 250);
                    AppendLog("SetAttribute(balance_coins, 250).");
                }, false,
                "upgrade_speed = 2", () =>
                {
                    NX10SDK.SetAttribute(StandardAttributes.UpgradeKey("speed"), 2);
                    AppendLog("SetAttribute(upgrade_speed, 2).");
                }, false);

            DrawGridRow(cols,
                "temp_mod_double_xp", () =>
                {
                    NX10SDK.SetAttribute(StandardAttributes.TemporaryModifierKey("double_xp"), "enabled");
                    AppendLog("SetAttribute(temporary_modifier_double_xp, enabled).");
                }, false,
                "no_ads = false", () =>
                {
                    NX10SDK.SetAttribute(StandardAttributes.NoAds, false);
                    AppendLog("SetAttribute(no_ads, false).");
                }, false,
                "RemoveAttribute(view)", () =>
                {
                    NX10SDK.RemoveAttribute(StandardAttributes.View);
                    AppendLog("RemoveAttribute(view).");
                }, false,
                "ClearAttributes()", () =>
                {
                    NX10SDK.ClearAttributes();
                    AppendLog("ClearAttributes() called.");
                }, false);

            if (GUILayout.Button("Test Reserved nx10_ Key (Expect Reject)", _buttonStyle, GUILayout.MinHeight(38f)))
            {
                NX10StatusSnapshot before = NX10SDK.GetStatusSnapshot();
                NX10SDK.SetAttribute("nx10_forbidden_test", "blocked");
                NX10StatusSnapshot after = NX10SDK.GetStatusSnapshot();
                AppendLog("nx10_ rejected: state version unchanged (" + before.CurrentStateVersion + " -> " + after.CurrentStateVersion + ").");
            }

            GUILayout.EndVertical();
        }

        private void DrawAdPropensityAndDiagnosticsSection(in NX10StatusSnapshot s)
        {
            if (!DrawSectionHeader("5. Ad Propensity & Full Diagnostics", ref _expandAdPropensityAndDiagnostics))
            {
                return;
            }

            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label(
                "Ad Propensity Status: " + s.AdPropensityStatus
                + "\nInterstitial Ads: " + s.InterstitialAdCount
                + " | Interstitial Quits: " + s.InterstitialQuitCount
                + " | Completed Sessions: " + s.CompletedSessionCount
                + "\nMedian Active Sec: " + (s.HasMedianActiveSeconds ? s.MedianActiveSeconds.ToString("F2") : "no value")
                + " | Median Ev/Min: " + (s.HasMedianEventAddPerMinute ? s.MedianEventAddPerMinute.ToString("F3") : "no value"),
                _labelStyle);

            GUILayout.Space(4f);
            GUILayout.Label(
                "Initialized: " + s.IsInitialized
                + " | Active: " + s.IsSessionActive
                + " | Collecting: " + s.IsCollecting
                + " | StoppedByGame: " + s.IsTelemetryStoppedByGame
                + " | Paused: " + s.IsPaused,
                _mutedLabelStyle);
            GUILayout.Label(
                "HasSession: " + s.HasActiveSession
                + " | HasBatchUrl: " + s.HasBatchEndpoint
                + "\nDetail: " + (string.IsNullOrEmpty(s.LastStatusDetail) ? "<none>" : s.LastStatusDetail),
                _mutedLabelStyle);
            GUILayout.Label(
                "Env: " + s.ActiveEnvironment
                + " | ControlPlane: " + (string.IsNullOrEmpty(s.ControlPlaneBaseUrl) ? "<none>" : s.ControlPlaneBaseUrl),
                _mutedLabelStyle);
            GUILayout.Label(
                "SessionId: " + (string.IsNullOrEmpty(s.ActiveSessionId) ? "<none>" : s.ActiveSessionId)
                + "\nSettingsVer: " + (string.IsNullOrEmpty(s.SettingsVersion) ? "<default>" : s.SettingsVersion)
                + " | SettingsLabel: " + (string.IsNullOrEmpty(s.SettingsLabel) ? "<none>" : s.SettingsLabel)
                + " | Refused: " + s.IsRefusedForAppRun,
                _mutedLabelStyle);
            GUILayout.Label(
                "History (Before): Sessions=" + s.HistorySessionsBefore
                + ", CollectedS=" + s.HistoryCollectedSecondsBefore
                + ", LongestS=" + s.HistoryLongestSessionSecondsBefore,
                _mutedLabelStyle);
            GUILayout.Label(
                "Motion (Bounded/Total): " + s.WindowBoundedMotionSamples + " / " + s.WindowTotalMotionSamples
                + " (" + s.ActiveMotionSource + ")"
                + "\nTouch (Win Contacts/Samples | Sess): " + s.WindowTouchContacts + " / " + s.WindowTouchSamples + " | " + s.SessionTouchSamples
                + " (" + s.ActiveTouchMode + ")",
                _mutedLabelStyle);
            GUILayout.Label(
                "Events: " + s.WindowEvents
                + " | StateVer: " + s.CurrentStateVersion
                + " | OpenSpans: " + s.OpenSpansCount
                + " | Gaps: " + s.WindowGapsCount
                + " | Diags: " + s.ActiveDiagnosticsCount,
                _mutedLabelStyle);
            GUILayout.Label(
                "Disk Queue: " + s.DiskQueuedBatches + " batch(es), " + s.DiskQueuedBytes + " B"
                + " | Retries (Sess/Up/401): " + s.SessionRetryAttempt + " / " + s.UploadRetryAttempt + " / " + s.Consecutive401Count,
                _mutedLabelStyle);
            GUILayout.EndVertical();
        }

        private void DrawSimulatorAndExportSection(int cols)
        {
            if (!DrawSectionHeader("6. Simulator & Offline Export", ref _expandSimulator))
            {
                return;
            }

            GUILayout.BeginVertical(_cardStyle);
            DrawGridRow(cols,
                "Simulate 1s Motion + Swipe", SimulateOneSecondMotionAndSwipe, false,
                "Export batch.binpb(.gz)", () =>
                {
                    bool ok = NX10SDK.TryExportCurrentBatch(
                        Application.persistentDataPath,
                        out string rawPath,
                        out string gzPath,
                        out string err);
                    if (ok)
                    {
                        _lastExportSummary = "Exported:\n" + rawPath + "\n" + gzPath;
                        AppendLog("Exported batch.binpb & batch.binpb.gz.");
                    }
                    else
                    {
                        _lastExportSummary = "Export failed: " + (err ?? "unknown error");
                        AppendLog(_lastExportSummary);
                    }
                }, false,
                null, null, false,
                null, null, false);

            if (!string.IsNullOrEmpty(_lastExportSummary))
            {
                GUILayout.Label(_lastExportSummary, _mutedLabelStyle);
            }

            GUILayout.EndVertical();
        }

        private void DrawLogSection()
        {
            if (!DrawSectionHeader("7. Activity Log (" + _logLines.Count + ")", ref _expandLogs))
            {
                return;
            }

            GUILayout.BeginVertical(_cardStyle);
            for (int i = _logLines.Count - 1; i >= 0; i--)
            {
                GUILayout.Label(_logLines[i], _mutedLabelStyle);
            }
            GUILayout.EndVertical();
        }

        private bool DrawSectionHeader(string title, ref bool expanded)
        {
            string prefix = expanded ? "▼ " : "▶ ";
            if (GUILayout.Button(prefix + title, _headerButtonStyle, GUILayout.MinHeight(36f)))
            {
                expanded = !expanded;
            }
            return expanded;
        }

        private void DrawModeChoiceButton(string label, NX10EnvironmentMode mode)
        {
            bool selected = _runtimeConfig.EnvironmentMode == mode;
            if (GUILayout.Button(selected ? ("● " + label) : label, selected ? _activeTabButtonStyle : _buttonStyle, GUILayout.MinHeight(36f)))
            {
                _runtimeConfig.EnvironmentMode = mode;
                NX10SDK.Configure(_runtimeConfig);
                AppendLog("EnvironmentMode -> " + mode + ".");
            }
        }

        private void DrawGridRow(
            int cols,
            string label0, Action action0, bool accent0,
            string label1, Action action1, bool accent1,
            string label2, Action action2, bool accent2,
            string label3, Action action3, bool accent3)
        {
            if (cols <= 2)
            {
                DrawPairRow(label0, action0, accent0, label1, action1, accent1);
                if (label2 != null || label3 != null)
                {
                    DrawPairRow(label2, action2, accent2, label3, action3, accent3);
                }
                return;
            }

            GUILayout.BeginHorizontal();
            DrawOptionalButton(label0, action0, accent0);
            DrawOptionalButton(label1, action1, accent1);
            if (label2 != null || label3 != null)
            {
                DrawOptionalButton(label2, action2, accent2);
                DrawOptionalButton(label3, action3, accent3);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawPairRow(string labelA, Action actionA, bool accentA, string labelB, Action actionB, bool accentB)
        {
            GUILayout.BeginHorizontal();
            DrawOptionalButton(labelA, actionA, accentA);
            DrawOptionalButton(labelB, actionB, accentB);
            GUILayout.EndHorizontal();
        }

        private void DrawOptionalButton(string label, Action action, bool accent)
        {
            if (label == null || action == null)
            {
                GUILayout.FlexibleSpace();
                return;
            }

            if (GUILayout.Button(label, accent ? _activeTabButtonStyle : _buttonStyle, GUILayout.MinHeight(38f)))
            {
                action();
            }
        }

        private void BuildCoreEventDefinitions()
        {
            _coreEventButtons = new CoreEventButtonDef[]
            {
                // 1. Levels (10)
                new CoreEventButtonDef(EventCategory.Levels, "LevelStarted", () =>
                {
                    NX10SDK.SendCoreEvent.LevelStarted(_levelCounter.ToString(), attemptNumber: 1, difficulty: 0.5);
                    AppendLog("LevelStarted(" + _levelCounter + ").");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "LevelSucceeded", () =>
                {
                    NX10SDK.SendCoreEvent.LevelSucceeded(_levelCounter.ToString(), score: 1250, duration: 42.5, attemptNumber: 1, trigger: "objective_met");
                    AppendLog("LevelSucceeded(" + _levelCounter + ", trigger=objective_met).");
                    _levelCounter++;
                }),
                new CoreEventButtonDef(EventCategory.Levels, "LevelFailed", () =>
                {
                    NX10SDK.SendCoreEvent.LevelFailed(_levelCounter.ToString(), score: 300, duration: 18.0, attemptNumber: 1, trigger: "time_expired");
                    AppendLog("LevelFailed(" + _levelCounter + ", trigger=time_expired).");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "LevelFinished", () =>
                {
                    NX10SDK.SendCoreEvent.LevelFinished(_levelCounter.ToString(), score: 950, attemptNumber: 1);
                    AppendLog("LevelFinished(" + _levelCounter + ", score=950).");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "TutorialStepStarted", () =>
                {
                    NX10SDK.SendCoreEvent.TutorialStepStarted("step_1_controls");
                    AppendLog("TutorialStepStarted(step_1_controls).");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "TutorialStepFinished", () =>
                {
                    NX10SDK.SendCoreEvent.TutorialStepFinished("step_1_controls");
                    AppendLog("TutorialStepFinished(step_1_controls).");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "CheckpointReached", () =>
                {
                    NX10SDK.SendCoreEvent.CheckpointReached("mid_level_gate");
                    AppendLog("CheckpointReached(mid_level_gate).");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "PlayerLevelIncrease", () =>
                {
                    NX10SDK.SendCoreEvent.PlayerLevelIncrease(_playerLevelCounter, 1, "xp_threshold");
                    AppendLog("PlayerLevelIncrease(newLevel=" + _playerLevelCounter + ").");
                    _playerLevelCounter++;
                }),
                new CoreEventButtonDef(EventCategory.Levels, "PlayerXpIncreased", () =>
                {
                    NX10SDK.SendCoreEvent.PlayerXpIncreased(150, "level_win");
                    AppendLog("PlayerXpIncreased(150, level_win).");
                }),
                new CoreEventButtonDef(EventCategory.Levels, "AchievementEarned", () =>
                {
                    NX10SDK.SendCoreEvent.AchievementEarned("first_victory");
                    AppendLog("AchievementEarned(first_victory).");
                }),

                // 2. Ads (5)
                new CoreEventButtonDef(EventCategory.Ads, "AdStarted (interstitial)", () =>
                {
                    NX10SDK.SendCoreEvent.AdStarted("interstitial", placement: "level_end", adsInSet: 1, adNumber: 1, id: "ad-int-1");
                    AppendLog("AdStarted(interstitial, id=ad-int-1).");
                }),
                new CoreEventButtonDef(EventCategory.Ads, "AdFinished (interstitial)", () =>
                {
                    NX10SDK.SendCoreEvent.AdFinished("interstitial", placement: "level_end", completed: true, adsInSet: 1, adNumber: 1, id: "ad-int-1");
                    AppendLog("AdFinished(interstitial, completed=true).");
                }),
                new CoreEventButtonDef(EventCategory.Ads, "AdRevenue", () =>
                {
                    NX10SDK.SendCoreEvent.AdRevenue("interstitial", 0.015, "USD", Outcomes.Converted, network: "demo_net", reason: "impression", id: "ad-int-1");
                    AppendLog("AdRevenue(0.015 USD, Converted).");
                }),
                new CoreEventButtonDef(EventCategory.Ads, "RewardedOfferShown", () =>
                {
                    NX10SDK.SendCoreEvent.RewardedOfferShown("offer-1", "extra_life", 1, "level_failed");
                    AppendLog("RewardedOfferShown(offer-1, extra_life).");
                }),
                new CoreEventButtonDef(EventCategory.Ads, "RewardedOfferHidden", () =>
                {
                    NX10SDK.SendCoreEvent.RewardedOfferHidden("offer-1", "extra_life", 1, "level_failed", "accepted");
                    AppendLog("RewardedOfferHidden(offer-1, accepted).");
                }),

                // 3. IAP & Econ (7)
                new CoreEventButtonDef(EventCategory.IapEcon, "PurchaseViewOpened", () =>
                {
                    NX10SDK.SendCoreEvent.PurchaseViewOpened("shop_bundle", product: "starter_pack", amount: 4.99, currency: "USD", id: "pv-1", entryPoint: "demo_panel");
                    AppendLog("PurchaseViewOpened(starter_pack, 4.99 USD).");
                }),
                new CoreEventButtonDef(EventCategory.IapEcon, "Purchase (4.99 USD)", () =>
                {
                    NX10SDK.SendCoreEvent.Purchase("starter_pack", 4.99, "USD", Outcomes.Converted, reason: "purchased", quantity: 1, transactionId: "tx-demo-1", id: "iap-1", entryPoint: "demo_panel");
                    AppendLog("Purchase(starter_pack, amount=4.99 USD).");
                }),
                new CoreEventButtonDef(EventCategory.IapEcon, "PurchaseViewClosed", () =>
                {
                    NX10SDK.SendCoreEvent.PurchaseViewClosed("shop_bundle", product: "starter_pack", amount: 4.99, currency: "USD", reason: "purchased", id: "pv-1", entryPoint: "demo_panel");
                    AppendLog("PurchaseViewClosed(starter_pack, purchased).");
                }),
                new CoreEventButtonDef(EventCategory.IapEcon, "VirtualCurrencyGained", () =>
                {
                    NX10SDK.SendCoreEvent.VirtualCurrencyGained("coins", 250, "level_win");
                    AppendLog("VirtualCurrencyGained(coins, +250).");
                }),
                new CoreEventButtonDef(EventCategory.IapEcon, "VirtualCurrencySpent", () =>
                {
                    NX10SDK.SendCoreEvent.VirtualCurrencySpent("coins", 100, "speed_upgrade");
                    AppendLog("VirtualCurrencySpent(coins, -100).");
                }),
                new CoreEventButtonDef(EventCategory.IapEcon, "UpgradeGained", () =>
                {
                    NX10SDK.SendCoreEvent.UpgradeGained("speed", 1, "shop");
                    AppendLog("UpgradeGained(speed, +1).");
                }),
                new CoreEventButtonDef(EventCategory.IapEcon, "UpgradeLost", () =>
                {
                    NX10SDK.SendCoreEvent.UpgradeLost("speed", 1, "reset");
                    AppendLog("UpgradeLost(speed, -1).");
                }),

                // 4. UI & Map (11)
                new CoreEventButtonDef(EventCategory.UiMap, "PopupShown", () =>
                {
                    NX10SDK.SendCoreEvent.PopupShown("in_game_purchase", "demo_button");
                    AppendLog("PopupShown(in_game_purchase, demo_button).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "PopupAccepted", () =>
                {
                    NX10SDK.SendCoreEvent.PopupAccepted("in_game_purchase", "demo_button");
                    AppendLog("PopupAccepted(in_game_purchase, demo_button).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "PopupClosed", () =>
                {
                    NX10SDK.SendCoreEvent.PopupClosed("in_game_purchase", "demo_button");
                    AppendLog("PopupClosed(in_game_purchase, demo_button).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "ButtonShown", () =>
                {
                    NX10SDK.SendCoreEvent.ButtonShown("shop", "main_hud");
                    AppendLog("ButtonShown(shop, main_hud).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "ButtonClicked", () =>
                {
                    NX10SDK.SendCoreEvent.ButtonClicked("shop", "main_hud");
                    AppendLog("ButtonClicked(shop, main_hud).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "ButtonHidden", () =>
                {
                    NX10SDK.SendCoreEvent.ButtonHidden("shop", "main_hud");
                    AppendLog("ButtonHidden(shop, main_hud).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "SettingsOpened", () =>
                {
                    NX10SDK.SendCoreEvent.SettingsOpened();
                    AppendLog("SettingsOpened().");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "SettingsClosed", () =>
                {
                    NX10SDK.SendCoreEvent.SettingsClosed();
                    AppendLog("SettingsClosed().");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "SettingsChanged", () =>
                {
                    NX10SDK.SendCoreEvent.SettingsChanged("music", "off");
                    AppendLog("SettingsChanged(music, off).");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "MapOpened", () =>
                {
                    NX10SDK.SendCoreEvent.MapOpened();
                    AppendLog("MapOpened().");
                }),
                new CoreEventButtonDef(EventCategory.UiMap, "MapClosed", () =>
                {
                    NX10SDK.SendCoreEvent.MapClosed();
                    AppendLog("MapClosed().");
                }),

                // 5. Combat (8)
                new CoreEventButtonDef(EventCategory.Combat, "FightStarted", () =>
                {
                    NX10SDK.SendCoreEvent.FightStarted("arena_wave", 3, 450.0);
                    AppendLog("FightStarted(arena_wave, 3 opps).");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "FightWon", () =>
                {
                    NX10SDK.SendCoreEvent.FightWon("arena_wave", 3, 25.0);
                    AppendLog("FightWon(arena_wave, hpLost=25).");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "FightLost", () =>
                {
                    NX10SDK.SendCoreEvent.FightLost("boss_fight", 1, 180.0, 0);
                    AppendLog("FightLost(boss_fight, oppHpRem=180).");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "PlayerDied", () =>
                {
                    NX10SDK.SendCoreEvent.PlayerDied();
                    AppendLog("PlayerDied().");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "ItemEquipped", () =>
                {
                    NX10SDK.SendCoreEvent.ItemEquipped("iron_sword", "weapon");
                    AppendLog("ItemEquipped(iron_sword, weapon).");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "TempModifierGained", () =>
                {
                    NX10SDK.SendCoreEvent.TemporaryModifierGained("double_xp", 1, "potion");
                    AppendLog("TemporaryModifierGained(double_xp, +1).");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "TempModifierLost", () =>
                {
                    NX10SDK.SendCoreEvent.TemporaryModifierLost("double_xp", 1, "expired");
                    AppendLog("TemporaryModifierLost(double_xp, -1).");
                }),
                new CoreEventButtonDef(EventCategory.Combat, "GameplayEvent", () =>
                {
                    NX10SDK.SendCoreEvent.GameplayEvent("jump_combo");
                    AppendLog("GameplayEvent(jump_combo -> gamplay_event).");
                }),

                // 6. Story & Hints (9)
                new CoreEventButtonDef(EventCategory.StoryHints, "CutsceneStarted", () =>
                {
                    NX10SDK.SendCoreEvent.CutsceneStarted("intro_01");
                    AppendLog("CutsceneStarted(intro_01).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "CutsceneSkipped", () =>
                {
                    NX10SDK.SendCoreEvent.CutsceneSkipped("intro_01", 4.5);
                    AppendLog("CutsceneSkipped(intro_01, 4.5s).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "CutsceneFinished", () =>
                {
                    NX10SDK.SendCoreEvent.CutsceneFinished("intro_01");
                    AppendLog("CutsceneFinished(intro_01).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "NpcChatStarted", () =>
                {
                    NX10SDK.SendCoreEvent.NpcChatStarted("blacksmith_01");
                    AppendLog("NpcChatStarted(blacksmith_01).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "NpcChatProgressed", () =>
                {
                    NX10SDK.SendCoreEvent.NpcChatProgressed("blacksmith_01", 380.0);
                    AppendLog("NpcChatProgressed(blacksmith_01, 380ms).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "NpcChatFinished", () =>
                {
                    NX10SDK.SendCoreEvent.NpcChatFinished("blacksmith_01");
                    AppendLog("NpcChatFinished(blacksmith_01).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "HintOffered", () =>
                {
                    NX10SDK.SendCoreEvent.HintOffered("puzzle_hint");
                    AppendLog("HintOffered(puzzle_hint).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "HintAccepted", () =>
                {
                    NX10SDK.SendCoreEvent.HintAccepted("puzzle_hint");
                    AppendLog("HintAccepted(puzzle_hint).");
                }),
                new CoreEventButtonDef(EventCategory.StoryHints, "HintRejected", () =>
                {
                    NX10SDK.SendCoreEvent.HintRejected("puzzle_hint");
                    AppendLog("HintRejected(puzzle_hint).");
                }),

                // 7. Gambling (5)
                new CoreEventButtonDef(EventCategory.Gambling, "GamblingRoundStarted", () =>
                {
                    NX10SDK.SendCoreEvent.GamblingRoundStarted("slots", machine: "lucky_7", betAmount: 10, betCurrency: "chips", autoSpin: false);
                    AppendLog("GamblingRoundStarted(slots, bet=10).");
                }),
                new CoreEventButtonDef(EventCategory.Gambling, "GamblingWagerAction", () =>
                {
                    NX10SDK.SendCoreEvent.GamblingWagerAction("poker", "chips", 25, "raise", "button");
                    AppendLog("GamblingWagerAction(poker, +25 raise).");
                }),
                new CoreEventButtonDef(EventCategory.Gambling, "GamblingDecision", () =>
                {
                    NX10SDK.SendCoreEvent.GamblingDecision("blackjack", "chips", 10, "hit");
                    AppendLog("GamblingDecision(blackjack, hit).");
                }),
                new CoreEventButtonDef(EventCategory.Gambling, "GamblingAutoToggled", () =>
                {
                    NX10SDK.SendCoreEvent.GamblingAutoToggled("slots", "on");
                    AppendLog("GamblingAutoToggled(slots, on).");
                }),
                new CoreEventButtonDef(EventCategory.Gambling, "GamblingRoundFinished", () =>
                {
                    NX10SDK.SendCoreEvent.GamblingRoundFinished("slots", "win", betAmount: 10, betCurrency: "chips", returnAmount: 35, returnCurrency: "chips", machine: "lucky_7");
                    AppendLog("GamblingRoundFinished(slots, win +35).");
                })
            };
        }

        private void FireAll55CoreEventsSmokeTest()
        {
            for (int i = 0; i < _coreEventButtons.Length; i++)
            {
                _coreEventButtons[i].Invoke();
            }
            AppendLog("Smoke test fired all " + _coreEventButtons.Length + " game-sent core events.");
        }

        private void OnClickStartSession()
        {
            _runtimeConfig.DemoMode = _demoModeOverride;
            NX10SDK.Configure(_runtimeConfig);

            bool ok = NX10SDK.StartSessionFromConfig(
                appVersion: NullIfEmpty(_appVersionOverride),
                buildNumber: NullIfEmpty(_buildNumberOverride),
                demo: _demoModeOverride,
                onCompleted: OnSessionStartCompleted);
            AppendLog(ok
                ? "SessionStart dispatched via NX10Config."
                : "StartSession failed (configure API key via Tools -> NX10 SDK -> Configuration or env var).");
        }

        private void OnSessionStartCompleted(SessionStartResult res)
        {
            AppendLog(
                "SessionStart -> HTTP " + res.StatusCode
                + " | Succeeded=" + res.Succeeded
                + " | Collecting=" + res.IsCollecting
                + " | Share=" + (string.IsNullOrEmpty(res.SettingsLabel) ? "<none>" : res.SettingsLabel)
                + " | " + res.Message);
        }

        private void OnClickEvaluateAdPropensity()
        {
            AdPropensityResult res = NX10SDK.GetAdPropensity();
            AppendLog("GetAdPropensity(): Status=" + res.Status
                + ", Score=" + res.Score.ToString("F4")
                + ", Above0.5=" + res.IsAboveCutoff(0.5) + ".");
        }

        private void SimulateOneSecondMotionAndSwipe()
        {
            long baseUs = Math.Max(NX10SDK.GetCurrentUnityTimeUs(), _simTimestampUs);

            // 100 Hz Accelerometer (ValueUnit.G per Unity Input System W1-09) + Gyroscope (rad/s) over 1s
            for (int i = 0; i < 100; i++)
            {
                long tsUs = baseUs + i * 10000L;
                float t = i * 0.01f;
                float ax = 0.02f * Mathf.Sin(t * 6.283185f);
                float ay = 0.015f * Mathf.Cos(t * 6.283185f);
                float az = 1.0f + 0.005f * Mathf.Sin(t * 12.56637f);

                NX10SDK.InjectSimulatedMotionSample(new RawMotionSample(
                    NX10.Contracts.Sensor.Accelerometer,
                    CaptureSource.UnityEvents,
                    FallbackReason.Unspecified,
                    Clock.Unity,
                    ValueUnit.G,
                    tsUs,
                    ax,
                    ay,
                    az));

                NX10SDK.InjectSimulatedMotionSample(new RawMotionSample(
                    NX10.Contracts.Sensor.Gyroscope,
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
                NX10SDK.InjectSimulatedMotionSample(new RawMotionSample(
                    NX10.Contracts.Sensor.Gravity,
                    CaptureSource.UnityEvents,
                    FallbackReason.Unspecified,
                    Clock.Unity,
                    ValueUnit.G,
                    tsUs,
                    0.005f,
                    0.002f,
                    1.0f));

                NX10SDK.InjectSimulatedMotionSample(new RawMotionSample(
                    NX10.Contracts.Sensor.Magnetometer,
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
                NX10SDK.InjectSimulatedTouchSample(new RawTouchSample(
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
            AppendLog("Injected 1s simulated motion + 60Hz touch swipe.");
        }

        private void EnsureStyles()
        {
            if (_stylesInitialized && _texBackdrop != null)
            {
                return;
            }

            _texBackdrop = MakeSolidTex(new Color(0.10f, 0.12f, 0.16f, 0.94f));
            _texCard = MakeSolidTex(new Color(0.16f, 0.19f, 0.25f, 0.96f));
            _texSummaryCard = MakeSolidTex(new Color(0.12f, 0.17f, 0.24f, 0.98f));
            _texNoteBox = MakeSolidTex(new Color(0.13f, 0.16f, 0.21f, 0.96f));
            _texHeader = MakeSolidTex(new Color(0.20f, 0.24f, 0.32f, 0.98f));
            _texButtonNormal = MakeSolidTex(new Color(0.24f, 0.29f, 0.37f, 0.98f));
            _texButtonHover = MakeSolidTex(new Color(0.30f, 0.36f, 0.46f, 0.98f));
            _texButtonActive = MakeSolidTex(new Color(0.16f, 0.36f, 0.56f, 0.98f));
            _texAccentNormal = MakeSolidTex(new Color(0.18f, 0.44f, 0.68f, 0.98f));
            _texAccentHover = MakeSolidTex(new Color(0.23f, 0.52f, 0.78f, 0.98f));

            Color textLight = new Color(0.95f, 0.97f, 1.0f, 1.0f);
            Color textMuted = new Color(0.80f, 0.85f, 0.92f, 1.0f);

            _backdropStyle = new GUIStyle(GUIStyle.none);
            _backdropStyle.normal.background = _texBackdrop;

            _cardStyle = new GUIStyle(GUI.skin.box);
            _cardStyle.normal.background = _texCard;
            _cardStyle.padding = new RectOffset(8, 8, 8, 8);
            _cardStyle.margin = new RectOffset(0, 0, 2, 4);

            _summaryCardStyle = new GUIStyle(GUI.skin.box);
            _summaryCardStyle.normal.background = _texSummaryCard;
            _summaryCardStyle.padding = new RectOffset(8, 8, 6, 6);
            _summaryCardStyle.margin = new RectOffset(0, 0, 2, 2);

            _noteBoxStyle = new GUIStyle(GUI.skin.box);
            _noteBoxStyle.normal.background = _texNoteBox;
            _noteBoxStyle.padding = new RectOffset(8, 8, 6, 6);
            _noteBoxStyle.margin = new RectOffset(0, 0, 4, 2);

            _titleStyle = new GUIStyle(GUI.skin.label);
            _titleStyle.fontSize = 15;
            _titleStyle.fontStyle = FontStyle.Bold;
            _titleStyle.wordWrap = true;
            _titleStyle.normal.textColor = textLight;
            _titleStyle.margin = new RectOffset(2, 2, 0, 2);

            _summaryLineStyle = new GUIStyle(GUI.skin.label);
            _summaryLineStyle.fontSize = 12;
            _summaryLineStyle.wordWrap = true;
            _summaryLineStyle.normal.textColor = textLight;
            _summaryLineStyle.margin = new RectOffset(0, 0, 1, 1);

            _headerButtonStyle = new GUIStyle(GUI.skin.button);
            _headerButtonStyle.fontSize = 14;
            _headerButtonStyle.fontStyle = FontStyle.Bold;
            _headerButtonStyle.alignment = TextAnchor.MiddleLeft;
            _headerButtonStyle.wordWrap = true;
            _headerButtonStyle.fixedHeight = 0f;
            _headerButtonStyle.padding = new RectOffset(10, 10, 6, 6);
            _headerButtonStyle.margin = new RectOffset(0, 0, 2, 0);
            _headerButtonStyle.normal.background = _texHeader;
            _headerButtonStyle.hover.background = _texButtonHover;
            _headerButtonStyle.active.background = _texButtonActive;
            _headerButtonStyle.normal.textColor = textLight;
            _headerButtonStyle.hover.textColor = textLight;
            _headerButtonStyle.active.textColor = textLight;

            _labelStyle = new GUIStyle(GUI.skin.label);
            _labelStyle.fontSize = 13;
            _labelStyle.wordWrap = true;
            _labelStyle.normal.textColor = textLight;

            _mutedLabelStyle = new GUIStyle(GUI.skin.label);
            _mutedLabelStyle.fontSize = 12;
            _mutedLabelStyle.wordWrap = true;
            _mutedLabelStyle.normal.textColor = textMuted;

            _buttonStyle = new GUIStyle(GUI.skin.button);
            _buttonStyle.fontSize = 13;
            _buttonStyle.wordWrap = true;
            _buttonStyle.fixedHeight = 0f;
            _buttonStyle.padding = new RectOffset(6, 6, 6, 6);
            _buttonStyle.margin = new RectOffset(3, 3, 3, 3);
            _buttonStyle.normal.background = _texButtonNormal;
            _buttonStyle.hover.background = _texButtonHover;
            _buttonStyle.active.background = _texButtonActive;
            _buttonStyle.normal.textColor = textLight;
            _buttonStyle.hover.textColor = textLight;
            _buttonStyle.active.textColor = textLight;

            _activeTabButtonStyle = new GUIStyle(_buttonStyle);
            _activeTabButtonStyle.fontStyle = FontStyle.Bold;
            _activeTabButtonStyle.normal.background = _texAccentNormal;
            _activeTabButtonStyle.hover.background = _texAccentHover;
            _activeTabButtonStyle.active.background = _texButtonActive;

            _toggleStyle = new GUIStyle(GUI.skin.toggle);
            _toggleStyle.fontSize = 13;
            _toggleStyle.wordWrap = true;
            _toggleStyle.normal.textColor = textLight;
            _toggleStyle.onNormal.textColor = textLight;
            _toggleStyle.hover.textColor = textLight;
            _toggleStyle.onHover.textColor = textLight;
            _toggleStyle.active.textColor = textLight;
            _toggleStyle.onActive.textColor = textLight;

            _stylesInitialized = true;
        }

        private static Texture2D MakeSolidTex(Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private static void DestroyStyleTexture(ref Texture2D tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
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
                : "Configured (len " + key.Length + ")";
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static float ComputeUiScale(float safeWidthPx, bool isPortrait)
        {
            if (isPortrait)
            {
                return Mathf.Clamp(safeWidthPx / PortraitVirtualWidth, 1f, 4f);
            }

            float dpi = Screen.dpi;
            if (dpi > 160f)
            {
                return Mathf.Clamp(dpi / 160f, 1f, 2.5f);
            }

            return Screen.width >= 1600 ? 1.25f : 1f;
        }
    }
}
#endif
