# NX10 Unity SDK (`com.nx10.unity-sdk`)

High-frequency native motion, event-stream touch, game event, span, state telemetry, and on-device `.sentis` ad propensity inference SDK for the NX10 platform (Schema v3).

- **Zero mandatory external dependencies:** Pure C# (`netstandard2.1`) + built-in Unity modules + self-compiling Android (`.java`) and iOS (`.mm`) native ring-buffer sensor plugins. On-device `.sentis` inference binds dynamically to `com.unity.ai.inference` (`Unity.InferenceEngine`) or `com.unity.sentis` (`Unity.Sentis`) when installed in the host project.
- **Zero-friction Editor setup & central config:** Auto-creates **`Assets/NX10/Resources/NX10Config.asset`** (or losslessly migrates a legacy config asset) on Editor load. Edit keys, 3-target routing, and developer logging in the branded UI Toolkit window (**Tools -> NX10 SDK -> Configuration** or **Window -> NX10 SDK -> Configuration**) with built-in `.gitignore` secret protection and live Staging/Production key testing, then call `NX10SDK.StartSession()` with zero arguments.
- **3-context Staging vs Production routing:** Independently route **Unity Editor**, **Development Builds**, and **Release Builds** between Staging (`https://control-plane.affectstack-stage.com`) and Production (`https://control-plane.affectstack.com`), with environment-isolated `CollectionHistory` and Decision 209 model feature stores.
- **Ergonomic Event Standard v8, Lifecycle Handles & Fluent State:** All **58** core events (55 game-sent helpers on `NX10SDK.SendCoreEvent` + 3 automatic SDK lifecycle events `app_backgrounded`, `app_foregrounded`, `app_quit`), **14** core spans (`CoreSpans`), **28** standard attributes (`StandardAttributes`), open-ended preset structs (`NX10View`, `NX10AdType`, `NX10OfferType`, `NX10OfferTrigger`, `NX10OfferHideReason`, `NX10LevelSuccessTrigger`, `NX10LevelFailTrigger`), zero-alloc lifecycle handles (`StartAd`, `StartBannerAd`, `ShowRewardedOffer`, `StartLevel`), and zero-alloc fluent state batching (`NX10SDK.SetAttributes(b => ...)` / `NX10SDK.State`).
- **On-device ad propensity inference (`NX10SDK.GetAdPropensity()` / `ShouldShowAd()`):** Non-blocking advance `.sentis` download, URL-keyed disk caching, persistent Decision 209 five-feature store (including killed-app recovery), and a 3-state fault-contained answer (`NotPermitted`, `NotYetDownloaded`, `Ready`).
- **Input plug-and-play & total fault containment:** Supports both Unity Input System (`com.unity.inputsystem`, linked optionally by GUID) and Legacy Input Manager (`ENABLE_LEGACY_INPUT_MANAGER`), non-throwing boundaries, off-main-thread Protobuf + GZip + disk persistence (`NX10Worker`), quantized delta + `Hold` folding, Four Window Rules (Decision 191), always-on `sensor_us` clock (Decision 196), and strict W8-26 bounds splitting.

## Installation (Unity Package Manager)

### Option 1: Unity Package Manager UI
1. Open **Window -> Package Manager**.
2. Click **`+` -> Add package from git URL...**
3. Enter:
   ```text
   https://github.com/nx10-devs/unity_sdk_asparagus.git#v2.1.1
   ```

### Option 2: `Packages/manifest.json`
```json
{
  "dependencies": {
    "com.nx10.unity-sdk": "https://github.com/nx10-devs/unity_sdk_asparagus.git#v2.1.1"
  }
}
```

> **Optional On-Device Inference Package:** When `inference_ad_propensity` is enabled in the Control Plane for your deployment, install Unity's **`com.unity.ai.inference`** (Unity 6) or **`com.unity.sentis`** package in your host Unity project so the SDK can load and run downloaded `.sentis` models on CPU. If neither package is installed, `NX10SDK.GetAdPropensity()` stays fault-contained and returns `AdPropensityStatus.NotYetDownloaded` (never throws).

## Configuration (`Tools -> NX10 SDK -> Configuration`)

1. When the package loads in Unity, `Assets/NX10/Resources/NX10Config.asset` is created automatically (or losslessly moved from a legacy config asset).
2. Open **Tools -> NX10 SDK -> Configuration** (or **Window -> NX10 SDK -> Configuration**).
3. If your `.gitignore` does not ignore `**/NX10Config.asset`, click the 1-click **Add `**/NX10Config.asset` to `.gitignore`** banner button so deployment keys are never committed.
4. Enter your **Staging Key** and **Production Key** (masked by default; or supply `NX10_STAGING_API_KEY`, `NX10_PRODUCTION_API_KEY`, or `NX10_API_KEY` via environment variables).
5. Configure **Environment Mode** and per-target routing:

| Environment Mode | Unity Editor | Development Builds | Release Builds | Control Plane Base URL |
| --- | --- | --- | --- | --- |
| `Automatic` (default) | Configurable (default: Staging) | Configurable (default: Staging) | Configurable (default: Production) | Switches per build context |
| `Staging` | Staging | Staging | Staging | `https://control-plane.affectstack-stage.com` |
| `Production` | Production | Production | Production | `https://control-plane.affectstack.com` |

6. Click **Test Staging Key** or **Test Production Key** to verify connectivity against `POST /routes/asparagus/sessions/start` directly from the Editor, then click **Save Changes**.

