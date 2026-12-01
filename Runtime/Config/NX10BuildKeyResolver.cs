using System;
using System.Collections.Generic;

namespace NX10
{
    /// <summary>
    /// Result of resolving CI / build-machine CLI arguments and environment variables on top of
    /// a baseline <see cref="NX10Configuration"/> prior to a Unity player build.
    /// </summary>
    public readonly struct NX10BuildInjectionPlan
    {
        public readonly NX10Configuration EffectiveConfiguration;
        public readonly bool StagingKeyOverridden;
        public readonly bool ProductionKeyOverridden;
        public readonly bool EnvironmentModeOverridden;
        public readonly bool HasAnyOverride;
        public readonly NX10Environment TargetEnvironment;
        public readonly bool HasTargetEnvironmentKey;

        public NX10BuildInjectionPlan(
            NX10Configuration effectiveConfiguration,
            bool stagingKeyOverridden,
            bool productionKeyOverridden,
            bool environmentModeOverridden,
            NX10Environment targetEnvironment,
            bool hasTargetEnvironmentKey)
        {
            EffectiveConfiguration = effectiveConfiguration ?? new NX10Configuration();
            StagingKeyOverridden = stagingKeyOverridden;
            ProductionKeyOverridden = productionKeyOverridden;
            EnvironmentModeOverridden = environmentModeOverridden;
            HasAnyOverride = stagingKeyOverridden || productionKeyOverridden || environmentModeOverridden;
            TargetEnvironment = targetEnvironment;
            HasTargetEnvironmentKey = hasTargetEnvironmentKey;
        }
    }

    /// <summary>
    /// Pure-C# build-time key and environment-mode resolver supporting CI / build-machine
    /// CLI flags (<c>-nx10StagingKey</c>, <c>-nx10ProductionKey</c>, <c>-nx10ApiKey</c>,
    /// <c>-nx10EnvironmentMode</c>) and environment variables (<c>NX10_STAGING_API_KEY</c>,
    /// <c>NX10_PRODUCTION_API_KEY</c>, <c>NX10_API_KEY</c>, <c>NX10_ENVIRONMENT_MODE</c>).
    /// Never throws and never exposes raw keys in log messages.
    /// </summary>
    public static class NX10BuildKeyResolver
    {
        public const string EnvironmentModeEnvVar = "NX10_ENVIRONMENT_MODE";

        public const string StagingKeyFlag = "-nx10StagingKey";
        public const string StagingApiKeyFlag = "-nx10StagingApiKey";
        public const string ProductionKeyFlag = "-nx10ProductionKey";
        public const string ProductionApiKeyFlag = "-nx10ProductionApiKey";
        public const string FallbackApiKeyFlag = "-nx10ApiKey";
        public const string EnvironmentModeFlag = "-nx10EnvironmentMode";

        public static NX10BuildInjectionPlan ResolveForBuild(
            NX10Configuration baseline,
            bool isDevelopmentBuild,
            IReadOnlyList<string> commandLineArgs = null,
            Func<string, string> envReader = null)
        {
            NX10Configuration effective = baseline != null ? baseline.Clone() : new NX10Configuration();
            bool stagingOverridden = false;
            bool productionOverridden = false;
            bool envModeOverridden = false;

            try
            {
                string cliStagingKey = ReadCliFlagValue(commandLineArgs, StagingKeyFlag, StagingApiKeyFlag);
                string cliProductionKey = ReadCliFlagValue(commandLineArgs, ProductionKeyFlag, ProductionApiKeyFlag);
                string cliFallbackKey = ReadCliFlagValue(commandLineArgs, FallbackApiKeyFlag, null);
                string cliEnvMode = ReadCliFlagValue(commandLineArgs, EnvironmentModeFlag, null);

                string envStagingKey = ReadEnvTrimmed(NX10Configuration.StagingApiKeyEnvVar, envReader);
                string envProductionKey = ReadEnvTrimmed(NX10Configuration.ProductionApiKeyEnvVar, envReader);
                string envFallbackKey = ReadEnvTrimmed(NX10Configuration.FallbackApiKeyEnvVar, envReader);
                string envModeRaw = ReadEnvTrimmed(EnvironmentModeEnvVar, envReader);

                // 1. Optional EnvironmentMode override (CLI > EnvVar; invalid values ignored safely).
                if (TryParseEnvironmentMode(cliEnvMode, out NX10EnvironmentMode parsedCliMode))
                {
                    effective.EnvironmentMode = parsedCliMode;
                    envModeOverridden = true;
                }
                else if (TryParseEnvironmentMode(envModeRaw, out NX10EnvironmentMode parsedEnvMode))
                {
                    effective.EnvironmentMode = parsedEnvMode;
                    envModeOverridden = true;
                }

                // 2. Staging Key precedence:
                //    CLI -nx10StagingKey / -nx10StagingApiKey
                //    > Env NX10_STAGING_API_KEY
                //    > (if baseline staging key is blank) CLI -nx10ApiKey > Env NX10_API_KEY
                if (!string.IsNullOrEmpty(cliStagingKey))
                {
                    effective.StagingApiKey = cliStagingKey;
                    stagingOverridden = true;
                }
                else if (!string.IsNullOrEmpty(envStagingKey))
                {
                    effective.StagingApiKey = envStagingKey;
                    stagingOverridden = true;
                }
                else if (string.IsNullOrWhiteSpace(effective.StagingApiKey))
                {
                    if (!string.IsNullOrEmpty(cliFallbackKey))
                    {
                        effective.StagingApiKey = cliFallbackKey;
                        stagingOverridden = true;
                    }
                    else if (!string.IsNullOrEmpty(envFallbackKey))
                    {
                        effective.StagingApiKey = envFallbackKey;
                        stagingOverridden = true;
                    }
                }

                // 3. Production Key precedence:
                //    CLI -nx10ProductionKey / -nx10ProductionApiKey
                //    > Env NX10_PRODUCTION_API_KEY
                //    > (if baseline production key is blank) CLI -nx10ApiKey > Env NX10_API_KEY
                if (!string.IsNullOrEmpty(cliProductionKey))
                {
                    effective.ProductionApiKey = cliProductionKey;
                    productionOverridden = true;
                }
                else if (!string.IsNullOrEmpty(envProductionKey))
                {
                    effective.ProductionApiKey = envProductionKey;
                    productionOverridden = true;
                }
                else if (string.IsNullOrWhiteSpace(effective.ProductionApiKey))
                {
                    if (!string.IsNullOrEmpty(cliFallbackKey))
                    {
                        effective.ProductionApiKey = cliFallbackKey;
                        productionOverridden = true;
                    }
                    else if (!string.IsNullOrEmpty(envFallbackKey))
                    {
                        effective.ProductionApiKey = envFallbackKey;
                        productionOverridden = true;
                    }
                }
            }
            catch
            {
                // Fault containment: build key resolution never throws.
            }

            NX10Environment targetEnv = effective.ResolveEnvironment(
                isEditor: false,
                isDevelopmentBuild: isDevelopmentBuild);
            string targetKey = targetEnv == NX10Environment.Staging
                ? effective.StagingApiKey
                : effective.ProductionApiKey;
            bool hasTargetKey = !string.IsNullOrWhiteSpace(targetKey);

            return new NX10BuildInjectionPlan(
                effective,
                stagingOverridden,
                productionOverridden,
                envModeOverridden,
                targetEnv,
                hasTargetKey);
        }

