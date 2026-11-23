using UnityEditor;
using UnityEngine;

namespace VFXHub
{
    public class VFXHubWindow : EditorWindow
    {
        [MenuItem("Window/VFX Hub")]
        public static void Open()
        {
            var window = GetWindow<VFXHubWindow>("VFX Hub");
            window.minSize = new Vector2(720f, 480f);
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("VFX Hub v0.1.0 skeleton loaded.", MessageType.Info);
        }
    }
}
