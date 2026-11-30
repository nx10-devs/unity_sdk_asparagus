# Changelog

All notable changes to the Asparagus Unity SDK (`com.nx10.asparagus`) are documented in this file.

## [1.4.0] - 2026-11-30

### Added
- **Branded UI Toolkit Configuration Window (`Tools -> Asparagus SDK -> Configuration` & `Window -> Asparagus SDK -> Configuration`):**
  - Dark-slate UI Toolkit `AsparagusConfigWindow` (`Editor/AsparagusConfigWindow.cs`, `Editor/AsparagusConfigWindow.uss`, `Editor/nx10_logo.png`) with masked Staging/Production API key fields + reveal toggle, 3-context routing controls (`Unity Editor`, `Development Builds`, `Release Builds`), session & developer console logging controls, unsaved-changes tracking (`SaveChanges`/`DiscardChanges`), and asset Ping shortcut.
  - `[InitializeOnLoad]` `AsparagusConfigInitializer` automatically creates **`Assets/NX10/Resources/AsparagusConfig.asset`** if missing or losslessly migrates a legacy `Assets/Resources/AsparagusConfig.asset` via `AssetDatabase.MoveAsset` (preserving keys and `.meta` GUID).
  - Custom Inspector (`AsparagusConfigInspector`) with a prominent **"Open Asparagus Configuration Window"** button and **Tools -> Asparagus SDK -> Select Config Asset** menu item.
  - Pure-C# `.gitignore` safety check (`AsparagusConfigGitIgnoreUtility`) with an in-window amber warning banner + 1-click **"Add `**/AsparagusConfig.asset` to `.gitignore`"** fix (also flagging legacy-only `Assets/Resources/` rules).
  - Live non-blocking Control Plane key tester (**Test Staging Key** / **Test Production Key**) formatted via `AsparagusConnectionTestFormatter` distinguishing active collection, accepted key with collection off, and errors without leaking secrets.
- **3-Context Build Routing, Developer Logging, Session Callbacks & Compliance Overloads:**
  - Independent `EditorEnvironment`, `DevelopmentBuildEnvironment`, and `ReleaseBuildEnvironment` routing (`AsparagusBuildContext`) with `AsparagusLogLevel` (`None`, `Warnings`, `Verbose`) and `LogInReleaseBuilds`.
  - Rich session status fields on `AsparagusStatusSnapshot` (`HasActiveSession`, `HasBatchEndpoint`, `LastStatusDetail`), `SessionStartResult` / `Action<SessionStartResult>` overloads on `StartSession` & `StartSessionFromConfig`, `AsparagusSDK.ShouldShowAd(double cutoff = 0.5)`, and typed compliance helpers `PersonalDataRequested(bool dryRun, ...)` / `PersonalDataDeletionRequested(bool dryRun, ...)`.
- **Smart Preset Structs, Stateful Lifecycle Handles & Zero-Alloc Fluent State Builder:**
  - Open-ended preset structs (`AsparagusView`, `AsparagusAdType`, `AsparagusOfferType`, `AsparagusOfferTrigger`, `AsparagusOfferHideReason`, `AsparagusLevelSuccessTrigger`, `AsparagusLevelFailTrigger`) with `implicit operator string`.
  - Zero-allocation, cross-copy-idempotent lifecycle handles (`AsparagusAdHandle`, `AsparagusOfferHandle`, `AsparagusLevelHandle`) via `StartAd(...)` / `StartBannerAd(...)`, `ShowRewardedOffer(...)`, and `StartLevel(...)` (exposed on both `AsparagusSDK` and `AsparagusSDK.SendCoreEvent`) plus automatic elapsed duration measurement.
  - Zero-alloc fluent state batch API (`AsparagusSDK.SetAttributes(b => ...)` and `AsparagusSDK.State` / `AsparagusStateApi`) covering all 28 `StandardAttributes`.
