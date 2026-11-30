using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Encoding;
using Asparagus.Sdk.Internal.Inference;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Runtime;
using Asparagus.Sdk.Internal.Storage;
using Asparagus.Sdk.Internal.Time;
using NUnit.Framework;

namespace Asparagus.Sdk.Tests
{
    [TestFixture]
    public sealed class Milestone17AdPropensityAndEndpointsTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "asparagus_m17_test_" + Guid.NewGuid().ToString("N"));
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

        // ====================================================================
        // 1. NamedEndpoint (field 14), inference_ad_propensity (field 28) & Compliance
        // ====================================================================

        [Test]
        public void NamedEndpointsAndInferenceSetting_ParseExactVersion_AndResolveComplianceUrls()
        {
            // 1a. Parse endpoints with "1" vs "01", unknown endpoints/fields, and inference_ad_propensity = true
            string jsonWithEndpoints = @"{
                ""status"": ""success"",
                ""data"": {
                    ""id_org"": ""org-1"",
                    ""id_deployment"": ""dep-1"",
                    ""id_source"": ""src-1"",
                    ""id_session"": ""ses-ep"",
                    ""token"": ""tok-ep"",
                    ""token_expires_utc_ms"": ""1794823260000"",
                    ""server_utc_ms"": ""1794736860000"",
                    ""batch_endpoint"": ""https://intake.stage/batches"",
                    ""access_request_endpoint"": ""https://legacy.stage/access"",
                    ""forget_request_endpoint"": ""https://legacy.stage/forget"",
                    ""endpoints"": [
                        { ""name"": ""access_request"", ""version"": ""01"", ""url"": ""https://wrong.stage/access01"" },
                        { ""name"": ""access_request"", ""version"": ""1"", ""url"": ""https://named.stage/access1"", ""extra_future"": [1, 2, 3] },
                        { ""name"": ""forget_request"", ""version"": ""1"", ""url"": ""https://named.stage/forget1"" },
                        { ""name"": ""ad_propensity_model"", ""version"": ""1"", ""url"": ""https://cdn.stage/models/m1.sentis"" },
                        { ""name"": ""future_endpoint"", ""version"": ""42"", ""url"": ""https://future.stage/x"" }
                    ],
                    ""settings"": {
                        ""version"": ""v9"",
                        ""inference_ad_propensity"": true
                    }
                }
            }";

            Assert.IsTrue(
                SessionJsonCodec.TryParseSessionStartResponse(jsonWithEndpoints, out SessionStartResponse resp, out _, out string parseErr),
                parseErr);
            Assert.IsTrue(resp.Settings.InferenceAdPropensity);
            Assert.AreEqual(5, resp.Endpoints.Count);

            Assert.IsTrue(resp.TryGetEndpointUrl(NamedEndpoint.AccessRequestName, NamedEndpoint.Version1, out string accUrl));
            Assert.AreEqual("https://named.stage/access1", accUrl);
            Assert.IsTrue(resp.TryGetEndpointUrl(NamedEndpoint.AccessRequestName, "01", out string accUrl01));
            Assert.AreEqual("https://wrong.stage/access01", accUrl01, "\"1\" and \"01\" must be distinct versions.");
            Assert.IsTrue(resp.TryGetEndpointUrl(NamedEndpoint.AdPropensityModelName, NamedEndpoint.Version1, out string modelUrl));
            Assert.AreEqual("https://cdn.stage/models/m1.sentis", modelUrl);
            Assert.IsFalse(resp.TryGetEndpointUrl(NamedEndpoint.AdPropensityModelName, "2", out _));

            // 1b. Default inference_ad_propensity is false when omitted
            string jsonOmitted = @"{
                ""status"": ""success"",
                ""data"": {
                    ""id_org"": ""org-1"",
                    ""id_deployment"": ""dep-1"",
                    ""id_source"": ""src-1"",
                    ""id_session"": ""ses-default"",
                    ""token"": ""tok-def"",
                    ""server_utc_ms"": ""1794736860000"",
                    ""settings"": { ""version"": ""v9"" }
                }
            }";
            Assert.IsTrue(
                SessionJsonCodec.TryParseSessionStartResponse(jsonOmitted, out SessionStartResponse defResp, out _, out string defErr),
                defErr);
            Assert.IsFalse(defResp.Settings.InferenceAdPropensity, "inference_ad_propensity must default to false.");

            // 1c. Compliance requests prefer NamedEndpoint ("access_request"/"forget_request", "1") and fall back to legacy fields
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            FakeModelRunner runner = new FakeModelRunner();

            using (AsparagusRuntime rt = CreateRuntime(clock, http, runner, autoLoad: false))
            {
                http.EnqueueJson(200L, jsonWithEndpoints);
                http.EnqueueResponse(200L, new byte[] { 1, 2, 3 }); // advance model GET
                rt.StartSession("https://control-plane.affectstack-stage.com", "key");

                bool accessOk = false;
                bool forgetOk = false;
                http.EnqueueJson(200L, "{}");
                rt.PersonalDataRequested("{\"user\":\"u1\"}", (ok, code) => accessOk = ok && code == 200L);
                http.EnqueueJson(200L, "{}");
                rt.PersonalDataDeletionRequested("{\"user\":\"u1\"}", (ok, code) => forgetOk = ok && code == 200L);

                Assert.IsTrue(accessOk);
                Assert.IsTrue(forgetOk);
                Assert.AreEqual("https://named.stage/access1", http.Calls[http.Calls.Count - 2].Spec.Url);
                Assert.AreEqual("https://named.stage/forget1", http.Calls[http.Calls.Count - 1].Spec.Url);

                // Fallback when endpoints array omits access_request / forget_request
                string jsonFallback = @"{
                    ""status"": ""success"",
                    ""data"": {
                        ""id_org"": ""org-1"",
                        ""id_deployment"": ""dep-1"",
                        ""id_source"": ""src-1"",
                        ""id_session"": ""ses-fb"",
                        ""token"": ""tok-fb"",
                        ""server_utc_ms"": ""1794736860000"",
                        ""access_request_endpoint"": ""https://legacy.stage/access"",
                        ""forget_request_endpoint"": ""https://legacy.stage/forget"",
                        ""endpoints"": []
                    }
                }";
                http.EnqueueJson(200L, jsonFallback);
                rt.StartSession("https://control-plane.affectstack-stage.com", "key");

                http.EnqueueJson(200L, "{}");
                rt.PersonalDataRequested("{}", (ok, code) => { });
                http.EnqueueJson(200L, "{}");
                rt.PersonalDataDeletionRequested("{}", (ok, code) => { });

                Assert.AreEqual("https://legacy.stage/access", http.Calls[http.Calls.Count - 2].Spec.Url);
                Assert.AreEqual("https://legacy.stage/forget", http.Calls[http.Calls.Count - 1].Spec.Url);
            }
        }

        // ====================================================================
        // 2. Decision 209: All 5 Worked Examples & Edge Cases (BUILDING_AN_SDK.md)
        // ====================================================================

        [Test]
        public void Decision209_AllFiveWorkedExamples_AndEdgeCases()
        {
            Dictionary<string, Value> interstitialFields = new Dictionary<string, Value>(StringComparer.Ordinal)
            {
                { "type", Value.FromText("interstitial") }
            };
            Dictionary<string, Value> rewardedFields = new Dictionary<string, Value>(StringComparer.Ordinal)
            {
                { "type", Value.FromText("rewarded") }
            };
            Dictionary<string, Value> capitalInterstitialFields = new Dictionary<string, Value>(StringComparer.Ordinal)
            {
                { "type", Value.FromText("Interstitial") }
            };

            // Example 1: New install -> (0, 0, 0, no value, no value)
            AdPropensityFeatureSnapshot snap = new AdPropensityFeatureSnapshot();
            AdPropensityFeatures ex1 = snap.ComputeFeatures();
            Assert.AreEqual(0L, ex1.InterstitialAdCount);
            Assert.AreEqual(0L, ex1.InterstitialQuitCount);
            Assert.AreEqual(0u, ex1.CompletedSessionCount);
            Assert.IsFalse(ex1.HasMedianActiveSeconds);
            Assert.IsFalse(ex1.HasMedianEventAddPerMinute);
            Assert.IsTrue(ex1.TryGetFeatureByName(AdPropensityFeatureNames.HistoricalMedianActiveSeconds, out bool hasSec1, out double valSec1));
            Assert.IsFalse(hasSec1, "Absent median must report hasValue = false, never 0.");
            Assert.IsTrue(double.IsNaN(valSec1));
            Assert.IsTrue(ex1.TryGetFeatureByName("historical-median-event-add-per-minute", out bool hasEv1, out double valEv1));
            Assert.IsFalse(hasEv1, "Hyphenated absent median must report hasValue = false, never 0.");
            Assert.IsTrue(double.IsNaN(valEv1));

            // Example 2: 120s of collection and 4 events (including 1 started + ended interstitial) -> (1, 0, 1, 120, 2)
            snap.HasUnfinishedSession = true;
            snap.OnGameEvent(CoreEventNames.AdStarted, interstitialFields);
            snap.OnGameEvent(CoreEventNames.AdFinished, interstitialFields);
            snap.OnGameEvent("custom_1", null);
            snap.OnGameEvent("custom_2", null);
            snap.FoldSession(120UL, snap.RunningGameEventCount);

            AdPropensityFeatures ex2 = snap.ComputeFeatures();
            Assert.AreEqual(1L, ex2.InterstitialAdCount);
            Assert.AreEqual(0L, ex2.InterstitialQuitCount);
            Assert.AreEqual(1u, ex2.CompletedSessionCount);
            Assert.IsTrue(ex2.HasMedianActiveSeconds);
            Assert.AreEqual(120.0, ex2.HistoricalMedianActiveSeconds, 1e-12);
            Assert.IsTrue(ex2.HasMedianEventAddPerMinute);
            Assert.AreEqual(2.0, ex2.HistoricalMedianEventAddPerMinute, 1e-12);

            // Example 3: 60s and 1 event (started-only interstitial)
            snap.HasUnfinishedSession = true;
            snap.OnGameEvent(CoreEventNames.AdStarted, interstitialFields);

            // While running, after event: (2, 1, 1, 120, 2)
            AdPropensityFeatures ex3Running = snap.ComputeFeatures();
            Assert.AreEqual(2L, ex3Running.InterstitialAdCount);
            Assert.AreEqual(1L, ex3Running.InterstitialQuitCount);
            Assert.AreEqual(1u, ex3Running.CompletedSessionCount);
            Assert.AreEqual(120.0, ex3Running.HistoricalMedianActiveSeconds, 1e-12);
            Assert.AreEqual(2.0, ex3Running.HistoricalMedianEventAddPerMinute, 1e-12);

            // After session ends: (2, 1, 2, 90, 1.5)
            snap.FoldSession(60UL, snap.RunningGameEventCount);
            AdPropensityFeatures ex3Over = snap.ComputeFeatures();
            Assert.AreEqual(2L, ex3Over.InterstitialAdCount);
            Assert.AreEqual(1L, ex3Over.InterstitialQuitCount);
            Assert.AreEqual(2u, ex3Over.CompletedSessionCount);
            Assert.AreEqual(90.0, ex3Over.HistoricalMedianActiveSeconds, 1e-12);
            Assert.AreEqual(1.5, ex3Over.HistoricalMedianEventAddPerMinute, 1e-12);

            // Example 4: 0s collection and 2 rewarded ad events -> (2, 1, 3, 90, 1.5)
            snap.HasUnfinishedSession = true;
            snap.OnGameEvent(CoreEventNames.AdStarted, rewardedFields);
            snap.OnGameEvent(CoreEventNames.AdFinished, rewardedFields);
            snap.FoldSession(0UL, snap.RunningGameEventCount);
            AdPropensityFeatures ex4 = snap.ComputeFeatures();
            Assert.AreEqual(2L, ex4.InterstitialAdCount);
            Assert.AreEqual(1L, ex4.InterstitialQuitCount);
            Assert.AreEqual(3u, ex4.CompletedSessionCount);
            Assert.AreEqual(90.0, ex4.HistoricalMedianActiveSeconds, 1e-12);
            Assert.AreEqual(1.5, ex4.HistoricalMedianEventAddPerMinute, 1e-12);

            // Example 5: 21 sessions (1 event each) with exact sequence from BUILDING_AN_SDK.md line 202
            ulong[] seq21 = { 5, 10, 12, 15, 20, 24, 30, 40, 48, 60, 80, 96, 120, 150, 160, 200, 240, 300, 400, 480, 600 };
            AdPropensityFeatureSnapshot snap21 = new AdPropensityFeatureSnapshot();
            for (int i = 0; i < 20; i++)
            {
                snap21.FoldSession(seq21[i], 1UL);
            }
            AdPropensityFeatures after20 = snap21.ComputeFeatures();
            Assert.AreEqual(20u, after20.CompletedSessionCount);
            Assert.AreEqual(70.0, after20.HistoricalMedianActiveSeconds, 1e-12);
            Assert.AreEqual(0.875, after20.HistoricalMedianEventAddPerMinute, 1e-12);

            snap21.FoldSession(seq21[20], 1UL);
            AdPropensityFeatures after21 = snap21.ComputeFeatures();
            Assert.AreEqual(21u, after21.CompletedSessionCount);
            Assert.AreEqual(88.0, after21.HistoricalMedianActiveSeconds, 1e-12);
            Assert.AreEqual(0.6875, after21.HistoricalMedianEventAddPerMinute, 1e-12);

            // Edge cases: negative quit count (no floor), double finish, capital "Interstitial" ignored,
            // and 0-event session adding to ActiveSeconds only (independent lists).
            AdPropensityFeatureSnapshot edge = new AdPropensityFeatureSnapshot();
            edge.OnGameEvent(CoreEventNames.AdFinished, interstitialFields);
            Assert.AreEqual(-1L, edge.ComputeFeatures().InterstitialQuitCount);
            edge.OnGameEvent(CoreEventNames.AdFinished, interstitialFields);
            Assert.AreEqual(-2L, edge.ComputeFeatures().InterstitialQuitCount);
            edge.OnGameEvent(CoreEventNames.AdStarted, capitalInterstitialFields);
            edge.OnGameEvent(CoreEventNames.AdStarted, null);
            Assert.AreEqual(0L, edge.ComputeFeatures().InterstitialAdCount);
            Assert.AreEqual(-2L, edge.ComputeFeatures().InterstitialQuitCount);
            Assert.AreEqual(4UL, edge.RunningGameEventCount);

            AdPropensityFeatureSnapshot ind = new AdPropensityFeatureSnapshot();
            ind.FoldSession(100UL, 0UL); // seconds added, event rate NOT added
            AdPropensityFeatures indFeat = ind.ComputeFeatures();
            Assert.AreEqual(1u, indFeat.CompletedSessionCount);
            Assert.IsTrue(indFeat.HasMedianActiveSeconds);
            Assert.AreEqual(100.0, indFeat.HistoricalMedianActiveSeconds, 1e-12);
            Assert.IsFalse(indFeat.HasMedianEventAddPerMinute);
        }

        // ====================================================================
        // 3. Decision 209 End-to-End Runtime: Rule 19 Exclusion, Env Isolation & Killed-App Recovery
        // ====================================================================

        [Test]
        public void Decision209_Runtime_ExcludesSdkEvents_IsolatesEnvironments_AndRecoversKilledApp()
        {
            string storageDir = Path.Combine(_tempDir, "killed_app_store");
            Directory.CreateDirectory(storageDir);

            // Launch 1: Staging session with inference_ad_propensity=false (still tracked from session 1 on!).
            // Collect 120s across two 60s windows, send 4 game events (1 interstitial start+finish + 2 custom),
            // and trigger Rule 19 pause/resume (app_backgrounded + app_foregrounded must NOT count as game events!).
            FakeClock clock1 = new FakeClock();
            MockHttpTransport http1 = new MockHttpTransport();
            FakeModelRunner runner1 = new FakeModelRunner();
            AsparagusRuntime rt1 = CreateRuntime(clock1, http1, runner1, autoLoad: true, storageDir: storageDir);

            http1.EnqueueJson(200L, MakeSessionJson("ses-stage-1", clock1.WallUtcMs, batchLengthS: 60u, inferenceAdPropensity: false));
            rt1.StartSession("https://control-plane.affectstack-stage.com", "key-stage");

            rt1.SendCoreEvent.AdStarted("interstitial", id: "int-1");
            rt1.SendCoreEvent.AdFinished("interstitial", completed: true, id: "int-1");
            rt1.SendEvent("custom_a");
            rt1.SendEvent("custom_b");

            // Close window 1 at +60s via pause (emits Rule 19 app_backgrounded -> excluded!)
            clock1.AdvanceUs(60000000L);
            rt1.OnApplicationPause(true);
            http1.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
            rt1.Tick();

            // Short resume (emits Rule 19 app_foregrounded -> excluded!) + collect another 60s
            clock1.AdvanceUs(5000000L);
            rt1.OnApplicationPause(false);
            clock1.AdvanceUs(60000000L);
            Assert.IsTrue(rt1.ForceCloseCurrentWindow(CloseReason.WindowFull));
            http1.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
            rt1.Tick();

            // While running, completed count is still 0, interstitial counts are (1, 0)
            AdPropensityFeatures live = rt1.GetAdPropensityFeatures();
            Assert.AreEqual(1L, live.InterstitialAdCount);
            Assert.AreEqual(0L, live.InterstitialQuitCount);
            Assert.AreEqual(0u, live.CompletedSessionCount);
            Assert.IsFalse(live.HasMedianActiveSeconds);

            // Simulate OS kill: DO NOT call StopSession() or Shutdown() on rt1!
            // Launch 2: Fresh AsparagusRuntime reads asparagus_model_features_stage.dat on startup load
            // and automatically folds the killed session (120s, 4 game events -> 120.0s, 2.0 ev/min).
            FakeClock clock2 = new FakeClock();
            MockHttpTransport http2 = new MockHttpTransport();
            FakeModelRunner runner2 = new FakeModelRunner();
            using (AsparagusRuntime rt2 = CreateRuntime(clock2, http2, runner2, autoLoad: true, storageDir: storageDir))
            {
                rt2.Configure(new AsparagusConfiguration { EnvironmentMode = AsparagusEnvironmentMode.Staging });
                AdPropensityFeatures recovered = rt2.GetAdPropensityFeatures();
                Assert.AreEqual(1L, recovered.InterstitialAdCount);
                Assert.AreEqual(0L, recovered.InterstitialQuitCount);
                Assert.AreEqual(1u, recovered.CompletedSessionCount, "Killed session must fold on next app startup.");
                Assert.IsTrue(recovered.HasMedianActiveSeconds);
                Assert.AreEqual(120.0, recovered.HistoricalMedianActiveSeconds, 1e-12);
                Assert.IsTrue(recovered.HasMedianEventAddPerMinute);
                Assert.AreEqual(2.0, recovered.HistoricalMedianEventAddPerMinute, 1e-12, "Rule 19 SDK events must NOT inflate game-event count.");

                // Production environment on same device storage is completely isolated!
                rt2.Configure(new AsparagusConfiguration { EnvironmentMode = AsparagusEnvironmentMode.Production });
                AdPropensityFeatures prodFeat = rt2.GetAdPropensityFeatures();
                Assert.AreEqual(0L, prodFeat.InterstitialAdCount);
                Assert.AreEqual(0L, prodFeat.InterstitialQuitCount);
                Assert.AreEqual(0u, prodFeat.CompletedSessionCount);
                Assert.IsFalse(prodFeat.HasMedianActiveSeconds);
                Assert.IsFalse(prodFeat.HasMedianEventAddPerMinute);

                // Example 4 end-to-end: non-collecting session (empty batch_endpoint) with 2 rewarded ad events
                http2.EnqueueJson(200L, MakeSessionJson("ses-stage-nocollect", clock2.WallUtcMs, batchEndpoint: "", inferenceAdPropensity: false));
                rt2.StartSession("https://control-plane.affectstack-stage.com", "key-stage");
                rt2.SendCoreEvent.AdStarted("rewarded");
                rt2.SendCoreEvent.AdFinished("rewarded", completed: true);
                rt2.StopSession();

                AdPropensityFeatures afterNoCollect = rt2.GetAdPropensityFeatures();
                Assert.AreEqual(1L, afterNoCollect.InterstitialAdCount);
                Assert.AreEqual(0L, afterNoCollect.InterstitialQuitCount);
                Assert.AreEqual(2u, afterNoCollect.CompletedSessionCount);
                Assert.AreEqual(120.0, afterNoCollect.HistoricalMedianActiveSeconds, 1e-12);
                Assert.AreEqual(2.0, afterNoCollect.HistoricalMedianEventAddPerMinute, 1e-12);
            }
        }

        // ====================================================================
        // 4. Advance Fetch, Retry Backoff, URL-Keyed Cache & 3-State GetAdPropensity()
        // ====================================================================

        [Test]
        public void AdPropensity_AdvanceFetch_RetryBackoff_UrlKeyedCache_AndThreeStateResults()
        {
            string storageDir = Path.Combine(_tempDir, "model_cache_test");
            Directory.CreateDirectory(storageDir);
            string url1 = "https://cdn.stage/models/ad_propensity_v1.sentis";
            string url2 = "https://cdn.stage/models/ad_propensity_v2.sentis";
            byte[] modelBytes1 = new byte[] { 0x53, 0x45, 0x4E, 0x54, 0x01 };
            byte[] modelBytes2 = new byte[] { 0x53, 0x45, 0x4E, 0x54, 0x02 };

            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            FakeModelRunner runner = new FakeModelRunner { FixedScore = 0.72 };

            using (AsparagusRuntime rt = CreateRuntime(clock, http, runner, autoLoad: true, storageDir: storageDir))
            {
                // A. Before any session starts -> NotPermitted, 0 GET calls
                Assert.AreEqual(AdPropensityStatus.NotPermitted, rt.GetAdPropensity().Status);
                Assert.IsFalse(rt.GetAdPropensity().HasResult);
                Assert.AreEqual(0, http.CountGets());

                // B. Session with inference_ad_propensity=false AND endpoint present -> NotPermitted, 0 GET calls
                http.EnqueueJson(200L, MakeSessionJson("ses-off", clock.WallUtcMs, inferenceAdPropensity: false, modelUrl: url1));
                rt.StartSession("https://control-plane.affectstack-stage.com", "key");
                rt.Tick();
                Assert.AreEqual(AdPropensityStatus.NotPermitted, rt.GetAdPropensity().Status);
                Assert.AreEqual(0, http.CountGets());

                // C. Session with inference_ad_propensity=true and NO ad_propensity_model v1 entry -> NotYetDownloaded, 0 GET calls
                http.EnqueueJson(200L, MakeSessionJson("ses-no-ep", clock.WallUtcMs, inferenceAdPropensity: true, modelUrl: null));
                rt.StartSession("https://control-plane.affectstack-stage.com", "key");
                rt.Tick();
                Assert.AreEqual(AdPropensityStatus.NotYetDownloaded, rt.GetAdPropensity().Status);
                Assert.AreEqual(0, http.CountGets());

                // D. Session with inference_ad_propensity=true + url1 -> advance GET dispatched immediately!
                http.HoldNextGet = true;
                http.EnqueueJson(200L, MakeSessionJson("ses-on-1", clock.WallUtcMs, inferenceAdPropensity: true, modelUrl: url1));
                rt.StartSession("https://control-plane.affectstack-stage.com", "key");

                // Verify GET was dispatched BEFORE any GetAdPropensity() call
                Assert.AreEqual(1, http.CountGets(), "SDK must fetch model in advance on session start.");
                Assert.AreEqual(url1, http.LastGetUrl);
                Assert.AreEqual(AdPropensityStatus.NotYetDownloaded, rt.GetAdPropensity().Status, "While GET is in flight -> NotYetDownloaded.");

                // First GET fails with 503 -> stays NotYetDownloaded, waits retry backoff (2000ms with 0-jitter policy)
                http.CompleteHeldGet(new HttpResponseResult(503L, null, 0, 12u, "unavailable"));
                Assert.AreEqual(AdPropensityStatus.NotYetDownloaded, rt.GetAdPropensity().Status);

                clock.AdvanceUs(1500000L); // 1.5s < 2.0s retry wait -> must NOT retry yet
                rt.Tick();
                Assert.AreEqual(1, http.CountGets());

                // Advance past 2.0s retry wait -> retries GET url1 and succeeds with 200
                http.HoldNextGet = false;
                http.EnqueueResponse(200L, modelBytes1);
                clock.AdvanceUs(600000L); // total 2.1s >= 2.0s
                rt.Tick();
                Assert.AreEqual(2, http.CountGets());
                Assert.IsTrue(runner.IsModelLoaded);
                Assert.AreEqual(url1, runner.LoadedModelUrl);

                AdPropensityResult readyRes = rt.GetAdPropensity();
                Assert.AreEqual(AdPropensityStatus.Ready, readyRes.Status);
                Assert.IsTrue(readyRes.HasResult);
                Assert.AreEqual(0.72, readyRes.Score, 1e-12);
                Assert.IsTrue(readyRes.IsAboveCutoff(0.5));
                Assert.IsFalse(readyRes.IsAboveCutoff(0.9));
                // Verify absent medians were passed as HasMedian == false (never 0!)
                Assert.IsFalse(runner.LastFeatures.HasMedianActiveSeconds);
                Assert.IsFalse(runner.LastFeatures.HasMedianEventAddPerMinute);

                // E. Next session with switch OFF must return NotPermitted even though model is loaded & cached!
                http.EnqueueJson(200L, MakeSessionJson("ses-off-again", clock.WallUtcMs, inferenceAdPropensity: false, modelUrl: url1));
                rt.StartSession("https://control-plane.affectstack-stage.com", "key");
                Assert.AreEqual(AdPropensityStatus.NotPermitted, rt.GetAdPropensity().Status);
                Assert.AreEqual(2, http.CountGets());
            }

            // F. Second app launch on same storageDir with SAME url1 -> loads from disk cache with ZERO HTTP GETs!
            FakeClock clock2 = new FakeClock();
            MockHttpTransport http2 = new MockHttpTransport();
            FakeModelRunner runner2 = new FakeModelRunner { FixedScore = 0.81 };
            using (AsparagusRuntime rt2 = CreateRuntime(clock2, http2, runner2, autoLoad: true, storageDir: storageDir))
            {
                // Before session start in new app run -> NotPermitted even with cached file on disk!
                Assert.AreEqual(AdPropensityStatus.NotPermitted, rt2.GetAdPropensity().Status);

                http2.EnqueueJson(200L, MakeSessionJson("ses-cached", clock2.WallUtcMs, inferenceAdPropensity: true, modelUrl: url1));
                rt2.StartSession("https://control-plane.affectstack-stage.com", "key");
                rt2.Tick();

                Assert.AreEqual(0, http2.CountGets(), "Cached URL must load from disk with zero network GETs.");
                Assert.AreEqual(1, runner2.LoadCount);
                Assert.AreEqual(url1, runner2.LoadedModelUrl);
                AdPropensityResult cachedRes = rt2.GetAdPropensity();
                Assert.AreEqual(AdPropensityStatus.Ready, cachedRes.Status);
                Assert.AreEqual(0.81, cachedRes.Score, 1e-12);

                // G. Third session with NEW url2 -> unloads url1 immediately, fetches url2, and prunes url1 from cache!
                http2.HoldNextGet = true;
                http2.EnqueueJson(200L, MakeSessionJson("ses-url2", clock2.WallUtcMs, inferenceAdPropensity: true, modelUrl: url2));
                rt2.StartSession("https://control-plane.affectstack-stage.com", "key");

                Assert.AreEqual(1, runner2.UnloadCount, "Changing model URL must unload stale model immediately.");
                Assert.AreEqual(AdPropensityStatus.NotYetDownloaded, rt2.GetAdPropensity().Status);
                Assert.AreEqual(1, http2.CountGets());
                Assert.AreEqual(url2, http2.LastGetUrl);

                runner2.FixedScore = 0.35;
                http2.CompleteHeldGet(new HttpResponseResult(200L, modelBytes2, modelBytes2.Length, 10u));
                Assert.AreEqual(url2, runner2.LoadedModelUrl);
                AdPropensityResult url2Res = rt2.GetAdPropensity();
                Assert.AreEqual(AdPropensityStatus.Ready, url2Res.Status);
                Assert.AreEqual(0.35, url2Res.Score, 1e-12);
                Assert.IsFalse(url2Res.IsAboveCutoff(0.5));

                // Verify superseded url1 file was pruned from asparagus_models/
                AdPropensityModelCache cacheCheck = new AdPropensityModelCache(storageDir);
                Assert.IsFalse(cacheCheck.TryLoadCachedModel(url1, out _), "Superseded url1 must be pruned from disk cache.");
                Assert.IsTrue(cacheCheck.TryLoadCachedModel(url2, out byte[] persisted2));
                Assert.AreEqual(modelBytes2, persisted2);
            }
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        private AsparagusRuntime CreateRuntime(
            FakeClock clock,
            MockHttpTransport http,
            IAdPropensityModelRunner modelRunner,
            bool autoLoad,
            string storageDir = null)
        {
            return new AsparagusRuntime(new AsparagusRuntimeOptions
            {
                SdkVersion = new SdkVersion(1, 3, 0),
                StorageBaseDirectory = storageDir ?? _tempDir,
                ClockSource = clock,
                HttpTransport = http,
                MotionSource = new FakeMotionSource(),
                TouchSource = new FakeTouchSource(),
                ScreenInfoProvider = new FakeScreenProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RetryPolicy = new RetryBackoffPolicy(() => 0.0), // deterministic full backoff (no random halving)
                RunWorkerSynchronouslyForTests = true,
                AutoLoadDiskQueueOnStart = autoLoad,
                ModelRunner = modelRunner
            });
        }

        private static string MakeSessionJson(
            string sessionId,
            long serverUtcMs,
            uint batchLengthS = 60u,
            string batchEndpoint = "https://intake.stage/batches",
            bool inferenceAdPropensity = false,
            string modelUrl = null)
        {
            string endpointsJson = string.IsNullOrEmpty(modelUrl)
                ? "[]"
                : "[{\"name\":\"ad_propensity_model\",\"version\":\"1\",\"url\":\"" + modelUrl + "\"}]";

            return "{"
                + "\"status\":\"success\","
                + "\"data\":{"
                + "\"id_org\":\"org-m17\","
                + "\"id_deployment\":\"dep-m17\","
                + "\"id_source\":\"src-m17\","
                + "\"id_session\":\"" + sessionId + "\","
                + "\"token\":\"tok-" + sessionId + "\","
                + "\"token_expires_utc_ms\":\"" + (serverUtcMs + 86400000L).ToString(CultureInfo.InvariantCulture) + "\","
                + "\"server_utc_ms\":\"" + serverUtcMs.ToString(CultureInfo.InvariantCulture) + "\","
                + "\"batch_endpoint\":\"" + batchEndpoint + "\","
                + "\"endpoints\":" + endpointsJson + ","
                + "\"settings\":{"
                + "\"version\":\"v9\","
                + "\"batch_length_s\":" + batchLengthS.ToString(CultureInfo.InvariantCulture) + ","
                + "\"compress\":false,"
                + "\"retry_first_wait_ms\":2000,"
                + "\"retry_longest_wait_ms\":300000,"
                + "\"inference_ad_propensity\":" + (inferenceAdPropensity ? "true" : "false")
                + "}"
                + "}"
                + "}";
        }

        private sealed class FakeModelRunner : IAdPropensityModelRunner
        {
            public double FixedScore = 0.5;
            public bool IsModelLoaded { get; private set; }
            public string LoadedModelUrl { get; private set; } = string.Empty;
            public int LoadCount { get; private set; }
            public int UnloadCount { get; private set; }
            public AdPropensityFeatures LastFeatures { get; private set; }

            public bool TryLoadModel(string sourceUrl, byte[] modelBytes, out bool isBackendUnavailable, out string error)
            {
                isBackendUnavailable = false;
                error = null;
                if (string.IsNullOrEmpty(sourceUrl) || modelBytes == null || modelBytes.Length == 0)
                {
                    error = "invalid";
                    return false;
                }
                IsModelLoaded = true;
                LoadedModelUrl = sourceUrl;
                LoadCount++;
                return true;
            }

            public bool TryEvaluate(in AdPropensityFeatures features, out double score, out string error)
            {
                error = null;
                LastFeatures = features;
                score = FixedScore;
                return IsModelLoaded;
            }

            public void Unload()
            {
                if (IsModelLoaded) UnloadCount++;
                IsModelLoaded = false;
                LoadedModelUrl = string.Empty;
            }

            public void Dispose()
            {
                IsModelLoaded = false;
                LoadedModelUrl = string.Empty;
            }
        }

        private sealed class FakeClock : IClockSource
        {
            public long SteadyTimeUs { get; set; }
            public long UnityTimeUs { get; set; } = 100000L;
            public long WallUtcMs { get; set; } = 1794736860000L;
            public int UtcOffsetMinutes { get; set; }

            public void AdvanceUs(long deltaUs)
            {
                SteadyTimeUs += deltaUs;
                UnityTimeUs += deltaUs;
                WallUtcMs += deltaUs / 1000L;
            }

            public bool TryGetSensorTimeUs(out long sensorUs)
            {
                sensorUs = 5000000L + SteadyTimeUs;
                return true;
            }
        }

        private sealed class FakeMotionSource : IMotionCaptureSource
        {
            public CaptureSource SourceKind { get { return CaptureSource.NativeAndroid; } }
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
            public bool IsTouchPaused { get; private set; }
            public void StartCapture(SessionSettings settings) { IsRunning = true; }
            public void StopCapture() { IsRunning = false; }
            public void SetTouchPaused(bool paused) { IsTouchPaused = paused; }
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
                    HeightPx = 2400u,
                    DensityDpi = 420f,
                    Orientation = Orientation.Portrait,
                    Origin = CoordinateOrigin.BottomLeft
                };
            }
        }

        private sealed class FakeSystemStateProvider : ISystemStateProvider
        {
            public bool TryGetScreenBrightness(out double brightness01) { brightness01 = 0.5; return false; }
            public bool TryGetScreenLocked(out bool isLocked) { isLocked = false; return false; }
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
                    DeviceIdentifier = "dev-m17",
                    Platform = Platform.Android,
                    AppVersion = string.IsNullOrEmpty(appVersionOverride) ? "1.3.0" : appVersionOverride,
                    BuildNumber = buildNumberOverride ?? "1",
                    DeviceProperties = new DeviceProperties { Model = "TestPhone", OsVersion = "Android 15", HasGyroscope = hasGyroscope }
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
            public bool HoldNextGet;
            public string LastGetUrl = string.Empty;
            private Action<HttpResponseResult> _heldGetCallback;

            public int CountGets()
            {
                int count = 0;
                for (int i = 0; i < Calls.Count; i++)
                {
                    if (string.Equals(Calls[i].Spec.Method, "GET", StringComparison.OrdinalIgnoreCase))
                    {
                        count++;
                    }
                }
                return count;
            }

            public void EnqueueResponse(long statusCode, byte[] body = null, uint rttMs = 15u)
            {
                _responses.Enqueue(new HttpResponseResult(statusCode, body, body != null ? body.Length : 0, rttMs));
            }

            public void EnqueueJson(long statusCode, string json, uint rttMs = 15u)
            {
                byte[] bytes = string.IsNullOrEmpty(json) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(json);
                EnqueueResponse(statusCode, bytes, rttMs);
            }

            public void CompleteHeldGet(HttpResponseResult result)
            {
                Action<HttpResponseResult> cb = _heldGetCallback;
                _heldGetCallback = null;
                cb?.Invoke(result);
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

                if (string.Equals(spec.Method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    LastGetUrl = spec.Url;
                    if (HoldNextGet)
                    {
                        _heldGetCallback = onCompleted;
                        return;
                    }
                }

                if (_responses.Count > 0)
                {
                    onCompleted?.Invoke(_responses.Dequeue());
                }
            }

            public void Tick() { }
            public void Dispose() { }
        }
    }
}
