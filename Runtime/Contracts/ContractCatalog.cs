using System;

namespace Asparagus.Sdk.Contracts
{
    /// <summary>
    /// All fourteen core span names defined in <c>core_events.json</c> (Event Standard v8 / contract-v9).
    /// </summary>
    public static class CoreSpans
    {
        public const string Level = "level";
        public const string Ad = "ad";
        public const string PurchaseView = "purchase_view";
        public const string Round = "round";
        public const string RewardedOffer = "rewarded_offer";
        public const string Backgrounded = "backgrounded";
        public const string Settings = "settings";
        public const string Popup = "popup";
        public const string TutorialOrOnboarding = "tutorial_or_onboarding";
        public const string Banner = "banner";
        public const string Cutscene = "cutscene";
        public const string NpcChat = "npc_chat";
        public const string Fight = "fight";
        public const string Map = "map";

        public static readonly string[] All =
        {
            Level,
            Ad,
            PurchaseView,
            Round,
            RewardedOffer,
            Backgrounded,
            Settings,
            Popup,
            TutorialOrOnboarding,
            Banner,
            Cutscene,
            NpcChat,
            Fight,
            Map
        };

        /// <summary>
        /// Formats an ad span name: <c>"ad"</c> if <paramref name="adType"/> is null or empty,
        /// otherwise <c>"ad_" + adType</c>.
        /// </summary>
        public static string AdForType(string adType)
        {
            return string.IsNullOrEmpty(adType) ? Ad : "ad_" + adType;
        }
    }

    public enum CoreEventRole : byte
    {
        None = 0,
        Opens = 1,
        Closes = 2
    }

    public readonly struct CoreEventMetadata
    {
        public readonly string Name;
        public readonly string DefaultSpan;
        public readonly CoreEventRole Role;
        public readonly bool CarriesOutcome;

        public CoreEventMetadata(string name, string defaultSpan, CoreEventRole role, bool carriesOutcome)
        {
            Name = name;
            DefaultSpan = defaultSpan;
            Role = role;
            CarriesOutcome = carriesOutcome;
        }
    }

    /// <summary>
    /// Names and zero-allocation role metadata lookup for all 58 core events in <c>core_events.json</c>.
    /// </summary>
    public static class CoreEventNames
    {
        public const string GameLevelStarted = "game_level_started";
        public const string GameLevelSucceeded = "game_level_succeeded";
        public const string GameLevelFailed = "game_level_failed";
        public const string AdStarted = "ad_started";
        public const string AdFinished = "ad_finished";
        public const string AdRevenue = "ad_revenue";
        public const string InAppPurchase = "in_app_purchase";
        public const string InAppPurchaseViewOpened = "in_app_purchase_view_opened";
        public const string InAppPurchaseViewClosed = "in_app_purchase_view_closed";
        public const string GamblingRoundStarted = "gambling_round_started";
        public const string GamblingRoundFinished = "gambling_round_finished";
        public const string AppQuit = "app_quit";
        public const string AppBackgrounded = "app_backgrounded";
        public const string AppForegrounded = "app_foregrounded";
        public const string GameLevelFinished = "game_level_finished";
        public const string TutorialStepStarted = "tutorial_step_started";
        public const string TutorialStepFinished = "tutorial_step_finished";
        public const string CheckpointReached = "checkpoint_reached";
        public const string PlayerLevelIncrease = "player_level_increase";
        public const string PlayerXpIncreased = "player_xp_increased";
        public const string RewardedOfferShown = "rewarded_offer_shown";
        public const string RewardedOfferHidden = "rewarded_offer_hidden";
        public const string PopupShown = "popup_shown";
        public const string PopupAccepted = "popup_accepted";
        public const string PopupClosed = "popup_closed";
        public const string ButtonShown = "button_shown";
        public const string ButtonClicked = "button_clicked";
        public const string ButtonHidden = "button_hidden";
        public const string VirtualCurrencyGained = "virtual_currency_gained";
        public const string VirtualCurrencySpent = "virtual_currency_spent";
        public const string GamblingWagerAction = "gambling_wager_action";
        public const string GamblingDecision = "gambling_decision";
        public const string GamblingAutoToggled = "gambling_auto_toggled";
        public const string UpgradeGained = "upgrade_gained";
        public const string UpgradeLost = "upgrade_lost";
        public const string TemporaryModifierGained = "temporary_modifier_gained";
        public const string TemporaryModifierLost = "temporary_modifier_lost";
        public const string AchievementEarned = "achievement_earned";
        public const string CutsceneStarted = "cutscene_started";
        public const string CutsceneSkipped = "cutscene_skipped";
        public const string CutsceneFinished = "cutscene_finished";
        public const string NpcChatStarted = "npc_chat_started";
        public const string NpcChatProgressed = "npc_chat_progressed";
        public const string NpcChatFinished = "npc_chat_finished";
        public const string ItemEquipped = "item_equipped";
        public const string FightStarted = "fight_started";
        public const string FightWon = "fight_won";
        public const string FightLost = "fight_lost";
        public const string PlayerDied = "player_died";
        public const string SettingsOpened = "settings_opened";
        public const string SettingsClosed = "settings_closed";
        public const string SettingsChanged = "settings_changed";
        public const string HintOffered = "hint_offered";
        public const string HintAccepted = "hint_accepted";
        public const string HintRejected = "hint_rejected";
        public const string MapOpened = "map_opened";
        public const string MapClosed = "map_closed";
        public const string GameplayEvent = "gamplay_event";

