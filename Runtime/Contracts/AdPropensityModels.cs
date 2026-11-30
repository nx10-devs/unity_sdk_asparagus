using System;

namespace Asparagus.Sdk.Contracts
{
    /// <summary>
    /// Canonical names of the five on-device features read by the ad propensity model
    /// (<c>BUILDING_AN_SDK.md</c> Decision 209).
    /// </summary>
    public static class AdPropensityFeatureNames
    {
        public const string InterstitialAdCount = "interstitial_ad_count";
        public const string InterstitialQuitCount = "interstitial_quit_count";
        public const string CompletedSessionCount = "completed_session_count";
        public const string HistoricalMedianActiveSeconds = "historical_median_active_seconds";
        public const string HistoricalMedianEventAddPerMinute = "historical_median_event_add_per_minute";
    }

    /// <summary>
    /// Allocation-free snapshot of the five on-device ad propensity features (Decision 209).
    /// Medians carry explicit presence flags so absent medians are passed as having no value
    /// (never as <c>0</c>).
    /// </summary>
    public readonly struct AdPropensityFeatures : IEquatable<AdPropensityFeatures>
    {
        public readonly long InterstitialAdCount;
        public readonly long InterstitialQuitCount;
        public readonly uint CompletedSessionCount;
        public readonly bool HasMedianActiveSeconds;
        public readonly double HistoricalMedianActiveSeconds;
        public readonly bool HasMedianEventAddPerMinute;
        public readonly double HistoricalMedianEventAddPerMinute;

        public AdPropensityFeatures(
            long interstitialAdCount,
            long interstitialQuitCount,
            uint completedSessionCount,
            bool hasMedianActiveSeconds,
            double historicalMedianActiveSeconds,
            bool hasMedianEventAddPerMinute,
            double historicalMedianEventAddPerMinute)
        {
            InterstitialAdCount = interstitialAdCount;
            InterstitialQuitCount = interstitialQuitCount;
            CompletedSessionCount = completedSessionCount;
            HasMedianActiveSeconds = hasMedianActiveSeconds;
            HistoricalMedianActiveSeconds = hasMedianActiveSeconds ? historicalMedianActiveSeconds : 0d;
            HasMedianEventAddPerMinute = hasMedianEventAddPerMinute;
            HistoricalMedianEventAddPerMinute = hasMedianEventAddPerMinute ? historicalMedianEventAddPerMinute : 0d;
        }

        /// <summary>
        /// Resolves a feature by canonical underscore name (<c>interstitial_ad_count</c>) or legacy
        /// Turnip hyphenated name (<c>interstitial-ad-count</c>). When a median has no value yet,
        /// returns <c>true</c> with <paramref name="hasValue"/> set to <c>false</c> (never <c>0</c>).
        /// </summary>
        public bool TryGetFeatureByName(string name, out bool hasValue, out double value)
        {
            switch (name)
            {
                case AdPropensityFeatureNames.InterstitialAdCount:
                case "interstitial-ad-count":
                    hasValue = true;
                    value = InterstitialAdCount;
                    return true;

                case AdPropensityFeatureNames.InterstitialQuitCount:
                case "interstitial-quit-count":
                    hasValue = true;
                    value = InterstitialQuitCount;
                    return true;

                case AdPropensityFeatureNames.CompletedSessionCount:
                case "completed-session-count":
                    hasValue = true;
                    value = CompletedSessionCount;
                    return true;

                case AdPropensityFeatureNames.HistoricalMedianActiveSeconds:
                case "historical-median-active-seconds":
                    hasValue = HasMedianActiveSeconds;
                    value = HasMedianActiveSeconds ? HistoricalMedianActiveSeconds : double.NaN;
                    return true;

                case AdPropensityFeatureNames.HistoricalMedianEventAddPerMinute:
                case "historical-median-event-add-per-minute":
                    hasValue = HasMedianEventAddPerMinute;
                    value = HasMedianEventAddPerMinute ? HistoricalMedianEventAddPerMinute : double.NaN;
                    return true;

                default:
                    hasValue = false;
                    value = double.NaN;
                    return false;
            }
        }

        public bool Equals(AdPropensityFeatures other)
        {
            return InterstitialAdCount == other.InterstitialAdCount
                && InterstitialQuitCount == other.InterstitialQuitCount
                && CompletedSessionCount == other.CompletedSessionCount
                && HasMedianActiveSeconds == other.HasMedianActiveSeconds
                && HistoricalMedianActiveSeconds.Equals(other.HistoricalMedianActiveSeconds)
                && HasMedianEventAddPerMinute == other.HasMedianEventAddPerMinute
                && HistoricalMedianEventAddPerMinute.Equals(other.HistoricalMedianEventAddPerMinute);
        }

        public override bool Equals(object obj)
        {
            return obj is AdPropensityFeatures other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = InterstitialAdCount.GetHashCode();
                hash = (hash * 397) ^ InterstitialQuitCount.GetHashCode();
                hash = (hash * 397) ^ (int)CompletedSessionCount;
                hash = (hash * 397) ^ HasMedianActiveSeconds.GetHashCode();
                hash = (hash * 397) ^ HistoricalMedianActiveSeconds.GetHashCode();
                hash = (hash * 397) ^ HasMedianEventAddPerMinute.GetHashCode();
                hash = (hash * 397) ^ HistoricalMedianEventAddPerMinute.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(AdPropensityFeatures left, AdPropensityFeatures right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AdPropensityFeatures left, AdPropensityFeatures right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// Three-state answer for on-device ad propensity inference (<c>session.proto</c> field 28).
    /// </summary>
    public enum AdPropensityStatus : byte
    {
        /// <summary>
        /// Switch is off or omitted in <c>Settings</c>, or no session has started in this app run
        /// (even if an earlier run left a cached model file on disk).
        /// </summary>
        NotPermitted = 0,

        /// <summary>
        /// Switch is on, and the SDK does not hold a loaded model yet (fetch running, fetch/load failed,
        /// or <c>endpoints</c> has no <c>("ad_propensity_model", "1")</c> entry).
        /// </summary>
        NotYetDownloaded = 1,

        /// <summary>
        /// Switch is on and the SDK holds the loaded model; <see cref="AdPropensityResult.Score"/> holds the answer.
        /// </summary>
        Ready = 2
    }

    /// <summary>
    /// Three-state result returned by <c>AsparagusSDK.GetAdPropensity()</c>.
    /// </summary>
    public readonly struct AdPropensityResult : IEquatable<AdPropensityResult>
    {
        public readonly AdPropensityStatus Status;
        public readonly double Score;

        private AdPropensityResult(AdPropensityStatus status, double score)
        {
            Status = status;
            Score = score;
        }

        public bool HasResult
        {
            get { return Status == AdPropensityStatus.Ready; }
        }

        /// <summary>
        /// Returns <c>true</c> when <see cref="Status"/> is <see cref="AdPropensityStatus.Ready"/>
        /// and <see cref="Score"/> is not NaN and is at least <paramref name="cutoff"/> (default <c>0.5</c>).
        /// </summary>
        public bool IsAboveCutoff(double cutoff = 0.5)
        {
            return Status == AdPropensityStatus.Ready && !double.IsNaN(Score) && Score >= cutoff;
        }

        public static AdPropensityResult NotPermitted()
        {
            return new AdPropensityResult(AdPropensityStatus.NotPermitted, 0d);
        }

        public static AdPropensityResult NotYetDownloaded()
        {
            return new AdPropensityResult(AdPropensityStatus.NotYetDownloaded, 0d);
        }

        public static AdPropensityResult FromScore(double score)
        {
            return new AdPropensityResult(AdPropensityStatus.Ready, score);
        }

        public bool Equals(AdPropensityResult other)
        {
            return Status == other.Status && Score.Equals(other.Score);
        }

        public override bool Equals(object obj)
        {
            return obj is AdPropensityResult other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Status * 397) ^ Score.GetHashCode();
            }
        }

        public static bool operator ==(AdPropensityResult left, AdPropensityResult right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AdPropensityResult left, AdPropensityResult right)
        {
            return !left.Equals(right);
        }
    }
}
