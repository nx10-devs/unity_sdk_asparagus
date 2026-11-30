using System;
using System.Collections.Generic;
using System.IO;
using Asparagus.Sdk.Contracts;

namespace Asparagus.Sdk.Internal.Storage
{
    /// <summary>
    /// In-memory and serializable state for the Decision 209 five-feature ad propensity model store,
    /// including running-session journaling for killed-app recovery (<c>BUILDING_AN_SDK.md</c> lines 163-208).
    /// </summary>
    public sealed class AdPropensityFeatureSnapshot
    {
        public const int MaxHistoryWindow = 20;

        public long InterstitialAdCount;
        public long InterstitialQuitCount;
        public uint CompletedSessionCount;

        public int ActiveSecondsCount;
        public readonly double[] ActiveSeconds = new double[MaxHistoryWindow];

        public int EventRateCount;
        public readonly double[] EventRates = new double[MaxHistoryWindow];

        // Running-session journal persisted alongside counts so a killed app's session is folded on next launch.
        public bool HasUnfinishedSession;
        public ulong RunningCollectedSeconds;
        public ulong RunningGameEventCount;

        // Reusable zero-GC scratch buffer for insertion-sorting <= 20 doubles during median calculation.
        private readonly double[] _medianScratch = new double[MaxHistoryWindow];

        public AdPropensityFeatureSnapshot Clone()
        {
            AdPropensityFeatureSnapshot copy = new AdPropensityFeatureSnapshot();
            copy.CopyFrom(this);
            return copy;
        }

        public void CopyFrom(AdPropensityFeatureSnapshot source)
        {
            if (source == null)
            {
                Reset();
                return;
            }

            InterstitialAdCount = source.InterstitialAdCount;
            InterstitialQuitCount = source.InterstitialQuitCount;
            CompletedSessionCount = source.CompletedSessionCount;

            ActiveSecondsCount = ClampWindowCount(source.ActiveSecondsCount);
            Array.Clear(ActiveSeconds, 0, MaxHistoryWindow);
            if (ActiveSecondsCount > 0)
            {
                Array.Copy(source.ActiveSeconds, 0, ActiveSeconds, 0, ActiveSecondsCount);
            }

            EventRateCount = ClampWindowCount(source.EventRateCount);
            Array.Clear(EventRates, 0, MaxHistoryWindow);
            if (EventRateCount > 0)
            {
                Array.Copy(source.EventRates, 0, EventRates, 0, EventRateCount);
            }

            HasUnfinishedSession = source.HasUnfinishedSession;
            RunningCollectedSeconds = source.RunningCollectedSeconds;
            RunningGameEventCount = source.RunningGameEventCount;
        }

        public void Reset()
        {
            InterstitialAdCount = 0L;
            InterstitialQuitCount = 0L;
            CompletedSessionCount = 0u;
            ActiveSecondsCount = 0;
            EventRateCount = 0;
            Array.Clear(ActiveSeconds, 0, MaxHistoryWindow);
            Array.Clear(EventRates, 0, MaxHistoryWindow);
            HasUnfinishedSession = false;
            RunningCollectedSeconds = 0UL;
            RunningGameEventCount = 0UL;
        }

        /// <summary>
        /// Records a single game-sent event (core or custom; NEVER called for SDK-sent Rule 19 events).
        /// Immediately moves <see cref="InterstitialAdCount"/> and <see cref="InterstitialQuitCount"/>
        /// for exact <c>ad_started</c> / <c>ad_finished</c> events with <c>type == "interstitial"</c>.
        /// </summary>
        public void OnGameEvent(string eventName, IReadOnlyDictionary<string, Value> fields)
        {
            if (RunningGameEventCount < ulong.MaxValue)
            {
                RunningGameEventCount++;
            }

            if (string.Equals(eventName, CoreEventNames.AdStarted, StringComparison.Ordinal))
            {
                if (IsExactInterstitialType(fields))
                {
                    if (InterstitialAdCount < long.MaxValue)
                    {
                        InterstitialAdCount++;
                    }
                    if (InterstitialQuitCount < long.MaxValue)
                    {
                        InterstitialQuitCount++;
                    }
                }
            }
            else if (string.Equals(eventName, CoreEventNames.AdFinished, StringComparison.Ordinal))
            {
                if (IsExactInterstitialType(fields))
                {
                    if (InterstitialQuitCount > long.MinValue)
                    {
                        InterstitialQuitCount--;
                    }
                }
            }
        }