        public static readonly string[] All =
        {
            GameLevelStarted,
            GameLevelSucceeded,
            GameLevelFailed,
            AdStarted,
            AdFinished,
            AdRevenue,
            InAppPurchase,
            InAppPurchaseViewOpened,
            InAppPurchaseViewClosed,
            GamblingRoundStarted,
            GamblingRoundFinished,
            AppQuit,
            AppBackgrounded,
            AppForegrounded,
            GameLevelFinished,
            TutorialStepStarted,
            TutorialStepFinished,
            CheckpointReached,
            PlayerLevelIncrease,
            PlayerXpIncreased,
            RewardedOfferShown,
            RewardedOfferHidden,
            PopupShown,
            PopupAccepted,
            PopupClosed,
            ButtonShown,
            ButtonClicked,
            ButtonHidden,
            VirtualCurrencyGained,
            VirtualCurrencySpent,
            GamblingWagerAction,
            GamblingDecision,
            GamblingAutoToggled,
            UpgradeGained,
            UpgradeLost,
            TemporaryModifierGained,
            TemporaryModifierLost,
            AchievementEarned,
            CutsceneStarted,
            CutsceneSkipped,
            CutsceneFinished,
            NpcChatStarted,
            NpcChatProgressed,
            NpcChatFinished,
            ItemEquipped,
            FightStarted,
            FightWon,
            FightLost,
            PlayerDied,
            SettingsOpened,
            SettingsClosed,
            SettingsChanged,
            HintOffered,
            HintAccepted,
            HintRejected,
            MapOpened,
            MapClosed,
            GameplayEvent
        };

        /// <summary>
        /// The three core events sent automatically by the SDK itself (Event Standard Rule 19).
        /// </summary>
        public static readonly string[] SdkEvents =
        {
            AppQuit,
            AppBackgrounded,
            AppForegrounded
        };

        public static bool IsSdkEvent(string eventName)
        {
            return eventName == AppQuit
                || eventName == AppBackgrounded
                || eventName == AppForegrounded;
        }

