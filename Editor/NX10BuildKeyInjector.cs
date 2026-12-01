#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace NX10.Editor
{
    /// <summary>
    /// Fault-contained Unity player build preprocessor and postprocessor that bakes CI / build-machine
    /// API keys (from <c>NX10_STAGING_API_KEY</c>, <c>NX10_PRODUCTION_API_KEY</c>, <c>NX10_API_KEY</c>,
    /// <c>NX10_ENVIRONMENT_MODE</c>, or <c>-nx10StagingKey</c> / <c>-nx10ProductionKey</c> /
    /// <c>-nx10ApiKey</c> / <c>-nx10EnvironmentMode</c> CLI flags) into
    /// <c>Assets/NX10/Resources/NX10Config.asset</c> prior to packaging and restores the working tree
    /// cleanly afterwards (including crash/abort recovery via <c>Temp/NX10BuildKeyInjector/</c>).
    /// Never fails a studio build and never logs raw API keys.
    /// </summary>
    [InitializeOnLoad]
    public sealed class NX10BuildKeyInjector : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        private const string Nx10RootFolder = "Assets/NX10";
        private const string BackupDirectory = "Temp/NX10BuildKeyInjector";
        private const string StateFilePath = "Temp/NX10BuildKeyInjector/state.txt";
        private const string BackupAssetPath = "Temp/NX10BuildKeyInjector/NX10Config.asset.bak";

        static NX10BuildKeyInjector()
        {
            EditorApplication.delayCall += CheckAndRestoreAfterBuildIfAborted;
        }

        public int callbackOrder
        {
            get { return -100; }
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            try
            {
                // Clean up any leftover backup from a previously aborted build first.
                RestorePendingBackupIfIdle(forceEvenIfBuilding: true);

                bool isDevBuild = report != null
                    && (report.summary.options & BuildOptions.Development) != 0;

                NX10Config existingConfig = LocateExistingConfigAsset();
                NX10Configuration baseline = existingConfig != null
                    ? existingConfig.ToConfiguration()
                    : new NX10Configuration();

                NX10BuildInjectionPlan plan = NX10BuildKeyResolver.ResolveForBuild(
                    baseline,
                    isDevBuild,
                    Environment.GetCommandLineArgs());

                if (!plan.HasTargetEnvironmentKey)
                {
                    Debug.LogWarning(
                        "[NX10 SDK] Build notice: no API key is configured for target environment '"
                        + plan.TargetEnvironment
                        + "'. Configure Assets/NX10/Resources/NX10Config.asset or set NX10_STAGING_API_KEY / NX10_PRODUCTION_API_KEY on your build machine.");
                }

                if (!plan.HasAnyOverride)
                {
                    return;
                }

                Directory.CreateDirectory(BackupDirectory);

                string targetAssetPath;
                if (existingConfig != null)
                {
                    targetAssetPath = AssetDatabase.GetAssetPath(existingConfig);
                    if (string.IsNullOrEmpty(targetAssetPath))
                    {
                        targetAssetPath = NX10Config.DefaultAssetPath;
                    }

                    if (File.Exists(targetAssetPath))
                    {
                        File.Copy(targetAssetPath, BackupAssetPath, overwrite: true);
                    }

                    WriteBackupState(
                        targetAssetPath,
                        assetExistedBefore: true,
                        createdNx10Folder: false,
                        createdResourcesFolder: false);
                }
                else
                {
                    bool nx10Existed = AssetDatabase.IsValidFolder(Nx10RootFolder);
                    bool resourcesExisted = AssetDatabase.IsValidFolder(NX10Config.DefaultAssetFolder);

                    targetAssetPath = NX10Config.DefaultAssetPath;
                    WriteBackupState(
                        targetAssetPath,
                        assetExistedBefore: false,
                        createdNx10Folder: !nx10Existed,
                        createdResourcesFolder: !resourcesExisted);

                    if (!nx10Existed)
                    {
                        AssetDatabase.CreateFolder("Assets", "NX10");
                    }

                    if (!resourcesExisted)
                    {
                        AssetDatabase.CreateFolder(Nx10RootFolder, "Resources");
                    }

                    existingConfig = ScriptableObject.CreateInstance<NX10Config>();
                    AssetDatabase.CreateAsset(existingConfig, targetAssetPath);
                }

                ApplyConfigurationToAsset(existingConfig, plan.EffectiveConfiguration);
                EditorUtility.SetDirty(existingConfig);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Debug.Log(
                    "[NX10 SDK] Injected CI build configuration for "
                    + plan.TargetEnvironment
                    + " build (StagingKey=" + (plan.StagingKeyOverridden ? "CI" : "Asset")
                    + ", ProductionKey=" + (plan.ProductionKeyOverridden ? "CI" : "Asset") + ").");

                EditorApplication.delayCall += CheckAndRestoreAfterBuildIfAborted;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Build key injection skipped due to unexpected error: " + ex.Message);
            }
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            try
            {
                RestorePendingBackup();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Post-build config restore encountered an error: " + ex.Message);
            }
        }

        private static void CheckAndRestoreAfterBuildIfAborted()
        {
            try
            {
                RestorePendingBackupIfIdle(forceEvenIfBuilding: false);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Deferred config restore encountered an error: " + ex.Message);
            }
        }

        private static void RestorePendingBackupIfIdle(bool forceEvenIfBuilding)
        {
            if (!File.Exists(StateFilePath))
            {
                return;
            }

            if (!forceEvenIfBuilding && BuildPipeline.isBuildingPlayer)
            {
                EditorApplication.delayCall += CheckAndRestoreAfterBuildIfAborted;
                return;
            }

            RestorePendingBackup();
        }

        private static void RestorePendingBackup()
        {
            if (!File.Exists(StateFilePath))
            {
                return;
            }

            try
            {
                string assetPath = string.Empty;
                bool assetExistedBefore = false;
                bool createdNx10Folder = false;
                bool createdResourcesFolder = false;

                string[] lines = File.ReadAllLines(StateFilePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line))
                    {
                        continue;
                    }

                    int sep = line.IndexOf('=');
                    if (sep <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, sep).Trim();
                    string val = line.Substring(sep + 1).Trim();
                    if (string.Equals(key, "AssetPath", StringComparison.Ordinal))
                    {
                        assetPath = val;
                    }
                    else if (string.Equals(key, "AssetExistedBefore", StringComparison.Ordinal))
                    {
                        assetExistedBefore = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                    }
                    else if (string.Equals(key, "CreatedNx10Folder", StringComparison.Ordinal))
                    {
                        createdNx10Folder = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                    }
                    else if (string.Equals(key, "CreatedResourcesFolder", StringComparison.Ordinal))
                    {
                        createdResourcesFolder = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                    }
                }

                if (assetExistedBefore)
                {
                    if (!string.IsNullOrEmpty(assetPath) && File.Exists(BackupAssetPath))
                    {
                        byte[] originalBytes = File.ReadAllBytes(BackupAssetPath);
                        File.WriteAllBytes(assetPath, originalBytes);
                        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(assetPath) && File.Exists(assetPath))
                    {
                        AssetDatabase.DeleteAsset(assetPath);
                    }

                    if (createdResourcesFolder && IsAssetFolderEmpty(NX10Config.DefaultAssetFolder))
                    {
                        AssetDatabase.DeleteAsset(NX10Config.DefaultAssetFolder);
                    }

                    if (createdNx10Folder && IsAssetFolderEmpty(Nx10RootFolder))
                    {
                        AssetDatabase.DeleteAsset(Nx10RootFolder);
                    }
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(BackupDirectory))
                    {
                        Directory.Delete(BackupDirectory, recursive: true);
                    }
                }
                catch
                {
                }
            }
        }

        private static NX10Config LocateExistingConfigAsset()
        {
            NX10Config canonical = AssetDatabase.LoadAssetAtPath<NX10Config>(NX10Config.DefaultAssetPath);
            if (canonical != null)
            {
                return canonical;
            }

            NX10Config inResources = Resources.Load<NX10Config>(NX10Config.ResourceName);
            if (inResources != null)
            {
                return inResources;
            }

            return AssetDatabase.LoadAssetAtPath<NX10Config>(NX10Config.LegacyRootAssetPath);
        }

        private static void ApplyConfigurationToAsset(NX10Config asset, NX10Configuration config)
        {
            SerializedObject serialized = new SerializedObject(asset);

            SerializedProperty envMode = serialized.FindProperty("_environmentMode");
            if (envMode != null)
            {
                envMode.enumValueIndex = (int)config.EnvironmentMode;
            }

            SerializedProperty stagingKey = serialized.FindProperty("_stagingApiKey");
            if (stagingKey != null)
            {
                stagingKey.stringValue = config.StagingApiKey ?? string.Empty;
            }

            SerializedProperty prodKey = serialized.FindProperty("_productionApiKey");
            if (prodKey != null)
            {
                prodKey.stringValue = config.ProductionApiKey ?? string.Empty;
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void WriteBackupState(
            string assetPath,
            bool assetExistedBefore,
            bool createdNx10Folder,
            bool createdResourcesFolder)
        {
            StringBuilder sb = new StringBuilder(160);
            sb.Append("AssetPath=").Append(assetPath ?? string.Empty).Append('\n');
            sb.Append("AssetExistedBefore=").Append(assetExistedBefore ? "true" : "false").Append('\n');
            sb.Append("CreatedNx10Folder=").Append(createdNx10Folder ? "true" : "false").Append('\n');
            sb.Append("CreatedResourcesFolder=").Append(createdResourcesFolder ? "true" : "false").Append('\n');
            File.WriteAllText(StateFilePath, sb.ToString(), new UTF8Encoding(false));
        }

        private static bool IsAssetFolderEmpty(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
            {
                return false;
            }

            string[] entries = Directory.GetFileSystemEntries(folderPath);
            for (int i = 0; i < entries.Length; i++)
            {
                if (!entries[i].EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
#endif
