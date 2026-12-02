# Changelog

All notable changes to the NX10 Unity SDK (`com.nx10.unity-sdk`) are documented in this file.

## [2.1.2] - 2026-12-02

### Added
- **Immediate Off-Main-Thread Lifecycle Batch Flush (`OnApplicationQuit`, `OnApplicationPause(true)`, `StopSession`):**
  - Added zero-dependency BCL `IBatchFlushTransport` and `HttpWebRequestBatchFlushTransport` (`Runtime/Internal/Network/HttpWebRequestBatchFlushTransport.cs`) with bounded timeouts, disabled HTTP keep-alive for clean socket teardown, accurate `WebException` HTTP status classification, and strict `Content-Encoding: gzip` contract compliance.
  - Extended `NX10Worker` with thread-safe FIFO `.abq` lifecycle batch flushing (`EnqueueLifecycleFlush` and `ReleaseAbortedInFlightUploadForShutdown`), preserving write-before-upload disk persistence, single-flight `_uploadInFlight` mutual exclusion with main-thread `UnityWebRequestHttpTransport`, and retryable vs permanent-refusal drop rollback semantics.
  - Wired non-blocking off-main-thread flushes in `NX10Runtime` on `OnApplicationPause(true)` (`app_backgrounded` / `CLOSE_REASON_PAUSED`) and `StopSession()` (`CLOSE_REASON_SESSION_ENDED`), plus a bounded `1200ms` shutdown flush on `OnApplicationQuit()` (`app_quit` / `CLOSE_REASON_QUIT`), with atomic `Interlocked` upload counters in `NX10TransportCoordinator`.
  - Added a bounded 8-second `UIApplication` background-task guard (`com.nx10.sdk.pause_flush`) in `Runtime/Plugins/iOS/NX10SensorPlugin.mm` on iOS pause (ended immediately on resume, stop, expiration, or timeout).
  - Added a `"Quit App (Triggers OnApplicationQuit -> app_quit)"` button in `Samples~/StageTestHarness/NX10StageTestPanel.cs` and added `Milestone30LifecycleFlushTests` (including real loopback TCP `HttpListener` verification).

## [2.1.1] - 2026-12-01

### Added
- **Zero-GC Live SDK Sensor Snapshot (`NX10SDK.GetSensorSnapshot()`):**
  - Added public read-only value structs `NX10MotionChannelReading`, `NX10TouchReading`, and `NX10SensorSnapshot` (`Runtime/NX10SensorSnapshot.cs`) reporting the exact latest SDK-ingested `(X, Y, Z)`, `Unit`, `CaptureSource`, `FallbackReason`, `WindowSamples`, and cumulative `SessionSamples` for Accelerometer, Gyroscope, Gravity, Magnetometer, and Touch (with zero hot-path allocations).
  - Tracked session closed-batch proof counters (`SessionClosedBatches`, `SessionClosedSensorBlocks`, `SessionClosedTouchBatches`) in `NX10Runtime` and `2xx` upload proof counters (`TotalUploadedBatches2xx`, `LastUploadStatusCode`) in `NX10TransportCoordinator`.
  - Updated `Samples~/StageTestHarness/NX10StageTestPanel.cs` with an expanded `"2. Live SDK Sensor Readings"` section driven purely by `NX10SDK.GetSensorSnapshot()`.
  - Added `Milestone28SensorSnapshotTests` verifying pre-session defaults, live motion/touch ingestion, window-close persistence of last reading & session counts, `2xx` upload counters, disabled (`*_hz == 0`) sensor gating, and new-session resets.

## [2.1.0] - 2026-12-01

