using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using NX10;
using NX10.Contracts;
using NX10.Internal.Runtime;
using NUnit.Framework;

namespace NX10.Tests.EditMode
{
    [TestFixture]
    public sealed class Milestone21EditorToolsAndReleaseTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(
                Path.GetTempPath(),
                "nx10_m21_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        [Test]
        public void ReleaseVersion_And_CanonicalConfigPath_Match_2_0_0()
        {
            Assert.AreEqual(new SdkVersion(2, 0, 0), NX10SDK.SdkVersion);
            Assert.AreEqual(new SdkVersion(2, 0, 0), new NX10RuntimeOptions().SdkVersion);

            Assert.AreEqual("NX10", typeof(NX10SDK).Namespace);
            Assert.AreEqual("Assets/NX10/Resources", NX10Configuration.DefaultAssetFolder);
            Assert.AreEqual("Assets/NX10/Resources/NX10Config.asset", NX10Configuration.DefaultAssetPath);
            Assert.AreEqual("Assets/Resources/NX10Config.asset", NX10Configuration.LegacyRootAssetPath);
            Assert.AreEqual("Assets/NX10/Resources/NX10Config.asset", NX10ConfigGitIgnoreUtility.CanonicalConfigRelativePath);
            Assert.AreEqual("/routes/asparagus/sessions/start", NX10Endpoints.SessionStartPath);

#if UNITY_5_3_OR_NEWER
            Assert.AreEqual("NX10", typeof(NX10Config).Namespace);
            Assert.AreEqual("Assets/NX10/Resources", NX10Config.DefaultAssetFolder);
            Assert.AreEqual("Assets/NX10/Resources/NX10Config.asset", NX10Config.DefaultAssetPath);
            Assert.AreEqual("Assets/Resources/NX10Config.asset", NX10Config.LegacyRootAssetPath);
#endif

            string packageJsonPath = LocatePackageJson();
            Assert.IsTrue(File.Exists(packageJsonPath), "Expected package.json at: " + packageJsonPath);
            string packageJson = File.ReadAllText(packageJsonPath, Encoding.UTF8);
            Assert.IsTrue(
                packageJson.IndexOf("\"name\": \"com.nx10.unity-sdk\"", StringComparison.Ordinal) >= 0,
                "Expected package.json name com.nx10.unity-sdk.");
            Assert.IsTrue(
                packageJson.IndexOf("\"version\": \"2.0.0\"", StringComparison.Ordinal) >= 0,
                "Expected package.json version 2.0.0.");

            string repoRoot = Path.GetDirectoryName(packageJsonPath);
            string asmdefMetaPath = Path.Combine(repoRoot, "Runtime", "NX10.Sdk.asmdef.meta");
            Assert.IsTrue(File.Exists(asmdefMetaPath), "Expected Runtime/NX10.Sdk.asmdef.meta");
            string asmdefMeta = File.ReadAllText(asmdefMetaPath, Encoding.UTF8);
            Assert.IsTrue(
                asmdefMeta.IndexOf("guid: 48c140062cb74004b910e4db1ca6d62f", StringComparison.OrdinalIgnoreCase) >= 0,
                "Expected preserved Runtime/NX10.Sdk.asmdef.meta GUID.");

            string configMetaPath = Path.Combine(repoRoot, "Runtime", "Config", "NX10Config.cs.meta");
            Assert.IsTrue(File.Exists(configMetaPath), "Expected Runtime/Config/NX10Config.cs.meta");
            string configMeta = File.ReadAllText(configMetaPath, Encoding.UTF8);
            Assert.IsTrue(
                configMeta.IndexOf("guid: 2d7a9e15c4084f3982b1e6c35a9d7f44", StringComparison.OrdinalIgnoreCase) >= 0,
                "Expected preserved Runtime/Config/NX10Config.cs.meta GUID.");
        }

        [Test]
        public void GitIgnoreUtility_UnignoredGitRepo_ReturnsFalse_AndTargetsRepoRoot()
        {
            string repoRoot = Path.Combine(_tempDir, "repo_unignored");
            string projectRoot = Path.Combine(repoRoot, "UnityGame");
            Directory.CreateDirectory(Path.Combine(repoRoot, ".git"));
            Directory.CreateDirectory(projectRoot);

            bool isProtected = NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(
                projectRoot,
                out string targetPath);

            Assert.IsFalse(isProtected);
            Assert.AreEqual(Path.Combine(repoRoot, ".gitignore"), targetPath);
        }

        [Test]
        public void GitIgnoreUtility_NonGitDirectory_ReturnsTrue()
        {
            string standaloneProject = Path.Combine(_tempDir, "not_a_git_repo");
            Directory.CreateDirectory(standaloneProject);

            bool isProtected = NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(
                standaloneProject,
                out string targetPath);

            Assert.IsTrue(isProtected);
            Assert.IsFalse(string.IsNullOrEmpty(targetPath));
        }

        [Test]
        public void GitIgnoreUtility_LegacyOnlyResourcesRules_ReturnFalse()
        {
            string[] legacyRules =
            {
                "**/Assets/Resources/NX10Config.asset\n**/Assets/Resources/NX10Config.asset.meta\n",
                "Assets/Resources/NX10Config.asset\nAssets/Resources/NX10Config.asset.meta\n",
                "# **/NX10Config.asset\n**/Assets/Resources/NX10Config.asset\n"
            };

            for (int i = 0; i < legacyRules.Length; i++)
            {
                string repoRoot = Path.Combine(_tempDir, "legacy_" + i);
                Directory.CreateDirectory(Path.Combine(repoRoot, ".git"));
                string gitIgnorePath = Path.Combine(repoRoot, ".gitignore");
                File.WriteAllText(gitIgnorePath, legacyRules[i], new UTF8Encoding(false));

                bool isProtected = NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(
                    repoRoot,
                    out string targetPath);

                Assert.IsFalse(isProtected, "Legacy rule case " + i + " must NOT protect Assets/NX10/Resources/NX10Config.asset.");
                Assert.AreEqual(gitIgnorePath, targetPath);
            }
        }

        [Test]
        public void GitIgnoreUtility_CanonicalRules_InProjectOrParentRepoRoot_ReturnTrue()
        {
            string[] projectRootRules =
            {
                "**/NX10Config.asset",
                "NX10Config.asset",
                "*NX10Config.asset*",
                "**/NX10/Resources/**",
                "**/Assets/NX10/Resources/NX10Config.asset",
                "Assets/NX10/Resources/NX10Config.asset",
                "**/Resources/NX10Config.asset"
            };

            for (int i = 0; i < projectRootRules.Length; i++)
            {
                string repoRoot = Path.Combine(_tempDir, "proj_rule_" + i);
                Directory.CreateDirectory(Path.Combine(repoRoot, ".git"));
                File.WriteAllText(
                    Path.Combine(repoRoot, ".gitignore"),
                    projectRootRules[i] + "\n",
                    new UTF8Encoding(false));

                bool isProtected = NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(
                    repoRoot,
                    out string _);

                Assert.IsTrue(isProtected, "Project root rule should protect config: " + projectRootRules[i]);
            }

            // Parent repo root (e.g. monorepo with nested Unity project under unity-app/MyGame)
            string[] parentRepoRules =
            {
                "**/NX10Config.asset",
                "NX10Config.asset",
                "**/Assets/NX10/Resources/NX10Config.asset",
                "**/NX10/Resources/**",
                "**/Resources/NX10Config.asset"
            };

            for (int i = 0; i < parentRepoRules.Length; i++)
            {
                string repoRoot = Path.Combine(_tempDir, "parent_rule_" + i);
                string nestedUnityProject = Path.Combine(repoRoot, "unity-app", "MyGame");
                Directory.CreateDirectory(Path.Combine(repoRoot, ".git"));
                Directory.CreateDirectory(nestedUnityProject);
                File.WriteAllText(
                    Path.Combine(repoRoot, ".gitignore"),
                    parentRepoRules[i] + "\n",
                    new UTF8Encoding(false));

                bool isProtected = NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(
                    nestedUnityProject,
                    out string targetPath);

                Assert.IsTrue(isProtected, "Parent repo rule should protect nested Unity config: " + parentRepoRules[i]);
                Assert.AreEqual(Path.Combine(repoRoot, ".gitignore"), targetPath);
            }
        }

        [Test]
        public void GitIgnoreUtility_EnsureConfigInGitIgnore_UpgradesLegacyFileIdempotently()
        {
            string repoRoot = Path.Combine(_tempDir, "upgrade_legacy");
            Directory.CreateDirectory(Path.Combine(repoRoot, ".git"));
            string gitIgnorePath = Path.Combine(repoRoot, ".gitignore");
            File.WriteAllText(
                gitIgnorePath,
                "Library/\n**/Assets/Resources/NX10Config.asset",
                new UTF8Encoding(false));

            Assert.IsFalse(NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(repoRoot, out string targetPath));
            Assert.AreEqual(gitIgnorePath, targetPath);

            Assert.IsTrue(NX10ConfigGitIgnoreUtility.EnsureConfigInGitIgnore(targetPath));
            Assert.IsTrue(NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(repoRoot, out string _));

            string afterFirst = File.ReadAllText(gitIgnorePath, Encoding.UTF8);
            Assert.IsTrue(afterFirst.IndexOf("**/NX10Config.asset", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(afterFirst.IndexOf("**/NX10Config.asset.meta", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(afterFirst.IndexOf("Library/", StringComparison.Ordinal) >= 0);

            // Second call must be a clean no-op (idempotent).
            Assert.IsTrue(NX10ConfigGitIgnoreUtility.EnsureConfigInGitIgnore(targetPath));
            string afterSecond = File.ReadAllText(gitIgnorePath, Encoding.UTF8);
            Assert.AreEqual(afterFirst, afterSecond);
        }

        [Test]
        public void ConnectionTestFormatter_EvaluatesCollecting_CollectionOff_AndFailures_WithoutSecretLeakage()
        {
            const string secretBearerToken = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.SUPER_SECRET_TOKEN_999";

            // 1. HTTP 200 with active batch_endpoint -> Collecting (zero token leakage)
            string collectingJson =
                "{\"status\":\"success\",\"data\":{"
                + "\"id_session\":\"sess_m21_001\","
                + "\"token\":\"" + secretBearerToken + "\","
                + "\"batch_endpoint\":\"https://ingest.affectstack-stage.com/batches\","
                + "\"settings_label\":\"stage-default\""
                + "}}";

            ConnectionTestSummary collecting = NX10ConnectionTestFormatter.EvaluateResponse(
                NX10Environment.Staging,
                200L,
                collectingJson,
                null);

            Assert.AreEqual(ConnectionTestOutcome.Collecting, collecting.Outcome);
            Assert.AreEqual(200L, collecting.StatusCode);
            Assert.AreEqual("sess_m21_001", collecting.SessionId);
            Assert.AreEqual("stage-default", collecting.SettingsLabel);
            Assert.IsTrue(collecting.Message.IndexOf("Staging", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(collecting.Message.IndexOf("sess_m21_001", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(collecting.Message.IndexOf("stage-default", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(collecting.Message.IndexOf(secretBearerToken, StringComparison.Ordinal) < 0);

            // 2. HTTP 200 with empty batch_endpoint -> KeyAcceptedCollectionOff (zero token leakage)
            string collectionOffJson =
                "{\"status\":\"success\",\"data\":{"
                + "\"id_session\":\"sess_m21_002\","
                + "\"token\":\"" + secretBearerToken + "\","
                + "\"batch_endpoint\":\"\","
                + "\"settings_label\":\"sampling-off\""
                + "}}";

            ConnectionTestSummary off = NX10ConnectionTestFormatter.EvaluateResponse(
                NX10Environment.Production,
                200L,
                collectionOffJson,
                null);

            Assert.AreEqual(ConnectionTestOutcome.KeyAcceptedCollectionOff, off.Outcome);
            Assert.AreEqual(200L, off.StatusCode);
            Assert.AreEqual("sess_m21_002", off.SessionId);
            Assert.AreEqual("sampling-off", off.SettingsLabel);
            Assert.IsTrue(off.Message.IndexOf("Production", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(off.Message.IndexOf("collection", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.IsTrue(off.Message.IndexOf(secretBearerToken, StringComparison.Ordinal) < 0);

            // 3. HTTP 401 -> Failed (never echoes raw response body or keys)
            const string rawKeyEcho = "ak_live_NEVER_LEAK_ME_12345";
            ConnectionTestSummary authFail = NX10ConnectionTestFormatter.EvaluateResponse(
                NX10Environment.Staging,
                401L,
                "{\"errors\":[\"invalid key " + rawKeyEcho + "\"]}",
                null);

            Assert.AreEqual(ConnectionTestOutcome.Failed, authFail.Outcome);
            Assert.AreEqual(401L, authFail.StatusCode);
            Assert.IsTrue(authFail.Message.IndexOf("401", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(authFail.Message.IndexOf(rawKeyEcho, StringComparison.Ordinal) < 0);

            // 4. Transport error -> Failed
            ConnectionTestSummary netFail = NX10ConnectionTestFormatter.EvaluateResponse(
                NX10Environment.Production,
                0L,
                string.Empty,
                "Cannot resolve destination host");

            Assert.AreEqual(ConnectionTestOutcome.Failed, netFail.Outcome);
            Assert.AreEqual(0L, netFail.StatusCode);
            Assert.IsTrue(netFail.Message.IndexOf("Cannot resolve destination host", StringComparison.Ordinal) >= 0);

            // 5. Malformed HTTP 200 JSON -> Failed
            ConnectionTestSummary badJson = NX10ConnectionTestFormatter.EvaluateResponse(
                NX10Environment.Staging,
                200L,
                "not-json-" + rawKeyEcho,
                null);

            Assert.AreEqual(ConnectionTestOutcome.Failed, badJson.Outcome);
            Assert.IsTrue(badJson.Message.IndexOf(rawKeyEcho, StringComparison.Ordinal) < 0);
        }

        private static string LocatePackageJson([CallerFilePath] string sourceFilePath = "")
        {
            if (!string.IsNullOrEmpty(sourceFilePath))
            {
                DirectoryInfo editModeDir = Directory.GetParent(sourceFilePath);
                DirectoryInfo testsDir = editModeDir != null ? editModeDir.Parent : null;
                DirectoryInfo repoDir = testsDir != null ? testsDir.Parent : null;
                if (repoDir != null)
                {
                    string candidate = Path.Combine(repoDir.FullName, "package.json");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            string upmCandidate = Path.GetFullPath(Path.Combine("Packages", "com.nx10.unity-sdk", "package.json"));
            if (File.Exists(upmCandidate))
            {
                return upmCandidate;
            }

            return Path.GetFullPath("package.json");
        }
    }
}
