using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Neuralife.R6.Editor
{
    public sealed class ResearchHubWindow : EditorWindow
    {
        const string HubPath = "Tools/R6/ResearchHub/ResearchHub.html";
        static readonly string[] Labs = { "A EMG", "B Door", "C Sponge", "D Key", "E Reach", "F Exo" };
        Vector2 scroll;

        [MenuItem("Neuralife/Research Hub")]
        public static void ShowHub()
        {
            GetWindow<ResearchHubWindow>("Research Hub");
        }

        static void Launch(string path)
        {
            if (!EditorApplication.ExecuteMenuItem(path))
                Debug.LogWarning("Unavailable in this checkout: " + path);
        }

        void OnGUI()
        {
            if (GUILayout.Button("Project Dashboard")) Launch("Neuralife/00. Project Dashboard");
            scroll = EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("Neuralife   /   Research Hub", EditorStyles.boldLabel);
            var file = Path.GetFullPath(Path.Combine(Application.dataPath, "..", HubPath));
            if (File.Exists(file))
            {
                if (GUILayout.Button("Open offline diagnostics and test checklist"))
                    Application.OpenURL(new Uri(file).AbsoluteUri);
            }
            else EditorGUILayout.HelpBox("Missing " + HubPath, MessageType.Warning);
            EditorGUILayout.HelpBox("R4 • Interaction Lab and Hand Sync are integrated. Use simulation only.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("R6 Lab   /   X01-X05   /   Unlock"))
                    Launch("Neuralife/R6/Open Lab");
                foreach (var label in Labs)
                    if (GUILayout.Button(label)) Launch("Neuralife/R6/" + label);
            }
            EditorGUILayout.HelpBox("R5 tasks: use the Neuralife > R5 menu. See the offline checklist for M01-M12.", MessageType.None);
            EditorGUILayout.EndScrollView();
        }
    }
}
