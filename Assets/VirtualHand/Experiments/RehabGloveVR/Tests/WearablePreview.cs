#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using Unity.Profiling;
using NUnit.Framework;
using System.Linq;
using System.Collections;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.GloveVR
{
    public class WearablePreview
    {
        [UnityTest]
        public IEnumerator SharedBonesAndSwitchCost()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/VirtualHand/Experiments/RehabGloveVR/NeuralifeGloveVRLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab=Object.FindObjectOfType<GloveVrLab>();
            Assert.AreEqual(GloveView.Bare,lab.View);
            var skins=lab.wrist.Select(w=>w.GetComponentInChildren<GloveVisualBinder>(true).GetComponent<SkinnedMeshRenderer>()).ToArray();
            var initial=skins.Select(x=>x.sharedMaterial).ToArray();
            int Materials()=>Resources.FindObjectsOfTypeAll<Material>().Length;
            for(int j=0;j<3;j++){lab.Act("visual");yield return null;}
            int before=Materials(),writes=lab.liveWrites;
            for(int k=0;k<21;k++){
                lab.Act("visual");yield return null;
                for(int i=0;i<2;i++){
                    Assert.AreEqual(1,lab.wrist[i].GetComponentsInChildren<GloveVisualBinder>(true).Length);
                    Assert.AreEqual(lab.View!=GloveView.Bare,skins[i].enabled);
                    Assert.AreSame(initial[i],skins[i].sharedMaterial);
                    Assert.IsTrue(skins[i].bones.SequenceEqual(GloveVisualBinder.Body(lab.Driver(i)).bones));
                }
            }
            Assert.AreEqual(writes,lab.liveWrites);
            Debug.Log($"Material count {before} -> {Materials()}");
            Assert.LessOrEqual(Materials(),before);
            var lines=new System.Collections.Generic.List<string>{"view,ms,batches,triangles,gcBytes"};
            var samples=new (GloveView view,float ms,int batches,int triangles,long bytes)[270];
            var target=RenderTexture.GetTemporary(1440,900,24);
            var previous=lab.head.targetTexture;
            lab.head.enabled=false;
            lab.head.targetTexture=target;
            using var gc=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
            for(int k=0;k<3;k++){
                for(int j=0;j<16;j++){lab.head.Render();yield return null;}
                for(int j=0;j<90;j++){
                    lab.head.Render();yield return null;
                    long bytes=gc.Valid&&gc.Count>0?gc.LastValue:-1;
                    samples[k*90+j]=(lab.View,Time.unscaledDeltaTime*1000,UnityStats.batches,UnityStats.triangles,bytes);
                }
                lab.Act("visual");
            }
            lab.head.enabled=true;
            lab.head.targetTexture=previous;RenderTexture.ReleaseTemporary(target);
            foreach(var x in samples)lines.Add(System.FormattableString.Invariant($"{x.view},{x.ms:F4},{x.batches},{x.triangles},{x.bytes}"));
            System.IO.File.WriteAllLines("Library/WearFrames.csv",lines);
        }
    }
}
#endif