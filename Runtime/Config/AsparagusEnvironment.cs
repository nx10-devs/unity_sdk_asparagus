using System;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Target Asparagus Control Plane environment.
    /// </summary>
    public enum AsparagusEnvironment : byte
    {
        Staging = 0,
        Production = 1
    }

    /// <summary>
    /// Controls how <see cref="AsparagusConfiguration"/> chooses between
    /// <see cref="AsparagusEnvironment.Staging"/> and <see cref="AsparagusEnvironment.Production"/>.
    /// </summary>
    public enum AsparagusEnvironmentMode : byte
    {
        /// <summary>
        /// Uses the per-build-context routing targets (<see cref="AsparagusConfiguration.EditorEnvironment"/>,
        /// <see cref="AsparagusConfiguration.DevelopmentBuildEnvironment"/>, and
        /// <see cref="AsparagusConfiguration.ReleaseBuildEnvironment"/>).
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
    /// Runtime build context used by <see cref="AsparagusEnvironmentMode.Automatic"/> and developer logging.
    /// </summary>
    public enum AsparagusBuildContext : byte
    {
        UnityEditor = 0,
        DevelopmentBuild = 1,
        ReleaseBuild = 2
    }

    /// <summary>
    /// Controls developer-facing console diagnostics emitted by the SDK.
    /// </summary>
    public enum AsparagusLogLevel : byte
    {
        None = 0,
        Warnings = 1,
        Verbose = 2
    }

    /// <summary>
    /// Canonical Control Plane URLs and environment classification helpers.
    /// </summary>
    public static class AsparagusEndpoints
    {
        public const string StagingControlPlaneBaseUrl = "https://control-plane.affectstack-stage.com";
        public const string ProductionControlPlaneBaseUrl = "https://control-plane.affectstack.com";
        public const string SessionStartPath = "/routes/asparagus/sessions/start";

        public static string GetControlPlaneBaseUrl(AsparagusEnvironment environment)
        {
            return environment == AsparagusEnvironment.Production
                ? ProductionControlPlaneBaseUrl
                : StagingControlPlaneBaseUrl;
        }

        public static string GetSessionStartUrl(AsparagusEnvironment environment)
        {
            return GetControlPlaneBaseUrl(environment) + SessionStartPath;
        }

        public static AsparagusEnvironment ClassifyEnvironment(string controlPlaneBaseUrl)
        {
            if (!string.IsNullOrEmpty(controlPlaneBaseUrl)
                && controlPlaneBaseUrl.IndexOf("affectstack-stage.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return AsparagusEnvironment.Staging;
            }

            return AsparagusEnvironment.Production;
        }
    }
}