### Added
- **CI / Build-Machine API Key Injection (`NX10BuildKeyResolver` & `NX10BuildKeyInjector`):**
  - Added pure-C# `NX10BuildKeyResolver` (`Runtime/Config/NX10BuildKeyResolver.cs`) resolving build-time key and environment-mode overrides from CLI flags (`-nx10StagingKey` / `-nx10StagingApiKey`, `-nx10ProductionKey` / `-nx10ProductionApiKey`, `-nx10ApiKey`, `-nx10EnvironmentMode`, supporting both `-flag value` and `-flag=value`) and CI environment variables (`NX10_STAGING_API_KEY`, `NX10_PRODUCTION_API_KEY`, `NX10_API_KEY`, `NX10_ENVIRONMENT_MODE`) with deterministic precedence (`CLI > EnvVar > Baseline`).
  - Added fault-contained `NX10BuildKeyInjector` (`Editor/NX10BuildKeyInjector.cs`, `IPreprocessBuildWithReport` / `IPostprocessBuildWithReport`, `callbackOrder = -100`) that bakes CI keys into `Assets/NX10/Resources/NX10Config.asset` before packaging, logs a secret-free warning if the target environment's key is missing, and cleanly restores the pre-build `.asset` bytes (or removes newly created temp config/folders) post-build with crash/abort recovery via `Temp/NX10BuildKeyInjector/`.
  - Added `Milestone25CiBuildInjectionTests` covering baseline preservation, env var overrides, CLI precedence & syntax variants, fallback slot behavior, and malformed/dangling flag fault containment.

### Changed
- `NX10ConfigInitializer` skips auto-creating an empty `NX10Config.asset` on headless `Application.isBatchMode` startup so CI checkouts accurately track pre-build config state.
- Upgraded the `NX10ConfigWindow` Git banner to a calm, dismissible **Source Control & CI Build Machines** card (`EditorPrefs` dismissal via **Dismiss (Keep in Git)** alongside 1-click **Add `**/NX10Config.asset` to `.gitignore`**).
- Bumped `com.nx10.unity-sdk` and `NX10SDK.SdkVersion` to `2.1.0` and documented CI/CD workflows in `README.md`.

## [2.0.0] - 2026-12-01