        public static bool TryGetMetadata(string eventName, out CoreEventMetadata metadata)
        {
            switch (eventName)
            {
                case GameLevelStarted:
                    metadata = new CoreEventMetadata(GameLevelStarted, CoreSpans.Level, CoreEventRole.Opens, false);
                    return true;
                case GameLevelSucceeded:
                    metadata = new CoreEventMetadata(GameLevelSucceeded, CoreSpans.Level, CoreEventRole.Closes, false);
                    return true;
                case GameLevelFailed:
                    metadata = new CoreEventMetadata(GameLevelFailed, CoreSpans.Level, CoreEventRole.Closes, false);
                    return true;
                case AdStarted:
                    metadata = new CoreEventMetadata(AdStarted, CoreSpans.Ad, CoreEventRole.Opens, false);
                    return true;
                case AdFinished:
                    metadata = new CoreEventMetadata(AdFinished, CoreSpans.Ad, CoreEventRole.Closes, false);
                    return true;
                case AdRevenue:
                    metadata = new CoreEventMetadata(AdRevenue, null, CoreEventRole.None, true);
                    return true;
                case InAppPurchase:
                    metadata = new CoreEventMetadata(InAppPurchase, null, CoreEventRole.None, true);
                    return true;
                case InAppPurchaseViewOpened:
                    metadata = new CoreEventMetadata(InAppPurchaseViewOpened, CoreSpans.PurchaseView, CoreEventRole.Opens, false);
                    return true;
                case InAppPurchaseViewClosed:
                    metadata = new CoreEventMetadata(InAppPurchaseViewClosed, CoreSpans.PurchaseView, CoreEventRole.Closes, false);
                    return true;
                case GamblingRoundStarted:
                    metadata = new CoreEventMetadata(GamblingRoundStarted, CoreSpans.Round, CoreEventRole.Opens, false);
                    return true;
                case GamblingRoundFinished:
                    metadata = new CoreEventMetadata(GamblingRoundFinished, CoreSpans.Round, CoreEventRole.Closes, false);
                    return true;
                case AppQuit:
                    metadata = new CoreEventMetadata(AppQuit, null, CoreEventRole.None, false);
                    return true;
                case AppBackgrounded:
                    metadata = new CoreEventMetadata(AppBackgrounded, CoreSpans.Backgrounded, CoreEventRole.Opens, false);
                    return true;
                case AppForegrounded:
                    metadata = new CoreEventMetadata(AppForegrounded, CoreSpans.Backgrounded, CoreEventRole.Closes, false);
                    return true;
                case GameLevelFinished:
                    metadata = new CoreEventMetadata(GameLevelFinished, null, CoreEventRole.None, false);
                    return true;
                case TutorialStepStarted:
                    metadata = new CoreEventMetadata(TutorialStepStarted, CoreSpans.TutorialOrOnboarding, CoreEventRole.Opens, false);
                    return true;
                case TutorialStepFinished:
                    metadata = new CoreEventMetadata(TutorialStepFinished, CoreSpans.TutorialOrOnboarding, CoreEventRole.Closes, false);
                    return true;
                case CheckpointReached:
                    metadata = new CoreEventMetadata(CheckpointReached, null, CoreEventRole.None, false);
                    return true;
                case PlayerLevelIncrease:
                    metadata = new CoreEventMetadata(PlayerLevelIncrease, null, CoreEventRole.None, false);
                    return true;
                case PlayerXpIncreased:
                    metadata = new CoreEventMetadata(PlayerXpIncreased, null, CoreEventRole.None, false);
                    return true;
                case RewardedOfferShown:
                    metadata = new CoreEventMetadata(RewardedOfferShown, CoreSpans.RewardedOffer, CoreEventRole.Opens, false);
                    return true;
                case RewardedOfferHidden:
                    metadata = new CoreEventMetadata(RewardedOfferHidden, CoreSpans.RewardedOffer, CoreEventRole.Closes, false);
                    return true;
                case PopupShown:
                    metadata = new CoreEventMetadata(PopupShown, CoreSpans.Popup, CoreEventRole.Opens, false);
                    return true;
                case PopupAccepted:
                    metadata = new CoreEventMetadata(PopupAccepted, null, CoreEventRole.None, false);
                    return true;
                case PopupClosed:
                    metadata = new CoreEventMetadata(PopupClosed, CoreSpans.Popup, CoreEventRole.Closes, false);
                    return true;
                case ButtonShown:
                    metadata = new CoreEventMetadata(ButtonShown, null, CoreEventRole.None, false);
                    return true;
                case ButtonClicked:
                    metadata = new CoreEventMetadata(ButtonClicked, null, CoreEventRole.None, false);
                    return true;
                case ButtonHidden:
                    metadata = new CoreEventMetadata(ButtonHidden, null, CoreEventRole.None, false);
                    return true;
                case VirtualCurrencyGained:
                    metadata = new CoreEventMetadata(VirtualCurrencyGained, null, CoreEventRole.None, false);
                    return true;
                case VirtualCurrencySpent:
                    metadata = new CoreEventMetadata(VirtualCurrencySpent, null, CoreEventRole.None, false);
                    return true;
                case GamblingWagerAction:
                    metadata = new CoreEventMetadata(GamblingWagerAction, null, CoreEventRole.None, false);
                    return true;
                case GamblingDecision:
                    metadata = new CoreEventMetadata(GamblingDecision, null, CoreEventRole.None, false);
                    return true;
                case GamblingAutoToggled:
                    metadata = new CoreEventMetadata(GamblingAutoToggled, null, CoreEventRole.None, false);
                    return true;
                case UpgradeGained:
                    metadata = new CoreEventMetadata(UpgradeGained, null, CoreEventRole.None, false);
                    return true;
                case UpgradeLost:
                    metadata = new CoreEventMetadata(UpgradeLost, null, CoreEventRole.None, false);
                    return true;
                case TemporaryModifierGained:
                    metadata = new CoreEventMetadata(TemporaryModifierGained, null, CoreEventRole.None, false);
                    return true;
                case TemporaryModifierLost:
                    metadata = new CoreEventMetadata(TemporaryModifierLost, null, CoreEventRole.None, false);
                    return true;
                case AchievementEarned:
                    metadata = new CoreEventMetadata(AchievementEarned, null, CoreEventRole.None, false);
                    return true;
                case CutsceneStarted:
                    metadata = new CoreEventMetadata(CutsceneStarted, CoreSpans.Cutscene, CoreEventRole.Opens, false);
                    return true;
                case CutsceneSkipped:
                    metadata = new CoreEventMetadata(CutsceneSkipped, CoreSpans.Cutscene, CoreEventRole.Closes, false);
                    return true;
                case CutsceneFinished:
                    metadata = new CoreEventMetadata(CutsceneFinished, CoreSpans.Cutscene, CoreEventRole.Closes, false);
                    return true;
                case NpcChatStarted:
                    metadata = new CoreEventMetadata(NpcChatStarted, CoreSpans.NpcChat, CoreEventRole.Opens, false);
                    return true;
                case NpcChatProgressed:
                    metadata = new CoreEventMetadata(NpcChatProgressed, null, CoreEventRole.None, false);
                    return true;
                case NpcChatFinished:
                    metadata = new CoreEventMetadata(NpcChatFinished, CoreSpans.NpcChat, CoreEventRole.Closes, false);
                    return true;
                case ItemEquipped:
                    metadata = new CoreEventMetadata(ItemEquipped, null, CoreEventRole.None, false);
                    return true;
                case FightStarted:
                    metadata = new CoreEventMetadata(FightStarted, CoreSpans.Fight, CoreEventRole.Opens, false);
                    return true;
                case FightWon:
                    metadata = new CoreEventMetadata(FightWon, CoreSpans.Fight, CoreEventRole.Closes, false);
                    return true;
                case FightLost:
                    metadata = new CoreEventMetadata(FightLost, CoreSpans.Fight, CoreEventRole.Closes, false);
                    return true;
                case PlayerDied:
                    metadata = new CoreEventMetadata(PlayerDied, null, CoreEventRole.None, false);
                    return true;
                case SettingsOpened:
                    metadata = new CoreEventMetadata(SettingsOpened, CoreSpans.Settings, CoreEventRole.Opens, false);
                    return true;
                case SettingsClosed:
                    metadata = new CoreEventMetadata(SettingsClosed, CoreSpans.Settings, CoreEventRole.Closes, false);
                    return true;
                case SettingsChanged:
                    metadata = new CoreEventMetadata(SettingsChanged, null, CoreEventRole.None, false);
                    return true;
                case HintOffered:
                    metadata = new CoreEventMetadata(HintOffered, null, CoreEventRole.None, false);
                    return true;
                case HintAccepted:
                    metadata = new CoreEventMetadata(HintAccepted, null, CoreEventRole.None, false);
                    return true;
                case HintRejected:
                    metadata = new CoreEventMetadata(HintRejected, null, CoreEventRole.None, false);
                    return true;
                case MapOpened:
                    metadata = new CoreEventMetadata(MapOpened, CoreSpans.Map, CoreEventRole.Opens, false);
                    return true;
                case MapClosed:
                    metadata = new CoreEventMetadata(MapClosed, CoreSpans.Map, CoreEventRole.Closes, false);
                    return true;
                case GameplayEvent:
                    metadata = new CoreEventMetadata(GameplayEvent, null, CoreEventRole.None, false);
                    return true;
                default:
                    metadata = default;
                    return false;
            }
        }