- Added comprehensive EditMode NUnit test suites (`Milestone19ConfigLoggingAndSessionDxTests`, `Milestone20HandlesTypesAndStateBuilderTests`, `Milestone21EditorToolsAndReleaseTests`).

### Changed
- Moved canonical config asset path to `Assets/NX10/Resources/AsparagusConfig.asset` (automatic lossless migration from `Assets/Resources/AsparagusConfig.asset`) and bumped `AsparagusSDK.SdkVersion` / `package.json` to `1.4.0`.

## [1.3.0] - 2026-11-30

### Added
- **Full `asparagus-contract-v9` Alignment:**
  - `NamedEndpoint` (`SessionStartResponse.Endpoints`, field 14) with exact ordinal `(name, version)` lookup (`TryGetEndpointUrl`) and compliance endpoint resolution (`("access_request", "1")` / `("forget_request", "1")` with top-level fallback).
  - `SessionSettings.InferenceAdPropensity` (field 28, default `false`), public `AdPropensityFeatureNames`, `AdPropensityFeatures`, `AdPropensityStatus` (`NotPermitted`, `NotYetDownloaded`, `Ready`), `AdPropensityResult` (`HasResult`, `IsAboveCutoff(cutoff)`), `AsparagusSDK.GetAdPropensity()`, and `AsparagusSDK.GetAdPropensityFeatures()`.
  - Decision 209 environment-scoped persistent 5-feature model store (`AdPropensityFeatureStore`: `asparagus_model_features.dat` / `asparagus_model_features_stage.dat`) tracking `interstitial_ad_count`, signed `interstitial_quit_count`, `completed_session_count`, `historical_median_active_seconds`, and `historical_median_event_add_per_minute` from session 1 on, with killed-app running-session recovery on startup load.
  - Advance non-blocking HTTP `GET` fetching (`HttpRequestSpec.CreateGet`), URL-keyed atomic `.sentis` disk cache (`AdPropensityModelCache`, pruning superseded URLs), jittered retry backoff matching uploads, and zero-dependency dynamic `SentisAdPropensityModelRunner` binding to `Unity.InferenceEngine` or `Unity.Sentis` (with `ignoreIfMissing="1"` in `Runtime/link.xml` and pluggable `IAdPropensityModelRunner`).
  - **Event Standard v8 (58 Core Events, 14 Spans, 28 Standard Attributes & Rule 19):**
    - Synced `Contracts~/events/core_events.json`, `Runtime/Contracts/Data/core_events.json`, and `Contracts~/events/README.md`.
    - Added 4 new `CoreSpans` (`Cutscene`, `NpcChat`, `Fight`, `Map`), all 58 `CoreEventNames` + `SdkEvents` + `IsSdkEvent`, all 28 `StandardAttributes` (25 scalars + 3 prefix families + key helpers), and 44 new zero-allocation `CoreEventSender` helpers.
    - Implemented Rule 19 automatic SDK lifecycle events (`app_backgrounded`, `app_foregrounded` including orphan `span_number = 0` after long-pause session expiry, and `app_quit` on `OnApplicationQuit()`).
  - **Four Window Rules (Decision 191 / W0-11), Always-On `sensor_us` Clock (Decision 196), `app_version` Enforcement (Decision 162) & `new_session_after_s = 300` Default (Decision 193):**
    - Strict window-boundary sample clamping/rollover with zero-GC chronological motion+touch merge-drain, background-pause batch separation (omitting `Batch.Touch` when paused), and always-on `ClockReading.SensorUs` whenever native sensor clock is readable.
- Updated `Samples~/StageTestHarness/AsparagusStageTestPanel.cs` with `PopupShown`/`PopupClosed`, interstitial ad buttons, `Evaluate Ad Propensity (GetAdPropensity())` button, and live ad propensity status + 5-feature dashboard.
- Added comprehensive EditMode NUnit test suites (`Milestone15WindowRulesTests`, `Milestone16EventsAndRule19Tests`, `Milestone17AdPropensityAndEndpointsTests`).

