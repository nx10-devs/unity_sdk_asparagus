namespace Asparagus.Sdk.Internal.Tracking
{
    /// <summary>
    /// Fault-contained sink for developer-facing console diagnostics.
    /// Never receives secrets, API keys, or bearer tokens (R40).
    /// </summary>
    public interface IAsparagusLogger
    {
        void LogWarning(string message);
        void LogInfo(string message);
    }

    /// <summary>
    /// Default developer console logger emitting <c>[Asparagus SDK]</c> prefixed messages
    /// to Unity's Console inside non-throwing <c>try/catch</c> guards.
    /// </summary>
    public sealed class UnityDeveloperLogger : IAsparagusLogger
    {
        private const string Prefix = "[Asparagus SDK] ";

        public void LogWarning(string message)
        {
#if UNITY_5_3_OR_NEWER
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            try
            {
                UnityEngine.Debug.LogWarning(Prefix + message);
            }
            catch
            {
            }
#endif
        }

        public void LogInfo(string message)
        {
#if UNITY_5_3_OR_NEWER
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            try
            {
                UnityEngine.Debug.Log(Prefix + message);
            }
            catch
            {
            }
#endif
        }
    }
}
