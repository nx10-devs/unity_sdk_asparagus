#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Asparagus.Sdk.Editor
{
    /// <summary>
    /// Automatically ensures <c>Assets/NX10/Resources/AsparagusConfig.asset</c> exists on Editor load
    /// and losslessly migrates any legacy <c>Assets/Resources/AsparagusConfig.asset</c> via
    /// <see cref="AssetDatabase.MoveAsset"/> (preserving serialized API keys and <c>.meta</c> GUID).
    /// </summary>
    [InitializeOnLoad]
    internal static class AsparagusConfigInitializer
    {
        private const string Nx10RootFolder = "Assets/NX10";

        static AsparagusConfigInitializer()
        {
            EditorApplication.delayCall += EnsureDefaultConfigAssetExists;
        }

        private static void EnsureDefaultConfigAssetExists()
        {
            try
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    EditorApplication.delayCall += EnsureDefaultConfigAssetExists;
                    return;
                }

                GetOrCreateConfigAsset(saveIfCreated: true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Asparagus SDK] Failed to initialize AsparagusConfig asset: " + ex.Message);
            }
        }

        internal static AsparagusConfig GetOrCreateConfigAsset(bool saveIfCreated = true)
        {
            try
            {
                // 1. Canonical path already exists — return immediately without touching it.
                AsparagusConfig canonical = AssetDatabase.LoadAssetAtPath<AsparagusConfig>(AsparagusConfig.DefaultAssetPath);
                if (canonical != null)
                {
                    return canonical;
                }

                // 2. Legacy v1.2/v1.3 path exists — move losslessly to Assets/NX10/Resources/.
                AsparagusConfig legacy = AssetDatabase.LoadAssetAtPath<AsparagusConfig>(AsparagusConfig.LegacyAssetPath);
                if (legacy != null)
                {
                    EnsureCanonicalFolderExists();
                    string moveError = AssetDatabase.MoveAsset(
                        AsparagusConfig.LegacyAssetPath,
                        AsparagusConfig.DefaultAssetPath);

                    if (string.IsNullOrEmpty(moveError))
                    {
                        AssetDatabase.SaveAssets();
                        AsparagusConfig moved = AssetDatabase.LoadAssetAtPath<AsparagusConfig>(AsparagusConfig.DefaultAssetPath);
                        return moved != null ? moved : legacy;
                    }

                    Debug.LogWarning(
                        "[Asparagus SDK] Could not migrate legacy AsparagusConfig asset to "
                        + AsparagusConfig.DefaultAssetPath + ": " + moveError);
                    return legacy;
                }

                // 3. Custom Resources folder placement — honor it without creating a duplicate.
                AsparagusConfig existingInResources = Resources.Load<AsparagusConfig>(AsparagusConfig.ResourceName);
                if (existingInResources != null)
                {
                    return existingInResources;
                }

                // 4. Create brand-new config asset at the canonical path.
                EnsureCanonicalFolderExists();
                AsparagusConfig created = ScriptableObject.CreateInstance<AsparagusConfig>();
                AssetDatabase.CreateAsset(created, AsparagusConfig.DefaultAssetPath);
                if (saveIfCreated)
                {
                    AssetDatabase.SaveAssets();
                }

                return created;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Asparagus SDK] Failed to load or create AsparagusConfig asset: " + ex.Message);
                return null;
            }
        }

        private static void EnsureCanonicalFolderExists()
        {
            if (!AssetDatabase.IsValidFolder(Nx10RootFolder))
            {
                AssetDatabase.CreateFolder("Assets", "NX10");
            }

            if (!AssetDatabase.IsValidFolder(AsparagusConfig.DefaultAssetFolder))
            {
                AssetDatabase.CreateFolder(Nx10RootFolder, "Resources");
            }
        }
    }
}
#endif
