namespace Asparagus.Sdk
{
    /// <summary>
    /// Outcome delivered to optional <c>Action&lt;SessionStartResult&gt;</c> callbacks on
    /// <c>AsparagusSDK.StartSession</c> / <c>StartSessionFromConfig</c>.
    /// </summary>
    public readonly struct SessionStartResult
    {
        public readonly bool Succeeded;
        public readonly bool IsCollecting;
        public readonly long StatusCode;
        public readonly string SessionId;
        public readonly string SettingsLabel;
        public readonly AsparagusEnvironment Environment;
        public readonly string Message;

        public SessionStartResult(
            bool succeeded,
            bool isCollecting,
            long statusCode,
            string sessionId,
            string settingsLabel,
            AsparagusEnvironment environment,
            string message)
        {
            Succeeded = succeeded;
            IsCollecting = isCollecting;
            StatusCode = statusCode;
            SessionId = sessionId ?? string.Empty;
            SettingsLabel = settingsLabel ?? string.Empty;
            Environment = environment;
            Message = message ?? string.Empty;
        }
    }
}
