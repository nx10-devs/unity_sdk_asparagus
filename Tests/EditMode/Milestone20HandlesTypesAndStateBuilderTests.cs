using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Encoding;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Runtime;
using Asparagus.Sdk.Internal.Time;
using NUnit.Framework;

namespace Asparagus.Sdk.Tests
{
    [TestFixture]
    public sealed class Milestone20HandlesTypesAndStateBuilderTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "asparagus_m20_test_" + Guid.NewGuid().ToString("N"));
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
        // 1. Smart Preset Structs
        // ====================================================================

        [Test]
        public void SmartPresetStructs_MatchCoreEventsJson_TrimCustom_AndConvertImplicitly()
        {
            // AsparagusView
            Assert.AreEqual("main_menu", AsparagusView.MainMenu.Value);
            Assert.AreEqual("settings", AsparagusView.Settings.Value);
            Assert.AreEqual("level_results", AsparagusView.LevelResults.Value);
            Assert.AreEqual("gameplay", (string)AsparagusView.Gameplay);
            Assert.AreEqual("map", AsparagusView.Map.Value);
            Assert.AreEqual("inventory", AsparagusView.Inventory.Value);
            Assert.AreEqual("shop", AsparagusView.Shop.Value);
            Assert.AreEqual("interstitial_ad", AsparagusView.InterstitialAd.Value);
            Assert.AreEqual("rewarded_ad", AsparagusView.RewardedAd.Value);

            AsparagusView customView = AsparagusView.Custom("  vip_shop  ");
            Assert.IsTrue(customView.IsValid);
            Assert.AreEqual("vip_shop", customView.Value);
            AsparagusView implicitView = "vip_shop";
            Assert.IsTrue(customView == implicitView);
            Assert.IsFalse(customView != implicitView);
            Assert.AreEqual(customView.GetHashCode(), implicitView.GetHashCode());
            Assert.IsFalse(AsparagusView.Custom("   ").IsValid);
            Assert.IsFalse(AsparagusView.Custom(null).IsValid);
            Assert.IsFalse(default(AsparagusView).IsValid);
            Assert.AreEqual(string.Empty, default(AsparagusView).Value);

            // AsparagusAdType
            Assert.AreEqual("interstitial", (string)AsparagusAdType.Interstitial);
            Assert.AreEqual("rewarded", AsparagusAdType.Rewarded.Value);
            Assert.AreEqual("banner", AsparagusAdType.Banner.Value);
            Assert.AreEqual("app_start", AsparagusAdType.AppStart.Value);
            Assert.AreEqual("native_feed", AsparagusAdType.Custom(" native_feed ").Value);

            // AsparagusOfferType / Trigger / HideReason
            Assert.AreEqual("upgrade_speed", AsparagusOfferType.UpgradeSpeed.Value);
            Assert.AreEqual("coins", AsparagusOfferType.Coins.Value);
            Assert.AreEqual("diamonds", AsparagusOfferType.Diamonds.Value);
            Assert.AreEqual("extra_life", AsparagusOfferType.ExtraLife.Value);

            Assert.AreEqual("low_coins_balance", AsparagusOfferTrigger.LowCoinsBalance.Value);
            Assert.AreEqual("revive_player", AsparagusOfferTrigger.RevivePlayer.Value);
            Assert.AreEqual("level_failed", AsparagusOfferTrigger.LevelFailed.Value);

            Assert.AreEqual("user_closed", AsparagusOfferHideReason.UserClosed.Value);
            Assert.AreEqual("view_changed", AsparagusOfferHideReason.ViewChanged.Value);
            Assert.AreEqual("expired", AsparagusOfferHideReason.Expired.Value);
            Assert.AreEqual("accepted", AsparagusOfferHideReason.Accepted.Value);

            // Level triggers
            Assert.AreEqual("objective_met", AsparagusLevelSuccessTrigger.ObjectiveMet.Value);
            Assert.AreEqual("time_survived", AsparagusLevelSuccessTrigger.TimeSurvived.Value);
            Assert.AreEqual("time_expired", AsparagusLevelFailTrigger.TimeExpired.Value);
            Assert.AreEqual("player_died", AsparagusLevelFailTrigger.PlayerDied.Value);
        }

        // ====================================================================
        // 2. AsparagusAdHandle + Decision 209 Protection + Multi-Ad Set + Banner
        // ====================================================================

        [Test]
        public void AsparagusAdHandle_IdempotentAcrossCopies_ProtectsDecision209_SupportsRevenueSetAndBanner()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-ad", clock.WallUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "key"));

                // 2a. Banner ad overlaps cleanly while interstitial plays
                AsparagusAdHandle banner = rt.StartBannerAd(placement: "bottom");
                Assert.IsTrue(banner.IsValid);
                Assert.IsTrue(banner.IsBanner);
                Assert.IsNull(banner.AdsInSet);
                Assert.IsNull(banner.AdNumber);

                // 2b. Interstitial ad -> Decision 209 counts move immediately to (1, 1)
                AsparagusAdHandle ad = rt.StartAd(AsparagusAdType.Interstitial, placement: "level_end");
                Assert.IsTrue(ad.IsValid);
                Assert.IsFalse(ad.IsBanner);
                Assert.IsFalse(ad.IsFinished);
                Assert.IsNotEmpty(ad.Id);
                Assert.AreEqual(1, ad.AdsInSet);
                Assert.AreEqual(1, ad.AdNumber);

                AdPropensityFeatures duringAd = rt.GetAdPropensityFeatures();
                Assert.AreEqual(1L, duringAd.InterstitialAdCount);
                Assert.AreEqual(1L, duringAd.InterstitialQuitCount);

                // Copy struct by value -> finish original -> copy must ALSO see IsFinished == true & reject double-finish!
                AsparagusAdHandle copy = ad;
                Assert.IsTrue(ad.Finish(completed: true));
                Assert.IsTrue(ad.IsFinished);
                Assert.IsTrue(copy.IsFinished);

                AdPropensityFeatures afterFinish = rt.GetAdPropensityFeatures();
                Assert.AreEqual(1L, afterFinish.InterstitialAdCount);
                Assert.AreEqual(0L, afterFinish.InterstitialQuitCount);

                Assert.IsFalse(copy.Finish(completed: true), "Duplicate Finish on struct copy must be a no-op.");
                Assert.AreEqual(0L, rt.GetAdPropensityFeatures().InterstitialQuitCount, "Double-finish must NOT drive quit count to -1!");

                // Revenue recorded after Finish shares the exact same Id
                ad.RecordRevenue(0.02, "USD", network: "applovin");

                // Finish banner after interstitial finished
                Assert.IsTrue(banner.Finish());
                Assert.IsFalse(banner.Finish());

                // 2c. Multi-ad rewarded set sharing same groupId
                AsparagusAdHandle rew1 = rt.StartAd(AsparagusAdType.Rewarded, placement: "revive", adsInSet: 2, adNumber: 1);
                AsparagusAdHandle rew2 = rew1.StartNextAdInSet(completedCurrent: true);
                Assert.IsTrue(rew1.IsFinished);
                Assert.IsTrue(rew2.IsValid);
                Assert.AreEqual(rew1.Id, rew2.Id, "Next ad in set must share group id.");
                Assert.AreEqual(2, rew2.AdNumber);
                Assert.AreEqual(2, rew2.AdsInSet);
                Assert.IsTrue(rew2.Finish(completed: true));

                Assert.AreEqual(0, rt.GetStatusSnapshot().OpenSpansCount);

                // Decode batch and verify wire events
                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Batch batch = DecodeLastUpload(http);
                // Events: banner start (0), int start (1), int finish (2), int revenue (3), banner finish (4),
                // rew1 start (5), rew1 finish (6), rew2 start (7), rew2 finish (8)
                Assert.AreEqual(9, batch.Events.Count);

                Assert.AreEqual("ad_banner", batch.Events[0].SpanName);
                Assert.AreEqual(SpanMarker.Open, batch.Events[0].SpanMarker);
                Assert.IsFalse(batch.Events[0].Fields.ContainsKey("ads_in_set"));
                Assert.AreEqual("ad_banner", batch.Events[4].SpanName);
                Assert.AreEqual(SpanMarker.Close, batch.Events[4].SpanMarker);
                Assert.AreEqual(batch.Events[0].SpanNumber, batch.Events[4].SpanNumber);

                Assert.AreEqual("ad_interstitial", batch.Events[1].SpanName);
                Assert.AreEqual(Value.FromText(ad.Id), batch.Events[1].Fields["id"]);
                Assert.AreEqual(Value.FromText(ad.Id), batch.Events[2].Fields["id"]);
                Assert.AreEqual(Value.FromFlag(true), batch.Events[2].Fields["completed"]);
                Assert.AreEqual(batch.Events[1].SpanNumber, batch.Events[2].SpanNumber);

                Assert.AreEqual(CoreEventNames.AdRevenue, batch.Events[3].Name);
                Assert.AreEqual(Value.FromText(ad.Id), batch.Events[3].Fields["id"]);
                Assert.AreEqual(Value.FromText("applovin"), batch.Events[3].Fields["network"]);
                Assert.AreEqual(Value.FromNumber(0.02), batch.Events[3].Fields["amount"]);
                Assert.AreEqual(Outcomes.Converted, batch.Events[3].Outcome);

                Assert.AreEqual(Value.FromText(rew1.Id), batch.Events[5].Fields["id"]);
                Assert.AreEqual(Value.FromNumber(1), batch.Events[5].Fields["ad_number"]);
                Assert.AreEqual(Value.FromText(rew1.Id), batch.Events[7].Fields["id"]);
                Assert.AreEqual(Value.FromNumber(2), batch.Events[7].Fields["ad_number"]);
                Assert.AreEqual(Value.FromNumber(2), batch.Events[8].Fields["ads_in_set"]);
            }
        }

        // ====================================================================
        // 3. AsparagusOfferHandle
        // ====================================================================

        [Test]
        public void AsparagusOfferHandle_OpensAndClosesRewardedOfferSpanIdempotently()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-offer", clock.WallUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "key"));

                AsparagusOfferHandle offer = rt.ShowRewardedOffer(
                    AsparagusOfferType.ExtraLife,
                    1,
                    AsparagusOfferTrigger.RevivePlayer);
                Assert.IsTrue(offer.IsValid);
                Assert.IsFalse(offer.IsHidden);
                Assert.IsNotEmpty(offer.Id);

                AsparagusOfferHandle copy = offer;
                Assert.IsTrue(offer.Hide(AsparagusOfferHideReason.Accepted));
                Assert.IsTrue(offer.IsHidden);
                Assert.IsTrue(copy.IsHidden);
                Assert.IsFalse(copy.Hide(AsparagusOfferHideReason.UserClosed), "Duplicate Hide on copy must return false.");

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Batch batch = DecodeLastUpload(http);
                Assert.AreEqual(2, batch.Events.Count);
                Assert.AreEqual(CoreEventNames.RewardedOfferShown, batch.Events[0].Name);
                Assert.AreEqual(CoreSpans.RewardedOffer, batch.Events[0].SpanName);
                Assert.AreEqual(CoreEventNames.RewardedOfferHidden, batch.Events[1].Name);
                Assert.AreEqual(batch.Events[0].SpanNumber, batch.Events[1].SpanNumber);
                Assert.AreEqual(Value.FromText(offer.Id), batch.Events[1].Fields["id"]);
                Assert.AreEqual(Value.FromText("extra_life"), batch.Events[1].Fields["type"]);
                Assert.AreEqual(Value.FromNumber(1), batch.Events[1].Fields["amount"]);
                Assert.AreEqual(Value.FromText("revive_player"), batch.Events[1].Fields["trigger"]);
                Assert.AreEqual(Value.FromText("accepted"), batch.Events[1].Fields["reason"]);
            }
        }

        // ====================================================================
        // 4. AsparagusLevelHandle (Auto Duration + Double-Close Protection)
        // ====================================================================

        [Test]
        public void AsparagusLevelHandle_AutoMeasuresDuration_AndPreventsDoubleClose()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-lvl", clock.WallUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "key"));

                // Attempt 1: Succeed with automatic elapsed duration (37.5s)
                AsparagusLevelHandle lvl1 = rt.StartLevel("world_1_3", attemptNumber: 2, difficulty: 0.7);
                Assert.IsTrue(lvl1.IsValid);
                Assert.IsFalse(lvl1.IsClosed);

                AsparagusLevelHandle lvl1Copy = lvl1;
                clock.AdvanceUs(37500000L);
                Assert.IsTrue(lvl1.Succeed(score: 9800));
                Assert.IsTrue(lvl1.IsClosed);
                Assert.IsTrue(lvl1Copy.IsClosed);
                Assert.IsFalse(lvl1Copy.Fail(score: 0, trigger: AsparagusLevelFailTrigger.PlayerDied), "Fail after Succeed must be ignored.");

                // Attempt 2: Fail with explicit trigger & auto duration (12.25s)
                AsparagusLevelHandle lvl2 = rt.StartLevel("world_1_4", attemptNumber: 1);
                clock.AdvanceUs(12250000L);
                Assert.IsTrue(lvl2.Fail(score: 120, trigger: AsparagusLevelFailTrigger.TimeExpired));
                Assert.IsFalse(lvl2.Succeed());

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Batch batch = DecodeLastUpload(http);
                Assert.AreEqual(4, batch.Events.Count);

                Assert.AreEqual(CoreEventNames.GameLevelStarted, batch.Events[0].Name);
                Assert.AreEqual(CoreEventNames.GameLevelSucceeded, batch.Events[1].Name);
                Assert.AreEqual(batch.Events[0].SpanNumber, batch.Events[1].SpanNumber);
                Assert.AreEqual(Value.FromText("world_1_3"), batch.Events[1].Fields["level"]);
                Assert.AreEqual(Value.FromNumber(2), batch.Events[1].Fields["attempt_number"]);
                Assert.AreEqual(Value.FromNumber(9800), batch.Events[1].Fields["score"]);
                Assert.AreEqual(Value.FromText("objective_met"), batch.Events[1].Fields["trigger"]);
                Assert.AreEqual(37.5, batch.Events[1].Fields["duration"].NumberValue, 1e-9);

                Assert.AreEqual(CoreEventNames.GameLevelStarted, batch.Events[2].Name);
                Assert.AreEqual(CoreEventNames.GameLevelFailed, batch.Events[3].Name);
                Assert.AreEqual(batch.Events[2].SpanNumber, batch.Events[3].SpanNumber);
                Assert.AreEqual(Value.FromText("time_expired"), batch.Events[3].Fields["trigger"]);
                Assert.AreEqual(12.25, batch.Events[3].Fields["duration"].NumberValue, 1e-9);
            }
        }

        // ====================================================================
        // 5. AsparagusStateApi & Fluent Batch Builder
        // ====================================================================

        [Test]
        public void AsparagusStateApi_AndFluentBatchBuilder_EmitSinglePatchedVersion_AndRejectNx10()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionJson("ses-state", clock.WallUtcMs));
                Assert.IsTrue(rt.StartSession(AsparagusEnvironment.Staging, "key"));

                uint vBefore = rt.GetStatusSnapshot().CurrentStateVersion;

                // Batch 1: 5 standard attributes in a single atomic version bump
                rt.SetAttributes(b => b
                    .SetView(AsparagusView.Gameplay)
                    .SetNoAds(true)
                    .SetBalance("coins", 500)
                    .SetPlayerHealth(80, 100));

                uint vAfterBatch1 = rt.GetStatusSnapshot().CurrentStateVersion;
                Assert.AreEqual(vBefore + 1u, vAfterBatch1, "Batched 5-key update must increment state version by only 1.");

                // Batch 2: SetSaveSlots batches current + total in 1 version bump
                rt.State.SetSaveSlots(1, 3);
                Assert.AreEqual(vAfterBatch1 + 1u, rt.GetStatusSnapshot().CurrentStateVersion);

                // Batch 3: Mix of valid keys + forbidden nx10_ key (nx10_ must be rejected!)
                rt.State.Batch(b => b
                    .SetGameLevel(4)
                    .SetMusicEnabled(false)
                    .SetUpgrade("speed", 3)
                    .SetTemporaryModifier("double_xp", "enabled")
                    .SetCustom("nx10_reserved", "bad"));
                Assert.AreEqual(vAfterBatch1 + 2u, rt.GetStatusSnapshot().CurrentStateVersion);

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Batch batch = DecodeLastUpload(http);
                // Verify batch 1 produced ONE StateRecord containing all 5 keys
                Assert.GreaterOrEqual(batch.StateRecords.Count, 3);
                StateRecord rec1 = batch.StateRecords[batch.StateRecords.Count - 3];
                Assert.AreEqual(5, rec1.Values.Count);
                Assert.AreEqual(Value.FromText("gameplay"), rec1.Values[StandardAttributes.View]);
                Assert.AreEqual(Value.FromFlag(true), rec1.Values[StandardAttributes.NoAds]);
                Assert.AreEqual(Value.FromNumber(500), rec1.Values[StandardAttributes.BalanceKey("coins")]);
                Assert.AreEqual(Value.FromNumber(80), rec1.Values[StandardAttributes.PlayerHealth]);
                Assert.AreEqual(Value.FromNumber(100), rec1.Values[StandardAttributes.MaxPlayerHealth]);

                StateRecord rec2 = batch.StateRecords[batch.StateRecords.Count - 2];
                Assert.AreEqual(2, rec2.Values.Count);
                Assert.AreEqual(Value.FromNumber(1), rec2.Values[StandardAttributes.CurrentSaveSlot]);
                Assert.AreEqual(Value.FromNumber(3), rec2.Values[StandardAttributes.TotalActiveSaveSlots]);

                StateRecord rec3 = batch.StateRecords[batch.StateRecords.Count - 1];
                Assert.AreEqual(4, rec3.Values.Count, "nx10_reserved must be rejected from batch.");
                Assert.IsFalse(rec3.Values.ContainsKey("nx10_reserved"));
                Assert.AreEqual(Value.FromText("4"), rec3.Values[StandardAttributes.GameLevel]);
                Assert.AreEqual(Value.FromText("off"), rec3.Values[StandardAttributes.SettingMusic]);
                Assert.AreEqual(Value.FromNumber(3), rec3.Values[StandardAttributes.UpgradeKey("speed")]);
                Assert.AreEqual(Value.FromText("enabled"), rec3.Values[StandardAttributes.TemporaryModifierKey("double_xp")]);

                // Verify family remove helpers work without throwing
                rt.State.RemoveBalance("coins");
                rt.State.RemoveUpgrade("speed");
                rt.State.RemoveTemporaryModifier("double_xp");
                rt.State.SetSaveSlots("slot_a", 2);
                Assert.Greater(rt.GetStatusSnapshot().CurrentStateVersion, vAfterBatch1 + 2u);
            }
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        private static Batch DecodeLastUpload(MockHttpTransport http)
        {
            RecordedHttpCall call = http.Calls[http.Calls.Count - 1];
            Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(call.BodyCopy, 0, call.BodyCopy.Length, out Batch decoded, out string err), err);
            return decoded;
        }

        private AsparagusRuntime CreateRuntime(FakeClock clock, MockHttpTransport http)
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
                RunWorkerSynchronouslyForTests = true,
                AutoLoadDiskQueueOnStart = false
            });
        }

        private static string MakeSessionJson(string sessionId, long serverUtcMs)
        {
            return "{"
                + "\"status\":\"success\","
                + "\"data\":{"
                + "\"id_org\":\"org-m20\","
                + "\"id_deployment\":\"dep-m20\","
                + "\"id_source\":\"src-m20\","
                + "\"id_session\":\"" + sessionId + "\","
                + "\"token\":\"tok-" + sessionId + "\","
                + "\"token_expires_utc_ms\":\"" + (serverUtcMs + 86400000L).ToString(CultureInfo.InvariantCulture) + "\","
                + "\"server_utc_ms\":\"" + serverUtcMs.ToString(CultureInfo.InvariantCulture) + "\","
                + "\"batch_endpoint\":\"https://intake.stage/batches\","
                + "\"settings\":{\"version\":\"v9\",\"batch_length_s\":60,\"compress\":false}"
                + "}"
                + "}";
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
                    DeviceIdentifier = "dev-m20",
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
