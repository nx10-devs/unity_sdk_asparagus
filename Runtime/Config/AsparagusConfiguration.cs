using System;

namespace Asparagus.Sdk
{
    /// <summary>
    /// Pure-C# configuration holding Staging and Production deployment API keys,
    /// per-build-context environment routing, developer logging settings, and default demo flag.
    /// </summary>
    public sealed class AsparagusConfiguration
    {
        public const string StagingApiKeyEnvVar = "ASPARAGUS_STAGING_API_KEY";
        public const string ProductionApiKeyEnvVar = "ASPARAGUS_PRODUCTION_API_KEY";
        public const string FallbackApiKeyEnvVar = "ASPARAGUS_API_KEY";
        public const string DefaultAssetFolder = "Assets/NX10/Resources";
        public const string DefaultAssetPath = "Assets/NX10/Resources/AsparagusConfig.asset";
        public const string LegacyAssetPath = "Assets/Resources/AsparagusConfig.asset";

        public AsparagusEnvironmentMode EnvironmentMode = AsparagusEnvironmentMode.Automatic;
        public AsparagusEnvironment EditorEnvironment = AsparagusEnvironment.Staging;
        public AsparagusEnvironment DevelopmentBuildEnvironment = AsparagusEnvironment.Staging;
        public AsparagusEnvironment ReleaseBuildEnvironment = AsparagusEnvironment.Production;

        public string StagingApiKey = string.Empty;
        public string ProductionApiKey = string.Empty;
        public bool DemoMode = false;

        public AsparagusLogLevel DeveloperLogLevel = AsparagusLogLevel.Warnings;
        public bool LogInReleaseBuilds = false;

        public AsparagusConfiguration Clone()
        {
            return new AsparagusConfiguration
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

        public AsparagusEnvironment ResolveEnvironment(AsparagusBuildContext buildContext)
        {
            switch (EnvironmentMode)
            {
                case AsparagusEnvironmentMode.Staging:
                    return AsparagusEnvironment.Staging;
                case AsparagusEnvironmentMode.Production:
                    return AsparagusEnvironment.Production;
                default:
                    switch (buildContext)
                    {
                        case AsparagusBuildContext.UnityEditor:
                            return EditorEnvironment;
                        case AsparagusBuildContext.DevelopmentBuild:
                            return DevelopmentBuildEnvironment;
                        default:
                            return ReleaseBuildEnvironment;
                    }
            }
        }

        public AsparagusEnvironment ResolveEnvironment(bool isEditor, bool isDevelopmentBuild)
        {
            AsparagusBuildContext context = isEditor
                ? AsparagusBuildContext.UnityEditor
                : (isDevelopmentBuild ? AsparagusBuildContext.DevelopmentBuild : AsparagusBuildContext.ReleaseBuild);
            return ResolveEnvironment(context);
        }

        public AsparagusEnvironment ResolveEnvironment(bool isEditorOrDevelopmentBuild)
        {
            return ResolveEnvironment(
                isEditor: isEditorOrDevelopmentBuild,
                isDevelopmentBuild: isEditorOrDevelopmentBuild);
        }

        public string ResolveControlPlaneBaseUrl(AsparagusBuildContext buildContext)
        {
            return AsparagusEndpoints.GetControlPlaneBaseUrl(ResolveEnvironment(buildContext));
        }

        public string ResolveControlPlaneBaseUrl(bool isEditorOrDevelopmentBuild)
        {
            return AsparagusEndpoints.GetControlPlaneBaseUrl(ResolveEnvironment(isEditorOrDevelopmentBuild));
        }

        public string ResolveApiKey(AsparagusBuildContext buildContext, Func<string, string> envReader = null)
        {
            return ResolveApiKeyForEnvironment(ResolveEnvironment(buildContext), envReader);
        }

        public string ResolveApiKey(bool isEditorOrDevelopmentBuild, Func<string, string> envReader = null)
        {
            return ResolveApiKeyForEnvironment(ResolveEnvironment(isEditorOrDevelopmentBuild), envReader);
        }

        public string ResolveApiKeyForEnvironment(AsparagusEnvironment environment, Func<string, string> envReader = null)
        {
            string configured = environment == AsparagusEnvironment.Staging
                ? TrimOrEmpty(StagingApiKey)
                : TrimOrEmpty(ProductionApiKey);

            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }

            string envSpecific = ReadEnvTrimmed(
                environment == AsparagusEnvironment.Staging ? StagingApiKeyEnvVar : ProductionApiKeyEnvVar,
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