### Changed
- Renamed `CoreEventSender.Purchase` parameter `price` -> `amount` and wire field key to `"amount"` per Decision 178 (never emits `"price"`), and added optional `trigger`, `id`, and `entryPoint` fields on existing core event helpers.
- Updated `SessionSettings.DefaultNewSessionAfterS` from `1800` to `300` (Decision 193) and bumped `AsparagusSDK.SdkVersion` / `package.json` to `1.3.0`.

## [1.2.1] - 2026-11-30

### Fixed
- Fixed real-device Android and iOS `Touchscreen` event capture in `UnityInputSystemTouchSource`: replaced `primaryTouch.ReadValueFromEvent(out TouchState)` (which required 56 bytes and silently rejected every 36-byte native `'TOUC'` `StateEvent`) with allocation-free leaf child control reads (`phase`, `touchId`, `position`, `radius`, `pressure`) and added support for multi-touch `'TOUC'` events, full-device `'TSCR'` `StateEvent`s, and `DeltaStateEvent`s while keeping `allowUnsafeCode: false`.
- Synced `_touchAggregator.TouchMode` dynamically from `_touchSource.CurrentTouchMode` before draining touch samples so runtime host changes to `InputSystem.settings.disableRedundantEventsMerging` immediately update `Touch.mode` (`TOUCH_MODE_EVENTS` vs `TOUCH_MODE_EVENTS_MERGED`) while keeping `Asparagus.Sdk` strictly read-only on `InputSystem.settings`.

### Added
- Cumulative `TouchWindowAggregator.SessionTouchSampleCount` and `AsparagusStatusSnapshot.SessionTouchSamples` (preserving source compatibility with optional defaulted constructor parameter).
- Demo-only `InputSystem.settings.disableRedundantEventsMerging` toggle (with original setting restored in `OnDestroy`) and cumulative session touch display in `Samples~/StageTestHarness/AsparagusStageTestPanel.cs`.
- EditMode regression tests verifying genuine 36-byte native `'TOUC'` `StateEvent`s (single-touch, multi-touch, and single-frame sub-frame bursts with `disableRedundantEventsMerging = true`), `DeltaStateEvent`s, live `TouchMode` syncing, and cumulative `SessionTouchSamples`.

## [1.2.0] - 2026-11-27

### Added
- Central `AsparagusConfig` Unity `ScriptableObject` (`Assets/Resources/AsparagusConfig.asset`), pure-C# `AsparagusConfiguration`, `AsparagusEnvironment` (`Staging` / `Production`), `AsparagusEnvironmentMode` (`Automatic` / `Staging` / `Production`), and `AsparagusEndpoints` (`https://control-plane.affectstack-stage.com` vs `https://control-plane.affectstack.com` -> `/routes/asparagus/sessions/start`).
- Unity Editor menu (`Asparagus.Sdk.Editor` assembly): **Tools -> Asparagus SDK -> Edit Configuration** creates (if missing) and selects `Assets/Resources/AsparagusConfig.asset`.
- Zero-argument `AsparagusSDK.StartSession()`, `AsparagusSDK.StartSession(bool demo, ...)`, `AsparagusSDK.StartSessionFromConfig(...)`, `AsparagusSDK.StartSession(AsparagusEnvironment, string apiKey, ...)`, `AsparagusSDK.Configure(AsparagusConfiguration)`, and `AsparagusSDK.GetActiveConfiguration()` with zero `CS0121` overload ambiguity.
- Environment-scoped off-main-thread `CollectionHistory` persistence: `asparagus_history_stage.dat` for Staging and `asparagus_history.dat` for Production so Staging testing never leaks into Production history.
- `AsparagusStatusSnapshot.ActiveEnvironment` and `AsparagusStatusSnapshot.ControlPlaneBaseUrl`.

