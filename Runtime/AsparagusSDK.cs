using System;
using System.Collections.Generic;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Capture;
using Asparagus.Sdk.Internal.Network;
using Asparagus.Sdk.Internal.Runtime;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Fault-contained public static facade for the Asparagus Unity SDK (Schema v3).
    /// Lazily auto-bootstraps its hidden <c>DontDestroyOnLoad</c> runtime host on first session start
    /// (zero scene/prefab wiring required). No method ever throws an exception into host game code.
    /// </summary>
    public static class AsparagusSDK
    {
        public static readonly SdkVersion SdkVersion = new SdkVersion(1, 3, 0);

        private sealed class StaticEventSink : IEventSink
        {
            public void SendEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
            {
                AsparagusSDK.SendEvent(eventName, eventData, span);
            }

            public void SendOutcomeEvent(string eventName, string outcome, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
            {
                AsparagusSDK.SendOutcomeEvent(eventName, outcome, eventData, span);
            }
        }

        private sealed class StaticStateSink : IStateSink
        {
            public void SetAttribute(string key, Value value)
            {
                AsparagusSDK.SetAttribute(key, value);
            }

            public void SetAttributes(IReadOnlyDictionary<string, Value> attributes)
            {
                AsparagusSDK.SetAttributes(attributes);
            }

            public void RemoveAttribute(string key)
            {
                AsparagusSDK.RemoveAttribute(key);
            }

            public void ClearAttributes()
            {
                AsparagusSDK.ClearAttributes();
            }
        }

        private static readonly object Sync = new object();
        private static readonly CoreEventSender StaticCoreEventSender = new CoreEventSender(new StaticEventSink(), ReadActiveSteadyTimeUs);
        private static readonly AsparagusStateApi StaticStateApi = new AsparagusStateApi(new StaticStateSink());

        private static AsparagusConfiguration _configuredOverride;
        private static AsparagusRuntime _runtime;
#if UNITY_5_3_OR_NEWER
        private static AsparagusBehaviour _behaviour;
#endif

        public static CoreEventSender SendCoreEvent
        {
            get { return StaticCoreEventSender; }
        }

        public static AsparagusStateApi State
        {
            get { return StaticStateApi; }
        }

        public static AsparagusAdHandle StartBannerAd(string placement = null, string customId = null)
        {
            return StaticCoreEventSender.StartBannerAd(placement, customId);
        }

        public static AsparagusAdHandle StartAd(
            AsparagusAdType type,
            string placement = null,
            int adsInSet = 1,
            int adNumber = 1,
            string groupId = null)
        {
            return StaticCoreEventSender.StartAd(type, placement, adsInSet, adNumber, groupId);
        }

        public static AsparagusOfferHandle ShowRewardedOffer(
            AsparagusOfferType type,
            double amount,
            AsparagusOfferTrigger trigger,
            string customId = null)
        {
            return StaticCoreEventSender.ShowRewardedOffer(type, amount, trigger, customId);
        }

        public static AsparagusLevelHandle StartLevel(
            string level,
            int? attemptNumber = null,
            double? difficulty = null)
        {
            return StaticCoreEventSender.StartLevel(level, attemptNumber, difficulty);
        }

        public static void Configure(AsparagusConfiguration config)
        {
            try
            {
                AsparagusRuntime rt;
                AsparagusConfiguration effective;
                lock (Sync)
                {
                    _configuredOverride = config != null ? config.Clone() : null;
                    rt = _runtime != null && !_runtime.IsShutdown ? _runtime : null;
                    effective = ResolveActiveConfigurationLocked();
                }

                if (rt != null)
                {
                    rt.Configure(effective);
                }
            }
            catch
            {
            }
        }

        public static AsparagusConfiguration GetActiveConfiguration()
        {
            try
            {
                lock (Sync)
                {
                    return ResolveActiveConfigurationLocked();
                }
            }
            catch
            {
                return new AsparagusConfiguration();
            }
        }

        public static bool StartSession()
        {
            return StartSessionFromConfig();
        }

        public static bool StartSession(Action<SessionStartResult> onCompleted)
        {
            return StartSessionFromConfig(onCompleted: onCompleted);
        }

        public static bool StartSession(
            bool demo,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null)
        {
            return StartSessionFromConfig(sessionProperties, appVersion, buildNumber, demo);
        }

        public static bool StartSessionFromConfig(
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool? demo = null,
            Action<SessionStartResult> onCompleted = null)
        {
            try
            {
                AsparagusConfiguration activeConfig = GetActiveConfiguration();
                AsparagusRuntime rt = EnsureRuntime();
                if (rt == null)
                {
                    SafeInvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty, AsparagusEnvironment.Staging, "SDK runtime unavailable."));
                    return false;
                }

                rt.Configure(activeConfig);
                return rt.StartSessionFromConfig(sessionProperties, appVersion, buildNumber, demo, onCompleted);
            }
            catch
            {
                SafeInvokeSessionStartCallback(onCompleted, new SessionStartResult(
                    false, false, 0L, string.Empty, string.Empty, AsparagusEnvironment.Staging, "Unexpected error starting session."));
                return false;
            }
        }

        public static bool StartSession(
            AsparagusEnvironment environment,
            string apiKey,
            Action<SessionStartResult> onCompleted)
        {
            return StartSession(
                AsparagusEndpoints.GetControlPlaneBaseUrl(environment),
                apiKey,
                null,
                null,
                null,
                false,
                onCompleted);
        }

        public static bool StartSession(
            AsparagusEnvironment environment,
            string apiKey,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool demo = false,
            Action<SessionStartResult> onCompleted = null)
        {
            return StartSession(
                AsparagusEndpoints.GetControlPlaneBaseUrl(environment),
                apiKey,
                sessionProperties,
                appVersion,
                buildNumber,
                demo,
                onCompleted);
        }

        public static bool StartSession(
            string apiKey,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool demo = false)
        {
            return StartSession(
                AsparagusTransportCoordinator.DefaultControlPlaneBaseUrl,
                apiKey,
                sessionProperties,
                appVersion,
                buildNumber,
                demo);
        }

        public static bool StartSession(
            string controlPlaneBaseUrl,
            string apiKey,
            IReadOnlyDictionary<string, Value> sessionProperties = null,
            string appVersion = null,
            string buildNumber = null,
            bool demo = false,
            Action<SessionStartResult> onCompleted = null)
        {
            try
            {
                AsparagusRuntime rt = EnsureRuntime();
                if (rt == null)
                {
                    SafeInvokeSessionStartCallback(onCompleted, new SessionStartResult(
                        false, false, 0L, string.Empty, string.Empty,
                        AsparagusEndpoints.ClassifyEnvironment(controlPlaneBaseUrl),
                        "SDK runtime unavailable."));
                    return false;
                }

                return rt.StartSession(controlPlaneBaseUrl, apiKey, sessionProperties, appVersion, buildNumber, demo, onCompleted);
            }
            catch
            {
                SafeInvokeSessionStartCallback(onCompleted, new SessionStartResult(
                    false, false, 0L, string.Empty, string.Empty,
                    AsparagusEndpoints.ClassifyEnvironment(controlPlaneBaseUrl),
                    "Unexpected error starting session."));
                return false;
            }
        }

        [Obsolete("Stage session start is live on the Control Plane; use AsparagusSDK.StartSession(apiKey) instead.")]
        public static bool StartSessionWithStageOverride(StageBootstrapConfig stageConfig)
        {
            try
            {
                AsparagusRuntime rt = EnsureRuntime();
                return rt != null && rt.StartSessionWithStageOverride(stageConfig);
            }
            catch
            {
                return false;
            }
        }

        [Obsolete("Stage session start is live on the Control Plane; use AsparagusSDK.StartSession(apiKey) instead.")]
        public static void UpdateStageToken(string newToken)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.UpdateStageToken(newToken);
                }
            }
            catch
            {
            }
        }

        public static void StopSession()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.StopSession();
                }
            }
            catch
            {
            }
        }

        public static void StartTelemetry()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.StartTelemetry();
                }
            }
            catch
            {
            }
        }

        public static void StopTelemetry()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.StopTelemetry();
                }
            }
            catch
            {
            }
        }

        public static void SetTouchPaused(bool paused)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.SetTouchPaused(paused);
                }
            }
            catch
            {
            }
        }

        public static void SendEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.SendEvent(eventName, eventData, span);
                }
            }
            catch
            {
            }
        }

        public static void SendOutcomeEvent(string eventName, string outcome, IReadOnlyDictionary<string, Value> eventData = null, string span = null)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.SendOutcomeEvent(eventName, outcome, eventData, span);
                }
            }
            catch
            {
            }
        }

        public static void SetAttributes(Action<AsparagusAttributesBatchBuilder> configure)
        {
            StaticStateApi.Batch(configure);
        }

        public static void SetAttributes(IReadOnlyDictionary<string, Value> attributes)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.SetAttributes(attributes);
                }
            }
            catch
            {
            }
        }

        public static void SetAttribute(string key, Value value)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.SetAttribute(key, value);
                }
            }
            catch
            {
            }
        }

        public static void SetAttribute(string key, string value)
        {
            SetAttribute(key, Value.FromText(value));
        }

        public static void SetAttribute(string key, double value)
        {
            SetAttribute(key, Value.FromNumber(value));
        }

        public static void SetAttribute(string key, bool value)
        {
            SetAttribute(key, Value.FromFlag(value));
        }

        public static void RemoveAttribute(string key)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.RemoveAttribute(key);
                }
            }
            catch
            {
            }
        }

        public static void ClearAttributes()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.ClearAttributes();
                }
            }
            catch
            {
            }
        }

        public static void PersonalDataRequested(string jsonBody, Action<bool, long> callback)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.PersonalDataRequested(jsonBody, callback);
                }
                else
                {
                    callback?.Invoke(false, 0L);
                }
            }
            catch
            {
            }
        }

        public static void PersonalDataRequested(bool dryRun, Action<bool, long, string> callback)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.PersonalDataRequested(dryRun, callback);
                }
                else
                {
                    callback?.Invoke(false, 0L, string.Empty);
                }
            }
            catch
            {
            }
        }

        public static void PersonalDataDeletionRequested(string jsonBody, Action<bool, long> callback)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.PersonalDataDeletionRequested(jsonBody, callback);
                }
                else
                {
                    callback?.Invoke(false, 0L);
                }
            }
            catch
            {
            }
        }

        public static void PersonalDataDeletionRequested(bool dryRun, Action<bool, long> callback)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.PersonalDataDeletionRequested(dryRun, callback);
                }
                else
                {
                    callback?.Invoke(false, 0L);
                }
            }
            catch
            {
            }
        }

        [Obsolete("Turnip activity prediction is not supported in Asparagus v3. Always returns not available with zero network calls.")]
        public static void RequestActivity(Action<bool, string> callback = null)
        {
            try
            {
                callback?.Invoke(false, "not available");
            }
            catch
            {
            }
        }

        [Obsolete("Turnip affect prediction is not supported in Asparagus v3. Always returns not available with zero network calls.")]
        public static void RequestAffect(Action<bool, float, string> callback = null)
        {
            try
            {
                callback?.Invoke(false, 0f, "not available");
            }
            catch
            {
            }
        }

        [Obsolete("Use SendEvent or SendCoreEvent instead. Forwards directly into the Asparagus event pipeline with zero Turnip network calls.")]
        public static void FireEvent(string eventName, IReadOnlyDictionary<string, Value> eventData = null, string source = null)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.FireEvent(eventName, eventData, source);
                }
            }
            catch
            {
            }
        }

        public static bool ForceCloseCurrentWindow(CloseReason reason = CloseReason.WindowFull)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                return rt != null && rt.ForceCloseCurrentWindow(reason);
            }
            catch
            {
                return false;
            }
        }

        public static bool TryExportCurrentBatch(
            string outputDirectory,
            out string rawFilePath,
            out string gzipFilePath,
            out string error)
        {
            rawFilePath = string.Empty;
            gzipFilePath = string.Empty;
            error = null;

            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt == null)
                {
                    error = "SDK is not initialized.";
                    return false;
                }

                return rt.TryExportClosedBatchFiles(outputDirectory, out rawFilePath, out gzipFilePath, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void InjectSimulatedMotionSample(in RawMotionSample sample)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.InjectSimulatedMotionSample(in sample);
                }
            }
            catch
            {
            }
        }

        public static void InjectSimulatedTouchSample(in RawTouchSample sample)
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                if (rt != null)
                {
                    rt.InjectSimulatedTouchSample(in sample);
                }
            }
            catch
            {
            }
        }

        public static AdPropensityResult GetAdPropensity()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                return rt != null ? rt.GetAdPropensity() : AdPropensityResult.NotPermitted();
            }
            catch
            {
                return AdPropensityResult.NotPermitted();
            }
        }

        public static bool ShouldShowAd(double cutoff = 0.5)
        {
            try
            {
                return GetAdPropensity().IsAboveCutoff(cutoff);
            }
            catch
            {
                return false;
            }
        }

        public static bool ShouldShowAd(double cutoff, out AdPropensityResult result)
        {
            try
            {
                result = GetAdPropensity();
                return result.IsAboveCutoff(cutoff);
            }
            catch
            {
                result = AdPropensityResult.NotPermitted();
                return false;
            }
        }

        public static AdPropensityFeatures GetAdPropensityFeatures()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                return rt != null ? rt.GetAdPropensityFeatures() : default;
            }
            catch
            {
                return default;
            }
        }

        public static AsparagusStatusSnapshot GetStatusSnapshot()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                return rt != null ? rt.GetStatusSnapshot() : default;
            }
            catch
            {
                return default;
            }
        }

        public static long GetCurrentUnityTimeUs()
        {
            try
            {
                AsparagusRuntime rt = GetRuntimeOrNull();
                return rt != null ? rt.CurrentUnityTimeUs : 0L;
            }
            catch
            {
                return 0L;
            }
        }

        public static void Shutdown()
        {
            try
            {
                AsparagusRuntime rtToShutdown;
#if UNITY_5_3_OR_NEWER
                AsparagusBehaviour hostToDestroy;
#endif
                lock (Sync)
                {
                    rtToShutdown = _runtime;
                    _runtime = null;
                    _configuredOverride = null;
#if UNITY_5_3_OR_NEWER
                    hostToDestroy = _behaviour;
                    _behaviour = null;
#endif
                }

                if (rtToShutdown != null)
                {
                    rtToShutdown.Shutdown();
                }

#if UNITY_5_3_OR_NEWER
                if (hostToDestroy != null)
                {
                    try
                    {
                        AsparagusBehaviour.ClearInstanceIfMatches(hostToDestroy);
                        UnityEngine.Object.Destroy(hostToDestroy.gameObject);
                    }
                    catch
                    {
                    }
                }
#endif
            }
            catch
            {
            }
        }

        private static void SafeInvokeSessionStartCallback(Action<SessionStartResult> callback, in SessionStartResult result)
        {
            if (callback == null)
            {
                return;
            }

            try
            {
                callback(result);
            }
            catch
            {
            }
        }

        private static long ReadActiveSteadyTimeUs()
        {
            AsparagusRuntime rt = GetRuntimeOrNull();
            if (rt != null)
            {
                return rt.CurrentSteadyTimeUs;
            }

            double freq = System.Diagnostics.Stopwatch.Frequency;
            return freq > 0.0
                ? (long)((System.Diagnostics.Stopwatch.GetTimestamp() * 1000000.0) / freq)
                : 0L;
        }

        private static AsparagusRuntime GetRuntimeOrNull()
        {
            lock (Sync)
            {
                return _runtime != null && !_runtime.IsShutdown ? _runtime : null;
            }
        }

        private static AsparagusConfiguration ResolveActiveConfigurationLocked()
        {
            if (_configuredOverride != null)
            {
                return _configuredOverride.Clone();
            }

#if UNITY_5_3_OR_NEWER
            AsparagusConfig asset = AsparagusConfig.LoadFromResources();
            if (asset != null)
            {
                return asset.ToConfiguration();
            }
#endif

            return new AsparagusConfiguration();
        }

        private static AsparagusRuntime EnsureRuntime()
        {
            lock (Sync)
            {
                if (_runtime == null || _runtime.IsShutdown)
                {
                    _runtime = new AsparagusRuntime(new AsparagusRuntimeOptions
                    {
                        SdkVersion = SdkVersion,
                        Configuration = ResolveActiveConfigurationLocked()
                    });
                }

#if UNITY_5_3_OR_NEWER
                if (_behaviour == null)
                {
                    _behaviour = AsparagusBehaviour.EnsureCreated(_runtime);
                }
#endif
                return _runtime;
            }
        }
    }
}
