using System;
using System.IO;
using System.Text;
using Asparagus.Sdk.Contracts;
using Asparagus.Sdk.Internal.Encoding;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Outcome classification for an Editor live Control Plane connection test.
    /// </summary>
    public enum ConnectionTestOutcome : byte
    {
        Collecting = 0,
        KeyAcceptedCollectionOff = 1,
        Failed = 2
    }

    /// <summary>
    /// Fault-contained summary produced by <see cref="AsparagusConnectionTestFormatter.EvaluateResponse"/>.
    /// Never contains API keys or session bearer tokens.
    /// </summary>
    public readonly struct ConnectionTestSummary
    {
        public readonly ConnectionTestOutcome Outcome;
        public readonly long StatusCode;
        public readonly string SessionId;
        public readonly string SettingsLabel;
        public readonly string Message;

        public ConnectionTestSummary(
            ConnectionTestOutcome outcome,
            long statusCode,
            string sessionId,
            string settingsLabel,
            string message)
        {
            Outcome = outcome;
            StatusCode = statusCode;
            SessionId = sessionId ?? string.Empty;
            SettingsLabel = settingsLabel ?? string.Empty;
            Message = message ?? string.Empty;
        }
    }

    /// <summary>
    /// Pure-C# Git safety utility verifying whether <c>Assets/NX10/Resources/AsparagusConfig.asset</c>
    /// is ignored by <c>.gitignore</c> in the project root or up to 3 ancestor directories.
    /// </summary>
    public static class AsparagusConfigGitIgnoreUtility
    {
        public const string CanonicalConfigRelativePath = "Assets/NX10/Resources/AsparagusConfig.asset";
        public const string CanonicalIgnoreHeader = "# Asparagus SDK API keys (never commit secrets)";
        public const string CanonicalAssetRule = "**/AsparagusConfig.asset";
        public const string CanonicalMetaRule = "**/AsparagusConfig.asset.meta";
        private const int MaxAncestorDepth = 3;

        /// <summary>
        /// Checks whether <c>Assets/NX10/Resources/AsparagusConfig.asset</c> under <paramref name="projectRootDir"/>
        /// is protected by a <c>.gitignore</c> rule in <paramref name="projectRootDir"/> or up to 3 ancestor
        /// directories. Returns <c>true</c> if the project does not appear to be inside a Git repository
        /// (no <c>.git</c> and no <c>.gitignore</c> found in the search chain).
        /// </summary>
        public static bool IsConfigProtectedByGitIgnore(string projectRootDir, out string targetGitIgnorePath)
        {
            targetGitIgnorePath = string.Empty;
            if (string.IsNullOrWhiteSpace(projectRootDir))
            {
                return true;
            }

            try
            {
                string normalizedProjectRoot = NormalizeDirectoryPath(Path.GetFullPath(projectRootDir.Trim()));
                string currentDir = normalizedProjectRoot;

                bool foundGitMarker = false;
                string gitRepoRoot = null;
                string nearestExistingGitIgnore = null;
                bool isProtected = false;

                for (int depth = 0; depth <= MaxAncestorDepth && !string.IsNullOrEmpty(currentDir); depth++)
                {
                    string gitMarkerPath = Path.Combine(currentDir, ".git");
                    bool hasGitHere = Directory.Exists(gitMarkerPath) || File.Exists(gitMarkerPath);
                    if (hasGitHere && !foundGitMarker)
                    {
                        foundGitMarker = true;
                        gitRepoRoot = currentDir;
                    }

                    string gitIgnorePath = Path.Combine(currentDir, ".gitignore");
                    if (File.Exists(gitIgnorePath))
                    {
                        if (nearestExistingGitIgnore == null)
                        {
                            nearestExistingGitIgnore = gitIgnorePath;
                        }

                        string relativeAssetPath = BuildRelativeAssetPath(currentDir, normalizedProjectRoot);
                        if (DoesGitIgnoreCoverPath(gitIgnorePath, relativeAssetPath))
                        {
                            isProtected = true;
                        }
                    }

                    // Do not walk outside the enclosing Git repository root.
                    if (hasGitHere)
                    {
                        break;
                    }

                    DirectoryInfo parent = Directory.GetParent(currentDir);
                    currentDir = parent != null ? NormalizeDirectoryPath(parent.FullName) : null;
                }

                if (!string.IsNullOrEmpty(nearestExistingGitIgnore))
                {
                    targetGitIgnorePath = nearestExistingGitIgnore;
                }
                else if (!string.IsNullOrEmpty(gitRepoRoot))
                {
                    targetGitIgnorePath = Path.Combine(gitRepoRoot, ".gitignore");
                }
                else
                {
                    targetGitIgnorePath = Path.Combine(normalizedProjectRoot, ".gitignore");
                }

                if (!foundGitMarker && string.IsNullOrEmpty(nearestExistingGitIgnore))
                {
                    return true;
                }

                return isProtected;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// Idempotently appends <c>**/AsparagusConfig.asset</c> and <c>**/AsparagusConfig.asset.meta</c>
        /// to <paramref name="gitIgnoreFilePath"/>, preserving existing contents and trailing newlines.
        /// </summary>
        public static bool EnsureConfigInGitIgnore(string gitIgnoreFilePath)
        {
            if (string.IsNullOrWhiteSpace(gitIgnoreFilePath))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(gitIgnoreFilePath.Trim());
                string parentDir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                string existing = File.Exists(fullPath)
                    ? File.ReadAllText(fullPath, System.Text.Encoding.UTF8)
                    : string.Empty;

                bool hasAssetRule = ContainsExactRule(existing, CanonicalAssetRule);
                bool hasMetaRule = ContainsExactRule(existing, CanonicalMetaRule);
                if (hasAssetRule && hasMetaRule)
                {
                    return true;
                }

                string newline = existing.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                StringBuilder sb = new StringBuilder(existing.Length + 128);
                sb.Append(existing);

                if (sb.Length > 0)
                {
                    if (sb[sb.Length - 1] != '\n')
                    {
                        sb.Append(newline);
                    }

                    if (!hasAssetRule && !hasMetaRule)
                    {
                        sb.Append(newline);
                    }
                }

                if (!hasAssetRule && !hasMetaRule)
                {
                    sb.Append(CanonicalIgnoreHeader);
                    sb.Append(newline);
                }

                if (!hasAssetRule)
                {
                    sb.Append(CanonicalAssetRule);
                    sb.Append(newline);
                }

                if (!hasMetaRule)
                {
                    sb.Append(CanonicalMetaRule);
                    sb.Append(newline);
                }

                File.WriteAllText(fullPath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool ContainsExactRule(string content, string expectedRule)
        {
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            int start = 0;
            while (start < content.Length)
            {
                int end = content.IndexOf('\n', start);
                if (end < 0)
                {
                    end = content.Length;
                }

                string line = content.Substring(start, end - start).Trim();
                if (string.Equals(line, expectedRule, StringComparison.Ordinal))
                {
                    return true;
                }

                start = end + 1;
            }

            return false;
        }

        private static bool DoesGitIgnoreCoverPath(string gitIgnorePath, string relativeAssetPath)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(gitIgnorePath, System.Text.Encoding.UTF8);
            }
            catch
            {
                return false;
            }

            bool ignored = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                bool isNegated = false;
                if (line[0] == '!')
                {
                    isNegated = true;
                    line = line.Substring(1).Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }
                }

                string normalizedPattern = line.Replace('\\', '/');
                if (DoesRuleMatchPath(normalizedPattern, relativeAssetPath))
                {
                    ignored = !isNegated;
                }
            }

            return ignored;
        }

        private static bool DoesRuleMatchPath(string pattern, string relativeAssetPath)
        {
            if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(relativeAssetPath))
            {
                return false;
            }

            bool directoryOnly = pattern[pattern.Length - 1] == '/';
            if (directoryOnly)
            {
                pattern = pattern.TrimEnd('/');
                if (pattern.Length == 0)
                {
                    return false;
                }
            }

            bool anchoredToRoot = pattern[0] == '/';
            if (anchoredToRoot)
            {
                pattern = pattern.Substring(1);
                if (pattern.Length == 0)
                {
                    return false;
                }
            }

            bool hasSlash = pattern.IndexOf('/') >= 0;

            if (directoryOnly)
            {
                // Matches if the pattern matches any ancestor directory of relativeAssetPath.
                int slashIdx = relativeAssetPath.IndexOf('/');
                while (slashIdx > 0)
                {
                    string ancestorDir = relativeAssetPath.Substring(0, slashIdx);
                    if (MatchesSingleTarget(pattern, hasSlash, anchoredToRoot, ancestorDir))
                    {
                        return true;
                    }

                    slashIdx = relativeAssetPath.IndexOf('/', slashIdx + 1);
                }

                return false;
            }

            // First check the full file path (and basename when pattern has no slash).
            if (MatchesSingleTarget(pattern, hasSlash, anchoredToRoot, relativeAssetPath))
            {
                return true;
            }

            // A non-trailing-slash rule can also ignore an entire parent directory (e.g. Assets/NX10/Resources).
            int dirSlash = relativeAssetPath.IndexOf('/');
            while (dirSlash > 0)
            {
                string ancestorDir = relativeAssetPath.Substring(0, dirSlash);
                if (MatchesSingleTarget(pattern, hasSlash, anchoredToRoot, ancestorDir))
                {
                    return true;
                }

                dirSlash = relativeAssetPath.IndexOf('/', dirSlash + 1);
            }

            return false;
        }

        private static bool MatchesSingleTarget(string pattern, bool hasSlash, bool anchoredToRoot, string targetPath)
        {
            if (!hasSlash && !anchoredToRoot)
            {
                // Unanchored filename/segment rule: matches the final path segment.
                int lastSlash = targetPath.LastIndexOf('/');
                string basename = lastSlash >= 0 ? targetPath.Substring(lastSlash + 1) : targetPath;
                return GlobSegmentMatch(pattern, basename);
            }

            string[] patternSegments = pattern.Split('/');
            string[] targetSegments = targetPath.Split('/');
            return GlobPathSegmentsMatch(patternSegments, 0, targetSegments, 0);
        }

        private static bool GlobPathSegmentsMatch(string[] pattern, int pIdx, string[] target, int tIdx)
        {
            while (pIdx < pattern.Length)
            {
                string pSeg = pattern[pIdx];
                if (pSeg == "**")
                {
                    // Skip consecutive "**" segments.
                    while (pIdx + 1 < pattern.Length && pattern[pIdx + 1] == "**")
                    {
                        pIdx++;
                    }

                    if (pIdx == pattern.Length - 1)
                    {
                        return true;
                    }

                    // "**" matches 0 or more path segments.
                    for (int nextT = tIdx; nextT <= target.Length; nextT++)
                    {
                        if (GlobPathSegmentsMatch(pattern, pIdx + 1, target, nextT))
                        {
                            return true;
                        }
                    }

                    return false;
                }

                if (tIdx >= target.Length)
                {
                    return false;
                }

                if (!GlobSegmentMatch(pSeg, target[tIdx]))
                {
                    return false;
                }

                pIdx++;
                tIdx++;
            }

            return tIdx == target.Length;
        }

        private static bool GlobSegmentMatch(string pattern, string text)
        {
            int p = 0;
            int t = 0;
            int starIdx = -1;
            int matchIdx = 0;

            while (t < text.Length)
            {
                if (p < pattern.Length && (pattern[p] == '?' || CharEquals(pattern[p], text[t])))
                {
                    p++;
                    t++;
                }
                else if (p < pattern.Length && pattern[p] == '*')
                {
                    starIdx = p;
                    matchIdx = t;
                    p++;
                }
                else if (starIdx >= 0)
                {
                    p = starIdx + 1;
                    matchIdx++;
                    t = matchIdx;
                }
                else
                {
                    return false;
                }
            }

            while (p < pattern.Length && pattern[p] == '*')
            {
                p++;
            }

            return p == pattern.Length;
        }

        private static bool CharEquals(char a, char b)
        {
            // Match case-insensitively on Windows/macOS style paths as well as exact ASCII.
            return char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
        }

        private static string BuildRelativeAssetPath(string baseDir, string projectRootDir)
        {
            if (string.Equals(baseDir, projectRootDir, StringComparison.OrdinalIgnoreCase))
            {
                return CanonicalConfigRelativePath;
            }

            string prefix = baseDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? baseDir
                : baseDir + Path.DirectorySeparatorChar;

            if (projectRootDir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string sub = projectRootDir.Substring(prefix.Length).Replace('\\', '/').Trim('/');
                if (!string.IsNullOrEmpty(sub))
                {
                    return sub + "/" + CanonicalConfigRelativePath;
                }
            }

            return CanonicalConfigRelativePath;
        }

        private static string NormalizeDirectoryPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmed.Length > 0 ? trimmed : path;
        }
    }

    /// <summary>
    /// Formats live Control Plane connection test responses into clear, secret-free developer status messages.
    /// </summary>
    public static class AsparagusConnectionTestFormatter
    {
        public static ConnectionTestSummary EvaluateResponse(
            AsparagusEnvironment env,
            long statusCode,
            string responseBody,
            string transportError)
        {
            string envLabel = env == AsparagusEnvironment.Production ? "Production" : "Staging";

            try
            {
                if (statusCode <= 0L)
                {
                    string reason = !string.IsNullOrWhiteSpace(transportError)
                        ? transportError.Trim()
                        : "Network unreachable or request timed out.";
                    return new ConnectionTestSummary(
                        ConnectionTestOutcome.Failed,
                        statusCode,
                        string.Empty,
                        string.Empty,
                        envLabel + " connection failed: " + reason);
                }

                if (statusCode == 200L)
                {
                    bool parsedOk = SessionJsonCodec.TryParseSessionStartResponse(
                        responseBody,
                        out SessionStartResponse parsed,
                        out string[] _,
                        out string parseError);

                    if (!parsedOk || parsed == null)
                    {
                        string detail = string.IsNullOrWhiteSpace(parseError)
                            ? "Unrecognized JSON envelope."
                            : parseError.Trim();
                        return new ConnectionTestSummary(
                            ConnectionTestOutcome.Failed,
                            statusCode,
                            string.Empty,
                            string.Empty,
                            envLabel + " returned HTTP 200 but response parsing failed: " + detail);
                    }

                    string sessionId = parsed.IdSession ?? string.Empty;
                    string settingsLabel = parsed.SettingsLabel ?? string.Empty;
                    bool hasBatchEndpoint = !string.IsNullOrWhiteSpace(parsed.BatchEndpoint);

                    if (hasBatchEndpoint)
                    {
                        StringBuilder okMsg = new StringBuilder(128);
                        okMsg.Append(envLabel);
                        okMsg.Append(" OK (HTTP 200) — Active & collecting");
                        if (!string.IsNullOrEmpty(settingsLabel))
                        {
                            okMsg.Append(" (settings: ");
                            okMsg.Append(settingsLabel);
                            okMsg.Append(')');
                        }
                        if (!string.IsNullOrEmpty(sessionId))
                        {
                            okMsg.Append(" [session: ");
                            okMsg.Append(sessionId);
                            okMsg.Append(']');
                        }
                        okMsg.Append('.');

                        return new ConnectionTestSummary(
                            ConnectionTestOutcome.Collecting,
                            statusCode,
                            sessionId,
                            settingsLabel,
                            okMsg.ToString());
                    }

                    StringBuilder offMsg = new StringBuilder(128);
                    offMsg.Append(envLabel);
                    offMsg.Append(" OK (HTTP 200) — Key accepted, but collection is currently off (no upload URL returned)");
                    if (!string.IsNullOrEmpty(settingsLabel))
                    {
                        offMsg.Append(" (settings: ");
                        offMsg.Append(settingsLabel);
                        offMsg.Append(')');
                    }
                    offMsg.Append('.');

                    return new ConnectionTestSummary(
                        ConnectionTestOutcome.KeyAcceptedCollectionOff,
                        statusCode,
                        sessionId,
                        settingsLabel,
                        offMsg.ToString());
                }

                if (statusCode == 401L || statusCode == 403L)
                {
                    return new ConnectionTestSummary(
                        ConnectionTestOutcome.Failed,
                        statusCode,
                        string.Empty,
                        string.Empty,
                        envLabel + " authentication failed (HTTP " + statusCode + ") — Check your " + envLabel + " API key.");
                }

                if (statusCode == 429L)
                {
                    return new ConnectionTestSummary(
                        ConnectionTestOutcome.Failed,
                        statusCode,
                        string.Empty,
                        string.Empty,
                        envLabel + " rate-limited the request (HTTP 429) — Please retry shortly.");
                }

                if (statusCode >= 500L && statusCode < 600L)
                {
                    return new ConnectionTestSummary(
                        ConnectionTestOutcome.Failed,
                        statusCode,
                        string.Empty,
                        string.Empty,
                        envLabel + " Control Plane temporarily unavailable (HTTP " + statusCode + ").");
                }

                return new ConnectionTestSummary(
                    ConnectionTestOutcome.Failed,
                    statusCode,
                    string.Empty,
                    string.Empty,
                    envLabel + " rejected request (HTTP " + statusCode + ").");
            }
            catch (Exception ex)
            {
                return new ConnectionTestSummary(
                    ConnectionTestOutcome.Failed,
                    statusCode,
                    string.Empty,
                    string.Empty,
                    envLabel + " test evaluation error: " + ex.Message);
            }
        }
    }
}