        private static string ReadCliFlagValue(
            IReadOnlyList<string> args,
            string primaryFlag,
            string aliasFlag)
        {
            if (args == null || args.Count == 0)
            {
                return string.Empty;
            }

            string resolved = string.Empty;
            for (int i = 0; i < args.Count; i++)
            {
                string token = args[i];
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                string trimmed = token.Trim();
                if (TryExtractInlineValue(trimmed, primaryFlag, out string inlineVal)
                    || (!string.IsNullOrEmpty(aliasFlag) && TryExtractInlineValue(trimmed, aliasFlag, out inlineVal)))
                {
                    if (!string.IsNullOrEmpty(inlineVal))
                    {
                        resolved = inlineVal;
                    }

                    continue;
                }

                if (MatchesFlagName(trimmed, primaryFlag)
                    || (!string.IsNullOrEmpty(aliasFlag) && MatchesFlagName(trimmed, aliasFlag)))
                {
                    if (i + 1 < args.Count)
                    {
                        string next = args[i + 1];
                        if (!string.IsNullOrWhiteSpace(next) && !IsKnownNx10Flag(next.Trim()))
                        {
                            resolved = next.Trim();
                            i++;
                        }
                    }
                }
            }

            return resolved;
        }

        private static bool TryExtractInlineValue(string token, string flagName, out string value)
        {
            value = string.Empty;
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(flagName))
            {
                return false;
            }

            if (token.Length <= flagName.Length + 1)
            {
                return false;
            }

            if (token[flagName.Length] != '=')
            {
                return false;
            }

            if (string.Compare(token, 0, flagName, 0, flagName.Length, StringComparison.OrdinalIgnoreCase) != 0)
            {
                return false;
            }

            string raw = token.Substring(flagName.Length + 1);
            value = string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim();
            return true;
        }

        private static bool MatchesFlagName(string token, string flagName)
        {
            return !string.IsNullOrEmpty(flagName)
                && string.Equals(token, flagName, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsKnownNx10Flag(string token)
        {
            if (string.IsNullOrEmpty(token) || token[0] != '-')
            {
                return false;
            }

            return token.StartsWith("-nx10", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryParseEnvironmentMode(string raw, out NX10EnvironmentMode mode)
        {
            mode = NX10EnvironmentMode.Automatic;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "Automatic", StringComparison.OrdinalIgnoreCase))
            {
                mode = NX10EnvironmentMode.Automatic;
                return true;
            }

            if (string.Equals(trimmed, "Staging", StringComparison.OrdinalIgnoreCase))
            {
                mode = NX10EnvironmentMode.Staging;
                return true;
            }

            if (string.Equals(trimmed, "Production", StringComparison.OrdinalIgnoreCase))
            {
                mode = NX10EnvironmentMode.Production;
                return true;
            }

            return false;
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
                return string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim();
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
