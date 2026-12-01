namespace NX10
{
    /// <summary>
    /// Outcome delivered to optional <c>Action&lt;SessionStartResult&gt;</c> callbacks on
    /// <c>NX10SDK.StartSession</c> / <c>StartSessionFromConfig</c>.
    /// </summary>
    public readonly struct SessionStartResult
    {
        public readonly bool Succeeded;
        public readonly bool IsCollecting;
        public readonly long StatusCode;
        public readonly string SessionId;
        public readonly string SettingsLabel;
        public readonly NX10Environment Environment;
        public readonly string Message;

        public SessionStartResult(
            bool succeeded,
            bool isCollecting,
            long statusCode,
            string sessionId,
            string settingsLabel,
            NX10Environment environment,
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
