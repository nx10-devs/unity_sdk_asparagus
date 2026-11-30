using System;
using Asparagus.Sdk.Contracts;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Zero-allocation stateful lifecycle handle for an active ad (<c>ad_started</c> -&gt; <c>ad_finished</c> / <c>ad_revenue</c>).
    /// Backed by a ring-buffered token on <see cref="CoreEventSender"/> so <see cref="Finish"/> is idempotent even across struct copies,
    /// protecting Decision 209 <c>interstitial_quit_count</c> from accidental double-finishes.
    /// </summary>
    public readonly struct AsparagusAdHandle
    {
        private readonly CoreEventSender _sender;
        private readonly uint _token;

        public readonly string Id;
        public readonly AsparagusAdType AdType;
        public readonly string Placement;
        public readonly bool IsBanner;
        public readonly int? AdsInSet;
        public readonly int? AdNumber;

        internal AsparagusAdHandle(
            CoreEventSender sender,
            uint token,
            string id,
            AsparagusAdType adType,
            string placement,
            bool isBanner,
            int? adsInSet,
            int? adNumber)
        {
            _sender = sender;
            _token = token;
            Id = id ?? string.Empty;
            AdType = adType;
            Placement = placement;
            IsBanner = isBanner;
            AdsInSet = adsInSet;
            AdNumber = adNumber;
        }

        public bool IsValid
        {
            get { return _sender != null && _token != 0u && AdType.IsValid; }
        }

        public bool IsFinished
        {
            get { return !IsValid || _sender.IsHandleTokenClosed(_token); }
        }

        public bool Finish(bool completed = true)
        {
            if (!IsValid)
            {
                return false;
            }

            try
            {
                if (!_sender.TryConsumeHandleToken(_token))
                {
                    return false;
                }

                if (IsBanner)
                {
                    _sender.AdFinished(
                        AsparagusAdType.Banner.Value,
                        Placement,
                        completed: null,
                        adsInSet: null,
                        adNumber: null,
                        id: Id);
                }
                else
                {
                    _sender.AdFinished(
                        AdType.Value,
                        Placement,
                        completed: completed,
                        adsInSet: AdsInSet,
                        adNumber: AdNumber,
                        id: Id);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public void RecordRevenue(
            double amount,
            string currency,
            string outcome = Outcomes.Converted,
            string network = null,
            string reason = null)
        {
            if (!IsValid)
            {
                return;
            }

            try
            {
                _sender.AdRevenue(
                    AdType.Value,
                    amount,
                    currency,
                    outcome,
                    network: network,
                    reason: reason,
                    id: Id);
            }
            catch
            {
            }
        }

        public AsparagusAdHandle StartNextAdInSet(bool completedCurrent = true)
        {
            if (!IsValid || IsBanner)
            {
                return this;
            }

            try
            {
                if (!IsFinished)
                {
                    Finish(completedCurrent);
                }

                int nextNumber = (AdNumber ?? 1) + 1;
                int nextSetSize = Math.Max(AdsInSet ?? 1, nextNumber);
                return _sender.StartAd(AdType, Placement, nextSetSize, nextNumber, Id);
            }
            catch
            {
                return default;
            }
        }
    }

    /// <summary>
    /// Zero-allocation stateful lifecycle handle for a rewarded offer (<c>rewarded_offer_shown</c> -&gt; <c>rewarded_offer_hidden</c>).
    /// Idempotent across struct copies.
    /// </summary>
    public readonly struct AsparagusOfferHandle
    {
        private readonly CoreEventSender _sender;
        private readonly uint _token;

        public readonly string Id;
        public readonly AsparagusOfferType OfferType;
        public readonly double Amount;
        public readonly AsparagusOfferTrigger Trigger;

        internal AsparagusOfferHandle(
            CoreEventSender sender,
            uint token,
            string id,
            AsparagusOfferType offerType,
            double amount,
            AsparagusOfferTrigger trigger)
        {
            _sender = sender;
            _token = token;
            Id = id ?? string.Empty;
            OfferType = offerType;
            Amount = amount;
            Trigger = trigger;
        }

        public bool IsValid
        {
            get { return _sender != null && _token != 0u && OfferType.IsValid && Trigger.IsValid; }
        }

        public bool IsHidden
        {
            get { return !IsValid || _sender.IsHandleTokenClosed(_token); }
        }

        public bool Hide(AsparagusOfferHideReason reason)
        {
            if (!IsValid || !reason.IsValid)
            {
                return false;
            }

            try
            {
                if (!_sender.TryConsumeHandleToken(_token))
                {
                    return false;
                }

                _sender.RewardedOfferHidden(Id, OfferType.Value, Amount, Trigger.Value, reason.Value);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Zero-allocation stateful lifecycle handle for a game level attempt (<c>game_level_started</c> -&gt;
    /// <c>game_level_succeeded</c> / <c>game_level_failed</c>) with automatic monotonic elapsed duration measurement.
    /// Idempotent across struct copies.
    /// </summary>
    public readonly struct AsparagusLevelHandle
    {
        private readonly CoreEventSender _sender;
        private readonly uint _token;
        private readonly long _startSteadyUs;

        public readonly string Level;
        public readonly int? AttemptNumber;
        public readonly double? Difficulty;

        internal AsparagusLevelHandle(
            CoreEventSender sender,
            uint token,
            long startSteadyUs,
            string level,
            int? attemptNumber,
            double? difficulty)
        {
            _sender = sender;
            _token = token;
            _startSteadyUs = startSteadyUs;
            Level = level ?? string.Empty;
            AttemptNumber = attemptNumber;
            Difficulty = difficulty;
        }

        public bool IsValid
        {
            get { return _sender != null && _token != 0u && !string.IsNullOrEmpty(Level); }
        }

        public bool IsClosed
        {
            get { return !IsValid || _sender.IsHandleTokenClosed(_token); }
        }

        public bool Succeed(
            double? score = null,
            AsparagusLevelSuccessTrigger trigger = default,
            double? durationSeconds = null)
        {
            if (!IsValid)
            {
                return false;
            }

            try
            {
                if (!_sender.TryConsumeHandleToken(_token))
                {
                    return false;
                }

                string effectiveTrigger = trigger.IsValid
                    ? trigger.Value
                    : AsparagusLevelSuccessTrigger.ObjectiveMet.Value;
                double effectiveDuration = durationSeconds.HasValue
                    ? durationSeconds.Value
                    : _sender.ComputeElapsedSeconds(_startSteadyUs);

                _sender.LevelSucceeded(Level, score, effectiveDuration, AttemptNumber, effectiveTrigger);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool Fail(
            double? score = null,
            AsparagusLevelFailTrigger trigger = default,
            double? durationSeconds = null)
        {
            if (!IsValid)
            {
                return false;
            }

            try
            {
                if (!_sender.TryConsumeHandleToken(_token))
                {
                    return false;
                }

                string effectiveTrigger = trigger.IsValid
                    ? trigger.Value
                    : AsparagusLevelFailTrigger.PlayerDied.Value;
                double effectiveDuration = durationSeconds.HasValue
                    ? durationSeconds.Value
                    : _sender.ComputeElapsedSeconds(_startSteadyUs);

                _sender.LevelFailed(Level, score, effectiveDuration, AttemptNumber, effectiveTrigger);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
