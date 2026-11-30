#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Asparagus.Sdk.Editor
{
    /// <summary>
    /// Unity Editor menu commands for opening the branded Asparagus SDK Configuration Window
    /// or selecting <c>Assets/NX10/Resources/AsparagusConfig.asset</c> in the Project view.
    /// </summary>
    public static class AsparagusConfigEditorMenu
    {
        [MenuItem("Tools/Asparagus SDK/Configuration", priority = 10)]
        public static void OpenConfigurationFromTools()
        {
            EditConfiguration();
        }

        [MenuItem("Window/Asparagus SDK/Configuration", priority = 2000)]
        public static void OpenConfigurationFromWindow()
        {
            EditConfiguration();
        }

        [MenuItem("Tools/Asparagus SDK/Select Config Asset", priority = 25)]
        public static void SelectConfigAsset()
        {
            try
            {
                AsparagusConfig config = AsparagusConfigInitializer.GetOrCreateConfigAsset(saveIfCreated: true);
                if (config == null)
                {
                    return;
                }

                EditorUtility.FocusProjectWindow();
                Selection.activeObject = config;
                EditorGUIUtility.PingObject(config);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Asparagus SDK] Failed to select AsparagusConfig asset: " + ex.Message);
            }
        }

        /// <summary>
        /// Programmatic entry point (kept for backward compatibility) opening
        /// <see cref="AsparagusConfigWindow"/>.
        /// </summary>
        public static void EditConfiguration()
        {
            try
            {
                AsparagusConfigWindow.Open();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Asparagus SDK] Failed to open Asparagus Configuration Window: " + ex.Message);
            }
        }
    }
}
#endif
