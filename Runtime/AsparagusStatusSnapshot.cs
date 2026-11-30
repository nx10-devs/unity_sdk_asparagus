using Asparagus.Sdk.Contracts;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Allocation-free read-only snapshot of live Asparagus SDK state for diagnostics and test UIs.
    /// </summary>
    public readonly struct AsparagusStatusSnapshot
    {
        public readonly bool IsInitialized;
        public readonly bool IsSessionActive;
        public readonly bool IsCollecting;
        public readonly bool IsTelemetryStoppedByGame;
        public readonly bool IsPaused;
        public readonly bool IsStageOverrideMode;
        public readonly bool IsRefusedForAppRun;

        public readonly string ActiveSessionId;
        public readonly string SettingsVersion;
        public readonly string SettingsLabel;
        public readonly ulong NextSequence;
        public readonly CaptureSource ActiveMotionSource;
        public readonly TouchMode ActiveTouchMode;

        public readonly int WindowBoundedMotionSamples;
        public readonly int WindowTotalMotionSamples;
        public readonly int WindowTouchContacts;
        public readonly int WindowTouchSamples;
        public readonly int WindowEvents;
        public readonly uint CurrentStateVersion;
        public readonly int OpenSpansCount;
        public readonly int WindowGapsCount;
        public readonly int ActiveDiagnosticsCount;

        public readonly int DiskQueuedBatches;
        public readonly long DiskQueuedBytes;
        public readonly int SessionRetryAttempt;
        public readonly int UploadRetryAttempt;
        public readonly int Consecutive401Count;

        public readonly uint HistorySessionsBefore;
        public readonly ulong HistoryCollectedSecondsBefore;
        public readonly uint HistoryLongestSessionSecondsBefore;

        public readonly AsparagusEnvironment ActiveEnvironment;
        public readonly string ControlPlaneBaseUrl;
        public readonly long SessionTouchSamples;

        public readonly AdPropensityStatus AdPropensityStatus;
        public readonly long InterstitialAdCount;
        public readonly long InterstitialQuitCount;
        public readonly uint CompletedSessionCount;
        public readonly bool HasMedianActiveSeconds;
        public readonly double MedianActiveSeconds;
        public readonly bool HasMedianEventAddPerMinute;
        public readonly double MedianEventAddPerMinute;

        public readonly bool HasActiveSession;
        public readonly bool HasBatchEndpoint;
        public readonly string LastStatusDetail;

        public AsparagusStatusSnapshot(
            bool isInitialized,
            bool isSessionActive,
            bool isCollecting,
            bool isTelemetryStoppedByGame,
            bool isPaused,
            bool isStageOverrideMode,
            bool isRefusedForAppRun,
            string activeSessionId,
            string settingsVersion,
            ulong nextSequence,
            CaptureSource activeMotionSource,
            TouchMode activeTouchMode,
            int windowBoundedMotionSamples,
            int windowTotalMotionSamples,
            int windowTouchContacts,
            int windowTouchSamples,
            int windowEvents,
            uint currentStateVersion,
            int openSpansCount,
            int windowGapsCount,
            int activeDiagnosticsCount,
            int diskQueuedBatches,
            long diskQueuedBytes,
            int sessionRetryAttempt,
            int uploadRetryAttempt,
            int consecutive401Count,
            string settingsLabel = null,
            uint historySessionsBefore = 0u,
            ulong historyCollectedSecondsBefore = 0UL,
            uint historyLongestSessionSecondsBefore = 0u,
            AsparagusEnvironment activeEnvironment = AsparagusEnvironment.Staging,
            string controlPlaneBaseUrl = null,
            long sessionTouchSamples = 0L,
            AdPropensityStatus adPropensityStatus = AdPropensityStatus.NotPermitted,
            long interstitialAdCount = 0L,
            long interstitialQuitCount = 0L,
            uint completedSessionCount = 0u,
            bool hasMedianActiveSeconds = false,
            double medianActiveSeconds = 0d,
            bool hasMedianEventAddPerMinute = false,
            double medianEventAddPerMinute = 0d,
            bool hasActiveSession = false,
            bool hasBatchEndpoint = false,
            string lastStatusDetail = null)
        {
            IsInitialized = isInitialized;
            IsSessionActive = isSessionActive;
            IsCollecting = isCollecting;
            IsTelemetryStoppedByGame = isTelemetryStoppedByGame;
            IsPaused = isPaused;
            IsStageOverrideMode = isStageOverrideMode;
            IsRefusedForAppRun = isRefusedForAppRun;

            ActiveSessionId = activeSessionId ?? string.Empty;
            SettingsVersion = settingsVersion ?? string.Empty;
            SettingsLabel = settingsLabel ?? string.Empty;
            NextSequence = nextSequence;
            ActiveMotionSource = activeMotionSource;
            ActiveTouchMode = activeTouchMode;

            WindowBoundedMotionSamples = windowBoundedMotionSamples;
            WindowTotalMotionSamples = windowTotalMotionSamples;
            WindowTouchContacts = windowTouchContacts;
            WindowTouchSamples = windowTouchSamples;
            WindowEvents = windowEvents;
            CurrentStateVersion = currentStateVersion;
            OpenSpansCount = openSpansCount;
            WindowGapsCount = windowGapsCount;
            ActiveDiagnosticsCount = activeDiagnosticsCount;

            DiskQueuedBatches = diskQueuedBatches;
            DiskQueuedBytes = diskQueuedBytes;
            SessionRetryAttempt = sessionRetryAttempt;
            UploadRetryAttempt = uploadRetryAttempt;
            Consecutive401Count = consecutive401Count;

            HistorySessionsBefore = historySessionsBefore;
            HistoryCollectedSecondsBefore = historyCollectedSecondsBefore;
            HistoryLongestSessionSecondsBefore = historyLongestSessionSecondsBefore;

            ActiveEnvironment = activeEnvironment;
            ControlPlaneBaseUrl = controlPlaneBaseUrl ?? string.Empty;
            SessionTouchSamples = sessionTouchSamples;

            AdPropensityStatus = adPropensityStatus;
            InterstitialAdCount = interstitialAdCount;
            InterstitialQuitCount = interstitialQuitCount;
            CompletedSessionCount = completedSessionCount;
            HasMedianActiveSeconds = hasMedianActiveSeconds;
            MedianActiveSeconds = hasMedianActiveSeconds ? medianActiveSeconds : 0d;
            HasMedianEventAddPerMinute = hasMedianEventAddPerMinute;
            MedianEventAddPerMinute = hasMedianEventAddPerMinute ? medianEventAddPerMinute : 0d;

            HasActiveSession = hasActiveSession;
            HasBatchEndpoint = hasBatchEndpoint;
            LastStatusDetail = lastStatusDetail ?? string.Empty;
        }
    }
}
