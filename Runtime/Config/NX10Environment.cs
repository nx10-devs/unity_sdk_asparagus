using System;

namespace NX10
{
    /// <summary>
    /// Target NX10 Control Plane environment.
    /// </summary>
    public enum NX10Environment : byte
    {
        Staging = 0,
        Production = 1
    }

    /// <summary>
    /// Controls how <see cref="NX10Configuration"/> chooses between
    /// <see cref="NX10Environment.Staging"/> and <see cref="NX10Environment.Production"/>.
    /// </summary>
    public enum NX10EnvironmentMode : byte
    {
        /// <summary>
        /// Uses the per-build-context routing targets (<see cref="NX10Configuration.EditorEnvironment"/>,
        /// <see cref="NX10Configuration.DevelopmentBuildEnvironment"/>, and
        /// <see cref="NX10Configuration.ReleaseBuildEnvironment"/>).
        /// </summary>
        Automatic = 0,

        /// <summary>
        /// Always targets Staging (<c>https://control-plane.affectstack-stage.com</c>).
        /// </summary>
        Staging = 1,

        /// <summary>
        /// Always targets Production (<c>https://control-plane.affectstack.com</c>).
        /// </summary>
        Production = 2
    }

    /// <summary>
    /// Runtime build context used by <see cref="NX10EnvironmentMode.Automatic"/> and developer logging.
    /// </summary>
    public enum NX10BuildContext : byte
    {
        UnityEditor = 0,
        DevelopmentBuild = 1,
        ReleaseBuild = 2
    }

    /// <summary>
    /// Controls developer-facing console diagnostics emitted by the SDK.
    /// </summary>
    public enum NX10LogLevel : byte
    {
        None = 0,
        Warnings = 1,
        Verbose = 2
    }

    /// <summary>
    /// Canonical Control Plane URLs and environment classification helpers.
    /// </summary>
    public static class NX10Endpoints
    {
        public const string StagingControlPlaneBaseUrl = "https://control-plane.affectstack-stage.com";
        public const string ProductionControlPlaneBaseUrl = "https://control-plane.affectstack.com";
        // Fixed live Control Plane HTTP session-start route path (do not rename).
        public const string SessionStartPath = "/routes/asparagus/sessions/start";

        public static string GetControlPlaneBaseUrl(NX10Environment environment)
        {
            return environment == NX10Environment.Production
                ? ProductionControlPlaneBaseUrl
                : StagingControlPlaneBaseUrl;
        }

        public static string GetSessionStartUrl(NX10Environment environment)
        {
            return GetControlPlaneBaseUrl(environment) + SessionStartPath;
        }

        public static NX10Environment ClassifyEnvironment(string controlPlaneBaseUrl)
        {
            if (!string.IsNullOrEmpty(controlPlaneBaseUrl)
                && controlPlaneBaseUrl.IndexOf("affectstack-stage.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return NX10Environment.Staging;
            }

            return NX10Environment.Production;
        }
    }
}
