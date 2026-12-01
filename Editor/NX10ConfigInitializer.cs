#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace NX10.Editor
{
    /// <summary>
    /// Automatically ensures <c>Assets/NX10/Resources/NX10Config.asset</c> exists on Editor load
    /// and losslessly migrates any legacy root or prior-named <see cref="NX10Config"/> asset via
    /// <see cref="AssetDatabase.MoveAsset"/> (preserving serialized API keys and <c>.meta</c> GUID).
    /// </summary>
    [InitializeOnLoad]
    internal static class NX10ConfigInitializer
    {
        private const string Nx10RootFolder = "Assets/NX10";
        private const string LegacyRootResourcesFolder = "Assets/Resources/";
        private const string CanonicalResourcesFolderPrefix = "Assets/NX10/Resources/";

        static NX10ConfigInitializer()
        {
            EditorApplication.delayCall += EnsureDefaultConfigAssetExists;
        }

        private static void EnsureDefaultConfigAssetExists()
        {
            try
            {
                // Skip auto-creating an empty config asset on headless CI/batchmode startup so
                // NX10BuildKeyInjector accurately tracks whether NX10Config.asset existed pre-build.
                if (Application.isBatchMode)
                {
                    return;
                }

                if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    EditorApplication.delayCall += EnsureDefaultConfigAssetExists;
                    return;
                }

                GetOrCreateConfigAsset(saveIfCreated: true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to initialize NX10Config asset: " + ex.Message);
            }
        }

        internal static NX10Config GetOrCreateConfigAsset(bool saveIfCreated = true)
        {
            try
            {
                // 1. Canonical path already exists — return immediately without touching it.
                NX10Config canonical = AssetDatabase.LoadAssetAtPath<NX10Config>(NX10Config.DefaultAssetPath);
                if (canonical != null)
                {
                    return canonical;
                }

                // 2. Legacy root Resources path exists — move losslessly to Assets/NX10/Resources/NX10Config.asset.
                NX10Config legacyRoot = AssetDatabase.LoadAssetAtPath<NX10Config>(NX10Config.LegacyRootAssetPath);
                if (legacyRoot != null)
                {
                    return TryMoveAssetLosslessly(NX10Config.LegacyRootAssetPath, legacyRoot);
                }

                // 3. Any existing NX10Config asset (including a prior-filename v1 config sharing the preserved
                //    NX10Config script GUID) inside Assets/NX10/Resources/ or Assets/Resources/ -> move losslessly.
                string[] guids = AssetDatabase.FindAssets("t:NX10Config");
                if (guids != null)
                {
                    for (int i = 0; i < guids.Length; i++)
                    {
                        string existingPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                        if (string.IsNullOrEmpty(existingPath))
                        {
                            continue;
                        }

                        if (existingPath.StartsWith(CanonicalResourcesFolderPrefix, StringComparison.OrdinalIgnoreCase)
                            || existingPath.StartsWith(LegacyRootResourcesFolder, StringComparison.OrdinalIgnoreCase))
                        {
                            NX10Config existingConfig = AssetDatabase.LoadAssetAtPath<NX10Config>(existingPath);
                            if (existingConfig != null)
                            {
                                return TryMoveAssetLosslessly(existingPath, existingConfig);
                            }
                        }
                    }
                }

                // 4. Custom Resources folder placement — honor it without creating a duplicate.
                NX10Config existingInResources = Resources.Load<NX10Config>(NX10Config.ResourceName);
                if (existingInResources != null)
                {
                    return existingInResources;
                }

                // 5. Create brand-new config asset at the canonical path.
                EnsureCanonicalFolderExists();
                NX10Config created = ScriptableObject.CreateInstance<NX10Config>();
                AssetDatabase.CreateAsset(created, NX10Config.DefaultAssetPath);
                if (saveIfCreated)
                {
                    AssetDatabase.SaveAssets();
                }

                return created;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to load or create NX10Config asset: " + ex.Message);
                return null;
            }
        }

        private static NX10Config TryMoveAssetLosslessly(string sourcePath, NX10Config fallbackAsset)
        {
            EnsureCanonicalFolderExists();
            string moveError = AssetDatabase.MoveAsset(sourcePath, NX10Config.DefaultAssetPath);
            if (string.IsNullOrEmpty(moveError))
            {
                AssetDatabase.SaveAssets();
                NX10Config moved = AssetDatabase.LoadAssetAtPath<NX10Config>(NX10Config.DefaultAssetPath);
                return moved != null ? moved : fallbackAsset;
            }

            Debug.LogWarning(
                "[NX10 SDK] Could not migrate legacy NX10Config asset from " + sourcePath + " to "
                + NX10Config.DefaultAssetPath + ": " + moveError);
            return fallbackAsset;
        }

        private static void EnsureCanonicalFolderExists()
        {
            if (!AssetDatabase.IsValidFolder(Nx10RootFolder))
            {
                AssetDatabase.CreateFolder("Assets", "NX10");
            }

            if (!AssetDatabase.IsValidFolder(NX10Config.DefaultAssetFolder))
            {
                AssetDatabase.CreateFolder(Nx10RootFolder, "Resources");
            }
        }
    }
}
#endif
