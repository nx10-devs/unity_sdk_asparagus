using System;

namespace NX10
{
    /// <summary>
    /// Standard and custom screen/view values for <c>StandardAttributes.View</c> (<c>core_events.json</c>).
    /// </summary>
    public readonly struct NX10View : IEquatable<NX10View>
    {
        public static readonly NX10View MainMenu = new NX10View("main_menu");
        public static readonly NX10View Settings = new NX10View("settings");
        public static readonly NX10View LevelResults = new NX10View("level_results");
        public static readonly NX10View Gameplay = new NX10View("gameplay");
        public static readonly NX10View Map = new NX10View("map");
        public static readonly NX10View Inventory = new NX10View("inventory");
        public static readonly NX10View Shop = new NX10View("shop");
        public static readonly NX10View InterstitialAd = new NX10View("interstitial_ad");
        public static readonly NX10View RewardedAd = new NX10View("rewarded_ad");

        private readonly string _value;

        private NX10View(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10View Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10View(value.Trim());
        }

        public static implicit operator string(NX10View item)
        {
            return item.Value;
        }

        public static implicit operator NX10View(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10View other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10View other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10View left, NX10View right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10View left, NX10View right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom ad type values (<c>core_events.json</c>).
    /// Using <see cref="Interstitial"/> guarantees exact lowercase <c>"interstitial"</c> for Decision 209 counting.
    /// </summary>
    public readonly struct NX10AdType : IEquatable<NX10AdType>
    {
        public static readonly NX10AdType Interstitial = new NX10AdType("interstitial");
        public static readonly NX10AdType Rewarded = new NX10AdType("rewarded");
        public static readonly NX10AdType Banner = new NX10AdType("banner");
        public static readonly NX10AdType AppStart = new NX10AdType("app_start");

        private readonly string _value;

        private NX10AdType(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10AdType Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10AdType(value.Trim());
        }

        public static implicit operator string(NX10AdType item)
        {
            return item.Value;
        }

        public static implicit operator NX10AdType(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10AdType other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10AdType other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10AdType left, NX10AdType right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10AdType left, NX10AdType right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom rewarded offer types (<c>core_events.json</c>).
    /// </summary>
    public readonly struct NX10OfferType : IEquatable<NX10OfferType>
    {
        public static readonly NX10OfferType UpgradeSpeed = new NX10OfferType("upgrade_speed");
        public static readonly NX10OfferType Coins = new NX10OfferType("coins");
        public static readonly NX10OfferType Diamonds = new NX10OfferType("diamonds");
        public static readonly NX10OfferType ExtraLife = new NX10OfferType("extra_life");

        private readonly string _value;

        private NX10OfferType(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10OfferType Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10OfferType(value.Trim());
        }

        public static implicit operator string(NX10OfferType item)
        {
            return item.Value;
        }

        public static implicit operator NX10OfferType(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10OfferType other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10OfferType other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10OfferType left, NX10OfferType right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10OfferType left, NX10OfferType right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom rewarded offer triggers (<c>core_events.json</c>).
    /// </summary>
    public readonly struct NX10OfferTrigger : IEquatable<NX10OfferTrigger>
    {
        public static readonly NX10OfferTrigger LowCoinsBalance = new NX10OfferTrigger("low_coins_balance");
        public static readonly NX10OfferTrigger RevivePlayer = new NX10OfferTrigger("revive_player");
        public static readonly NX10OfferTrigger LevelFailed = new NX10OfferTrigger("level_failed");

        private readonly string _value;

        private NX10OfferTrigger(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10OfferTrigger Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10OfferTrigger(value.Trim());
        }

        public static implicit operator string(NX10OfferTrigger item)
        {
            return item.Value;
        }

        public static implicit operator NX10OfferTrigger(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10OfferTrigger other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10OfferTrigger other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10OfferTrigger left, NX10OfferTrigger right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10OfferTrigger left, NX10OfferTrigger right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom rewarded offer hide reasons (<c>core_events.json</c>).
    /// </summary>
    public readonly struct NX10OfferHideReason : IEquatable<NX10OfferHideReason>
    {
        public static readonly NX10OfferHideReason UserClosed = new NX10OfferHideReason("user_closed");
        public static readonly NX10OfferHideReason ViewChanged = new NX10OfferHideReason("view_changed");
        public static readonly NX10OfferHideReason Expired = new NX10OfferHideReason("expired");
        public static readonly NX10OfferHideReason Accepted = new NX10OfferHideReason("accepted");

        private readonly string _value;

        private NX10OfferHideReason(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10OfferHideReason Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10OfferHideReason(value.Trim());
        }

        public static implicit operator string(NX10OfferHideReason item)
        {
            return item.Value;
        }

        public static implicit operator NX10OfferHideReason(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10OfferHideReason other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10OfferHideReason other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10OfferHideReason left, NX10OfferHideReason right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10OfferHideReason left, NX10OfferHideReason right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom level success triggers (<c>core_events.json</c>).
    /// </summary>
    public readonly struct NX10LevelSuccessTrigger : IEquatable<NX10LevelSuccessTrigger>
    {
        public static readonly NX10LevelSuccessTrigger ObjectiveMet = new NX10LevelSuccessTrigger("objective_met");
        public static readonly NX10LevelSuccessTrigger TimeSurvived = new NX10LevelSuccessTrigger("time_survived");

        private readonly string _value;

        private NX10LevelSuccessTrigger(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10LevelSuccessTrigger Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10LevelSuccessTrigger(value.Trim());
        }

        public static implicit operator string(NX10LevelSuccessTrigger item)
        {
            return item.Value;
        }

        public static implicit operator NX10LevelSuccessTrigger(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10LevelSuccessTrigger other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10LevelSuccessTrigger other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10LevelSuccessTrigger left, NX10LevelSuccessTrigger right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10LevelSuccessTrigger left, NX10LevelSuccessTrigger right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom level fail triggers (<c>core_events.json</c>).
    /// </summary>
    public readonly struct NX10LevelFailTrigger : IEquatable<NX10LevelFailTrigger>
    {
        public static readonly NX10LevelFailTrigger TimeExpired = new NX10LevelFailTrigger("time_expired");
        public static readonly NX10LevelFailTrigger PlayerDied = new NX10LevelFailTrigger("player_died");

        private readonly string _value;

        private NX10LevelFailTrigger(string value)
        {
            _value = value;
        }

        public string Value
        {
            get { return _value ?? string.Empty; }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrWhiteSpace(_value); }
        }

        public static NX10LevelFailTrigger Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new NX10LevelFailTrigger(value.Trim());
        }

        public static implicit operator string(NX10LevelFailTrigger item)
        {
            return item.Value;
        }

        public static implicit operator NX10LevelFailTrigger(string value)
        {
            return Custom(value);
        }

        public bool Equals(NX10LevelFailTrigger other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is NX10LevelFailTrigger other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(NX10LevelFailTrigger left, NX10LevelFailTrigger right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(NX10LevelFailTrigger left, NX10LevelFailTrigger right)
        {
            return !left.Equals(right);
        }
    }
}
