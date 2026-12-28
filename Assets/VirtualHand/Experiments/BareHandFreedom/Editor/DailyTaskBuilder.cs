using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public static class DailyTaskBuilder
    {
        public const string Path = "Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity";

        [MenuItem("Neuralife/Daily Tasks/Open Lab")]
        public static void Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!File.Exists(Path)) Generate();
            else EditorSceneManager.OpenScene(Path);
        }

        public static void Generate()
        {
            var scene = EditorSceneManager.OpenScene(BareHandFreedomLabBuilder.DualArmsScenePath);
            var original = UnityEngine.Object.FindObjectOfType<BareHandFreedomLab>();
            var daily = original.gameObject.AddComponent<DailyTaskLab>();
            daily.source = original.source;
            daily.arms = original.dualArms;
            daily.view = Camera.main;
            daily.font = AssetDatabase.LoadAssetAtPath<Font>("Assets/VirtualHand/Experiments/BareHandFreedom/DailyAdl.ttf");
            if (!daily.font) throw new InvalidOperationException("Missing DailySans");
            UnityEngine.Object.DestroyImmediate(original.trackingStatus.canvas.gameObject);
            UnityEngine.Object.DestroyImmediate(original);
            daily.name = "Daily Tasks";
            if (!EditorSceneManager.SaveScene(scene, Path, true))
                throw new InvalidOperationException("Failed to save independent task scene");
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Neuralife/Daily Tasks/Build PICO APK")]
        public static void Build()
        {
            if (!File.Exists(Path)) Generate();
            BareHandFreedomLabBuilder.BuildPicoScene(Path, "com.neuralife.dailyhands.adl5",
                "Neuralife ADL 5", "Neuralife-ADL5.apk");
        }
    }
}
