# Asparagus Unity SDK (`com.nx10.asparagus`)

High-frequency native motion, event-stream touch, game event, span, state telemetry, and on-device `.sentis` ad propensity inference SDK for the Asparagus data stack (`asparagus-contract-v9`, Schema v3).

- **Zero mandatory external dependencies:** Pure C# (`netstandard2.1`) + built-in Unity modules + self-compiling Android (`.java`) and iOS (`.mm`) native ring-buffer sensor plugins. On-device `.sentis` inference binds dynamically to `com.unity.ai.inference` (`Unity.InferenceEngine`) or `com.unity.sentis` (`Unity.Sentis`) when installed in the host project.
- **Zero-friction Editor setup & central config:** Auto-creates **`Assets/NX10/Resources/AsparagusConfig.asset`** (or losslessly migrates a legacy `Assets/Resources/AsparagusConfig.asset`) on Editor load. Edit keys, 3-target routing, and developer logging in the branded UI Toolkit window (**Tools -> Asparagus SDK -> Configuration** or **Window -> Asparagus SDK -> Configuration**) with built-in `.gitignore` secret protection and live Staging/Production key testing, then call `AsparagusSDK.StartSession()` with zero arguments.
- **3-context Staging vs Production routing:** Independently route **Unity Editor**, **Development Builds**, and **Release Builds** between Staging (`https://control-plane.affectstack-stage.com`) and Production (`https://control-plane.affectstack.com`), with environment-isolated `CollectionHistory` and Decision 209 model feature stores.
- **Ergonomic Event Standard v8, Lifecycle Handles & Fluent State:** All **58** core events (55 game-sent helpers on `AsparagusSDK.SendCoreEvent` + 3 automatic SDK lifecycle events `app_backgrounded`, `app_foregrounded`, `app_quit`), **14** core spans (`CoreSpans`), **28** standard attributes (`StandardAttributes`), open-ended preset structs (`AsparagusView`, `AsparagusAdType`, `AsparagusOfferType`, `AsparagusOfferTrigger`, `AsparagusOfferHideReason`, `AsparagusLevelSuccessTrigger`, `AsparagusLevelFailTrigger`), zero-alloc lifecycle handles (`StartAd`, `StartBannerAd`, `ShowRewardedOffer`, `StartLevel`), and zero-alloc fluent state batching (`AsparagusSDK.SetAttributes(b => ...)` / `AsparagusSDK.State`).
- **On-device ad propensity inference (`AsparagusSDK.GetAdPropensity()` / `ShouldShowAd()`):** Non-blocking advance `.sentis` download, URL-keyed disk caching, persistent Decision 209 five-feature store (including killed-app recovery), and a 3-state fault-contained answer (`NotPermitted`, `NotYetDownloaded`, `Ready`).
- **Input plug-and-play & total fault containment:** Supports both Unity Input System (`com.unity.inputsystem`, linked optionally by GUID) and Legacy Input Manager (`ENABLE_LEGACY_INPUT_MANAGER`), non-throwing boundaries, off-main-thread Protobuf + GZip + disk persistence (`AsparagusWorker`), quantized delta + `Hold` folding, Four Window Rules (Decision 191), always-on `sensor_us` clock (Decision 196), and strict W8-26 bounds splitting.

## Installation (Unity Package Manager)

### Option 1: Unity Package Manager UI
1. Open **Window -> Package Manager**.
2. Click **`+` -> Add package from git URL...**
3. Enter:
   ```text
   https://github.com/nx10-devs/unity_sdk_asparagus.git#v1.4.0
   ```

### Option 2: `Packages/manifest.json`
```json
{
  "dependencies": {
    "com.nx10.asparagus": "https://github.com/nx10-devs/unity_sdk_asparagus.git#v1.4.0"
  }
}
```

> **Optional On-Device Inference Package:** When `inference_ad_propensity` is enabled in the Control Plane for your deployment, install Unity's **`com.unity.ai.inference`** (Unity 6) or **`com.unity.sentis`** package in your host Unity project so the SDK can load and run downloaded `.sentis` models on CPU. If neither package is installed, `AsparagusSDK.GetAdPropensity()` stays fault-contained and returns `AdPropensityStatus.NotYetDownloaded` (never throws).

## Configuration (`Tools -> Asparagus SDK -> Configuration`)