### Changed
- Updated `Samples~/StageTestHarness/AsparagusStageTestPanel.cs` to load `Resources/AsparagusConfig` (or an optional Inspector override), allow non-destructive runtime `Automatic` / `Staging` / `Production` preview switching, exercise `CoreSpans.Banner`, and display resolved environment, Control Plane URL, and masked Staging/Production key status.
- Bumped `SdkVersion` to `1.2.0`.

## [1.1.0] - 2026-11-27

### Added
- `asparagus-contract-v6` & `asparagus-contract-v7` compliance:
  - 10th core span `CoreSpans.Banner = "banner"` in `CoreSpans.All` (preserving `CoreSpans.AdForType("banner") == "ad_banner"`).
  - `CollectionHistory` (`SessionStartRequest.History`, `session.proto` field 10) serialized in Protobuf JSON with `"collected_seconds_before"` as a quoted JSON string (and omitted when all fields are zero), persisted atomically off the main thread in `asparagus_history.dat` via `CollectionHistoryStore` + `AsparagusWorker`.
  - `SessionStartResponse.SettingsLabel` (`settings_label`, `session.proto` field 13) parsed cleanly and exposed alongside `CollectionHistory` counters in `AsparagusStatusSnapshot`.
- Hardcoded Control Plane base URL (`https://control-plane.affectstack-stage.com` -> `/routes/asparagus/sessions/start`) and 1-argument `AsparagusSDK.StartSession(apiKey)` developer entrypoint.

### Changed
- Removed obsolete `defaults.json` contract copies per Decision 159 (SDK uses built-in `SessionSettings` safety-net defaults) and updated `Contracts~/` to `asparagus-contract-v7`.
- Updated `Samples~/StageTestHarness/AsparagusStageTestPanel.cs` to configure `_apiKey`, `_autoStartSessionOnStart`, `_demoMode`, and optional app/build overrides via Unity Inspector `[SerializeField]` fields (removing the legacy Connection Mode UI).
- Marked `AsparagusSDK.StartSessionWithStageOverride` and `AsparagusSDK.UpdateStageToken` as `[Obsolete]`.

## [1.0.0] - 2026-11-27

### Added
- Full `asparagus-contract-v5` (Schema v3) Protobuf and Session JSON wire codecs with zero external dependencies (`netstandard2.1`, C# 9.0, zero `System.Linq`).
- Monotonic `SessionClock` (server-anchored, whole-second windowing, pause/resume `CLOCK_STEPPED` & `new_session_after_s` expiry), `StateTracker` (`nx10_*` reserved key protection, SDK brightness/lock updates), `EventAndSpanTracker` (all 18 span/event rules), and strongly-typed `CoreEventSender` + `CoreSpans`.
- Zero-GC quantized delta + `Hold`/`TouchHold` stream encoders with W0-10 magnetometer exclusion and Unity Input System / Legacy Input Manager capture sources.
- Native Android (`AsparagusSensorPlugin.java` + `proguard-user.txt`) and iOS (`AsparagusSensorPlugin.mm`) off-thread ring-buffer sensor plugins with silent per-sensor fallback and explicit UPM `PluginImporter` `.meta` platform configuration.
- Proactive W8-26 bounds splitting (`BatchWindowCoordinator`), `AutoResetEvent` off-main-thread `AsparagusWorker`, atomic write-before-upload `DiskBatchQueue` with cross-session recovery and atomic dropped-batch rollback, and full HTTP status matrix transport (`AsparagusTransportCoordinator` + `UnityWebRequestHttpTransport`).
- Auto-bootstrapped fault-contained `AsparagusSDK` facade (`[AsparagusSDK]` `DontDestroyOnLoad` host), IL2CPP `link.xml`, 52 EditMode NUnit tests, and optional **Stage Test & Diagnostics Harness** UPM sample.
