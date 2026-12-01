#if UNITY_5_3_OR_NEWER
using UnityEngine;

namespace NX10
{
    /// <summary>
    /// Central Unity <see cref="ScriptableObject"/> configuration loaded from
    /// <c>Assets/NX10/Resources/NX10Config.asset</c> by <see cref="NX10SDK.StartSession()"/>.
    /// Create or open it via <b>Tools -&gt; NX10 SDK -&gt; Configuration</b>.
    /// </summary>
    [CreateAssetMenu(fileName = "NX10Config", menuName = "NX10 SDK/Configuration")]
    public sealed class NX10Config : ScriptableObject
    {
        public const string ResourceName = "NX10Config";
        public const string DefaultAssetFolder = "Assets/NX10/Resources";
        public const string DefaultAssetPath = "Assets/NX10/Resources/NX10Config.asset";
        public const string LegacyRootAssetPath = "Assets/Resources/NX10Config.asset";

        [Header("Environment Selection")]
        [Tooltip("Automatic routes per build context (Unity Editor, Development Builds, Release Builds).")]
        [SerializeField] private NX10EnvironmentMode _environmentMode = NX10EnvironmentMode.Automatic;

        [Tooltip("Target environment when running inside the Unity Editor (used when Environment Mode is Automatic).")]
        [SerializeField] private NX10Environment _editorEnvironment = NX10Environment.Staging;

        [Tooltip("Target environment in Development player builds (used when Environment Mode is Automatic).")]
        [SerializeField] private NX10Environment _developmentBuildEnvironment = NX10Environment.Staging;

        [Tooltip("Target environment in non-development Release player builds (used when Environment Mode is Automatic).")]
        [SerializeField] private NX10Environment _releaseBuildEnvironment = NX10Environment.Production;

        [Header("Deployment API Keys")]
        [Tooltip("API key used when the active environment resolves to Staging (https://control-plane.affectstack-stage.com).")]
        [SerializeField] private string _stagingApiKey = string.Empty;

        [Tooltip("API key used when the active environment resolves to Production (https://control-plane.affectstack.com).")]
        [SerializeField] private string _productionApiKey = string.Empty;

        [Header("Session Options")]
        [Tooltip("When enabled, StartSession() sends demo=true unless overridden in code.")]
        [SerializeField] private bool _demoMode = false;

        [Header("Developer Console Logging")]
        [Tooltip("Controls [NX10 SDK] console logs in Editor and Development builds.")]
        [SerializeField] private NX10LogLevel _developerLogLevel = NX10LogLevel.Warnings;

        [Tooltip("When false (default), developer console logs are suppressed in Release player builds.")]
        [SerializeField] private bool _logInReleaseBuilds = false;

        public NX10EnvironmentMode EnvironmentMode
        {
            get { return _environmentMode; }
        }

        public NX10Environment EditorEnvironment
        {
            get { return _editorEnvironment; }
        }

        public NX10Environment DevelopmentBuildEnvironment
        {
            get { return _developmentBuildEnvironment; }
        }

        public NX10Environment ReleaseBuildEnvironment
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

        public NX10LogLevel DeveloperLogLevel
        {
            get { return _developerLogLevel; }
        }

        public bool LogInReleaseBuilds
        {
            get { return _logInReleaseBuilds; }
        }

        public NX10Configuration ToConfiguration()
        {
            return new NX10Configuration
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

        public static NX10Config LoadFromResources()
        {
            try
            {
                return Resources.Load<NX10Config>(ResourceName);
            }
            catch
            {
                return null;
            }
        }
    }
}
#endif