## CI / CD & Build Machines

`NX10BuildKeyInjector` (`IPreprocessBuildWithReport` / `IPostprocessBuildWithReport`) automatically bakes CI keys into `Assets/NX10/Resources/NX10Config.asset` before Unity packages `Resources/` into Android (`.apk` / `.aab`), iOS (Xcode / `.ipa`), or desktop builds, and restores the working tree cleanly post-build (with automatic crash/abort recovery via `Temp/NX10BuildKeyInjector/`). Both team workflows work out of the box:

- **Workflow 1 — Private Repository (Commit `NX10Config.asset`):**
  - Commit `Assets/NX10/Resources/NX10Config.asset` with your keys (or commit it with blank keys to share routing/logging settings across the team while keeping keys out of Git). Click **Dismiss (Keep in Git)** on the `Source Control & CI Build Machines` banner in **Tools -> NX10 SDK -> Configuration**.
- **Workflow 2 — `.gitignore` `NX10Config.asset` + CI Injection (Recommended for Open/Multi-Team Repos):**
  - Add `**/NX10Config.asset` and `**/NX10Config.asset.meta` to `.gitignore` (1-click in **Tools -> NX10 SDK -> Configuration**).
  - Configure secret environment variables on your build machine (Unity Cloud Build / Build Automation, GitHub Actions, GitLab CI, Jenkins, TeamCity):
    - `NX10_STAGING_API_KEY`
    - `NX10_PRODUCTION_API_KEY`
    - `NX10_API_KEY` (optional fallback if the target slot is blank)
    - `NX10_ENVIRONMENT_MODE` (optional: `Automatic`, `Staging`, or `Production`)
  - Or pass Unity CLI arguments (which take precedence over environment variables and support both `-flag value` and `-flag=value`):
    - `-nx10StagingKey <key>` (alias `-nx10StagingApiKey`)
    - `-nx10ProductionKey <key>` (alias `-nx10ProductionApiKey`)
    - `-nx10ApiKey <key>`
    - `-nx10EnvironmentMode <Automatic|Staging|Production>`
  - Headless `-batchmode` startup skips auto-creating an empty config asset, `OnPreprocessBuild` injects the resolved keys before packaging, and `OnPostprocessBuild` restores the exact pre-build `.asset` bytes (or deletes the temporary file/folders) so `git status` remains clean.

## Quickstart

```csharp
using NX10;
using NX10.Contracts;

// Start a session using Assets/NX10/Resources/NX10Config.asset (zero arguments!)
// Optional callback reports Succeeded / IsCollecting / StatusCode / Environment.
NX10SDK.StartSession(result =>
{
    if (result.Succeeded && !result.IsCollecting)
    {
        // Key accepted by Control Plane, but collection is disabled for this session/device.
    }
});

// Zero-alloc fluent state batching (all 28 StandardAttributes supported)
NX10SDK.SetAttributes(s => s
    .SetGameLevel("1")
    .SetBalance("coins", 500)
    .SetPlayerLevel(3));

// Stateful lifecycle handles with smart presets & automatic duration measurement
NX10LevelHandle level = NX10SDK.StartLevel("1", attemptNumber: 1, difficulty: 0.5);
level.Succeed(score: 1250, trigger: NX10LevelSuccessTrigger.ObjectiveMet);

// Evaluate on-device ad propensity (non-blocking, zero network calls)
if (NX10SDK.ShouldShowAd(cutoff: 0.5))
{
    NX10AdHandle ad = NX10SDK.StartAd(NX10AdType.Interstitial, placement: "level_end");
    ad.Finish(completed: true);
}

// Track a rewarded-offer lifecycle with smart presets
NX10OfferHandle offer = NX10SDK.ShowRewardedOffer(
    NX10OfferType.ExtraLife,
    amount: 1,
    trigger: NX10OfferTrigger.RevivePlayer);
offer.Hide(NX10OfferHideReason.Accepted);

// Record an IAP purchase core event
NX10SDK.SendCoreEvent.Purchase(
    "starter_pack",
    amount: 4.99,
    currency: "USD",
    outcome: Outcomes.Converted,
    entryPoint: "permanent_shop");

// Typed GDPR / privacy compliance requests
NX10SDK.PersonalDataRequested(dryRun: false, (ok, statusCode, requestUrl) => { });
NX10SDK.PersonalDataDeletionRequested(dryRun: false, (ok, statusCode) => { });

// Pause or stop telemetry cleanly at any time
NX10SDK.SetTouchPaused(true);
NX10SDK.StopTelemetry();
NX10SDK.StartTelemetry();
NX10SDK.StopSession();
```

## Optional Sample Harness

To try an interactive runtime test panel (config-backed Staging/Production switching, core event / interstitial ad / `GetAdPropensity()` buttons, 1s desktop motion+swipe simulator, live status dashboard with `ActiveEnvironment`, `ControlPlaneBaseUrl`, `HasActiveSession`, `HasBatchEndpoint`, `SettingsLabel`, `CollectionHistory`, and on-device ad propensity status + 5 features, and `.binpb` / `.binpb.gz` offline export):

1. Open **Window -> Package Manager -> NX10 Unity SDK -> Samples -> Stage Test & Diagnostics Harness -> Import**.
2. Configure keys via **Tools -> NX10 SDK -> Configuration**.
3. Add `NX10StageTestPanel` to any GameObject in your scene and press **Play**.
