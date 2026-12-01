using System;
using System.Collections.Generic;
using NX10;
using NUnit.Framework;

namespace NX10.Tests.EditMode
{
    [TestFixture]
    public sealed class Milestone25CiBuildInjectionTests
    {
        private static Func<string, string> CreateEnvMap(params (string key, string value)[] entries)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Length; i++)
            {
                map[entries[i].key] = entries[i].value;
            }

            return key => map.TryGetValue(key, out string val) ? val : null;
        }

        [Test]
        public void ResolveForBuild_NoOverrides_PreservesBaselineAndTargetKeyStatus()
        {
            NX10Configuration baseline = new NX10Configuration
            {
                EnvironmentMode = NX10EnvironmentMode.Automatic,
                EditorEnvironment = NX10Environment.Staging,
                DevelopmentBuildEnvironment = NX10Environment.Staging,
                ReleaseBuildEnvironment = NX10Environment.Production,
                StagingApiKey = "stage_from_asset",
                ProductionApiKey = string.Empty,
                DemoMode = true,
                DeveloperLogLevel = NX10LogLevel.Verbose,
                LogInReleaseBuilds = true
            };

            Func<string, string> emptyEnv = CreateEnvMap();

            // Development build -> Staging (key present in baseline)
            NX10BuildInjectionPlan devPlan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: true,
                commandLineArgs: Array.Empty<string>(),
                envReader: emptyEnv);

            Assert.IsFalse(devPlan.HasAnyOverride);
            Assert.IsFalse(devPlan.StagingKeyOverridden);
            Assert.IsFalse(devPlan.ProductionKeyOverridden);
            Assert.IsFalse(devPlan.EnvironmentModeOverridden);
            Assert.AreEqual(NX10Environment.Staging, devPlan.TargetEnvironment);
            Assert.IsTrue(devPlan.HasTargetEnvironmentKey);
            Assert.AreEqual("stage_from_asset", devPlan.EffectiveConfiguration.StagingApiKey);
            Assert.AreEqual(string.Empty, devPlan.EffectiveConfiguration.ProductionApiKey);

            // Release build -> Production (key missing in baseline)
            NX10BuildInjectionPlan relPlan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: false,
                commandLineArgs: Array.Empty<string>(),
                envReader: emptyEnv);

            Assert.IsFalse(relPlan.HasAnyOverride);
            Assert.AreEqual(NX10Environment.Production, relPlan.TargetEnvironment);
            Assert.IsFalse(relPlan.HasTargetEnvironmentKey);
        }

        [Test]
        public void ResolveForBuild_EnvironmentVariables_OverrideKeysAndMode_PreservingRoutingAndLogging()
        {
            NX10Configuration baseline = new NX10Configuration
            {
                EnvironmentMode = NX10EnvironmentMode.Automatic,
                EditorEnvironment = NX10Environment.Production,
                DevelopmentBuildEnvironment = NX10Environment.Staging,
                ReleaseBuildEnvironment = NX10Environment.Production,
                StagingApiKey = "old_stage_key",
                ProductionApiKey = string.Empty,
                DemoMode = true,
                DeveloperLogLevel = NX10LogLevel.Verbose,
                LogInReleaseBuilds = true
            };

            Func<string, string> ciEnv = CreateEnvMap(
                (NX10Configuration.StagingApiKeyEnvVar, "  ci_stage_key_123  "),
                (NX10Configuration.ProductionApiKeyEnvVar, "\tci_prod_key_456\n"),
                (NX10BuildKeyResolver.EnvironmentModeEnvVar, "production"));

            NX10BuildInjectionPlan plan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: true,
                commandLineArgs: Array.Empty<string>(),
                envReader: ciEnv);

            Assert.IsTrue(plan.HasAnyOverride);
            Assert.IsTrue(plan.StagingKeyOverridden);
            Assert.IsTrue(plan.ProductionKeyOverridden);
            Assert.IsTrue(plan.EnvironmentModeOverridden);

            Assert.AreEqual("ci_stage_key_123", plan.EffectiveConfiguration.StagingApiKey);
            Assert.AreEqual("ci_prod_key_456", plan.EffectiveConfiguration.ProductionApiKey);
            Assert.AreEqual(NX10EnvironmentMode.Production, plan.EffectiveConfiguration.EnvironmentMode);
            Assert.AreEqual(NX10Environment.Production, plan.TargetEnvironment);
            Assert.IsTrue(plan.HasTargetEnvironmentKey);

            // Preserves all non-overridden routing & logging fields
            Assert.AreEqual(NX10Environment.Production, plan.EffectiveConfiguration.EditorEnvironment);
            Assert.AreEqual(NX10Environment.Staging, plan.EffectiveConfiguration.DevelopmentBuildEnvironment);
            Assert.AreEqual(NX10Environment.Production, plan.EffectiveConfiguration.ReleaseBuildEnvironment);
            Assert.IsTrue(plan.EffectiveConfiguration.DemoMode);
            Assert.AreEqual(NX10LogLevel.Verbose, plan.EffectiveConfiguration.DeveloperLogLevel);
            Assert.IsTrue(plan.EffectiveConfiguration.LogInReleaseBuilds);
        }

        [Test]
        public void ResolveForBuild_CliFlags_TakePrecedenceOverEnvVars_AndSupportSpaceAndEqualsForms()
        {
            NX10Configuration baseline = new NX10Configuration
            {
                EnvironmentMode = NX10EnvironmentMode.Automatic,
                StagingApiKey = "asset_stage",
                ProductionApiKey = "asset_prod"
            };

            Func<string, string> ciEnv = CreateEnvMap(
                (NX10Configuration.StagingApiKeyEnvVar, "env_stage"),
                (NX10Configuration.ProductionApiKeyEnvVar, "env_prod"),
                (NX10BuildKeyResolver.EnvironmentModeEnvVar, "Production"));

            string[] args =
            {
                "-batchmode",
                "-nographics",
                "-nx10StagingKey", "  cli_stage_space  ",
                "-NX10PRODUCTIONKEY=cli_prod_equals",
                "-nx10EnvironmentMode", "Staging"
            };

            NX10BuildInjectionPlan plan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: false,
                commandLineArgs: args,
                envReader: ciEnv);

            Assert.IsTrue(plan.HasAnyOverride);
            Assert.IsTrue(plan.StagingKeyOverridden);
            Assert.IsTrue(plan.ProductionKeyOverridden);
            Assert.IsTrue(plan.EnvironmentModeOverridden);
            Assert.AreEqual("cli_stage_space", plan.EffectiveConfiguration.StagingApiKey);
            Assert.AreEqual("cli_prod_equals", plan.EffectiveConfiguration.ProductionApiKey);
            Assert.AreEqual(NX10EnvironmentMode.Staging, plan.EffectiveConfiguration.EnvironmentMode);
            Assert.AreEqual(NX10Environment.Staging, plan.TargetEnvironment);
            Assert.IsTrue(plan.HasTargetEnvironmentKey);

            // Also verify alias flags -nx10StagingApiKey and -nx10ProductionApiKey
            string[] aliasArgs =
            {
                "-nx10StagingApiKey=alias_stage",
                "-nx10ProductionApiKey", "alias_prod"
            };

            NX10BuildInjectionPlan aliasPlan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: false,
                commandLineArgs: aliasArgs,
                envReader: CreateEnvMap());

            Assert.AreEqual("alias_stage", aliasPlan.EffectiveConfiguration.StagingApiKey);
            Assert.AreEqual("alias_prod", aliasPlan.EffectiveConfiguration.ProductionApiKey);
        }

        [Test]
        public void ResolveForBuild_FallbackApiKey_OnlyFillsBlankSlots_WithoutOverwritingExistingKeys()
        {
            NX10Configuration baseline = new NX10Configuration
            {
                StagingApiKey = "keep_existing_stage",
                ProductionApiKey = string.Empty
            };

            Func<string, string> envWithFallback = CreateEnvMap(
                (NX10Configuration.FallbackApiKeyEnvVar, "env_fallback_key"));

            NX10BuildInjectionPlan envPlan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: false,
                commandLineArgs: Array.Empty<string>(),
                envReader: envWithFallback);

            Assert.IsFalse(envPlan.StagingKeyOverridden);
            Assert.IsTrue(envPlan.ProductionKeyOverridden);
            Assert.AreEqual("keep_existing_stage", envPlan.EffectiveConfiguration.StagingApiKey);
            Assert.AreEqual("env_fallback_key", envPlan.EffectiveConfiguration.ProductionApiKey);
            Assert.IsTrue(envPlan.HasTargetEnvironmentKey);

            // CLI -nx10ApiKey takes precedence over env NX10_API_KEY for blank slot
            NX10BuildInjectionPlan cliFallbackPlan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: false,
                commandLineArgs: new[] { "-nx10ApiKey=cli_fallback_key" },
                envReader: envWithFallback);

            Assert.IsFalse(cliFallbackPlan.StagingKeyOverridden);
            Assert.IsTrue(cliFallbackPlan.ProductionKeyOverridden);
            Assert.AreEqual("keep_existing_stage", cliFallbackPlan.EffectiveConfiguration.StagingApiKey);
            Assert.AreEqual("cli_fallback_key", cliFallbackPlan.EffectiveConfiguration.ProductionApiKey);
        }

        [Test]
        public void ResolveForBuild_MalformedOrDanglingFlags_NeverThrowAndIgnoreInvalidModes()
        {
            NX10Configuration baseline = new NX10Configuration
            {
                EnvironmentMode = NX10EnvironmentMode.Automatic,
                StagingApiKey = string.Empty,
                ProductionApiKey = string.Empty
            };

            // Dangling flag at end, adjacent -nx10 flag with missing value, invalid mode, and throwing envReader
            string[] badArgs =
            {
                null,
                "   ",
                "-nx10EnvironmentMode", "NotARealMode",
                "-nx10StagingKey",
                "-nx10ProductionKey", "valid_prod_key",
                "-nx10ApiKey"
            };

            Func<string, string> throwingEnv = _ => throw new InvalidOperationException("Simulated env failure");

            NX10BuildInjectionPlan plan = NX10BuildKeyResolver.ResolveForBuild(
                baseline,
                isDevelopmentBuild: false,
                commandLineArgs: badArgs,
                envReader: throwingEnv);

            Assert.IsFalse(plan.EnvironmentModeOverridden);
            Assert.AreEqual(NX10EnvironmentMode.Automatic, plan.EffectiveConfiguration.EnvironmentMode);
            Assert.IsFalse(plan.StagingKeyOverridden);
            Assert.IsTrue(plan.ProductionKeyOverridden);
            Assert.AreEqual("valid_prod_key", plan.EffectiveConfiguration.ProductionApiKey);
            Assert.IsTrue(plan.HasTargetEnvironmentKey);
        }
    }
}
