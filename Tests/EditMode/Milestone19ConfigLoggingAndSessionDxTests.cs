using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Inference;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Runtime;
using Asparagus.Sdk.Internal.Time;
using Asparagus.Sdk.Internal.Tracking;
using NUnit.Framework;

namespace Asparagus.Sdk.Tests
{
    [TestFixture]
    public sealed class Milestone19ConfigLoggingAndSessionDxTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "asparagus_m19_test_" + Guid.NewGuid().ToString("N"));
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
        // 1. 3-Context Build Routing (UnityEditor / DevelopmentBuild / ReleaseBuild)
        // ====================================================================

        [Test]
        public void ThreeContextBuildRouting_ResolvesIndependently_AndHonorsExplicitOverrides()
        {
            // Defaults under Automatic: Editor=Staging, Dev=Staging, Release=Production
            AsparagusConfiguration defaults = new AsparagusConfiguration
            {
                StagingApiKey = "stage-k",
                ProductionApiKey = "prod-k"
            };
            Assert.AreEqual(AsparagusEnvironment.Staging, defaults.ResolveEnvironment(AsparagusBuildContext.UnityEditor));
            Assert.AreEqual(AsparagusEnvironment.Staging, defaults.ResolveEnvironment(AsparagusBuildContext.DevelopmentBuild));
            Assert.AreEqual(AsparagusEnvironment.Production, defaults.ResolveEnvironment(AsparagusBuildContext.ReleaseBuild));
            Assert.AreEqual("stage-k", defaults.ResolveApiKey(AsparagusBuildContext.UnityEditor));
            Assert.AreEqual("stage-k", defaults.ResolveApiKey(AsparagusBuildContext.DevelopmentBuild));
            Assert.AreEqual("prod-k", defaults.ResolveApiKey(AsparagusBuildContext.ReleaseBuild));

            // Custom 3-context routing (e.g. QA phone Release build -> Staging, Dev -> Production!)
            AsparagusConfiguration custom = new AsparagusConfiguration
            {
                EnvironmentMode = AsparagusEnvironmentMode.Automatic,
                EditorEnvironment = AsparagusEnvironment.Staging,
                DevelopmentBuildEnvironment = AsparagusEnvironment.Production,
                ReleaseBuildEnvironment = AsparagusEnvironment.Staging,
                StagingApiKey = "qa-stage-key",
                ProductionApiKey = "dev-prod-key",
                DeveloperLogLevel = AsparagusLogLevel.Verbose,
                LogInReleaseBuilds = true
            };

            AsparagusConfiguration cloned = custom.Clone();
            Assert.AreEqual(AsparagusEnvironment.Staging, cloned.ResolveEnvironment(isEditor: true, isDevelopmentBuild: false));
            Assert.AreEqual(AsparagusEnvironment.Production, cloned.ResolveEnvironment(isEditor: false, isDevelopmentBuild: true));
            Assert.AreEqual(AsparagusEnvironment.Staging, cloned.ResolveEnvironment(isEditor: false, isDevelopmentBuild: false));
            Assert.AreEqual(AsparagusEndpoints.StagingControlPlaneBaseUrl, cloned.ResolveControlPlaneBaseUrl(AsparagusBuildContext.ReleaseBuild));
            Assert.AreEqual(AsparagusEndpoints.ProductionControlPlaneBaseUrl, cloned.ResolveControlPlaneBaseUrl(AsparagusBuildContext.DevelopmentBuild));
            Assert.AreEqual("qa-stage-key", cloned.ResolveApiKey(AsparagusBuildContext.ReleaseBuild));
            Assert.AreEqual("dev-prod-key", cloned.ResolveApiKey(AsparagusBuildContext.DevelopmentBuild));
            Assert.AreEqual(AsparagusLogLevel.Verbose, cloned.DeveloperLogLevel);
            Assert.IsTrue(cloned.LogInReleaseBuilds);

            // Explicit EnvironmentMode overrides all 3 contexts
            cloned.EnvironmentMode = AsparagusEnvironmentMode.Production;
            Assert.AreEqual(AsparagusEnvironment.Production, cloned.ResolveEnvironment(AsparagusBuildContext.UnityEditor));
            Assert.AreEqual(AsparagusEnvironment.Production, cloned.ResolveEnvironment(AsparagusBuildContext.DevelopmentBuild));
            Assert.AreEqual(AsparagusEnvironment.Production, cloned.ResolveEnvironment(AsparagusBuildContext.ReleaseBuild));

            cloned.EnvironmentMode = AsparagusEnvironmentMode.Staging;
            Assert.AreEqual(AsparagusEnvironment.Staging, cloned.ResolveEnvironment(AsparagusBuildContext.ReleaseBuild));

            // Runtime honors BuildContextOverride end-to-end
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            using (AsparagusRuntime rt = CreateRuntime(clock, http, buildContext: AsparagusBuildContext.ReleaseBuild, config: custom))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-qa-rel", clock.WallUtcMs));
                Assert.IsTrue(rt.StartSession());
                Assert.AreEqual(1, http.Calls.Count);
                StringAssert.StartsWith(AsparagusEndpoints.StagingControlPlaneBaseUrl, http.Calls[0].Spec.Url);
            }
        }

        // ====================================================================
        // 2. Developer Console Logging & Release Silence (Zero Secret Leaks)
        // ====================================================================

        [Test]
        public void DeveloperConsoleLogging_RespectsLogLevels_ReleaseSilence_AndNeverLeaksKeys()
        {
            const string secretKey = "SUPER_SECRET_DEMO_KEY_DO_NOT_LOG_987654";

            // 2a. Warnings level in UnityEditor: logs missing key, empty batch_endpoint, nx10_ rejection, 401 refusal; NOT verbose start
            RecordingLogger logger = new RecordingLogger();
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            AsparagusConfiguration cfg = new AsparagusConfiguration
            {
                EnvironmentMode = AsparagusEnvironmentMode.Staging,
                StagingApiKey = string.Empty,
                DeveloperLogLevel = AsparagusLogLevel.Warnings,
                LogInReleaseBuilds = false
            };

            using (AsparagusRuntime rt = CreateRuntime(clock, http, buildContext: AsparagusBuildContext.UnityEditor, config: cfg, logger: logger))
            {
                // Missing API key -> warning
                Assert.IsFalse(rt.StartSession());
                Assert.AreEqual(1, logger.Warnings.Count);
                StringAssert.Contains("no API key configured", logger.Warnings[0]);

                // 200 OK with empty batch_endpoint -> warning
                cfg.StagingApiKey = secretKey;
                rt.Configure(cfg);
                http.EnqueueJson(200L, MakeSessionJson("ses-empty-ep", clock.WallUtcMs, batchEndpoint: ""));
                Assert.IsTrue(rt.StartSession());
                Assert.AreEqual(2, logger.Warnings.Count);
                StringAssert.Contains("batch_endpoint is empty", logger.Warnings[1]);

                // 200 OK collecting -> NO info log under Warnings level, YES under Verbose
                http.EnqueueJson(200L, MakeSessionJson("ses-collect", clock.WallUtcMs, batchEndpoint: "https://intake.stage/batches"));
                Assert.IsTrue(rt.StartSession());
                Assert.AreEqual(0, logger.Infos.Count);

                cfg.DeveloperLogLevel = AsparagusLogLevel.Verbose;
                rt.Configure(cfg);
                http.EnqueueJson(200L, MakeSessionJson("ses-verbose", clock.WallUtcMs, batchEndpoint: "https://intake.stage/batches"));
                Assert.IsTrue(rt.StartSession());
                Assert.AreEqual(1, logger.Infos.Count);
                StringAssert.Contains("Session started and collecting", logger.Infos[0]);

                // Reserved nx10_ key rejection -> warning
                rt.SetAttribute("nx10_forbidden", Value.FromText("x"));
                Assert.AreEqual(3, logger.Warnings.Count);
                StringAssert.Contains("nx10_forbidden", logger.Warnings[2]);

                // HTTP 401 refusal -> warning (and secret API key NEVER appears in any log!)
                http.EnqueueJson(401L, "{\"status\":\"error\"}");
                rt.StartSession(AsparagusEnvironment.Staging, secretKey);
                Assert.AreEqual(4, logger.Warnings.Count);
                StringAssert.Contains("HTTP 401", logger.Warnings[3]);

                // Subsequent StartSession after refusal -> warning
                Assert.IsFalse(rt.StartSession());
                Assert.AreEqual(5, logger.Warnings.Count);
                StringAssert.Contains("already refused", logger.Warnings[4]);

                // Verify R40: secret API key never leaked into any warning or info log
                for (int i = 0; i < logger.Warnings.Count; i++)
                {
                    StringAssert.DoesNotContain(secretKey, logger.Warnings[i]);
                }
                for (int i = 0; i < logger.Infos.Count; i++)
                {
                    StringAssert.DoesNotContain(secretKey, logger.Infos[i]);
                }
            }

            // 2b. AsparagusLogLevel.None suppresses everything
            RecordingLogger noneLogger = new RecordingLogger();
            AsparagusConfiguration noneCfg = new AsparagusConfiguration { DeveloperLogLevel = AsparagusLogLevel.None };
            using (AsparagusRuntime rtNone = CreateRuntime(new FakeClock(), new MockHttpTransport(), buildContext: AsparagusBuildContext.UnityEditor, config: noneCfg, logger: noneLogger))
            {
                Assert.IsFalse(rtNone.StartSession());
                Assert.AreEqual(0, noneLogger.Warnings.Count);
                Assert.AreEqual(0, noneLogger.Infos.Count);
            }

            // 2c. ReleaseBuild suppresses logs when LogInReleaseBuilds == false, emits when true
            RecordingLogger relLogger = new RecordingLogger();
            AsparagusConfiguration relCfg = new AsparagusConfiguration
            {
                DeveloperLogLevel = AsparagusLogLevel.Verbose,
                LogInReleaseBuilds = false
            };
            using (AsparagusRuntime rtRel = CreateRuntime(new FakeClock(), new MockHttpTransport(), buildContext: AsparagusBuildContext.ReleaseBuild, config: relCfg, logger: relLogger))
            {
                Assert.IsFalse(rtRel.StartSession());
                Assert.AreEqual(0, relLogger.Warnings.Count, "Release builds must suppress console logs by default.");

                relCfg.LogInReleaseBuilds = true;
                rtRel.Configure(relCfg);
                Assert.IsFalse(rtRel.StartSession());
                Assert.AreEqual(1, relLogger.Warnings.Count, "Release builds log when LogInReleaseBuilds = true.");
            }
        }

        // ====================================================================
        // 3. SessionStartResult Callbacks & Rich AsparagusStatusSnapshot
        // ====================================================================

        [Test]
        public void SessionStartCallbacks_AndRichStatusSnapshot_HandleAllOutcomes()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            AsparagusConfiguration cfg = new AsparagusConfiguration
            {
                EnvironmentMode = AsparagusEnvironmentMode.Staging,
                StagingApiKey = string.Empty
            };

            using (AsparagusRuntime rt = CreateRuntime(clock, http, buildContext: AsparagusBuildContext.UnityEditor, config: cfg))
            {
                // 3a. Missing API key -> synchronous callback with Succeeded=false, StatusCode=0
                int cbCount = 0;
                SessionStartResult lastRes = default;
                bool started = rt.StartSession(r => { cbCount++; lastRes = r; });
                Assert.IsFalse(started);
                Assert.AreEqual(1, cbCount);
                Assert.IsFalse(lastRes.Succeeded);
                Assert.IsFalse(lastRes.IsCollecting);
                Assert.AreEqual(0L, lastRes.StatusCode);
                StringAssert.Contains("no API key", lastRes.Message);
                StringAssert.Contains("Missing API key", rt.GetStatusSnapshot().LastStatusDetail);

                // 3b. 200 OK with non-empty batch_endpoint -> collecting
                cfg.StagingApiKey = "valid-key";
                rt.Configure(cfg);
                cbCount = 0;
                http.EnqueueJson(200L, MakeSessionJson("ses-ok", clock.WallUtcMs, batchEndpoint: "https://intake.stage/batches", settingsLabel: "stage-default"));
                Assert.IsTrue(rt.StartSession(r => { cbCount++; lastRes = r; }));
                Assert.AreEqual(1, cbCount);
                Assert.IsTrue(lastRes.Succeeded);
                Assert.IsTrue(lastRes.IsCollecting);
                Assert.AreEqual(200L, lastRes.StatusCode);
                Assert.AreEqual("ses-ok", lastRes.SessionId);
                Assert.AreEqual("stage-default", lastRes.SettingsLabel);
                Assert.AreEqual(AsparagusEnvironment.Staging, lastRes.Environment);

                AsparagusStatusSnapshot snapOk = rt.GetStatusSnapshot();
                Assert.IsTrue(snapOk.HasActiveSession);
                Assert.IsTrue(snapOk.HasBatchEndpoint);
                Assert.IsTrue(snapOk.IsCollecting);
                Assert.AreEqual(string.Empty, snapOk.LastStatusDetail);

                // 3c. 200 OK with empty batch_endpoint (W7-13 collection switch off) -> HasActiveSession=true, HasBatchEndpoint=false
                cbCount = 0;
                http.EnqueueJson(200L, MakeSessionJson("ses-no-upload", clock.WallUtcMs, batchEndpoint: "", settingsLabel: "off-switch"));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "valid-key", r => { cbCount++; lastRes = r; }));
                Assert.AreEqual(1, cbCount);
                Assert.IsTrue(lastRes.Succeeded);
                Assert.IsFalse(lastRes.IsCollecting);
                Assert.AreEqual(200L, lastRes.StatusCode);
                Assert.AreEqual("ses-no-upload", lastRes.SessionId);

                AsparagusStatusSnapshot snapNoUpload = rt.GetStatusSnapshot();
                Assert.IsTrue(snapNoUpload.HasActiveSession, "200 OK with empty batch_endpoint must report HasActiveSession=true.");
                Assert.IsFalse(snapNoUpload.HasBatchEndpoint);
                Assert.IsFalse(snapNoUpload.IsCollecting);
                Assert.IsFalse(snapNoUpload.IsSessionActive, "WindowCoordinator remains inactive when not collecting.");
                Assert.IsNotEmpty(snapNoUpload.LastStatusDetail);

                // 3d. Transient 503 followed by 200 OK -> callback fires ONCE on the 200 OK!
                cbCount = 0;
                http.EnqueueResponse(503L, null);
                Assert.IsTrue(rt.StartSession(r => { cbCount++; lastRes = r; }));
                Assert.AreEqual(0, cbCount, "Transient 503 must keep callback pending.");
                StringAssert.Contains("Waiting retry #1", rt.GetStatusSnapshot().LastStatusDetail);

                http.EnqueueJson(200L, MakeSessionJson("ses-after-503", clock.WallUtcMs, batchEndpoint: "https://intake.stage/batches"));
                clock.AdvanceUs(3000000L); // past 2s default first retry wait
                rt.Tick();
                Assert.AreEqual(1, cbCount, "Callback must fire once when retry succeeds with 200 OK.");
                Assert.IsTrue(lastRes.Succeeded);
                Assert.IsTrue(lastRes.IsCollecting);
                Assert.AreEqual("ses-after-503", lastRes.SessionId);

                // 3e. Non-retryable 401 -> callback fires once with Succeeded=false, StatusCode=401
                cbCount = 0;
                http.EnqueueJson(401L, "{\"status\":\"error\"}");
                Assert.IsTrue(rt.StartSession(r => { cbCount++; lastRes = r; }));
                Assert.AreEqual(1, cbCount);
                Assert.IsFalse(lastRes.Succeeded);
                Assert.IsFalse(lastRes.IsCollecting);
                Assert.AreEqual(401L, lastRes.StatusCode);
                Assert.IsTrue(rt.GetStatusSnapshot().IsRefusedForAppRun);
                StringAssert.Contains("Refused (HTTP 401)", rt.GetStatusSnapshot().LastStatusDetail);
            }
        }

        // ====================================================================
        // 4. ShouldShowAd Convenience Helpers
        // ====================================================================

        [Test]
        public void ShouldShowAd_HandlesNotPermittedNotDownloadedAndCutoffs()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();
            FakeModelRunner runner = new FakeModelRunner { FixedScore = 0.72 };

            using (AsparagusRuntime rt = CreateRuntime(clock, http, modelRunner: runner))
            {
                // Before session -> false (NotPermitted)
                Assert.IsFalse(rt.ShouldShowAd());
                Assert.IsFalse(rt.ShouldShowAd(0.5, out AdPropensityResult r0));
                Assert.AreEqual(AdPropensityStatus.NotPermitted, r0.Status);

                // Switch on, no model URL -> false (NotYetDownloaded)
                http.EnqueueJson(200L, MakeSessionJson("ses-inf-nomodel", clock.WallUtcMs, inferenceAdPropensity: true, modelUrl: null));
                rt.StartSession(AsparagusEnvironment.Staging, "key");
                Assert.IsFalse(rt.ShouldShowAd());
                Assert.IsFalse(rt.ShouldShowAd(0.1, out AdPropensityResult r1));
                Assert.AreEqual(AdPropensityStatus.NotYetDownloaded, r1.Status);

                // Switch on + model URL -> downloads & loads -> cutoff comparison works cleanly
                http.EnqueueJson(200L, MakeSessionJson("ses-inf-ready", clock.WallUtcMs, inferenceAdPropensity: true, modelUrl: "https://cdn.stage/m.sentis"));
                http.EnqueueResponse(200L, new byte[] { 1, 2, 3, 4 });
                rt.StartSession(AsparagusEnvironment.Staging, "key");

                Assert.IsTrue(rt.ShouldShowAd());
                Assert.IsTrue(rt.ShouldShowAd(0.72));
                Assert.IsFalse(rt.ShouldShowAd(0.80, out AdPropensityResult r2));
                Assert.AreEqual(AdPropensityStatus.Ready, r2.Status);
                Assert.AreEqual(0.72, r2.Score, 1e-12);
            }
        }

        // ====================================================================
        // 5. Typed Compliance Overloads (dryRun true/false + requestUrl parsing)
        // ====================================================================

        [Test]
        public void TypedComplianceOverloads_SerializeDatetimeAndActualDryRun_AndExtractRequestUrl()
        {
            FakeClock clock = new FakeClock { WallUtcMs = 1794736860123L };
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                string sessionJson = @"{
                    ""status"": ""success"",
                    ""data"": {
                        ""id_org"": ""org-1"",
                        ""id_deployment"": ""dep-1"",
                        ""id_source"": ""src-1"",
                        ""id_session"": ""ses-comp"",
                        ""token"": ""tok-comp"",
                        ""token_expires_utc_ms"": ""1794823260123"",
                        ""server_utc_ms"": ""1794736860123"",
                        ""batch_endpoint"": ""https://intake.stage/batches"",
                        ""endpoints"": [
                            { ""name"": ""access_request"", ""version"": ""1"", ""url"": ""https://cp.stage/access"" },
                            { ""name"": ""forget_request"", ""version"": ""1"", ""url"": ""https://cp.stage/forget"" }
                        ]
                    }
                }";

                http.EnqueueJson(200L, sessionJson);
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "key"));

                // Access request with dryRun: false -> nested data.requestUrl extracted
                bool accOk = false;
                long accCode = 0L;
                string accUrl = null;
                http.EnqueueJson(200L, "{\"status\":\"success\",\"data\":{\"requestUrl\":\"https://downloads.stage/export-123\"}}");
                rt.PersonalDataRequested(dryRun: false, (ok, code, url) =>
                {
                    accOk = ok;
                    accCode = code;
                    accUrl = url;
                });

                Assert.IsTrue(accOk);
                Assert.AreEqual(200L, accCode);
                Assert.AreEqual("https://downloads.stage/export-123", accUrl);
                string accBodyFalse = Encoding.UTF8.GetString(http.Calls[http.Calls.Count - 1].BodyCopy);
                StringAssert.Contains("\"dryRun\":false", accBodyFalse);
                StringAssert.Contains("\"datetimeRequested\":\"2026-11-", accBodyFalse);
                StringAssert.Contains("Z\"", accBodyFalse);

                // Access request with dryRun: true -> top-level request_url extracted
                http.EnqueueJson(200L, "{\"request_url\":\"https://downloads.stage/dryrun-456\"}");
                rt.PersonalDataRequested(dryRun: true, (ok, code, url) =>
                {
                    accOk = ok;
                    accCode = code;
                    accUrl = url;
                });

                Assert.IsTrue(accOk);
                Assert.AreEqual("https://downloads.stage/dryrun-456", accUrl);
                string accBodyTrue = Encoding.UTF8.GetString(http.Calls[http.Calls.Count - 1].BodyCopy);
                StringAssert.Contains("\"dryRun\":true", accBodyTrue);

                // Deletion request with dryRun: false (verifies old_sdk hardcoded-true bug is NOT present!)
                bool delOk = false;
                long delCode = 0L;
                http.EnqueueJson(200L, "{\"status\":\"success\"}");
                rt.PersonalDataDeletionRequested(dryRun: false, (ok, code) =>
                {
                    delOk = ok;
                    delCode = code;
                });
                Assert.IsTrue(delOk);
                Assert.AreEqual(200L, delCode);
                string delBodyFalse = Encoding.UTF8.GetString(http.Calls[http.Calls.Count - 1].BodyCopy);
                StringAssert.Contains("\"dryRun\":false", delBodyFalse);

                // Deletion request with dryRun: true
                http.EnqueueJson(200L, "{\"status\":\"success\"}");
                rt.PersonalDataDeletionRequested(dryRun: true, (ok, code) =>
                {
                    delOk = ok;
                    delCode = code;
                });
                Assert.IsTrue(delOk);
                string delBodyTrue = Encoding.UTF8.GetString(http.Calls[http.Calls.Count - 1].BodyCopy);
                StringAssert.Contains("\"dryRun\":true", delBodyTrue);
            }
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        private AsparagusRuntime CreateRuntime(
            FakeClock clock,
            MockHttpTransport http,
            AsparagusBuildContext buildContext = AsparagusBuildContext.UnityEditor,
            AsparagusConfiguration config = null,
            IAsparagusLogger logger = null,
            IAdPropensityModelRunner modelRunner = null)
        {
            return new AsparagusRuntime(new AsparagusRuntimeOptions
            {
                SdkVersion = new SdkVersion(1, 3, 0),
                StorageBaseDirectory = _tempDir,
                ClockSource = clock,
                HttpTransport = http,
                MotionSource = new FakeMotionSource(),
                TouchSource = new FakeTouchSource(),
                ScreenInfoProvider = new FakeScreenProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RetryPolicy = new RetryBackoffPolicy(() => 0.0),
                Configuration = config ?? new AsparagusConfiguration(),
                BuildContextOverride = buildContext,
                Logger = logger ?? new RecordingLogger(),
                ModelRunner = modelRunner ?? new FakeModelRunner(),
                RunWorkerSynchronouslyForTests = true,
                AutoLoadDiskQueueOnStart = false
            });
        }

        private static string MakeSessionJson(
            string sessionId,
            long serverUtcMs,
            string batchEndpoint = "https://intake.stage/batches",
            string settingsLabel = "v9-label",
            bool inferenceAdPropensity = false,
            string modelUrl = null)
        {
            string endpointsJson = string.IsNullOrEmpty(modelUrl)
                ? "[]"
                : "[{\"name\":\"ad_propensity_model\",\"version\":\"1\",\"url\":\"" + modelUrl + "\"}]";

            return "{"
                + "\"status\":\"success\","
                + "\"data\":{"
                + "\"id_org\":\"org-m19\","
                + "\"id_deployment\":\"dep-m19\","
                + "\"id_source\":\"src-m19\","
                + "\"id_session\":\"" + sessionId + "\","
                + "\"token\":\"tok-" + sessionId + "\","
                + "\"token_expires_utc_ms\":\"" + (serverUtcMs + 86400000L).ToString(CultureInfo.InvariantCulture) + "\","
                + "\"server_utc_ms\":\"" + serverUtcMs.ToString(CultureInfo.InvariantCulture) + "\","
                + "\"batch_endpoint\":\"" + batchEndpoint + "\","
                + "\"settings_label\":\"" + settingsLabel + "\","
                + "\"endpoints\":" + endpointsJson + ","
                + "\"settings\":{"
                + "\"version\":\"v9\","
                + "\"batch_length_s\":60,"
                + "\"compress\":false,"
                + "\"inference_ad_propensity\":" + (inferenceAdPropensity ? "true" : "false")
                + "}"
                + "}"
                + "}";
        }

        private sealed class RecordingLogger : IAsparagusLogger
        {
            public readonly List<string> Warnings = new List<string>();
            public readonly List<string> Infos = new List<string>();
            public void LogWarning(string message) { Warnings.Add(message); }
            public void LogInfo(string message) { Infos.Add(message); }
        }

        private sealed class FakeModelRunner : IAdPropensityModelRunner
        {
            public double FixedScore = 0.5;
            public bool IsModelLoaded { get; private set; }
            public string LoadedModelUrl { get; private set; } = string.Empty;

            public bool TryLoadModel(string sourceUrl, byte[] modelBytes, out bool isBackendUnavailable, out string error)
            {
                isBackendUnavailable = false;
                error = null;
                IsModelLoaded = true;
                LoadedModelUrl = sourceUrl ?? string.Empty;
                return true;
            }

            public bool TryEvaluate(in AdPropensityFeatures features, out double score, out string error)
            {
                error = null;
                score = FixedScore;
                return IsModelLoaded;
            }

            public void Unload() { IsModelLoaded = false; LoadedModelUrl = string.Empty; }
            public void Dispose() { IsModelLoaded = false; LoadedModelUrl = string.Empty; }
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
                    DeviceIdentifier = "dev-m19",
                    Platform = Platform.Android,
                    AppVersion = string.IsNullOrEmpty(appVersionOverride) ? "1.4.0" : appVersionOverride,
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

            public void EnqueueResponse(long statusCode, byte[] body = null, uint rttMs = 15u)
            {
                _responses.Enqueue(new HttpResponseResult(statusCode, body, body != null ? body.Length : 0, rttMs));
            }

            public void EnqueueJson(long statusCode, string json, uint rttMs = 15u)
            {
                byte[] bytes = string.IsNullOrEmpty(json) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(json);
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
    }
}
