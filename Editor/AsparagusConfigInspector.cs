#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Asparagus.Sdk.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="AsparagusConfig"/> adding a prominent shortcut
    /// to open <see cref="AsparagusConfigWindow"/> above the default serialized fields.
    /// </summary>
    [CustomEditor(typeof(AsparagusConfig))]
    public sealed class AsparagusConfigInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            try
            {
                if (GUILayout.Button("Open Asparagus Configuration Window", GUILayout.Height(30f)))
                {
                    AsparagusConfigWindow.Open();
                }

                EditorGUILayout.Space(6f);
                DrawDefaultInspector();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Asparagus SDK] Failed to render AsparagusConfig Inspector: " + ex.Message);
            }
        }
    }
}
#endif
