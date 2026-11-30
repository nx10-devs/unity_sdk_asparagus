using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Asparagus.Sdk;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Encoding;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Runtime;
using Asparagus.Sdk.Internal.Storage;
using Asparagus.Sdk.Internal.Time;
using Asparagus.Sdk.Internal.Tracking;
using NUnit.Framework;

namespace Asparagus.Sdk.Tests
{
    [TestFixture]
    public sealed class Milestone16EventsAndRule19Tests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "asparagus_m16_test_" + Guid.NewGuid().ToString("N"));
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
        // 1. Contract Parity Against Runtime/Contracts/Data/core_events.json
        // ====================================================================

        [Test]
        public void CoreEventsJson_MatchesContractCatalog_All58Events14Spans28AttributesAnd3SdkEvents()
        {
            string jsonPath = ResolveCoreEventsJsonPath();
            Assert.IsTrue(File.Exists(jsonPath), "Expected core_events.json at: " + jsonPath);

            string jsonText = File.ReadAllText(jsonPath, Encoding.UTF8);
            object rootObj = MiniJsonParser.Parse(jsonText);
            Dictionary<string, object> root = rootObj as Dictionary<string, object>;
            Assert.IsNotNull(root, "core_events.json root must be a JSON object.");

            // 1a. Verify all 14 spans in exact order
            List<object> spansJson = root["spans"] as List<object>;
            Assert.IsNotNull(spansJson);
            Assert.AreEqual(14, spansJson.Count);
            Assert.AreEqual(spansJson.Count, CoreSpans.All.Length);
            for (int i = 0; i < spansJson.Count; i++)
            {
                Dictionary<string, object> spanObj = spansJson[i] as Dictionary<string, object>;
                Assert.IsNotNull(spanObj, "Span entry " + i + " must be a JSON object.");
                Assert.AreEqual((string)spanObj["name"], CoreSpans.All[i], "Span mismatch at index " + i);
            }

            // 1b. Verify all 3 sdk_events in exact order + IsSdkEvent()
            List<object> sdkEventsJson = root["sdk_events"] as List<object>;
            Assert.IsNotNull(sdkEventsJson);
            Assert.AreEqual(3, sdkEventsJson.Count);
            Assert.AreEqual(sdkEventsJson.Count, CoreEventNames.SdkEvents.Length);
            HashSet<string> sdkSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < sdkEventsJson.Count; i++)
            {
                string sdkName = (string)sdkEventsJson[i];
                Assert.AreEqual(sdkName, CoreEventNames.SdkEvents[i], "SDK event mismatch at index " + i);
                Assert.IsTrue(CoreEventNames.IsSdkEvent(sdkName));
                sdkSet.Add(sdkName);
            }
            Assert.IsFalse(CoreEventNames.IsSdkEvent(null));
            Assert.IsFalse(CoreEventNames.IsSdkEvent(string.Empty));
            Assert.IsFalse(CoreEventNames.IsSdkEvent("custom_event"));

            // 1c. Verify all 58 events in exact order + TryGetMetadata parity
            List<object> eventsJson = root["events"] as List<object>;
            Assert.IsNotNull(eventsJson);
            Assert.AreEqual(58, eventsJson.Count);
            Assert.AreEqual(eventsJson.Count, CoreEventNames.All.Length);

            for (int i = 0; i < eventsJson.Count; i++)
            {
                Dictionary<string, object> ev = eventsJson[i] as Dictionary<string, object>;
                Assert.IsNotNull(ev, "Event entry " + i + " must be a JSON object.");

                string name = (string)ev["name"];
                string span = ev["span"] as string;
                string expectedSpan = string.IsNullOrEmpty(span) ? null : span;
                string roleStr = (string)ev["role"];
                bool carriesOutcome = (bool)ev["carries_outcome"];

                CoreEventRole expectedRole;
                if (roleStr == "OPENS") expectedRole = CoreEventRole.Opens;
                else if (roleStr == "CLOSES") expectedRole = CoreEventRole.Closes;
                else if (roleStr == "NONE") expectedRole = CoreEventRole.None;
                else throw new AssertionException("Unexpected role '" + roleStr + "' for event " + name);

                Assert.AreEqual(name, CoreEventNames.All[i], "CoreEventNames.All order mismatch at index " + i);
                Assert.IsTrue(CoreEventNames.TryGetMetadata(name, out CoreEventMetadata meta), "Missing metadata for " + name);
                Assert.AreEqual(name, meta.Name);
                Assert.AreEqual(expectedSpan, meta.DefaultSpan, "DefaultSpan mismatch for " + name);
                Assert.AreEqual(expectedRole, meta.Role, "Role mismatch for " + name);
                Assert.AreEqual(carriesOutcome, meta.CarriesOutcome, "CarriesOutcome mismatch for " + name);
                Assert.AreEqual(sdkSet.Contains(name), CoreEventNames.IsSdkEvent(name), "IsSdkEvent mismatch for " + name);
            }

            // 1d. Verify all 28 standard attributes (25 scalar + 3 family prefixes)
            List<object> attrsJson = root["attributes"] as List<object>;
            Assert.IsNotNull(attrsJson);
            Assert.AreEqual(28, attrsJson.Count);

            HashSet<string> catalogAttrKeys = new HashSet<string>(StringComparer.Ordinal);
            FieldInfo[] attrFields = typeof(StandardAttributes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < attrFields.Length; i++)
            {
                if (attrFields[i].IsLiteral && attrFields[i].FieldType == typeof(string))
                {
                    catalogAttrKeys.Add((string)attrFields[i].GetRawConstantValue());
                }
            }

            Assert.AreEqual(28, catalogAttrKeys.Count, "StandardAttributes must define all 28 attribute keys/prefixes.");
            for (int i = 0; i < attrsJson.Count; i++)
            {
                Dictionary<string, object> attr = attrsJson[i] as Dictionary<string, object>;
                string key = (string)attr["key"];
                Assert.IsTrue(catalogAttrKeys.Contains(key), "StandardAttributes missing key: " + key);
            }

            Assert.AreEqual("balance_coins", StandardAttributes.BalanceKey("coins"));
            Assert.AreEqual("balance_", StandardAttributes.BalanceKey(null));
            Assert.AreEqual("upgrade_speed", StandardAttributes.UpgradeKey("speed"));
            Assert.AreEqual("upgrade_", StandardAttributes.UpgradeKey(string.Empty));
            Assert.AreEqual("temporary_modifier_double_xp", StandardAttributes.TemporaryModifierKey("double_xp"));
            Assert.AreEqual("temporary_modifier_", StandardAttributes.TemporaryModifierKey(null));

            // 1e. Rule 19: CoreEventSender must NOT expose AppBackgrounded / AppForegrounded / AppQuit
            Type senderType = typeof(CoreEventSender);
            Assert.IsNull(senderType.GetMethod("AppBackgrounded", BindingFlags.Public | BindingFlags.Instance));
            Assert.IsNull(senderType.GetMethod("AppForegrounded", BindingFlags.Public | BindingFlags.Instance));
            Assert.IsNull(senderType.GetMethod("AppQuit", BindingFlags.Public | BindingFlags.Instance));
        }

        // ====================================================================
        // 2. Decision 178 ("amount") + All 44 New & Updated CoreEventSender Methods
        // ====================================================================

        private sealed class TrackerEventSink : IEventSink
        {
            private readonly EventAndSpanTracker _tracker;
            public long NowUnityUs = 100000L;

            public TrackerEventSink(EventAndSpanTracker tracker)
            {
                _tracker = tracker;
            }

            public void SendEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
            {
                NowUnityUs += 1000L;
                _tracker.RecordEvent(eventName, eventData, false, null, span, NowUnityUs);
            }

            public void SendOutcomeEvent(string eventName, string outcome, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
            {
                NowUnityUs += 1000L;
                _tracker.RecordEvent(eventName, eventData, true, outcome, span, NowUnityUs);
            }
        }

        [Test]
        public void CoreEventSender_PurchaseUsesAmountKey_AndAllNewAndUpdatedCoreEventsRoundTrip()
        {
            WindowCallOrder callOrder = new WindowCallOrder();
            EventAndSpanTracker tracker = new EventAndSpanTracker(callOrder);
            TrackerEventSink sink = new TrackerEventSink(tracker);
            CoreEventSender sender = new CoreEventSender(sink);

            // Updated original methods (Decision 178 amount + id/entry_point/trigger)
            sender.Purchase("gems_100", 9.99, "USD", Outcomes.Converted, reason: "ok", quantity: 2, transactionId: "tx-16", id: "iap-1", entryPoint: "shop_banner");
            sender.LevelStarted("lvl-1", attemptNumber: 1, difficulty: 0.5);
            sender.LevelSucceeded("lvl-1", score: 1500, duration: 30.5, attemptNumber: 1, trigger: "goal_reached");
            sender.LevelStarted("lvl-2", attemptNumber: 2, difficulty: 0.8);
            sender.LevelFailed("lvl-2", score: 200, duration: 12.0, attemptNumber: 2, trigger: "out_of_moves");
            sender.AdStarted("rewarded", placement: "revive", adsInSet: 1, adNumber: 1, id: "ad-1");
            sender.AdFinished("rewarded", placement: "revive", completed: true, adsInSet: 1, adNumber: 1, id: "ad-1");
            sender.AdRevenue("rewarded", 0.03, "USD", Outcomes.Converted, network: "admob", reason: "watched", id: "ad-1");
            sender.PurchaseViewOpened("bundle", product: "starter", amount: 4.99, currency: "USD", id: "pv-1", entryPoint: "lobby");
            sender.PurchaseViewClosed("bundle", product: "starter", amount: 4.99, currency: "USD", reason: "bought", id: "pv-1", entryPoint: "lobby");

            // All 44 new game-sent core events
            sender.LevelFinished("lvl-3", score: 999, attemptNumber: 1);
            sender.TutorialStepStarted("step_1");
            sender.TutorialStepFinished("step_1");
            sender.CheckpointReached("boss_gate");
            sender.PlayerLevelIncrease(5, 1, "xp_cap");
            sender.PlayerXpIncreased(250, "quest_complete");
            sender.RewardedOfferShown("ro-1", "extra_life", 1, "level_failed");
            sender.RewardedOfferHidden("ro-1", "extra_life", 1, "level_failed", "accepted");
            sender.PopupShown("in_game_purchase", "low_coins");
            sender.PopupAccepted("in_game_purchase", "low_coins");
            sender.PopupClosed("in_game_purchase", "low_coins");
            sender.ButtonShown("shop", "hud");
            sender.ButtonClicked("shop", "hud");
            sender.ButtonHidden("shop", "hud");
            sender.VirtualCurrencyGained("coins", 500, "level_win");
            sender.VirtualCurrencySpent("coins", 100, "sword_upgrade");
            sender.GamblingWagerAction("poker", "chips", 50, "raise", "button");
            sender.GamblingDecision("blackjack", "chips", 25, "hit");
            sender.GamblingAutoToggled("slots", "on");
            sender.UpgradeGained("speed", 2, "shop");
            sender.UpgradeLost("speed", 1, "reset");
            sender.TemporaryModifierGained("double_xp", 1, "potion");
            sender.TemporaryModifierLost("double_xp", 1, "expired");
            sender.AchievementEarned("first_victory");
            sender.CutsceneStarted("intro_01");
            sender.CutsceneSkipped("intro_01", 4.25);
            sender.CutsceneStarted("outro_01");
            sender.CutsceneFinished("outro_01");
            sender.NpcChatStarted("blacksmith_01");
            sender.NpcChatProgressed("blacksmith_01", 420.5);
            sender.NpcChatFinished("blacksmith_01");
            sender.ItemEquipped("iron_sword", "weapon");
            sender.FightStarted("arena", 3, 450.0);
            sender.FightWon("arena", 3, 40.0);
            sender.FightStarted("boss", 1, 1000.0);
            sender.FightLost("boss", 1, 320.0, 0);
            sender.PlayerDied();
            sender.SettingsOpened();
            sender.SettingsChanged("music", "off");
            sender.SettingsClosed();
            sender.HintOffered("puzzle_3");
            sender.HintAccepted("puzzle_3");
            sender.HintRejected("puzzle_4");
            sender.MapOpened();
            sender.MapClosed();
            sender.GameplayEvent("jump_combo");

            Batch batch = new Batch
            {
                Header = new Header
                {
                    IdOrg = "org",
                    IdDeployment = "dep",
                    IdSource = "src",
                    IdSession = "ses-m16",
                    Sequence = 1,
                    SchemaVersion = BatchConstants.SchemaVersion
                }
            };
            tracker.FlushWindowTo(batch);
            Assert.AreEqual(56, batch.Events.Count);
            Assert.AreEqual(0, tracker.OpenSpanCount, "All opened spans should be cleanly closed.");

            // Round-trip through Protobuf wire codec
            ProtobufWireWriter writer = new ProtobufWireWriter();
            Assert.IsTrue(BatchProtobufCodec.TryEncodeBatch(batch, writer, out string encErr), encErr);
            byte[] wire = writer.ToArray();
            Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(wire, 0, wire.Length, out Batch dec, out string decErr), decErr);
            Assert.AreEqual(56, dec.Events.Count);

            // Verify Decision 178: in_app_purchase uses "amount" (NEVER "price") + id + entry_point
            GameEvent purchase = dec.Events[0];
            Assert.AreEqual(CoreEventNames.InAppPurchase, purchase.Name);
            Assert.AreEqual(Value.FromNumber(9.99), purchase.Fields["amount"]);
            Assert.IsFalse(purchase.Fields.ContainsKey("price"), "Decision 178: in_app_purchase must NOT write 'price'.");
            Assert.AreEqual(Value.FromText("iap-1"), purchase.Fields["id"]);
            Assert.AreEqual(Value.FromText("shop_banner"), purchase.Fields["entry_point"]);

            // Verify updated original fields
            Assert.AreEqual(Value.FromText("goal_reached"), dec.Events[2].Fields["trigger"]);
            Assert.AreEqual(Value.FromText("out_of_moves"), dec.Events[4].Fields["trigger"]);
            Assert.AreEqual(Value.FromText("ad-1"), dec.Events[5].Fields["id"]);
            Assert.AreEqual(Value.FromText("ad-1"), dec.Events[6].Fields["id"]);
            Assert.AreEqual(Value.FromText("ad-1"), dec.Events[7].Fields["id"]);
            Assert.AreEqual(Value.FromText("pv-1"), dec.Events[8].Fields["id"]);
            Assert.AreEqual(Value.FromText("lobby"), dec.Events[8].Fields["entry_point"]);
            Assert.AreEqual(Value.FromText("pv-1"), dec.Events[9].Fields["id"]);
            Assert.AreEqual(Value.FromText("lobby"), dec.Events[9].Fields["entry_point"]);

            // Verify representative new events & span pairs
            Assert.AreEqual(CoreEventNames.GameLevelFinished, dec.Events[10].Name);
            Assert.AreEqual(Value.FromNumber(999), dec.Events[10].Fields["score"]);

            // tutorial_or_onboarding span open/close
            Assert.AreEqual(CoreSpans.TutorialOrOnboarding, dec.Events[11].SpanName);
            Assert.AreEqual(SpanMarker.Open, dec.Events[11].SpanMarker);
            Assert.AreEqual(SpanMarker.Close, dec.Events[12].SpanMarker);
            Assert.AreEqual(dec.Events[11].SpanNumber, dec.Events[12].SpanNumber);

            // rewarded_offer span open/close
            Assert.AreEqual(CoreSpans.RewardedOffer, dec.Events[16].SpanName);
            Assert.AreEqual(dec.Events[16].SpanNumber, dec.Events[17].SpanNumber);
            Assert.AreEqual(Value.FromText("accepted"), dec.Events[17].Fields["reason"]);

            // popup span open/close + accepted (NONE)
            Assert.AreEqual(CoreSpans.Popup, dec.Events[18].SpanName);
            Assert.AreEqual(SpanMarker.Open, dec.Events[18].SpanMarker);
            Assert.AreEqual(SpanMarker.Unspecified, dec.Events[19].SpanMarker);
            Assert.AreEqual(SpanMarker.Close, dec.Events[20].SpanMarker);
            Assert.AreEqual(dec.Events[18].SpanNumber, dec.Events[20].SpanNumber);

            // cutscene span open -> skipped, and open -> finished
            Assert.AreEqual(CoreSpans.Cutscene, dec.Events[34].SpanName);
            Assert.AreEqual(dec.Events[34].SpanNumber, dec.Events[35].SpanNumber);
            Assert.AreEqual(Value.FromNumber(4.25), dec.Events[35].Fields["time_elapsed_seconds"]);
            Assert.AreEqual(dec.Events[36].SpanNumber, dec.Events[37].SpanNumber);

            // npc_chat span open -> progressed (NONE) -> finished
            Assert.AreEqual(CoreSpans.NpcChat, dec.Events[38].SpanName);
            Assert.AreEqual(SpanMarker.Unspecified, dec.Events[39].SpanMarker);
            Assert.AreEqual(Value.FromNumber(420.5), dec.Events[39].Fields["reaction_time_ms"]);
            Assert.AreEqual(dec.Events[38].SpanNumber, dec.Events[40].SpanNumber);

            // fight span open -> won, and open -> lost
            Assert.AreEqual(CoreSpans.Fight, dec.Events[42].SpanName);
            Assert.AreEqual(dec.Events[42].SpanNumber, dec.Events[43].SpanNumber);
            Assert.AreEqual(Value.FromNumber(40.0), dec.Events[43].Fields["player_health_lost"]);
            Assert.AreEqual(dec.Events[44].SpanNumber, dec.Events[45].SpanNumber);
            Assert.AreEqual(Value.FromNumber(320.0), dec.Events[45].Fields["total_opponent_health_remaining"]);
            Assert.AreEqual(Value.FromNumber(0), dec.Events[45].Fields["number_of_opponents_defeated"]);

            // player_died, settings, hint, map, gamplay_event
            Assert.AreEqual(CoreEventNames.PlayerDied, dec.Events[46].Name);
            Assert.AreEqual(0, dec.Events[46].Fields.Count);
            Assert.AreEqual(CoreSpans.Settings, dec.Events[47].SpanName);
            Assert.AreEqual(dec.Events[47].SpanNumber, dec.Events[49].SpanNumber);
            Assert.AreEqual(CoreSpans.Map, dec.Events[53].SpanName);
            Assert.AreEqual(dec.Events[53].SpanNumber, dec.Events[54].SpanNumber);
            Assert.AreEqual("gamplay_event", dec.Events[55].Name);
            Assert.AreEqual(Value.FromText("jump_combo"), dec.Events[55].Fields["type"]);

            // Verify StandardAttributes work with StateTracker
            StateTracker state = new StateTracker(callOrder);
            Assert.IsTrue(state.SetAttribute(StandardAttributes.PlayerHealth, Value.FromNumber(100), 1000L));
            Assert.IsTrue(state.SetAttribute(StandardAttributes.BalanceKey("coins"), Value.FromNumber(500), 2000L));
            Assert.IsTrue(state.SetAttribute(StandardAttributes.UpgradeKey("speed"), Value.FromNumber(2), 3000L));
            Assert.IsTrue(state.SetAttribute(StandardAttributes.TemporaryModifierKey("double_xp"), Value.FromText("enabled"), 4000L));
            Assert.AreEqual(4, state.CurrentState.Count);
        }

        // ====================================================================
        // 3. Rule 19 Automatic SDK Lifecycle Events
        // ====================================================================

        [Test]
        public void Rule19_ShortPauseResume_EmitsAppBackgroundedAndAppForegroundedWithMatchingSpan()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-r19-short", "tok-1", clock.WallUtcMs, newSessionAfterS: 300u));
                rt.StartSession("https://cp.stage", "key");

                clock.AdvanceUs(1000000L);
                rt.OnApplicationPause(true);

                // Paused batch contains app_backgrounded opening "backgrounded" span #1
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.AreEqual(2, http.Calls.Count);
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch pausedBatch, out string err1), err1);
                Assert.AreEqual(CloseReason.Paused, pausedBatch.Header.CloseReason);
                Assert.AreEqual(1, pausedBatch.Events.Count);
                Assert.AreEqual(CoreEventNames.AppBackgrounded, pausedBatch.Events[0].Name);
                Assert.AreEqual(CoreSpans.Backgrounded, pausedBatch.Events[0].SpanName);
                Assert.AreEqual(SpanMarker.Open, pausedBatch.Events[0].SpanMarker);
                Assert.AreEqual(1u, pausedBatch.Events[0].SpanNumber);
                Assert.AreEqual(1, rt.GetStatusSnapshot().OpenSpansCount, "backgrounded span must remain open while paused.");

                // Short pause (10s < 300s) -> same session resumes and emits app_foregrounded closing #1
                clock.AdvanceUs(10000000L);
                rt.OnApplicationPause(false);
                Assert.AreEqual(0, rt.GetStatusSnapshot().OpenSpansCount, "app_foregrounded must close backgrounded span.");

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[2].BodyCopy, 0, http.Calls[2].BodyCopy.Length, out Batch resumedBatch, out string err2), err2);
                Assert.AreEqual("ses-r19-short", resumedBatch.Header.IdSession);
                Assert.AreEqual(1, resumedBatch.Carried.OpenSpans.Spans.Count);
                Assert.AreEqual(CoreSpans.Backgrounded, resumedBatch.Carried.OpenSpans.Spans[0].Name);
                Assert.AreEqual(1u, resumedBatch.Carried.OpenSpans.Spans[0].Number);
                Assert.AreEqual(1, resumedBatch.Events.Count);
                Assert.AreEqual(CoreEventNames.AppForegrounded, resumedBatch.Events[0].Name);
                Assert.AreEqual(CoreSpans.Backgrounded, resumedBatch.Events[0].SpanName);
                Assert.AreEqual(SpanMarker.Close, resumedBatch.Events[0].SpanMarker);
                Assert.AreEqual(1u, resumedBatch.Events[0].SpanNumber);
            }
        }

        [Test]
        public void Rule19_LongPauseStartsNewSession_EmitsOrphanAppForegroundedWithSpanNumberZero()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-old", "tok-1", clock.WallUtcMs, newSessionAfterS: 300u));
                rt.StartSession("https://cp.stage", "key");

                clock.AdvanceUs(1000000L);
                rt.OnApplicationPause(true);

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch oldPaused, out _));
                Assert.AreEqual(CoreEventNames.AppBackgrounded, oldPaused.Events[0].Name);
                Assert.AreEqual(SpanMarker.Open, oldPaused.Events[0].SpanMarker);
                Assert.AreEqual(1u, oldPaused.Events[0].SpanNumber);

                // Away 305s > new_session_after_s (300s) -> old session ends leaving backgrounded open;
                // new session starts and immediately emits app_foregrounded as an orphan close (span_number = 0).
                clock.AdvanceUs(305000000L);
                http.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-new", "tok-2", clock.WallUtcMs, newSessionAfterS: 300u));
                rt.OnApplicationPause(false);

                Assert.AreEqual("ses-new", rt.GetStatusSnapshot().ActiveSessionId);
                Assert.AreEqual(0, rt.GetStatusSnapshot().OpenSpansCount);

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();

                RecordedHttpCall upload = http.Calls[http.Calls.Count - 1];
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(upload.BodyCopy, 0, upload.BodyCopy.Length, out Batch newBatch, out string decErr), decErr);
                Assert.AreEqual("ses-new", newBatch.Header.IdSession);
                Assert.AreEqual(1UL, newBatch.Header.Sequence);
                Assert.AreEqual(0, newBatch.Carried.OpenSpans.Spans.Count);
                Assert.AreEqual(1, newBatch.Events.Count);
                Assert.AreEqual(CoreEventNames.AppForegrounded, newBatch.Events[0].Name);
                Assert.AreEqual(CoreSpans.Backgrounded, newBatch.Events[0].SpanName);
                Assert.AreEqual(SpanMarker.Close, newBatch.Events[0].SpanMarker);
                Assert.AreEqual(0u, newBatch.Events[0].SpanNumber, "Rule 19 + Rule 8: app_foregrounded in new session must have span_number = 0.");
            }
        }

        [Test]
        public void Rule19_OnApplicationQuitEmitsAppQuit_ShutdownAndDisposeDoNot()
        {
            // Case A: OnApplicationQuit() -> emits app_quit in CloseReason.Quit batch
            string quitDir = Path.Combine(_tempDir, "quit_case");
            Directory.CreateDirectory(quitDir);
            FakeClock clockA = new FakeClock();
            MockHttpTransport httpA = new MockHttpTransport();
            AsparagusRuntime rtQuit = CreateRuntime(clockA, httpA, quitDir);
            try
            {
                httpA.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-quit", "tok-q", clockA.WallUtcMs, newSessionAfterS: 300u));
                rtQuit.StartSession("https://cp.stage", "key");
                clockA.AdvanceUs(1000000L);
                rtQuit.OnApplicationQuit();
            }
            finally
            {
                rtQuit.Dispose();
            }

            Batch quitBatch = ReadSingleQueuedBatch(quitDir, clockA.WallUtcMs);
            Assert.IsNotNull(quitBatch, "Expected persisted quit batch on disk.");
            Assert.AreEqual(CloseReason.Quit, quitBatch.Header.CloseReason);
            Assert.AreEqual(1, quitBatch.Events.Count);
            Assert.AreEqual(CoreEventNames.AppQuit, quitBatch.Events[0].Name);
            Assert.AreEqual(string.Empty, quitBatch.Events[0].SpanName);
            Assert.AreEqual(SpanMarker.Unspecified, quitBatch.Events[0].SpanMarker);
            Assert.AreEqual(0u, quitBatch.Events[0].SpanNumber);

            // Case B: Shutdown() / Dispose() -> does NOT emit app_quit
            string shutdownDir = Path.Combine(_tempDir, "shutdown_case");
            Directory.CreateDirectory(shutdownDir);
            FakeClock clockB = new FakeClock();
            MockHttpTransport httpB = new MockHttpTransport();
            using (AsparagusRuntime rtShutdown = CreateRuntime(clockB, httpB, shutdownDir))
            {
                httpB.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-sd", "tok-s", clockB.WallUtcMs, newSessionAfterS: 300u));
                rtShutdown.StartSession("https://cp.stage", "key");
                clockB.AdvanceUs(1000000L);
                rtShutdown.Shutdown();
            }

            Batch shutdownBatch = ReadSingleQueuedBatch(shutdownDir, clockB.WallUtcMs);
            Assert.IsNotNull(shutdownBatch, "Expected persisted shutdown batch on disk.");
            Assert.AreEqual(CloseReason.Quit, shutdownBatch.Header.CloseReason);
            Assert.AreEqual(0, shutdownBatch.Events.Count, "Programmatic Shutdown/Dispose must not emit app_quit.");
        }

        [Test]
        public void Rule19_DuplicateManualGameSendOfLifecycleEvents_HandledCleanlyByRules7And8()
        {
            FakeClock clock = new FakeClock();
            MockHttpTransport http = new MockHttpTransport();

            using (AsparagusRuntime rt = CreateRuntime(clock, http))
            {
                http.EnqueueJson(200L, MakeSessionStartSuccessJson("ses-dup", "tok-d", clock.WallUtcMs, newSessionAfterS: 300u));
                rt.StartSession("https://cp.stage", "key");

                // Game manually sends app_backgrounded before SDK pauses (Rule 7 duplicate open)
                Assert.DoesNotThrow(() => rt.SendEvent(CoreEventNames.AppBackgrounded));
                clock.AdvanceUs(1000000L);
                Assert.DoesNotThrow(() => rt.OnApplicationPause(true));

                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[1].BodyCopy, 0, http.Calls[1].BodyCopy.Length, out Batch pausedBatch, out _));
                Assert.AreEqual(2, pausedBatch.Events.Count);
                Assert.AreEqual(CoreEventNames.AppBackgrounded, pausedBatch.Events[0].Name);
                Assert.AreEqual(1u, pausedBatch.Events[0].SpanNumber);
                Assert.AreEqual(CoreEventNames.AppBackgrounded, pausedBatch.Events[1].Name);
                Assert.AreEqual(2u, pausedBatch.Events[1].SpanNumber, "Rule 7: second open gets a new span number.");

                // SDK resumes (closes #2), then game manually sends duplicate app_foregrounded (Rule 8 orphan close #0)
                clock.AdvanceUs(5000000L);
                Assert.DoesNotThrow(() => rt.OnApplicationPause(false));
                Assert.DoesNotThrow(() => rt.SendEvent(CoreEventNames.AppForegrounded));

                Assert.IsTrue(rt.ForceCloseCurrentWindow(CloseReason.WindowFull));
                http.EnqueueResponse(200L, new byte[] { 0x08, 0x01 });
                rt.Tick();
                Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(http.Calls[2].BodyCopy, 0, http.Calls[2].BodyCopy.Length, out Batch resumedBatch, out _));
                Assert.AreEqual(2, resumedBatch.Events.Count);
                Assert.AreEqual(CoreEventNames.AppForegrounded, resumedBatch.Events[0].Name);
                Assert.AreEqual(SpanMarker.Close, resumedBatch.Events[0].SpanMarker);
                Assert.AreEqual(2u, resumedBatch.Events[0].SpanNumber);
                Assert.AreEqual(CoreEventNames.AppForegrounded, resumedBatch.Events[1].Name);
                Assert.AreEqual(SpanMarker.Close, resumedBatch.Events[1].SpanMarker);
                Assert.AreEqual(0u, resumedBatch.Events[1].SpanNumber, "Rule 8: duplicate close when span is not open gets span_number = 0.");
            }
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        private static string ResolveCoreEventsJsonPath([CallerFilePath] string thisFilePath = "")
        {
            if (!string.IsNullOrEmpty(thisFilePath))
            {
                string dir = Path.GetDirectoryName(thisFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    string candidate = Path.GetFullPath(Path.Combine(dir, "..", "..", "Runtime", "Contracts", "Data", "core_events.json"));
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            string cwdCandidate = Path.Combine(Environment.CurrentDirectory, "Runtime", "Contracts", "Data", "core_events.json");
            if (File.Exists(cwdCandidate))
            {
                return cwdCandidate;
            }

            return Path.Combine(Environment.CurrentDirectory, "Packages", "com.nx10.asparagus", "Runtime", "Contracts", "Data", "core_events.json");
        }

        private static Batch ReadSingleQueuedBatch(string storageDir, long nowUtcMs)
        {
            DiskBatchQueue q = new DiskBatchQueue(storageDir);
            q.LoadFromDisk(nowUtcMs);
            Assert.IsTrue(q.TryPeekOldest(nowUtcMs, out QueuedBatchMetadata entry), "Expected at least one queued batch on disk.");
            Assert.IsTrue(q.TryReadPayload(in entry, out byte[] payload), "Failed to read queued batch payload.");
            Assert.IsTrue(BatchProtobufCodec.TryDecodeBatch(payload, 0, payload.Length, out Batch decoded, out string err), err);
            return decoded;
        }

        private AsparagusRuntime CreateRuntime(FakeClock clock, MockHttpTransport http, string storageDir = null)
        {
            return new AsparagusRuntime(new AsparagusRuntimeOptions
            {
                StorageBaseDirectory = storageDir ?? _tempDir,
                ClockSource = clock,
                HttpTransport = http,
                MotionSource = new FakeMotionSource(),
                TouchSource = new FakeTouchSource(),
                ScreenInfoProvider = new FakeScreenInfoProvider(),
                SystemStateProvider = new FakeSystemStateProvider(),
                DeviceMetadataProvider = new FakeDeviceMetadataProvider(),
                RunWorkerSynchronouslyForTests = true,
                AutoLoadDiskQueueOnStart = false
            });
        }

        private static string MakeSessionStartSuccessJson(string sessionId, string token, long serverUtcMs, uint newSessionAfterS)
        {
            return "{"
                + "\"status\":\"success\","
                + "\"data\":{"
                + "\"id_org\":\"org-1\","
                + "\"id_deployment\":\"dep-1\","
                + "\"id_source\":\"src-1\","
                + "\"id_session\":\"" + sessionId + "\","
                + "\"token\":\"" + token + "\","
                + "\"token_expires_utc_ms\":\"" + (serverUtcMs + 86400000L).ToString(CultureInfo.InvariantCulture) + "\","
                + "\"server_utc_ms\":\"" + serverUtcMs.ToString(CultureInfo.InvariantCulture) + "\","
                + "\"batch_endpoint\":\"https://intake.stage/batches\","
                + "\"settings\":{\"version\":\"v9\",\"collect\":true,\"batch_length_s\":60,\"compress\":false,\"new_session_after_s\":" + newSessionAfterS.ToString(CultureInfo.InvariantCulture) + "}"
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

        private sealed class FakeScreenInfoProvider : IScreenInfoProvider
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
                    DeviceIdentifier = "dev-m16",
                    Platform = Platform.Android,
                    AppVersion = string.IsNullOrEmpty(appVersionOverride) ? "1.0.0" : appVersionOverride,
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

        /// <summary>
        /// Dependency-free JSON parser used strictly in tests to verify Runtime/Contracts/Data/core_events.json parity.
        /// </summary>
        private sealed class MiniJsonParser
        {
            private readonly string _json;
            private int _pos;

            private MiniJsonParser(string json)
            {
                _json = json;
            }

            public static object Parse(string json)
            {
                MiniJsonParser p = new MiniJsonParser(json);
                return p.ParseValue();
            }

            private void SkipWhitespace()
            {
                while (_pos < _json.Length)
                {
                    char c = _json[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') _pos++;
                    else break;
                }
            }

            private object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _json.Length) throw new FormatException("Unexpected end of JSON.");
                char c = _json[_pos];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't') { ExpectLiteral("true"); return true; }
                if (c == 'f') { ExpectLiteral("false"); return false; }
                if (c == 'n') { ExpectLiteral("null"); return null; }
                return ParseNumber();
            }

            private Dictionary<string, object> ParseObject()
            {
                _pos++; // '{'
                Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWhitespace();
                if (_pos < _json.Length && _json[_pos] == '}')
                {
                    _pos++;
                    return dict;
                }

                while (_pos < _json.Length)
                {
                    SkipWhitespace();
                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _json.Length || _json[_pos] != ':') throw new FormatException("Expected ':' in JSON object.");
                    _pos++;
                    dict[key] = ParseValue();
                    SkipWhitespace();
                    if (_pos < _json.Length && _json[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _json.Length && _json[_pos] == '}')
                    {
                        _pos++;
                        return dict;
                    }
                    throw new FormatException("Expected ',' or '}' in JSON object.");
                }

                throw new FormatException("Unterminated JSON object.");
            }

            private List<object> ParseArray()
            {
                _pos++; // '['
                List<object> list = new List<object>();
                SkipWhitespace();
                if (_pos < _json.Length && _json[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (_pos < _json.Length)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    if (_pos < _json.Length && _json[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _json.Length && _json[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }
                    throw new FormatException("Expected ',' or ']' in JSON array.");
                }

                throw new FormatException("Unterminated JSON array.");
            }

            private string ParseString()
            {
                if (_json[_pos] != '"') throw new FormatException("Expected '\"'.");
                _pos++;
                StringBuilder sb = new StringBuilder();
                while (_pos < _json.Length)
                {
                    char c = _json[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (_pos >= _json.Length) throw new FormatException("Unterminated escape.");
                        char esc = _json[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                string hex = _json.Substring(_pos, 4);
                                _pos += 4;
                                sb.Append((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                                break;
                            default:
                                sb.Append(esc);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private double ParseNumber()
            {
                int start = _pos;
                while (_pos < _json.Length)
                {
                    char c = _json[_pos];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') _pos++;
                    else break;
                }
                return double.Parse(_json.Substring(start, _pos - start), CultureInfo.InvariantCulture);
            }

            private void ExpectLiteral(string lit)
            {
                if (_pos + lit.Length > _json.Length || string.CompareOrdinal(_json, _pos, lit, 0, lit.Length) != 0)
                {
                    throw new FormatException("Expected '" + lit + "'.");
                }
                _pos += lit.Length;
            }
        }
    }
}
