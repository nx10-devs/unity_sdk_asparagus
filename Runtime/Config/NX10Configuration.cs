using System;

namespace NX10
{
    /// <summary>
    /// Pure-C# configuration holding Staging and Production deployment API keys,
    /// per-build-context environment routing, developer logging settings, and default demo flag.
    /// </summary>
    public sealed class NX10Configuration
    {
        public const string StagingApiKeyEnvVar = "NX10_STAGING_API_KEY";
        public const string ProductionApiKeyEnvVar = "NX10_PRODUCTION_API_KEY";
        public const string FallbackApiKeyEnvVar = "NX10_API_KEY";
        public const string DefaultAssetFolder = "Assets/NX10/Resources";
        public const string DefaultAssetPath = "Assets/NX10/Resources/NX10Config.asset";
        public const string LegacyRootAssetPath = "Assets/Resources/NX10Config.asset";

        public NX10EnvironmentMode EnvironmentMode = NX10EnvironmentMode.Automatic;
        public NX10Environment EditorEnvironment = NX10Environment.Staging;
        public NX10Environment DevelopmentBuildEnvironment = NX10Environment.Staging;
        public NX10Environment ReleaseBuildEnvironment = NX10Environment.Production;

        public string StagingApiKey = string.Empty;
        public string ProductionApiKey = string.Empty;
        public bool DemoMode = false;

        public NX10LogLevel DeveloperLogLevel = NX10LogLevel.Warnings;
        public bool LogInReleaseBuilds = false;

        public NX10Configuration Clone()
        {
            return new NX10Configuration
            {
                EnvironmentMode = EnvironmentMode,
                EditorEnvironment = EditorEnvironment,
                DevelopmentBuildEnvironment = DevelopmentBuildEnvironment,
                ReleaseBuildEnvironment = ReleaseBuildEnvironment,
                StagingApiKey = StagingApiKey ?? string.Empty,
                ProductionApiKey = ProductionApiKey ?? string.Empty,
                DemoMode = DemoMode,
                DeveloperLogLevel = DeveloperLogLevel,
                LogInReleaseBuilds = LogInReleaseBuilds
            };
        }

        public NX10Environment ResolveEnvironment(NX10BuildContext buildContext)
        {
            switch (EnvironmentMode)
            {
                case NX10EnvironmentMode.Staging:
                    return NX10Environment.Staging;
                case NX10EnvironmentMode.Production:
                    return NX10Environment.Production;
                default:
                    switch (buildContext)
                    {
                        case NX10BuildContext.UnityEditor:
                            return EditorEnvironment;
                        case NX10BuildContext.DevelopmentBuild:
                            return DevelopmentBuildEnvironment;
                        default:
                            return ReleaseBuildEnvironment;
                    }
            }
        }

        public NX10Environment ResolveEnvironment(bool isEditor, bool isDevelopmentBuild)
        {
            NX10BuildContext context = isEditor
                ? NX10BuildContext.UnityEditor
                : (isDevelopmentBuild ? NX10BuildContext.DevelopmentBuild : NX10BuildContext.ReleaseBuild);
            return ResolveEnvironment(context);
        }

        public NX10Environment ResolveEnvironment(bool isEditorOrDevelopmentBuild)
        {
            return ResolveEnvironment(
                isEditor: isEditorOrDevelopmentBuild,
                isDevelopmentBuild: isEditorOrDevelopmentBuild);
        }

        public string ResolveControlPlaneBaseUrl(NX10BuildContext buildContext)
        {
            return NX10Endpoints.GetControlPlaneBaseUrl(ResolveEnvironment(buildContext));
        }

        public string ResolveControlPlaneBaseUrl(bool isEditorOrDevelopmentBuild)
        {
            return NX10Endpoints.GetControlPlaneBaseUrl(ResolveEnvironment(isEditorOrDevelopmentBuild));
        }

        public string ResolveApiKey(NX10BuildContext buildContext, Func<string, string> envReader = null)
        {
            return ResolveApiKeyForEnvironment(ResolveEnvironment(buildContext), envReader);
        }

        public string ResolveApiKey(bool isEditorOrDevelopmentBuild, Func<string, string> envReader = null)
        {
            return ResolveApiKeyForEnvironment(ResolveEnvironment(isEditorOrDevelopmentBuild), envReader);
        }

        public string ResolveApiKeyForEnvironment(NX10Environment environment, Func<string, string> envReader = null)
        {
            string configured = environment == NX10Environment.Staging
                ? TrimOrEmpty(StagingApiKey)
                : TrimOrEmpty(ProductionApiKey);

            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }

            string envSpecific = ReadEnvTrimmed(
                environment == NX10Environment.Staging ? StagingApiKeyEnvVar : ProductionApiKeyEnvVar,
                envReader);
            if (!string.IsNullOrEmpty(envSpecific))
            {
                return envSpecific;
            }

            return ReadEnvTrimmed(FallbackApiKeyEnvVar, envReader);
        }

        private static string ReadEnvTrimmed(string variableName, Func<string, string> envReader)
        {
            if (string.IsNullOrEmpty(variableName))
            {
                return string.Empty;
            }

            try
            {
                string raw = envReader != null
                    ? envReader(variableName)
                    : Environment.GetEnvironmentVariable(variableName);
                return TrimOrEmpty(raw);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string TrimOrEmpty(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }
    }
}
