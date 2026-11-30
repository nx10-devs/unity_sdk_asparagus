using System;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Standard and custom screen/view values for <c>StandardAttributes.View</c> (<c>core_events.json</c>).
    /// </summary>
    public readonly struct AsparagusView : IEquatable<AsparagusView>
    {
        public static readonly AsparagusView MainMenu = new AsparagusView("main_menu");
        public static readonly AsparagusView Settings = new AsparagusView("settings");
        public static readonly AsparagusView LevelResults = new AsparagusView("level_results");
        public static readonly AsparagusView Gameplay = new AsparagusView("gameplay");
        public static readonly AsparagusView Map = new AsparagusView("map");
        public static readonly AsparagusView Inventory = new AsparagusView("inventory");
        public static readonly AsparagusView Shop = new AsparagusView("shop");
        public static readonly AsparagusView InterstitialAd = new AsparagusView("interstitial_ad");
        public static readonly AsparagusView RewardedAd = new AsparagusView("rewarded_ad");

        private readonly string _value;

        private AsparagusView(string value)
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

        public static AsparagusView Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusView(value.Trim());
        }

        public static implicit operator string(AsparagusView item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusView(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusView other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusView other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusView left, AsparagusView right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusView left, AsparagusView right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom ad type values (<c>core_events.json</c>).
    /// Using <see cref="Interstitial"/> guarantees exact lowercase <c>"interstitial"</c> for Decision 209 counting.
    /// </summary>
    public readonly struct AsparagusAdType : IEquatable<AsparagusAdType>
    {
        public static readonly AsparagusAdType Interstitial = new AsparagusAdType("interstitial");
        public static readonly AsparagusAdType Rewarded = new AsparagusAdType("rewarded");
        public static readonly AsparagusAdType Banner = new AsparagusAdType("banner");
        public static readonly AsparagusAdType AppStart = new AsparagusAdType("app_start");

        private readonly string _value;

        private AsparagusAdType(string value)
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

        public static AsparagusAdType Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusAdType(value.Trim());
        }

        public static implicit operator string(AsparagusAdType item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusAdType(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusAdType other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusAdType other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusAdType left, AsparagusAdType right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusAdType left, AsparagusAdType right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom rewarded offer types (<c>core_events.json</c>).
    /// </summary>
    public readonly struct AsparagusOfferType : IEquatable<AsparagusOfferType>
    {
        public static readonly AsparagusOfferType UpgradeSpeed = new AsparagusOfferType("upgrade_speed");
        public static readonly AsparagusOfferType Coins = new AsparagusOfferType("coins");
        public static readonly AsparagusOfferType Diamonds = new AsparagusOfferType("diamonds");
        public static readonly AsparagusOfferType ExtraLife = new AsparagusOfferType("extra_life");

        private readonly string _value;

        private AsparagusOfferType(string value)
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

        public static AsparagusOfferType Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusOfferType(value.Trim());
        }

        public static implicit operator string(AsparagusOfferType item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusOfferType(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusOfferType other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusOfferType other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusOfferType left, AsparagusOfferType right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusOfferType left, AsparagusOfferType right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom rewarded offer triggers (<c>core_events.json</c>).
    /// </summary>
    public readonly struct AsparagusOfferTrigger : IEquatable<AsparagusOfferTrigger>
    {
        public static readonly AsparagusOfferTrigger LowCoinsBalance = new AsparagusOfferTrigger("low_coins_balance");
        public static readonly AsparagusOfferTrigger RevivePlayer = new AsparagusOfferTrigger("revive_player");
        public static readonly AsparagusOfferTrigger LevelFailed = new AsparagusOfferTrigger("level_failed");

        private readonly string _value;

        private AsparagusOfferTrigger(string value)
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

        public static AsparagusOfferTrigger Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusOfferTrigger(value.Trim());
        }

        public static implicit operator string(AsparagusOfferTrigger item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusOfferTrigger(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusOfferTrigger other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusOfferTrigger other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusOfferTrigger left, AsparagusOfferTrigger right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusOfferTrigger left, AsparagusOfferTrigger right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom rewarded offer hide reasons (<c>core_events.json</c>).
    /// </summary>
    public readonly struct AsparagusOfferHideReason : IEquatable<AsparagusOfferHideReason>
    {
        public static readonly AsparagusOfferHideReason UserClosed = new AsparagusOfferHideReason("user_closed");
        public static readonly AsparagusOfferHideReason ViewChanged = new AsparagusOfferHideReason("view_changed");
        public static readonly AsparagusOfferHideReason Expired = new AsparagusOfferHideReason("expired");
        public static readonly AsparagusOfferHideReason Accepted = new AsparagusOfferHideReason("accepted");

        private readonly string _value;

        private AsparagusOfferHideReason(string value)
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

        public static AsparagusOfferHideReason Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusOfferHideReason(value.Trim());
        }

        public static implicit operator string(AsparagusOfferHideReason item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusOfferHideReason(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusOfferHideReason other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusOfferHideReason other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusOfferHideReason left, AsparagusOfferHideReason right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusOfferHideReason left, AsparagusOfferHideReason right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom level success triggers (<c>core_events.json</c>).
    /// </summary>
    public readonly struct AsparagusLevelSuccessTrigger : IEquatable<AsparagusLevelSuccessTrigger>
    {
        public static readonly AsparagusLevelSuccessTrigger ObjectiveMet = new AsparagusLevelSuccessTrigger("objective_met");
        public static readonly AsparagusLevelSuccessTrigger TimeSurvived = new AsparagusLevelSuccessTrigger("time_survived");

        private readonly string _value;

        private AsparagusLevelSuccessTrigger(string value)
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

        public static AsparagusLevelSuccessTrigger Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusLevelSuccessTrigger(value.Trim());
        }

        public static implicit operator string(AsparagusLevelSuccessTrigger item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusLevelSuccessTrigger(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusLevelSuccessTrigger other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusLevelSuccessTrigger other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusLevelSuccessTrigger left, AsparagusLevelSuccessTrigger right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusLevelSuccessTrigger left, AsparagusLevelSuccessTrigger right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Standard and custom level fail triggers (<c>core_events.json</c>).
    /// </summary>
    public readonly struct AsparagusLevelFailTrigger : IEquatable<AsparagusLevelFailTrigger>
    {
        public static readonly AsparagusLevelFailTrigger TimeExpired = new AsparagusLevelFailTrigger("time_expired");
        public static readonly AsparagusLevelFailTrigger PlayerDied = new AsparagusLevelFailTrigger("player_died");

        private readonly string _value;

        private AsparagusLevelFailTrigger(string value)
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

        public static AsparagusLevelFailTrigger Custom(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            return new AsparagusLevelFailTrigger(value.Trim());
        }

        public static implicit operator string(AsparagusLevelFailTrigger item)
        {
            return item.Value;
        }

        public static implicit operator AsparagusLevelFailTrigger(string value)
        {
            return Custom(value);
        }

        public bool Equals(AsparagusLevelFailTrigger other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AsparagusLevelFailTrigger other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(AsparagusLevelFailTrigger left, AsparagusLevelFailTrigger right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AsparagusLevelFailTrigger left, AsparagusLevelFailTrigger right)
        {
            return !left.Equals(right);
        }
    }
}
