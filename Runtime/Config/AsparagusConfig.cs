#if UNITY_5_3_OR_NEWER
using UnityEngine;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Central Unity <see cref="ScriptableObject"/> configuration loaded from
    /// <c>Assets/NX10/Resources/AsparagusConfig.asset</c> by <see cref="AsparagusSDK.StartSession()"/>.
    /// Create or open it via <b>Tools -&gt; Asparagus SDK -&gt; Configuration</b>.
    /// </summary>
    [CreateAssetMenu(fileName = "AsparagusConfig", menuName = "Asparagus SDK/Configuration")]
    public sealed class AsparagusConfig : ScriptableObject
    {
        public const string ResourceName = "AsparagusConfig";
        public const string DefaultAssetFolder = "Assets/NX10/Resources";
        public const string DefaultAssetPath = "Assets/NX10/Resources/AsparagusConfig.asset";
        public const string LegacyAssetPath = "Assets/Resources/AsparagusConfig.asset";

        [Header("Environment Selection")]
        [Tooltip("Automatic routes per build context (Unity Editor, Development Builds, Release Builds).")]
        [SerializeField] private AsparagusEnvironmentMode _environmentMode = AsparagusEnvironmentMode.Automatic;

        [Tooltip("Target environment when running inside the Unity Editor (used when Environment Mode is Automatic).")]
        [SerializeField] private AsparagusEnvironment _editorEnvironment = AsparagusEnvironment.Staging;

        [Tooltip("Target environment in Development player builds (used when Environment Mode is Automatic).")]
        [SerializeField] private AsparagusEnvironment _developmentBuildEnvironment = AsparagusEnvironment.Staging;

        [Tooltip("Target environment in non-development Release player builds (used when Environment Mode is Automatic).")]
        [SerializeField] private AsparagusEnvironment _releaseBuildEnvironment = AsparagusEnvironment.Production;

        [Header("Deployment API Keys")]
        [Tooltip("API key used when the active environment resolves to Staging (https://control-plane.affectstack-stage.com).")]
        [SerializeField] private string _stagingApiKey = string.Empty;

        [Tooltip("API key used when the active environment resolves to Production (https://control-plane.affectstack.com).")]
        [SerializeField] private string _productionApiKey = string.Empty;

        [Header("Session Options")]
        [Tooltip("When enabled, StartSession() sends demo=true unless overridden in code.")]
        [SerializeField] private bool _demoMode = false;

        [Header("Developer Console Logging")]
        [Tooltip("Controls [Asparagus SDK] console logs in Editor and Development builds.")]
        [SerializeField] private AsparagusLogLevel _developerLogLevel = AsparagusLogLevel.Warnings;

        [Tooltip("When false (default), developer console logs are suppressed in Release player builds.")]
        [SerializeField] private bool _logInReleaseBuilds = false;

        public AsparagusEnvironmentMode EnvironmentMode
        {
            get { return _environmentMode; }
        }

        public AsparagusEnvironment EditorEnvironment
        {
            get { return _editorEnvironment; }
        }

        public AsparagusEnvironment DevelopmentBuildEnvironment
        {
            get { return _developmentBuildEnvironment; }
        }

        public AsparagusEnvironment ReleaseBuildEnvironment
        {
            get { return _releaseBuildEnvironment; }
        }

        public string StagingApiKey
        {
            get { return _stagingApiKey ?? string.Empty; }
        }

        public string ProductionApiKey
        {
            get { return _productionApiKey ?? string.Empty; }
        }

        public bool DemoMode
        {
            get { return _demoMode; }
        }

        public AsparagusLogLevel DeveloperLogLevel
        {
            get { return _developerLogLevel; }
        }

        public bool LogInReleaseBuilds
        {
            get { return _logInReleaseBuilds; }
        }

        public AsparagusConfiguration ToConfiguration()
        {
            return new AsparagusConfiguration
            {
                EnvironmentMode = _environmentMode,
                EditorEnvironment = _editorEnvironment,
                DevelopmentBuildEnvironment = _developmentBuildEnvironment,
                ReleaseBuildEnvironment = _releaseBuildEnvironment,
                StagingApiKey = _stagingApiKey ?? string.Empty,
                ProductionApiKey = _productionApiKey ?? string.Empty,
                DemoMode = _demoMode,
                DeveloperLogLevel = _developerLogLevel,
                LogInReleaseBuilds = _logInReleaseBuilds
            };
        }

        public static AsparagusConfig LoadFromResources()
        {
            try
            {
                return Resources.Load<AsparagusConfig>(ResourceName);
            }
            catch
            {
                return null;
            }
        }
    }
}
#endif
