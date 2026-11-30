using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Asparagus.Sdk.Contracts
{
    /// <summary>
    /// Target sink for sending generic and outcome game events.
    /// </summary>
    public interface IEventSink
    {
        void SendEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string span = null);
        void SendOutcomeEvent(string eventName, string outcome, IReadOnlyDictionary<string, Value> eventData = null, string span = null);
    }

    /// <summary>
    /// Strongly-typed helper for sending all 55 game-sent core events defined in <c>core_events.json</c>
    /// (the three SDK lifecycle events <c>app_backgrounded</c>, <c>app_foregrounded</c>, and <c>app_quit</c>
    /// are emitted automatically by the SDK per Event Standard Rule 19).
    /// Reuses an internal scratch dictionary under a lightweight lock so core event calls incur
    /// zero per-call dictionary allocations while remaining thread-safe and non-throwing.
    /// </summary>
    public sealed class CoreEventSender
    {
        private const int ClosedTokenRingSize = 128;

        private readonly IEventSink _sink;
        private readonly Func<long> _steadyTimeUsProvider;
        private readonly object _scratchLock = new object();
        private readonly Dictionary<string, Value> _scratch = new Dictionary<string, Value>(10, StringComparer.Ordinal);
        private readonly object _handleLock = new object();
        private readonly uint[] _closedHandleTokens = new uint[ClosedTokenRingSize];
        private uint _nextHandleToken = 1u;
        private int _closedHandleCursor;

        public CoreEventSender(IEventSink sink, Func<long> steadyTimeUsProvider = null)
        {
            _sink = sink;
            _steadyTimeUsProvider = steadyTimeUsProvider;
        }

        public AsparagusAdHandle StartBannerAd(string placement = null, string customId = null)
        {
            if (_sink == null) return default;

            try
            {
                string id = string.IsNullOrWhiteSpace(customId)
                    ? Guid.NewGuid().ToString("N")
                    : customId.Trim();
                uint token = IssueHandleToken();

                AdStarted(
                    type: AsparagusAdType.Banner.Value,
                    placement: placement,
                    adsInSet: null,
                    adNumber: null,
                    id: id);

                return new AsparagusAdHandle(
                    this,
                    token,
                    id,
                    AsparagusAdType.Banner,
                    placement,
                    isBanner: true,
                    adsInSet: null,
                    adNumber: null);
            }
            catch
            {
                return default;
            }
        }

        public AsparagusAdHandle StartAd(
            AsparagusAdType type,
            string placement = null,
            int adsInSet = 1,
            int adNumber = 1,
            string groupId = null)
        {
            if (_sink == null || !type.IsValid) return default;

            try
            {
                if (type == AsparagusAdType.Banner)
                {
                    return StartBannerAd(placement, groupId);
                }

                int sanitizedSet = adsInSet < 1 ? 1 : adsInSet;
                int sanitizedNum = adNumber < 1 ? 1 : adNumber;
                string id = string.IsNullOrWhiteSpace(groupId)
                    ? Guid.NewGuid().ToString("N")
                    : groupId.Trim();
                uint token = IssueHandleToken();

                AdStarted(
                    type: type.Value,
                    placement: placement,
                    adsInSet: sanitizedSet,
                    adNumber: sanitizedNum,
                    id: id);

                return new AsparagusAdHandle(
                    this,
                    token,
                    id,
                    type,
                    placement,
                    isBanner: false,
                    adsInSet: sanitizedSet,
                    adNumber: sanitizedNum);
            }
            catch
            {
                return default;
            }
        }

        public AsparagusOfferHandle ShowRewardedOffer(
            AsparagusOfferType type,
            double amount,
            AsparagusOfferTrigger trigger,
            string customId = null)
        {
            if (_sink == null || !type.IsValid || !trigger.IsValid) return default;

            try
            {
                string id = string.IsNullOrWhiteSpace(customId)
                    ? Guid.NewGuid().ToString("N")
                    : customId.Trim();
                uint token = IssueHandleToken();

                RewardedOfferShown(id, type.Value, amount, trigger.Value);

                return new AsparagusOfferHandle(
                    this,
                    token,
                    id,
                    type,
                    amount,
                    trigger);
            }
            catch
            {
                return default;
            }
        }

        public AsparagusLevelHandle StartLevel(
            string level,
            int? attemptNumber = null,
            double? difficulty = null)
        {
            if (_sink == null || string.IsNullOrEmpty(level)) return default;

            try
            {
                long startSteadyUs = ReadSteadyTimeUs();
                uint token = IssueHandleToken();

                LevelStarted(level, attemptNumber, difficulty);

                return new AsparagusLevelHandle(
                    this,
                    token,
                    startSteadyUs,
                    level,
                    attemptNumber,
                    difficulty);
            }
            catch
            {
                return default;
            }
        }

        internal uint IssueHandleToken()
        {
            lock (_handleLock)
            {
                uint token = _nextHandleToken++;
                if (token == 0u)
                {
                    token = _nextHandleToken++;
                }
                return token;
            }
        }

        internal bool IsHandleTokenClosed(uint token)
        {
            if (token == 0u)
            {
                return true;
            }

            lock (_handleLock)
            {
                for (int i = 0; i < ClosedTokenRingSize; i++)
                {
                    if (_closedHandleTokens[i] == token)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        internal bool TryConsumeHandleToken(uint token)
        {
            if (token == 0u)
            {
                return false;
            }

            lock (_handleLock)
            {
                for (int i = 0; i < ClosedTokenRingSize; i++)
                {
                    if (_closedHandleTokens[i] == token)
                    {
                        return false;
                    }
                }

                _closedHandleTokens[_closedHandleCursor] = token;
                _closedHandleCursor = (_closedHandleCursor + 1) & (ClosedTokenRingSize - 1);
                return true;
            }
        }

        internal long ReadSteadyTimeUs()
        {
            if (_steadyTimeUsProvider != null)
            {
                try
                {
                    return _steadyTimeUsProvider();
                }
                catch
                {
                }
            }

            double freq = Stopwatch.Frequency;
            return freq > 0.0
                ? (long)((Stopwatch.GetTimestamp() * 1000000.0) / freq)
                : 0L;
        }

        internal double ComputeElapsedSeconds(long startSteadyUs)
        {
            long deltaUs = ReadSteadyTimeUs() - startSteadyUs;
            return deltaUs > 0L ? (deltaUs / 1000000.0) : 0.0;
        }

        public void LevelStarted(
            string level,
            int? attemptNumber = null,
            double? difficulty = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (level != null) _scratch["level"] = Value.FromText(level);
                    if (attemptNumber.HasValue) _scratch["attempt_number"] = Value.FromNumber(attemptNumber.Value);
                    if (difficulty.HasValue) _scratch["difficulty"] = Value.FromNumber(difficulty.Value);

                    _sink.SendEvent(
                        CoreEventNames.GameLevelStarted,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Level : span);
                    _scratch.Clear();
                }
            }
            catch
            {
                // Fault containment: never throw into host game code.
            }
        }

        public void LevelSucceeded(
            string level,
            double? score = null,
            double? duration = null,
            int? attemptNumber = null,
            string trigger = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (level != null) _scratch["level"] = Value.FromText(level);
                    if (score.HasValue) _scratch["score"] = Value.FromNumber(score.Value);
                    if (duration.HasValue) _scratch["duration"] = Value.FromNumber(duration.Value);
                    if (attemptNumber.HasValue) _scratch["attempt_number"] = Value.FromNumber(attemptNumber.Value);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(
                        CoreEventNames.GameLevelSucceeded,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Level : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void LevelFailed(
            string level,
            double? score = null,
            double? duration = null,
            int? attemptNumber = null,
            string trigger = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (level != null) _scratch["level"] = Value.FromText(level);
                    if (score.HasValue) _scratch["score"] = Value.FromNumber(score.Value);
                    if (duration.HasValue) _scratch["duration"] = Value.FromNumber(duration.Value);
                    if (attemptNumber.HasValue) _scratch["attempt_number"] = Value.FromNumber(attemptNumber.Value);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(
                        CoreEventNames.GameLevelFailed,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Level : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void LevelFinished(
            string level,
            double score,
            int? attemptNumber = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (level != null) _scratch["level"] = Value.FromText(level);
                    if (attemptNumber.HasValue) _scratch["attempt_number"] = Value.FromNumber(attemptNumber.Value);
                    _scratch["score"] = Value.FromNumber(score);

                    _sink.SendEvent(CoreEventNames.GameLevelFinished, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void AdStarted(
            string type,
            string placement = null,
            int? adsInSet = null,
            int? adNumber = null,
            string id = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (!string.IsNullOrEmpty(type)) _scratch["type"] = Value.FromText(type);
                    if (!string.IsNullOrEmpty(placement)) _scratch["placement"] = Value.FromText(placement);
                    if (adsInSet.HasValue) _scratch["ads_in_set"] = Value.FromNumber(adsInSet.Value);
                    if (adNumber.HasValue) _scratch["ad_number"] = Value.FromNumber(adNumber.Value);
                    if (id != null) _scratch["id"] = Value.FromText(id);

                    _sink.SendEvent(
                        CoreEventNames.AdStarted,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.AdForType(type) : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void AdFinished(
            string type,
            string placement = null,
            bool? completed = null,
            int? adsInSet = null,
            int? adNumber = null,
            string id = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (!string.IsNullOrEmpty(type)) _scratch["type"] = Value.FromText(type);
                    if (!string.IsNullOrEmpty(placement)) _scratch["placement"] = Value.FromText(placement);
                    if (adsInSet.HasValue) _scratch["ads_in_set"] = Value.FromNumber(adsInSet.Value);
                    if (adNumber.HasValue) _scratch["ad_number"] = Value.FromNumber(adNumber.Value);
                    if (completed.HasValue) _scratch["completed"] = Value.FromFlag(completed.Value);
                    if (id != null) _scratch["id"] = Value.FromText(id);

                    _sink.SendEvent(
                        CoreEventNames.AdFinished,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.AdForType(type) : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void AdRevenue(
            string type,
            double amount,
            string currency,
            string outcome = Outcomes.Converted,
            string network = null,
            string reason = null,
            string id = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (!string.IsNullOrEmpty(type)) _scratch["type"] = Value.FromText(type);
                    if (!string.IsNullOrEmpty(network)) _scratch["network"] = Value.FromText(network);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (currency != null) _scratch["currency"] = Value.FromText(currency);
                    if (!string.IsNullOrEmpty(reason)) _scratch["reason"] = Value.FromText(reason);
                    if (id != null) _scratch["id"] = Value.FromText(id);

                    _sink.SendOutcomeEvent(
                        CoreEventNames.AdRevenue,
                        outcome ?? Outcomes.Converted,
                        _scratch,
                        span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void Purchase(
            string product,
            double amount,
            string currency,
            string outcome = Outcomes.Converted,
            string reason = null,
            int? quantity = null,
            string transactionId = null,
            string id = null,
            string entryPoint = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (product != null) _scratch["product"] = Value.FromText(product);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (currency != null) _scratch["currency"] = Value.FromText(currency);
                    if (!string.IsNullOrEmpty(reason)) _scratch["reason"] = Value.FromText(reason);
                    if (quantity.HasValue) _scratch["quantity"] = Value.FromNumber(quantity.Value);
                    if (!string.IsNullOrEmpty(transactionId)) _scratch["transaction_id"] = Value.FromText(transactionId);
                    if (id != null) _scratch["id"] = Value.FromText(id);
                    if (entryPoint != null) _scratch["entry_point"] = Value.FromText(entryPoint);

                    _sink.SendOutcomeEvent(
                        CoreEventNames.InAppPurchase,
                        outcome ?? Outcomes.Converted,
                        _scratch,
                        span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void PurchaseViewOpened(
            string type,
            string product = null,
            double? amount = null,
            string currency = null,
            string id = null,
            string entryPoint = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    if (!string.IsNullOrEmpty(product)) _scratch["product"] = Value.FromText(product);
                    if (amount.HasValue) _scratch["amount"] = Value.FromNumber(amount.Value);
                    if (!string.IsNullOrEmpty(currency)) _scratch["currency"] = Value.FromText(currency);
                    if (id != null) _scratch["id"] = Value.FromText(id);
                    if (entryPoint != null) _scratch["entry_point"] = Value.FromText(entryPoint);

                    _sink.SendEvent(
                        CoreEventNames.InAppPurchaseViewOpened,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.PurchaseView : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void PurchaseViewClosed(
            string type,
            string product = null,
            double? amount = null,
            string currency = null,
            string reason = null,
            string id = null,
            string entryPoint = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    if (!string.IsNullOrEmpty(product)) _scratch["product"] = Value.FromText(product);
                    if (amount.HasValue) _scratch["amount"] = Value.FromNumber(amount.Value);
                    if (!string.IsNullOrEmpty(currency)) _scratch["currency"] = Value.FromText(currency);
                    if (!string.IsNullOrEmpty(reason)) _scratch["reason"] = Value.FromText(reason);
                    if (id != null) _scratch["id"] = Value.FromText(id);
                    if (entryPoint != null) _scratch["entry_point"] = Value.FromText(entryPoint);

                    _sink.SendEvent(
                        CoreEventNames.InAppPurchaseViewClosed,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.PurchaseView : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void GamblingRoundStarted(
            string gameType,
            string machine = null,
            double? betAmount = null,
            string betCurrency = null,
            bool? autoSpin = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (gameType != null) _scratch["game_type"] = Value.FromText(gameType);
                    if (!string.IsNullOrEmpty(machine)) _scratch["machine"] = Value.FromText(machine);
                    if (betAmount.HasValue) _scratch["bet_amount"] = Value.FromNumber(betAmount.Value);
                    if (!string.IsNullOrEmpty(betCurrency)) _scratch["bet_currency"] = Value.FromText(betCurrency);
                    if (autoSpin.HasValue) _scratch["auto_spin"] = Value.FromFlag(autoSpin.Value);

                    _sink.SendEvent(
                        CoreEventNames.GamblingRoundStarted,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Round : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void GamblingRoundFinished(
            string gameType,
            string result,
            double? betAmount = null,
            string betCurrency = null,
            double? returnAmount = null,
            string returnCurrency = null,
            string machine = null,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (gameType != null) _scratch["game_type"] = Value.FromText(gameType);
                    if (result != null) _scratch["result"] = Value.FromText(result);
                    if (betAmount.HasValue) _scratch["bet_amount"] = Value.FromNumber(betAmount.Value);
                    if (!string.IsNullOrEmpty(betCurrency)) _scratch["bet_currency"] = Value.FromText(betCurrency);
                    if (returnAmount.HasValue) _scratch["return_amount"] = Value.FromNumber(returnAmount.Value);
                    if (!string.IsNullOrEmpty(returnCurrency)) _scratch["return_currency"] = Value.FromText(returnCurrency);
                    if (!string.IsNullOrEmpty(machine)) _scratch["machine"] = Value.FromText(machine);

                    _sink.SendEvent(
                        CoreEventNames.GamblingRoundFinished,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Round : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void TutorialStepStarted(string step, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (step != null) _scratch["step"] = Value.FromText(step);

                    _sink.SendEvent(
                        CoreEventNames.TutorialStepStarted,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.TutorialOrOnboarding : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void TutorialStepFinished(string step, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (step != null) _scratch["step"] = Value.FromText(step);

                    _sink.SendEvent(
                        CoreEventNames.TutorialStepFinished,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.TutorialOrOnboarding : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void CheckpointReached(string type, string span = null)
        {
            SendSingleTextField(CoreEventNames.CheckpointReached, "type", type, span);
        }

        public void PlayerLevelIncrease(double newLevel, double amount, string trigger, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    _scratch["new_level"] = Value.FromNumber(newLevel);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(CoreEventNames.PlayerLevelIncrease, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void PlayerXpIncreased(double amount, string trigger, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(CoreEventNames.PlayerXpIncreased, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void RewardedOfferShown(
            string id,
            string type,
            double amount,
            string trigger,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (id != null) _scratch["id"] = Value.FromText(id);
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(
                        CoreEventNames.RewardedOfferShown,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.RewardedOffer : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void RewardedOfferHidden(
            string id,
            string type,
            double amount,
            string trigger,
            string reason,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (id != null) _scratch["id"] = Value.FromText(id);
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);
                    if (reason != null) _scratch["reason"] = Value.FromText(reason);

                    _sink.SendEvent(
                        CoreEventNames.RewardedOfferHidden,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.RewardedOffer : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void PopupShown(string type, string trigger, string span = null)
        {
            SendTypeAndTrigger(
                CoreEventNames.PopupShown,
                type,
                trigger,
                string.IsNullOrEmpty(span) ? CoreSpans.Popup : span);
        }

        public void PopupAccepted(string type, string trigger, string span = null)
        {
            SendTypeAndTrigger(CoreEventNames.PopupAccepted, type, trigger, span);
        }

        public void PopupClosed(string type, string trigger, string span = null)
        {
            SendTypeAndTrigger(
                CoreEventNames.PopupClosed,
                type,
                trigger,
                string.IsNullOrEmpty(span) ? CoreSpans.Popup : span);
        }

        public void ButtonShown(string type, string trigger, string span = null)
        {
            SendTypeAndTrigger(CoreEventNames.ButtonShown, type, trigger, span);
        }

        public void ButtonClicked(string type, string trigger, string span = null)
        {
            SendTypeAndTrigger(CoreEventNames.ButtonClicked, type, trigger, span);
        }

        public void ButtonHidden(string type, string trigger, string span = null)
        {
            SendTypeAndTrigger(CoreEventNames.ButtonHidden, type, trigger, span);
        }

        public void VirtualCurrencyGained(string currency, double amount, string trigger, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (currency != null) _scratch["currency"] = Value.FromText(currency);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(CoreEventNames.VirtualCurrencyGained, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void VirtualCurrencySpent(string currency, double amount, string purchase, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (currency != null) _scratch["currency"] = Value.FromText(currency);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (purchase != null) _scratch["purchase"] = Value.FromText(purchase);

                    _sink.SendEvent(CoreEventNames.VirtualCurrencySpent, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void GamblingWagerAction(
            string gameType,
            string currency,
            double amountDelta,
            string actionType,
            string position,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (gameType != null) _scratch["game_type"] = Value.FromText(gameType);
                    if (currency != null) _scratch["currency"] = Value.FromText(currency);
                    _scratch["amount_delta"] = Value.FromNumber(amountDelta);
                    if (actionType != null) _scratch["action_type"] = Value.FromText(actionType);
                    if (position != null) _scratch["position"] = Value.FromText(position);

                    _sink.SendEvent(CoreEventNames.GamblingWagerAction, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void GamblingDecision(
            string gameType,
            string currency,
            double amount,
            string decision,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (gameType != null) _scratch["game_type"] = Value.FromText(gameType);
                    if (currency != null) _scratch["currency"] = Value.FromText(currency);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (decision != null) _scratch["decision"] = Value.FromText(decision);

                    _sink.SendEvent(CoreEventNames.GamblingDecision, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void GamblingAutoToggled(string gameType, string state, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (gameType != null) _scratch["game_type"] = Value.FromText(gameType);
                    if (state != null) _scratch["state"] = Value.FromText(state);

                    _sink.SendEvent(CoreEventNames.GamblingAutoToggled, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void UpgradeGained(string type, double amount, string trigger, string span = null)
        {
            SendTypeAmountTrigger(CoreEventNames.UpgradeGained, type, amount, trigger, span);
        }

        public void UpgradeLost(string type, double amount, string trigger, string span = null)
        {
            SendTypeAmountTrigger(CoreEventNames.UpgradeLost, type, amount, trigger, span);
        }

        public void TemporaryModifierGained(string type, double amount, string trigger, string span = null)
        {
            SendTypeAmountTrigger(CoreEventNames.TemporaryModifierGained, type, amount, trigger, span);
        }

        public void TemporaryModifierLost(string type, double amount, string trigger, string span = null)
        {
            SendTypeAmountTrigger(CoreEventNames.TemporaryModifierLost, type, amount, trigger, span);
        }

        public void AchievementEarned(string type, string span = null)
        {
            SendSingleTextField(CoreEventNames.AchievementEarned, "type", type, span);
        }

        public void CutsceneStarted(string sceneId, string span = null)
        {
            SendSingleTextField(
                CoreEventNames.CutsceneStarted,
                "scene_id",
                sceneId,
                string.IsNullOrEmpty(span) ? CoreSpans.Cutscene : span);
        }

        public void CutsceneSkipped(string sceneId, double timeElapsedSeconds, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (sceneId != null) _scratch["scene_id"] = Value.FromText(sceneId);
                    _scratch["time_elapsed_seconds"] = Value.FromNumber(timeElapsedSeconds);

                    _sink.SendEvent(
                        CoreEventNames.CutsceneSkipped,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Cutscene : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void CutsceneFinished(string sceneId, string span = null)
        {
            SendSingleTextField(
                CoreEventNames.CutsceneFinished,
                "scene_id",
                sceneId,
                string.IsNullOrEmpty(span) ? CoreSpans.Cutscene : span);
        }

        public void NpcChatStarted(string chatId, string span = null)
        {
            SendSingleTextField(
                CoreEventNames.NpcChatStarted,
                "chat_id",
                chatId,
                string.IsNullOrEmpty(span) ? CoreSpans.NpcChat : span);
        }

        public void NpcChatProgressed(string chatId, double reactionTimeMs, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (chatId != null) _scratch["chat_id"] = Value.FromText(chatId);
                    _scratch["reaction_time_ms"] = Value.FromNumber(reactionTimeMs);

                    _sink.SendEvent(CoreEventNames.NpcChatProgressed, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void NpcChatFinished(string chatId, string span = null)
        {
            SendSingleTextField(
                CoreEventNames.NpcChatFinished,
                "chat_id",
                chatId,
                string.IsNullOrEmpty(span) ? CoreSpans.NpcChat : span);
        }

        public void ItemEquipped(string item, string type, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (item != null) _scratch["item"] = Value.FromText(item);
                    if (type != null) _scratch["type"] = Value.FromText(type);

                    _sink.SendEvent(CoreEventNames.ItemEquipped, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void FightStarted(
            string type,
            int numberOfOpponents,
            double totalOpponentHealth,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    _scratch["number_of_opponents"] = Value.FromNumber(numberOfOpponents);
                    _scratch["total_opponent_health"] = Value.FromNumber(totalOpponentHealth);

                    _sink.SendEvent(
                        CoreEventNames.FightStarted,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Fight : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void FightWon(
            string type,
            int numberOfOpponents,
            double playerHealthLost,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    _scratch["number_of_opponents"] = Value.FromNumber(numberOfOpponents);
                    _scratch["player_health_lost"] = Value.FromNumber(playerHealthLost);

                    _sink.SendEvent(
                        CoreEventNames.FightWon,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Fight : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void FightLost(
            string type,
            int numberOfOpponents,
            double totalOpponentHealthRemaining,
            int numberOfOpponentsDefeated,
            string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    _scratch["number_of_opponents"] = Value.FromNumber(numberOfOpponents);
                    _scratch["total_opponent_health_remaining"] = Value.FromNumber(totalOpponentHealthRemaining);
                    _scratch["number_of_opponents_defeated"] = Value.FromNumber(numberOfOpponentsDefeated);

                    _sink.SendEvent(
                        CoreEventNames.FightLost,
                        _scratch,
                        string.IsNullOrEmpty(span) ? CoreSpans.Fight : span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void PlayerDied(string span = null)
        {
            SendNoFields(CoreEventNames.PlayerDied, span);
        }

        public void SettingsOpened(string span = null)
        {
            SendNoFields(
                CoreEventNames.SettingsOpened,
                string.IsNullOrEmpty(span) ? CoreSpans.Settings : span);
        }

        public void SettingsClosed(string span = null)
        {
            SendNoFields(
                CoreEventNames.SettingsClosed,
                string.IsNullOrEmpty(span) ? CoreSpans.Settings : span);
        }

        public void SettingsChanged(string type, string value, string span = null)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    if (value != null) _scratch["value"] = Value.FromText(value);

                    _sink.SendEvent(CoreEventNames.SettingsChanged, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        public void HintOffered(string type, string span = null)
        {
            SendSingleTextField(CoreEventNames.HintOffered, "type", type, span);
        }

        public void HintAccepted(string type, string span = null)
        {
            SendSingleTextField(CoreEventNames.HintAccepted, "type", type, span);
        }

        public void HintRejected(string type, string span = null)
        {
            SendSingleTextField(CoreEventNames.HintRejected, "type", type, span);
        }

        public void MapOpened(string span = null)
        {
            SendNoFields(
                CoreEventNames.MapOpened,
                string.IsNullOrEmpty(span) ? CoreSpans.Map : span);
        }

        public void MapClosed(string span = null)
        {
            SendNoFields(
                CoreEventNames.MapClosed,
                string.IsNullOrEmpty(span) ? CoreSpans.Map : span);
        }

        public void GameplayEvent(string type, string span = null)
        {
            SendSingleTextField(CoreEventNames.GameplayEvent, "type", type, span);
        }

        private void SendNoFields(string eventName, string span)
        {
            if (_sink == null) return;

            try
            {
                _sink.SendEvent(eventName, null, span);
            }
            catch
            {
            }
        }

        private void SendSingleTextField(string eventName, string key, string value, string span)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (value != null) _scratch[key] = Value.FromText(value);

                    _sink.SendEvent(eventName, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        private void SendTypeAndTrigger(string eventName, string type, string trigger, string span)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(eventName, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }

        private void SendTypeAmountTrigger(string eventName, string type, double amount, string trigger, string span)
        {
            if (_sink == null) return;

            try
            {
                lock (_scratchLock)
                {
                    _scratch.Clear();
                    if (type != null) _scratch["type"] = Value.FromText(type);
                    _scratch["amount"] = Value.FromNumber(amount);
                    if (trigger != null) _scratch["trigger"] = Value.FromText(trigger);

                    _sink.SendEvent(eventName, _scratch, span);
                    _scratch.Clear();
                }
            }
            catch
            {
            }
        }
    }
}