        /// <summary>
        /// Folds one completed session into <see cref="CompletedSessionCount"/> and the two independent
        /// 20-session sliding lists (<see cref="ActiveSeconds"/> and <see cref="EventRates"/>), then clears
        /// the running-session journal.
        /// </summary>
        public void FoldSession(ulong collectedWholeSeconds, ulong gameEventCount)
        {
            if (CompletedSessionCount < uint.MaxValue)
            {
                CompletedSessionCount++;
            }

            if (collectedWholeSeconds >= 1UL)
            {
                PushWindowValue(ActiveSeconds, ref ActiveSecondsCount, (double)collectedWholeSeconds);

                if (gameEventCount >= 1UL)
                {
                    double ratePerMinute = ((double)gameEventCount * 60.0) / (double)collectedWholeSeconds;
                    PushWindowValue(EventRates, ref EventRateCount, ratePerMinute);
                }
            }

            HasUnfinishedSession = false;
            RunningCollectedSeconds = 0UL;
            RunningGameEventCount = 0UL;
        }

        /// <summary>
        /// Computes the five Decision 209 features with zero heap allocations.
        /// </summary>
        public AdPropensityFeatures ComputeFeatures()
        {
            bool hasMedSec = TryComputeMedian(ActiveSeconds, ActiveSecondsCount, _medianScratch, out double medSec);
            bool hasMedRate = TryComputeMedian(EventRates, EventRateCount, _medianScratch, out double medRate);

            return new AdPropensityFeatures(
                InterstitialAdCount,
                InterstitialQuitCount,
                CompletedSessionCount,
                hasMedSec,
                medSec,
                hasMedRate,
                medRate);
        }

        private static bool IsExactInterstitialType(IReadOnlyDictionary<string, Value> fields)
        {
            if (fields == null)
            {
                return false;
            }

            return fields.TryGetValue("type", out Value typeVal)
                && typeVal.Kind == ValueKind.Text
                && string.Equals(typeVal.TextValue, "interstitial", StringComparison.Ordinal);
        }

        private static void PushWindowValue(double[] buffer, ref int count, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return;
            }

            if (count < MaxHistoryWindow)
            {
                buffer[count] = value;
                count++;
                return;
            }

            // 21st value pushes index 0 (oldest) out while preserving chronological session-end order.
            for (int i = 1; i < MaxHistoryWindow; i++)
            {
                buffer[i - 1] = buffer[i];
            }
            buffer[MaxHistoryWindow - 1] = value;
            count = MaxHistoryWindow;
        }

        private static bool TryComputeMedian(double[] source, int count, double[] scratch, out double median)
        {
            if (count <= 0)
            {
                median = 0d;
                return false;
            }

            int n = count > MaxHistoryWindow ? MaxHistoryWindow : count;
            for (int i = 0; i < n; i++)
            {
                scratch[i] = source[i];
            }

            // Insertion sort over <= 20 doubles: nanoseconds and zero allocations.
            for (int i = 1; i < n; i++)
            {
                double key = scratch[i];
                int j = i - 1;
                while (j >= 0 && scratch[j] > key)
                {
                    scratch[j + 1] = scratch[j];
                    j--;
                }
                scratch[j + 1] = key;
            }

            int mid = n / 2;
            if ((n & 1) == 1)
            {
                median = scratch[mid];
            }
            else
            {
                median = (scratch[mid - 1] + scratch[mid]) * 0.5;
            }

            return true;
        }