        public static CoreEventRole GetRole(string eventName)
        {
            return TryGetMetadata(eventName, out CoreEventMetadata metadata)
                ? metadata.Role
                : CoreEventRole.None;
        }
    }

    public static class StandardStateKeys
    {
        public const string GameLevel = "game_level";
        public const string View = "view";
        public const string Mode = "mode";
    }

    /// <summary>
    /// All 28 standard game state attributes (25 scalar keys and 3 prefix families) defined in <c>core_events.json</c>.
    /// </summary>
    public static class StandardAttributes
    {
        public const string GameLevel = "game_level";
        public const string TutorialStep = "tutorial_step";
        public const string PlayerLevel = "player_level";
        public const string PlayerXp = "player_xp";
        public const string NextPlayerLevelXp = "next_player_level_xp";
        public const string PlayerHealth = "player_health";
        public const string MaxPlayerHealth = "max_player_health";
        public const string PlayerStamina = "player_stamina";
        public const string MaxPlayerStamina = "max_player_stamina";
        public const string EquippedWeapon = "equipped_weapon";
        public const string EquippedShield = "equipped_shield";
        public const string EquippedArmour = "equipped_armour";
        public const string View = "view";
        public const string Location = "location";
        public const string SettingGraphicsQuality = "setting_graphics_quality";
        public const string SettingMusic = "setting_music";
        public const string BannerAdVisible = "banner_ad_visible";
        public const string InterstitialAdRateSeconds = "interstitial_ad_rate_seconds";
        public const string NoAds = "no_ads";
        public const string InTutorial = "in_tutorial";
        public const string WagerAmount = "wager_amount";
        public const string PotSize = "pot_size";
        public const string GamblingGameStage = "gambling_game_stage";
        public const string TotalActiveSaveSlots = "total_active_save_slots";
        public const string CurrentSaveSlot = "current_save_slot";

        public const string BalancePrefix = "balance_";
        public const string UpgradePrefix = "upgrade_";
        public const string TemporaryModifierPrefix = "temporary_modifier_";

        public static string BalanceKey(string currency)
        {
            return string.IsNullOrEmpty(currency) ? BalancePrefix : BalancePrefix + currency;
        }

        public static string UpgradeKey(string upgrade)
        {
            return string.IsNullOrEmpty(upgrade) ? UpgradePrefix : UpgradePrefix + upgrade;
        }

        public static string TemporaryModifierKey(string modifier)
        {
            return string.IsNullOrEmpty(modifier) ? TemporaryModifierPrefix : TemporaryModifierPrefix + modifier;
        }
    }

    public static class SdkStateKeys
    {
        public const string ReservedPrefix = "nx10_";
        public const string ScreenBrightness = "nx10_screen_brightness";
        public const string ScreenLocked = "nx10_screen_locked";

        public static bool IsReservedKey(string key)
        {
            return !string.IsNullOrEmpty(key) && key.StartsWith(ReservedPrefix, StringComparison.Ordinal);
        }
    }

    public static class Outcomes
    {
        public const string Converted = "Converted";
        public const string UnConverted = "UnConverted";
    }
}
