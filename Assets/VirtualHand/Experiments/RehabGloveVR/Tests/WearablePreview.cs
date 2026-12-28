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
        public IEnumerator ReplaySimulationUsesRealScene()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/VirtualHand/Experiments/RehabGloveVR/NeuralifeGloveVRLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab=Object.FindObjectOfType<GloveVrLab>();
            lab.enabled=false;
            var t=Time.realtimeSinceStartupAsDouble;
            const string env="NEURALIFE_R2_REPLAY";
            var previous=System.Environment.GetEnvironmentVariable(env);
            var path=System.IO.Path.GetTempFileName();
            try
            {
                System.IO.File.WriteAllText(path,"R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,300,HOLD\n3,500,HOLD\n4,700,OPEN\n5,900,STOP\n");
                System.Environment.SetEnvironmentVariable(env,path);
                lab.side=1;lab.task=Exercise.Ball;lab.digits=DigitInput.Demo;
                lab.wristMode=WristInput.Fixed;lab.contact=false;
                lab.Configure();lab.Position(true);lab.Step(t);
                lab.Act("visual");
                Assert.True(lab.Begin());
                for(int k=1;k<=46;k++)
                {
                    lab.Step(t+.02*k);
                    if(k==24)
                    {
                        Assert.AreEqual("HOLD",lab.ReplayCommand);
                        Assert.AreEqual("R2-SIM",lab.rig.Raw[1].SourceId);
                        Assert.AreEqual(GloveProvenance.Preset,lab.rig.Raw[1].Origin);
                        Assert.Greater(lab.bends[1][1],.3f);
                        lab.desk.Feedback(lab.score);
                        lab.panel.Draw();
                        lab.SendMessage("LateUpdate");
                        var skin=lab.wrist[1].GetComponentInChildren<GloveVisualBinder>(true).GetComponent<SkinnedMeshRenderer>();
                        Assert.True(skin.enabled);
                        Assert.Greater(Vector3.Distance(lab.desk.ball.position,lab.wrist[1].position),.18f);
                        var folder=System.Environment.GetEnvironmentVariable("NEURALIFE_R2_SCREEN");
                        if(!string.IsNullOrEmpty(folder))
                        {
                            var old=RenderTexture.active;
                            var prev=lab.head.targetTexture;
                            var rt=RenderTexture.GetTemporary(1440,900,24);
                            var img=new Texture2D(1440,900,TextureFormat.RGB24,false);
                            try
                            {
                                Canvas.ForceUpdateCanvases();
                                lab.head.targetTexture=rt;lab.head.Render();RenderTexture.active=rt;
                                img.ReadPixels(new Rect(0,0,1440,900),0,0);img.Apply();
                                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"glove-r2.png"),img.EncodeToPNG());
                            }
                            finally
                            {
                                lab.head.targetTexture=prev;RenderTexture.active=old;
                                RenderTexture.ReleaseTemporary(rt);Object.Destroy(img);
                            }
                        }
                    }
                    if(k==40)Assert.AreEqual(0,lab.rig.Raw[1].Bend[1]);
                }
                Assert.AreEqual(ScreenMode.Paused,lab.page);
                Assert.AreEqual(0,lab.score.Done);
                lab.Resume();
                Assert.AreEqual(ScreenMode.Paused,lab.page);
            }
            finally
            {
                System.Environment.SetEnvironmentVariable(env,previous);
                System.IO.File.Delete(path);
                lab.Finish("cancelled");
            }
        }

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