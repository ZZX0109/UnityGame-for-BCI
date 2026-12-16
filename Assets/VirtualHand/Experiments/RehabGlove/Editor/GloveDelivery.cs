#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove.Editor
{
    public static class GloveDelivery
    {
        [MenuItem("Neuralife/Rehab Glove/Build Windows Demo")]
        public static void Build()
        {
            const string folder="Assets/VirtualHand/Experiments/RehabGlove/Resources/NeuralifePractice/";
            if(!AssetDatabase.LoadAssetAtPath<GameObject>(folder+"Foam.prefab"))
            {
                var sphere=GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(sphere.GetComponent<Collider>());
                var m=new Material(Shader.Find("Standard")){color=new Color(.095f,.47f,.95f)};
                m.SetFloat("_Glossiness",.25f);
                AssetDatabase.CreateAsset(m,folder+"BlueFoam.mat");
                sphere.GetComponent<Renderer>().sharedMaterial=m;
                sphere.transform.localScale=Vector3.one*.072f;
                PrefabUtility.SaveAsPrefabAsset(sphere,folder+"Foam.prefab");
                Object.DestroyImmediate(sphere);
            }
            NeuralifeGloveLabBuilder.BuildScene();
            NeuralifeHandAssessmentLabBuilder.BuildScene();
            NeuralifeRehabTrainingLabBuilder.BuildScene();
            Package();
        }
        public static void Package()
        {
            var scenes=new[]{NeuralifeRehabTrainingLabBuilder.ScenePath,NeuralifeGloveLabBuilder.ScenePath,NeuralifeHandAssessmentLabBuilder.ScenePath};
            var summary=BuildPipeline.BuildPlayer(scenes,"BuildOutput/Practice/Neuralife.exe",BuildTarget.StandaloneWindows64,BuildOptions.None).summary;
            if(summary.result!=BuildResult.Succeeded)throw new System.Exception(summary.result.ToString());
            const string samples="evidence/GLM-GLOVE-REHAB/FirstPass/Samples";
            foreach(var id in new[]{"success","disconnect","partial","cup","coordination","finger","pair"})
            {
                var example=System.IO.Path.Combine(samples,id);
                var dest="BuildOutput/Practice/Samples/"+id;
                System.IO.Directory.CreateDirectory(dest);
                foreach(string name in new[]{"session.json","frames.csv","events.csv","result.json"})
                    System.IO.File.Copy(System.IO.Path.Combine(example,name),System.IO.Path.Combine(dest,name),true);
            }
            const string folder="BuildOutput/Practice/";
            System.IO.Directory.CreateDirectory(folder+"Imports");
            foreach(string source in System.IO.Directory.GetFiles("evidence/GLM-GLOVE-REHAB/SecondPass/Imports"))
                System.IO.File.Copy(source,folder+"Imports/"+System.IO.Path.GetFileName(source),true);
            System.IO.File.WriteAllLines(folder+"scenes.txt",scenes);
            System.IO.File.WriteAllText(folder+"version.txt",SessionFiles.Revision());
            Debug.Log("Glove Player "+summary.totalSize+" bytes");
        }
    }
}
#endif
