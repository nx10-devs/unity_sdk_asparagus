#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace NX10.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="NX10Config"/> adding a prominent shortcut
    /// to open <see cref="NX10ConfigWindow"/> above the default serialized fields.
    /// </summary>
    [CustomEditor(typeof(NX10Config))]
    public sealed class NX10ConfigInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            try
            {
                if (GUILayout.Button("Open NX10 Configuration Window", GUILayout.Height(30f)))
                {
                    NX10ConfigWindow.Open();
                }

                EditorGUILayout.Space(6f);
                DrawDefaultInspector();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to render NX10Config Inspector: " + ex.Message);
            }
        }
    }
}
#endif