### Changed (Breaking Brand & Package Rename)
- **UPM Package & Assemblies:** Renamed UPM package to **`com.nx10.unity-sdk`** (`"displayName": "NX10 Unity SDK"`, version `2.0.0`) and renamed assembly definitions to `NX10.Sdk`, `NX10.Sdk.Editor`, `NX10.Sdk.Samples.StageTestHarness`, and `NX10.Sdk.Tests.EditMode` (preserving `.meta` GUIDs including `Runtime/NX10.Sdk.asmdef.meta` = `48c140062cb74004b910e4db1ca6d62f` and `Runtime/Config/NX10Config.cs.meta` = `2d7a9e15c4084f3982b1e6c35a9d7f44` for lossless config asset upgrades).
- **Root C# Namespace & Public API:** Renamed root namespace to **`NX10`** (`NX10.Contracts`, `NX10.Editor`, `NX10.Samples`, `NX10.Internal.*`, `NX10.Tests`) and renamed public types to `NX10SDK`, `NX10Config`, `NX10Configuration`, `NX10Environment`, `NX10EnvironmentMode`, `NX10BuildContext`, `NX10LogLevel`, `NX10Endpoints`, `NX10StatusSnapshot`, `NX10View`, `NX10AdType`, `NX10OfferType`, `NX10OfferTrigger`, `NX10OfferHideReason`, `NX10LevelSuccessTrigger`, `NX10LevelFailTrigger`, `NX10AdHandle`, `NX10OfferHandle`, `NX10LevelHandle`, `NX10StateApi`, `NX10AttributesBatchBuilder`, `NX10ConfigGitIgnoreUtility`, and `NX10ConnectionTestFormatter`.
- **Canonical Config, Env Vars & Storage:** Updated config asset path to `Assets/NX10/Resources/NX10Config.asset`, environment variables to `NX10_STAGING_API_KEY` / `NX10_PRODUCTION_API_KEY` / `NX10_API_KEY`, developer log prefix to `[NX10 SDK]`, background worker thread to `NX10Worker`, hidden host object to `[NX10SDK]`, and disk persistence paths to `nx10_batches`, `nx10_history*.dat`, `nx10_model_features*.dat`, and `nx10_models`.
- **Native Plugins:** Renamed Android plugin to `com.nx10.sdk.NX10SensorPlugin` (`Runtime/Plugins/Android/NX10SensorPlugin.java`, updated `proguard-user.txt` & `AndroidNativeMotionBridge.cs`, thread `"NX10Sensors"`) and iOS plugin to `Runtime/Plugins/iOS/NX10SensorPlugin.mm` (`nx10_sensor_*` C entry points, dispatch queue `"com.nx10.sdk.sensors"`, updated `IosNativeMotionBridge.cs`).
- **Editor Tooling & Sample:** Renamed menus to **Tools -> NX10 SDK -> Configuration**, **Window -> NX10 SDK -> Configuration**, and **Tools -> NX10 SDK -> Select Config Asset**; renamed UI Toolkit window to `NX10ConfigWindow` / `NX10ConfigWindow.uss`, initializer to `NX10ConfigInitializer` (with automatic lossless `AssetDatabase.MoveAsset` migration of prior config assets sharing `NX10Config`'s preserved script GUID), inspector to `NX10ConfigInspector`, and sample panel to `Samples~/StageTestHarness/NX10StageTestPanel.cs`.
- **Preserved Backend Contract:** `NX10Endpoints.SessionStartPath` intentionally remains `"/routes/asparagus/sessions/start"` to match the live Control Plane HTTP route.

## [1.4.0] - 2026-11-30

### Added
- **Branded UI Toolkit Configuration Window (`Tools -> NX10 SDK -> Configuration` & `Window -> NX10 SDK -> Configuration`):**
  - Dark-slate UI Toolkit config window (`NX10ConfigWindow.cs`, `NX10ConfigWindow.uss`, `nx10_logo.png`) with masked Staging/Production API key fields + reveal toggle, 3-context routing controls (`Unity Editor`, `Development Builds`, `Release Builds`), session & developer console logging controls, unsaved-changes tracking (`SaveChanges`/`DiscardChanges`), and asset Ping shortcut.
  - `[InitializeOnLoad]` config initializer automatically creating `Assets/NX10/Resources/` config asset if missing or losslessly migrating a legacy `Assets/Resources/` config asset via `AssetDatabase.MoveAsset`.
  - Custom Inspector with a prominent open-window button and **Select Config Asset** menu item.
  - Pure-C# `.gitignore` safety check with an in-window amber warning banner + 1-click fix.
  - Live non-blocking Control Plane key tester (**Test Staging Key** / **Test Production Key**) distinguishing active collection, accepted key with collection off, and errors without leaking secrets.
- **3-Context Build Routing, Developer Logging, Session Callbacks & Compliance Overloads:**
  - Independent `EditorEnvironment`, `DevelopmentBuildEnvironment`, and `ReleaseBuildEnvironment` routing with log level controls and `LogInReleaseBuilds`.
  - Rich session status fields (`HasActiveSession`, `HasBatchEndpoint`, `LastStatusDetail`), `SessionStartResult` / `Action<SessionStartResult>` overloads on `StartSession` & `StartSessionFromConfig`, `ShouldShowAd(double cutoff = 0.5)`, and typed compliance helpers `PersonalDataRequested(bool dryRun, ...)` / `PersonalDataDeletionRequested(bool dryRun, ...)`.
- **Smart Preset Structs, Stateful Lifecycle Handles & Zero-Alloc Fluent State Builder:**
  - Open-ended preset structs (`NX10View`, `NX10AdType`, `NX10OfferType`, `NX10OfferTrigger`, `NX10OfferHideReason`, `NX10LevelSuccessTrigger`, `NX10LevelFailTrigger`) with `implicit operator string`.
  - Zero-allocation, cross-copy-idempotent lifecycle handles (`NX10AdHandle`, `NX10OfferHandle`, `NX10LevelHandle`) via `StartAd(...)` / `StartBannerAd(...)`, `ShowRewardedOffer(...)`, and `StartLevel(...)` plus automatic elapsed duration measurement.
  - Zero-alloc fluent state batch API (`SetAttributes(b => ...)` and `State`) covering all 28 `StandardAttributes`.

## [1.3.0] - 2026-11-30

### Added
- **Full Contract v9 Alignment:**
  - `NamedEndpoint` (`SessionStartResponse.Endpoints`, field 14) with exact ordinal `(name, version)` lookup (`TryGetEndpointUrl`) and compliance endpoint resolution (`("access_request", "1")` / `("forget_request", "1")` with top-level fallback).
  - `SessionSettings.InferenceAdPropensity` (field 28, default `false`), public `AdPropensityFeatureNames`, `AdPropensityFeatures`, `AdPropensityStatus` (`NotPermitted`, `NotYetDownloaded`, `Ready`), `AdPropensityResult` (`HasResult`, `IsAboveCutoff(cutoff)`), `GetAdPropensity()`, and `GetAdPropensityFeatures()`.
  - Decision 209 environment-scoped persistent 5-feature model store tracking `interstitial_ad_count`, signed `interstitial_quit_count`, `completed_session_count`, `historical_median_active_seconds`, and `historical_median_event_add_per_minute` from session 1 on, with killed-app running-session recovery on startup load.
  - Advance non-blocking HTTP `GET` fetching (`HttpRequestSpec.CreateGet`), URL-keyed atomic `.sentis` disk cache (`AdPropensityModelCache`, pruning superseded URLs), jittered retry backoff matching uploads, and zero-dependency dynamic `SentisAdPropensityModelRunner` binding to `Unity.InferenceEngine` or `Unity.Sentis` (with `ignoreIfMissing="1"` in `Runtime/link.xml`).
  - **Event Standard v8 (58 Core Events, 14 Spans, 28 Standard Attributes & Rule 19):** 4 new `CoreSpans` (`Cutscene`, `NpcChat`, `Fight`, `Map`), all 58 `CoreEventNames` + `SdkEvents`, all 28 `StandardAttributes`, 44 new zero-allocation `CoreEventSender` helpers, and automatic Rule 19 SDK lifecycle events (`app_backgrounded`, `app_foregrounded`, `app_quit`).
  - **Four Window Rules (Decision 191 / W0-11), Always-On `sensor_us` Clock (Decision 196), `app_version` Enforcement (Decision 162) & `new_session_after_s = 300` Default (Decision 193).**

### Changed
- Renamed `CoreEventSender.Purchase` parameter `price` -> `amount` and wire field key to `"amount"` per Decision 178, and updated `SessionSettings.DefaultNewSessionAfterS` from `1800` to `300`.

## [1.2.1] - 2026-11-30

### Fixed
- Fixed real-device Android and iOS `Touchscreen` event capture in `UnityInputSystemTouchSource` for 36-byte native `'TOUC'` `StateEvent`s, multi-touch `'TOUC'` events, full-device `'TSCR'` `StateEvent`s, and `DeltaStateEvent`s while keeping `allowUnsafeCode: false`.
- Synced `_touchAggregator.TouchMode` dynamically from `_touchSource.CurrentTouchMode` while keeping the SDK strictly read-only on `InputSystem.settings`.

## [1.2.0] - 2026-11-27

### Added
- Central `ScriptableObject` config, pure-C# configuration, `Staging` / `Production` Control Plane routing (`https://control-plane.affectstack-stage.com` vs `https://control-plane.affectstack.com` -> `/routes/asparagus/sessions/start`), zero-argument `StartSession()`, and environment-scoped `CollectionHistory` persistence.

## [1.1.0] - 2026-11-27

### Added
- Contract v6 & v7 compliance (`CoreSpans.Banner`, `CollectionHistory` persistence, `SessionStartResponse.SettingsLabel`) and removed obsolete `defaults.json` copies per Decision 159.

## [1.0.0] - 2026-11-27

### Added
- Initial Schema v3 Protobuf & Session JSON wire codecs, monotonic `SessionClock`, `StateTracker`, `EventAndSpanTracker`, zero-GC delta/`Hold` encoders, native Android & iOS ring-buffer sensor plugins, proactive W8-26 bounds splitting, off-main-thread background worker, write-before-upload `DiskBatchQueue`, full HTTP retry transport, IL2CPP `link.xml`, and EditMode NUnit test suite.
