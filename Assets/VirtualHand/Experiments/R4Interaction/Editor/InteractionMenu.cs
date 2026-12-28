using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.R4Interaction.Editor
{
    public static class InteractionMenu
    {
        const string Source="Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        public const string ScenePath="Assets/VirtualHand/Experiments/R4Interaction/InteractionLab.unity";

        [MenuItem("Neuralife/R4/Open Interaction Lab")]
        public static void Open()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            bool create=!AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            if(create && !AssetDatabase.CopyAsset(Source,ScenePath))
                throw new System.IO.IOException(ScenePath);
            var scene=EditorSceneManager.OpenScene(ScenePath);
            var host=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            if(!host || host.gameObject.scene!=scene)
                throw new System.InvalidOperationException("Expected PhysicalGraspLabDriver in "+ScenePath);
            if(host.TryGetComponent<BilateralTaskMenu>(out var old)) old.enabled=false;
            if(!host.TryGetComponent<InteractionLab>(out var lab)) lab=host.gameObject.AddComponent<InteractionLab>();
            lab.Build=Revision();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        static string Revision()
        {
            try
            {
                var info=new System.Diagnostics.ProcessStartInfo("git","rev-parse HEAD")
                {
                    UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true,
                    WorkingDirectory=System.IO.Path.GetDirectoryName(Application.dataPath)
                };
                using(var process=System.Diagnostics.Process.Start(info))
                    if(process.WaitForExit(3000) && process.ExitCode==0) return process.StandardOutput.ReadToEnd().Trim();
            }
            catch(System.ComponentModel.Win32Exception ex) { Debug.LogWarning(ex.Message); }
            Debug.LogWarning("未能读取 Git 版本，请在 InteractionLab.Build 填入提交。");
            return null;
        }
    }
}