1. When the package loads in Unity, `Assets/NX10/Resources/AsparagusConfig.asset` is created automatically (or losslessly moved from legacy `Assets/Resources/AsparagusConfig.asset`).
2. Open **Tools -> Asparagus SDK -> Configuration** (or **Window -> Asparagus SDK -> Configuration**).
3. If your `.gitignore` does not ignore `**/AsparagusConfig.asset`, click the 1-click **Add `**/AsparagusConfig.asset` to `.gitignore`** banner button so deployment keys are never committed.
4. Enter your **Staging Key** and **Production Key** (masked by default; or supply `ASPARAGUS_STAGING_API_KEY`, `ASPARAGUS_PRODUCTION_API_KEY`, or `ASPARAGUS_API_KEY` via environment variables).
5. Configure **Environment Mode** and per-target routing:

| Environment Mode | Unity Editor | Development Builds | Release Builds | Control Plane Base URL |
| --- | --- | --- | --- | --- |
| `Automatic` (default) | Configurable (default: Staging) | Configurable (default: Staging) | Configurable (default: Production) | Switches per build context |
| `Staging` | Staging | Staging | Staging | `https://control-plane.affectstack-stage.com` |
| `Production` | Production | Production | Production | `https://control-plane.affectstack.com` |

6. Click **Test Staging Key** or **Test Production Key** to verify connectivity against `POST /routes/asparagus/sessions/start` directly from the Editor, then click **Save Changes**.

## Quickstart

```csharp
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;

// Start a session using Assets/NX10/Resources/AsparagusConfig.asset (zero arguments!)
// Optional callback reports Succeeded / IsCollecting / StatusCode / Environment.
AsparagusSDK.StartSession(result =>
{
    if (result.Succeeded && !result.IsCollecting)
    {
        // Key accepted by Control Plane, but collection is disabled for this session/device.
    }
});

// Zero-alloc fluent state batching (all 28 StandardAttributes supported)
AsparagusSDK.SetAttributes(s => s
    .SetGameLevel("1")
    .SetBalance("coins", 500)
    .SetPlayerLevel(3));

// Stateful lifecycle handles with smart presets & automatic duration measurement
AsparagusLevelHandle level = AsparagusSDK.StartLevel("1", attemptNumber: 1, difficulty: 0.5);
level.Succeed(score: 1250, trigger: AsparagusLevelSuccessTrigger.ObjectiveMet);

// Evaluate on-device ad propensity (non-blocking, zero network calls)
if (AsparagusSDK.ShouldShowAd(cutoff: 0.5))
{
    AsparagusAdHandle ad = AsparagusSDK.StartAd(AsparagusAdType.Interstitial, placement: "level_end");
    ad.Finish(completed: true);
}

// Track a rewarded-offer lifecycle with smart presets
AsparagusOfferHandle offer = AsparagusSDK.ShowRewardedOffer(
    AsparagusOfferType.ExtraLife,
    amount: 1,
    trigger: AsparagusOfferTrigger.RevivePlayer);
offer.Hide(AsparagusOfferHideReason.Accepted);

// Record an IAP purchase core event
AsparagusSDK.SendCoreEvent.Purchase(
    "starter_pack",
    amount: 4.99,
    currency: "USD",
    outcome: Outcomes.Converted,
    entryPoint: "permanent_shop");

// Typed GDPR / privacy compliance requests
AsparagusSDK.PersonalDataRequested(dryRun: false, (ok, statusCode, requestUrl) => { });
AsparagusSDK.PersonalDataDeletionRequested(dryRun: false, (ok, statusCode) => { });

// Pause or stop telemetry cleanly at any time
AsparagusSDK.SetTouchPaused(true);
AsparagusSDK.StopTelemetry();
AsparagusSDK.StartTelemetry();
AsparagusSDK.StopSession();
```

## Optional Sample Harness

To try an interactive runtime test panel (config-backed Staging/Production switching, core event / interstitial ad / `GetAdPropensity()` buttons, 1s desktop motion+swipe simulator, live status dashboard with `ActiveEnvironment`, `ControlPlaneBaseUrl`, `HasActiveSession`, `HasBatchEndpoint`, `SettingsLabel`, `CollectionHistory`, and on-device ad propensity status + 5 features, and `.binpb` / `.binpb.gz` offline export):

1. Open **Window -> Package Manager -> Asparagus SDK -> Samples -> Stage Test & Diagnostics Harness -> Import**.
2. Configure keys via **Tools -> Asparagus SDK -> Configuration**.
3. Add `AsparagusStageTestPanel` to any GameObject in your scene and press **Play**.
