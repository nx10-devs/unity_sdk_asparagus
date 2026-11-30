# Asparagus Unity SDK (`com.nx10.asparagus`)

High-frequency native motion, event-stream touch, game event, span, state telemetry, and on-device `.sentis` ad propensity inference SDK for the Asparagus data stack (`asparagus-contract-v9`, Schema v3).

- **Zero mandatory external dependencies:** Pure C# (`netstandard2.1`) + built-in Unity modules + self-compiling Android (`.java`) and iOS (`.mm`) native ring-buffer sensor plugins. On-device `.sentis` inference binds dynamically to `com.unity.ai.inference` (`Unity.InferenceEngine`) or `com.unity.sentis` (`Unity.Sentis`) when installed in the host project.
- **Zero-argument session start & central config:** Configure both Staging and Production API keys once in `Assets/Resources/AsparagusConfig.asset` via **Tools -> Asparagus SDK -> Edit Configuration** and call `AsparagusSDK.StartSession()` — lazily bootstraps its hidden `DontDestroyOnLoad` host (`[AsparagusSDK]`) with zero scene/prefab wiring.
- **Automatic Staging vs Production routing:** Switches cleanly between Staging (`https://control-plane.affectstack-stage.com`) and Production (`https://control-plane.affectstack.com`) and isolates `CollectionHistory` and on-device model features per environment.
- **Full Event Standard v8 & Rule 19 lifecycle events:** All **58** core events (55 game-sent strongly-typed helpers on `AsparagusSDK.SendCoreEvent` + 3 automatic SDK lifecycle events `app_backgrounded`, `app_foregrounded`, `app_quit`), **14** core spans (`CoreSpans`), and **28** standard attributes (`StandardAttributes`).
- **On-device ad propensity inference (`AsparagusSDK.GetAdPropensity()`):** Non-blocking advance `.sentis` download, URL-keyed disk caching, persistent Decision 209 five-feature store (including killed-app recovery), and a 3-state fault-contained answer (`NotPermitted`, `NotYetDownloaded`, `Ready`).
- **Input plug-and-play & total fault containment:** Supports both Unity Input System (`com.unity.inputsystem`, linked optionally by GUID) and Legacy Input Manager (`ENABLE_LEGACY_INPUT_MANAGER`), non-throwing boundaries, off-main-thread Protobuf + GZip + disk persistence (`AsparagusWorker`), quantized delta + `Hold` folding, Four Window Rules (Decision 191), always-on `sensor_us` clock (Decision 196), and strict W8-26 bounds splitting.

## Installation (Unity Package Manager)

### Option 1: Unity Package Manager UI
1. Open **Window -> Package Manager**.
2. Click **`+` -> Add package from git URL...**
3. Enter:
   ```text
   https://github.com/nx10-devs/unity_sdk_asparagus.git#v1.3.0
   ```

### Option 2: `Packages/manifest.json`
```json
{
  "dependencies": {
    "com.nx10.asparagus": "https://github.com/nx10-devs/unity_sdk_asparagus.git#v1.3.0"
  }
}
```

> **Optional On-Device Inference Package:** When `inference_ad_propensity` is enabled in the Control Plane for your deployment, install Unity's **`com.unity.ai.inference`** (Unity 6) or **`com.unity.sentis`** package in your host Unity project so the SDK can load and run downloaded `.sentis` models on CPU. If neither package is installed, `AsparagusSDK.GetAdPropensity()` stays fault-contained and returns `AdPropensityStatus.NotYetDownloaded` (never throws).

## Configuration (`Tools -> Asparagus SDK -> Edit Configuration`)

1. In Unity, click **Tools -> Asparagus SDK -> Edit Configuration**. This creates and selects `Assets/Resources/AsparagusConfig.asset`.
2. Enter your **Staging Api Key** and **Production Api Key** (or supply `ASPARAGUS_STAGING_API_KEY`, `ASPARAGUS_PRODUCTION_API_KEY`, or `ASPARAGUS_API_KEY` via environment variables). Never commit real secrets to public Git repositories.
3. Choose **Environment Mode**:

| Environment Mode | Unity Editor & Development Builds | Release Player Builds | Control Plane Base URL |
| --- | --- | --- | --- |
| `Automatic` (default) | Staging | Production | Switches automatically |
| `Staging` | Staging | Staging | `https://control-plane.affectstack-stage.com` |
| `Production` | Production | Production | `https://control-plane.affectstack.com` |

Session start route: `POST /routes/asparagus/sessions/start`.

## Quickstart

```csharp
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;

// Start a session using Assets/Resources/AsparagusConfig.asset (zero arguments!)
AsparagusSDK.StartSession();

// Send strongly-typed core events & spans (55 game-sent helpers across 14 spans;
// app_backgrounded, app_foregrounded, and app_quit are sent automatically by the SDK)
AsparagusSDK.SendCoreEvent.LevelStarted("1", attemptNumber: 1, difficulty: 0.5);
AsparagusSDK.SetAttribute(StandardAttributes.GameLevel, "1");
AsparagusSDK.SetAttribute(StandardAttributes.BalanceKey("coins"), 500);
AsparagusSDK.SendCoreEvent.LevelSucceeded("1", score: 1250, duration: 42.5, trigger: "goal_reached");
AsparagusSDK.SendCoreEvent.PopupShown("in_game_purchase", "level_end");
AsparagusSDK.SendCoreEvent.PopupClosed("in_game_purchase", "level_end");

// Evaluate on-device ad propensity (non-blocking, zero network calls, 3-state answer)
AdPropensityResult propensity = AsparagusSDK.GetAdPropensity();
if (propensity.Status == AdPropensityStatus.Ready && propensity.IsAboveCutoff(0.5))
{
    // Good moment to show an ad
}

// Pause or stop telemetry cleanly at any time
AsparagusSDK.SetTouchPaused(true);
AsparagusSDK.StopTelemetry();
AsparagusSDK.StartTelemetry();
AsparagusSDK.StopSession();
```

## Optional Sample Harness

To try an interactive runtime test panel (config-backed Staging/Production switching, core event / interstitial ad / `GetAdPropensity()` buttons, 1s desktop motion+swipe simulator, live status dashboard with `ActiveEnvironment`, `ControlPlaneBaseUrl`, `SettingsLabel`, `CollectionHistory`, and on-device ad propensity status + 5 features, and `.binpb` / `.binpb.gz` offline export):

1. Open **Window -> Package Manager -> Asparagus SDK -> Samples -> Stage Test & Diagnostics Harness -> Import**.
2. Configure keys via **Tools -> Asparagus SDK -> Edit Configuration**.
3. Add `AsparagusStageTestPanel` to any GameObject in your scene and press **Play**.
