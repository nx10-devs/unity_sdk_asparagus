#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace NX10.Editor
{
    /// <summary>
    /// Unity Editor menu commands for opening the branded NX10 SDK Configuration Window
    /// or selecting <c>Assets/NX10/Resources/NX10Config.asset</c> in the Project view.
    /// </summary>
    public static class NX10ConfigEditorMenu
    {
        [MenuItem("Tools/NX10 SDK/Configuration", priority = 10)]
        public static void OpenConfigurationFromTools()
        {
            EditConfiguration();
        }

        [MenuItem("Window/NX10 SDK/Configuration", priority = 2000)]
        public static void OpenConfigurationFromWindow()
        {
            EditConfiguration();
        }

        [MenuItem("Tools/NX10 SDK/Select Config Asset", priority = 25)]
        public static void SelectConfigAsset()
        {
            try
            {
                NX10Config config = NX10ConfigInitializer.GetOrCreateConfigAsset(saveIfCreated: true);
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
                Debug.LogWarning("[NX10 SDK] Failed to select NX10Config asset: " + ex.Message);
            }
        }

        /// <summary>
        /// Programmatic entry point (kept for backward compatibility) opening
        /// <see cref="NX10ConfigWindow"/>.
        /// </summary>
        public static void EditConfiguration()
        {
            try
            {
                NX10ConfigWindow.Open();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to open NX10 Configuration Window: " + ex.Message);
            }
        }
    }
}
#endif