        private static int ClampWindowCount(int count)
        {
            if (count < 0) return 0;
            if (count > MaxHistoryWindow) return MaxHistoryWindow;
            return count;
        }
    }

    /// <summary>
    /// Fault-contained atomic persistence for environment-scoped Decision 209 five-feature model state
    /// (<c>asparagus_model_features.dat</c> for Production and <c>asparagus_model_features_stage.dat</c> for Staging).
    /// All disk operations MUST execute strictly off Unity's main thread on <c>AsparagusWorker</c>.
    /// </summary>
    public sealed class AdPropensityFeatureStore
    {
        public const string FileName = "asparagus_model_features.dat";
        public const string StagingFileName = "asparagus_model_features_stage.dat";
        private const string TempFileName = "asparagus_model_features.dat.tmp";
        private const string StagingTempFileName = "asparagus_model_features_stage.dat.tmp";

        private static readonly byte[] MagicBytes = { (byte)'A', (byte)'M', (byte)'F', (byte)'1' };
        private const byte FormatVersion = 1;

        private readonly string _baseDirectory;
        private readonly string _productionFilePath;
        private readonly string _productionTempPath;
        private readonly string _stagingFilePath;
        private readonly string _stagingTempPath;

        public AdPropensityFeatureStore(string baseDirectory)
        {
            _baseDirectory = string.IsNullOrEmpty(baseDirectory) ? Path.GetTempPath() : baseDirectory;
            _productionFilePath = Path.Combine(_baseDirectory, FileName);
            _productionTempPath = Path.Combine(_baseDirectory, TempFileName);
            _stagingFilePath = Path.Combine(_baseDirectory, StagingFileName);
            _stagingTempPath = Path.Combine(_baseDirectory, StagingTempFileName);
        }

        public string GetFilePath(AsparagusEnvironment environment)
        {
            return environment == AsparagusEnvironment.Staging
                ? _stagingFilePath
                : _productionFilePath;
        }

        public AdPropensityFeatureSnapshot LoadFromDisk(AsparagusEnvironment environment)
        {
            return LoadFromDisk(environment, out _);
        }

        /// <summary>
        /// Loads the environment's persisted feature state. If a prior launch crashed or was killed
        /// mid-session (<see cref="AdPropensityFeatureSnapshot.HasUnfinishedSession"/> is <c>true</c>),
        /// automatically folds the recovered session into completed counts &amp; medians and sets
        /// <paramref name="recoveredUnfinishedSession"/> to <c>true</c>.
        /// </summary>
        public AdPropensityFeatureSnapshot LoadFromDisk(
            AsparagusEnvironment environment,
            out bool recoveredUnfinishedSession)
        {
            recoveredUnfinishedSession = false;
            string filePath = environment == AsparagusEnvironment.Staging ? _stagingFilePath : _productionFilePath;
            string tempPath = environment == AsparagusEnvironment.Staging ? _stagingTempPath : _productionTempPath;

            try
            {
                SafeDeleteFile(tempPath);

                if (!File.Exists(filePath))
                {
                    return new AdPropensityFeatureSnapshot();
                }

                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs, System.Text.Encoding.UTF8, false))
                {
                    if (fs.Length < 44L)
                    {
                        return new AdPropensityFeatureSnapshot();
                    }

                    byte[] magic = br.ReadBytes(4);
                    if (magic.Length != 4
                        || magic[0] != MagicBytes[0]
                        || magic[1] != MagicBytes[1]
                        || magic[2] != MagicBytes[2]
                        || magic[3] != MagicBytes[3])
                    {
                        return new AdPropensityFeatureSnapshot();
                    }

                    byte version = br.ReadByte();
                    if (version != FormatVersion)
                    {
                        return new AdPropensityFeatureSnapshot();
                    }

                    AdPropensityFeatureSnapshot snap = new AdPropensityFeatureSnapshot
                    {
                        InterstitialAdCount = br.ReadInt64(),
                        InterstitialQuitCount = br.ReadInt64(),
                        CompletedSessionCount = br.ReadUInt32()
                    };

                    byte activeCount = br.ReadByte();
                    if (activeCount > AdPropensityFeatureSnapshot.MaxHistoryWindow)
                    {
                        return new AdPropensityFeatureSnapshot();
                    }

                    snap.ActiveSecondsCount = activeCount;
                    for (int i = 0; i < activeCount; i++)
                    {
                        double val = br.ReadDouble();
                        if (double.IsNaN(val) || double.IsInfinity(val))
                        {
                            return new AdPropensityFeatureSnapshot();
                        }
                        snap.ActiveSeconds[i] = val;
                    }

                    byte rateCount = br.ReadByte();
                    if (rateCount > AdPropensityFeatureSnapshot.MaxHistoryWindow)
                    {
                        return new AdPropensityFeatureSnapshot();
                    }

                    snap.EventRateCount = rateCount;
                    for (int i = 0; i < rateCount; i++)
                    {
                        double val = br.ReadDouble();
                        if (double.IsNaN(val) || double.IsInfinity(val))
                        {
                            return new AdPropensityFeatureSnapshot();
                        }
                        snap.EventRates[i] = val;
                    }

                    bool hasUnfinished = br.ReadByte() != 0;
                    ulong runningSec = br.ReadUInt64();
                    ulong runningEvents = br.ReadUInt64();

                    if (hasUnfinished)
                    {
                        snap.FoldSession(runningSec, runningEvents);
                        recoveredUnfinishedSession = true;
                    }

                    return snap;
                }
            }
            catch
            {
                return new AdPropensityFeatureSnapshot();
            }
        }

        public bool SaveToDisk(AsparagusEnvironment environment, AdPropensityFeatureSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return false;
            }

            string filePath = environment == AsparagusEnvironment.Staging ? _stagingFilePath : _productionFilePath;
            string tempPath = environment == AsparagusEnvironment.Staging ? _stagingTempPath : _productionTempPath;

            try
            {
                if (!Directory.Exists(_baseDirectory))
                {
                    Directory.CreateDirectory(_baseDirectory);
                }

                int activeCount = snapshot.ActiveSecondsCount < 0
                    ? 0
                    : (snapshot.ActiveSecondsCount > AdPropensityFeatureSnapshot.MaxHistoryWindow
                        ? AdPropensityFeatureSnapshot.MaxHistoryWindow
                        : snapshot.ActiveSecondsCount);
                int rateCount = snapshot.EventRateCount < 0
                    ? 0
                    : (snapshot.EventRateCount > AdPropensityFeatureSnapshot.MaxHistoryWindow
                        ? AdPropensityFeatureSnapshot.MaxHistoryWindow
                        : snapshot.EventRateCount);

                using (FileStream fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 512))
                using (BinaryWriter bw = new BinaryWriter(fs, System.Text.Encoding.UTF8, false))
                {
                    bw.Write(MagicBytes);
                    bw.Write(FormatVersion);
                    bw.Write(snapshot.InterstitialAdCount);
                    bw.Write(snapshot.InterstitialQuitCount);
                    bw.Write(snapshot.CompletedSessionCount);
                    bw.Write((byte)activeCount);
                    for (int i = 0; i < activeCount; i++)
                    {
                        bw.Write(snapshot.ActiveSeconds[i]);
                    }
                    bw.Write((byte)rateCount);
                    for (int i = 0; i < rateCount; i++)
                    {
                        bw.Write(snapshot.EventRates[i]);
                    }
                    bw.Write((byte)(snapshot.HasUnfinishedSession ? 1 : 0));
                    bw.Write(snapshot.RunningCollectedSeconds);
                    bw.Write(snapshot.RunningGameEventCount);
                    bw.Flush();
                }

                if (File.Exists(filePath))
                {
                    SafeDeleteFile(filePath);
                }

                File.Move(tempPath, filePath);
                return true;
            }
            catch
            {
                SafeDeleteFile(tempPath);
                return false;
            }
        }

        private static void SafeDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
