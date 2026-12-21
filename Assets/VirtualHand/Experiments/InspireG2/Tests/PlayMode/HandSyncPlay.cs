#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;

namespace Neuralife.G2.Play
{
    public class HandSyncPlay
    {
        const string Scene="Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity";

        [UnityTest] public IEnumerator ThreeModels()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            var lab=UnityEngine.Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
            string dir="BuildOutput/HandSync/Trials";
            Directory.CreateDirectory(dir);
            Assert.NotNull(lab.Garment);
            Assert.IsTrue(lab.Worn.HasNativeProfileBindings);
            Debug.Log("HS03 mesh "+lab.Detailed+" "+lab.Garment.sharedMesh.name);
            foreach(var clip in new[]{SyncClip.Open,SyncClip.Fist,SyncClip.Pinch,SyncClip.Cylinder,SyncClip.Fault,SyncClip.Replay})
            {
                lab.Restart(clip);
                var tip=lab.Worn.GetComponentsInChildren<Transform>().First(n=>n.name.StartsWith("middle_03.R_end"));
                var open=tip.position;
                using var sink=File.CreateText(Path.Combine(dir,clip+".sync.ndjson"));
                int held=0,lift=0,release=0;
                for(int i=0;i<HandSyncTrial.Frames;i++)
                {
                    if(i>0)lab.Advance();
                    var row=lab.Row;
                    Assert.AreEqual(i,row.seq);
                    Assert.AreEqual(i*25,row.t_ms);
                    Assert.IsFalse(row.device_authorized);
                    sink.WriteLine(row.ToLine());
                    if(lab.Trial.Stopped){Assert.IsNull(row.rh5);break;}
                    Assert.AreEqual(5,row.followers.Length);
                    Assert.AreEqual(8,row.zone_valid.Length);
                    Assert.True(lab.Trial.Model.Legal(row.rh5));
                    if(clip==SyncClip.Pinch){Assert.IsNull(row.glove);Assert.AreEqual("pinch_unavailable",row.quality);}
                    if(clip==SyncClip.Fault && i>=72){Assert.IsNull(row.glove);Assert.AreEqual("channel",row.quality);}
                    if(clip==SyncClip.Open)Assert.That(row.rh5.All(v=>Math.Abs(v)<.00001f));
                    if(i==100 && clip==SyncClip.Fist)
                    {
                        Assert.Greater(Vector3.Distance(open,tip.position),.03f);
                        Assert.That(row.glove.All(v=>v>.6f));Assert.IsTrue(row.elena[16]>.9f);
                        Assert.That(row.rh5[0]>1f);
                    }
                    if(i==100 && clip==SyncClip.Pinch)Assert.That(row.rh5[4]>1 && row.rh5[0]<.2f);
                    if(clip==SyncClip.Cylinder)
                    {
                        if(row.RH.grip)held++;
                        if(row.RH.lifted)lift++;
                        if(row.RH.released)release++;
                        if(i==32)Assert.IsFalse(row.RH.grip);
                        if(i==0)Assert.True(row.RH.palm_support && !row.RH.contact);
                        Assert.True(row.EL.geometry_valid && row.G.geometry_valid,"wearer proxy overlap "+i);
                        Assert.True(row.RH.geometry_valid,"RH5 proxy overlap "+i);
                        Assert.AreEqual(5,row.EL.gap_mm.Length);
                        Assert.AreEqual(5,row.G.gap_mm.Length);
                    }
                    if(i==(clip==SyncClip.Cylinder?160:clip==SyncClip.Fault?80:108))
                    {
                        yield return null;
                        lab.RenderViews();
                        var prev=RenderTexture.active;
                        var pic=new Texture2D(1800,600,TextureFormat.RGB24,false);
                        for(int k=0;k<3;k++)
                        {
                            if(k==1 && row.glove==null)
                            {
                                pic.SetPixels(600,0,600,600,Enumerable.Repeat(Color.black,600*600).ToArray());
                                continue;
                            }
                            RenderTexture.active=(RenderTexture)lab.View(k);
                            pic.ReadPixels(new Rect(0,0,600,600),k*600,0);
                        }
                        pic.Apply();
                        File.WriteAllBytes(Path.Combine(dir,clip+".png"),pic.EncodeToPNG());
                        RenderTexture.active=prev;
                        UnityEngine.Object.Destroy(pic);
                    }
                }
                Debug.Log("HS03 "+clip+" frames="+(lab.Trial.Index+1)+" RH held/lift/release="+held+"/"+lift+"/"+release);
                if(clip==SyncClip.Cylinder)Assert.IsTrue(held>0 && lift>0 && release==1);
                if(clip==SyncClip.Replay||clip==SyncClip.Fault)Assert.IsTrue(lab.Trial.Stopped);
                if(clip==SyncClip.Fist)
                {
                    lab.Seek(100);var saved=lab.Row.ToLine();
                    lab.Seek(8);lab.Seek(100);
                    Assert.AreEqual(saved,lab.Row.ToLine());
                }
                yield return null;
            }
            // Same virtual PRED input as LabPlay.R2PredictionFollowsManualJointPath.
            string pred=Path.GetTempFileName();
            try
            {
                File.WriteAllText(pred,"R2_INTENT,0,PRED\n0,0,REST\n1,20,CLOSE\n2,200,HOLD\n3,400,STOP\n");
                lab.Restart(SyncClip.Replay,pred);
                Assert.AreEqual("REST",lab.Row.intent);
                lab.Advance();
                Assert.AreEqual("CLOSE",lab.Row.intent);
                Assert.AreEqual("PRED",lab.Row.source);
                Assert.Greater(lab.Row.rh5_goal[4],1f);
                Assert.Greater(lab.Row.glove_goal[4],.7f);
                Assert.Greater(lab.Row.elena[16],.9f);
                lab.Seek(16);
                Assert.True(lab.Trial.Stopped && !lab.Row.device_authorized);
            }
            finally{File.Delete(pred);}
            lab.Restart(SyncClip.Free);
            lab.InputPose[4]=.7f;
            lab.Advance();
            Assert.Greater(lab.Row.rh5_goal[4],.5f);
            Assert.AreEqual(0,lab.Row.rh5_goal[0]);
            using(var sink=File.CreateText(Path.Combine(dir,"Free.sync.ndjson")))
            {
                lab.Restart(SyncClip.Free);
                for(int i=0;i<81;i++)
                {
                    if(i>0)
                    {
                        lab.InputPose[4]=.7f-.5f*i/80;
                        lab.InputPose[17]=i/80f;
                        lab.Advance();
                    }
                    sink.WriteLine(lab.Row.ToLine());
                }
                var expected=lab.Row;
                lab.Restart(SyncClip.Free,null,true);
                lab.Seek(80);lab.Seek(10);lab.Seek(80);
                Assert.IsTrue(lab.Reviewing);
                Assert.AreEqual(expected.glove,lab.Row.glove);
                Assert.AreEqual(expected.elena,lab.Row.elena);
                Assert.AreEqual(expected.rh5,lab.Row.rh5);
            }
        }

        [UnityTest] public IEnumerator WrapEvidence()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            var lab=UnityEngine.Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
            var output=Environment.GetEnvironmentVariable("NL_RUN")??"BuildOutput/HandSync/Sweep";
            Directory.CreateDirectory(output);
            Assert.True(lab.Detailed);
            foreach(var config in new[]{(0,0,0),(1,-4,0),(2,0,0),(3,0,0),(3,-3,0),(3,3,0),(3,0,-5),(3,0,5)})
            {
                var (mode,offset,yaw)=config;
                lab.WrapMode=mode;lab.InitialOffset=offset*.001f;lab.InitialYaw=yaw;
                lab.Restart(SyncClip.Cylinder);
                string tag=mode+"_"+offset+"_"+yaw;
                using var sink=File.CreateText(Path.Combine(output,tag+".sync.ndjson"));
                for(int i=0;i<HandSyncTrial.Frames;i++){
                    if(i>0)lab.Advance();
                    sink.WriteLine(lab.Row.ToLine());
                    if(i==107 && offset==0&&yaw==0 && (mode==0||mode==3)){
                        lab.RenderViews();
                        var objects=GameObject.FindObjectsOfType<MeshRenderer>().Where(v=>v.name=="Independent simulated cylinder").ToArray();
                        foreach(var skin in new[]{Neuralife.VirtualHand.RehabGlove.GloveVisualBinder.Body(lab.Bare),lab.Garment}){
                            var mesh=new Mesh();
                            // Use the renderer scale convention of the palm registration.
                            skin.BakeMesh(mesh,true);
                            var body=objects.OrderBy(v=>(v.transform.position-skin.bounds.center).sqrMagnitude).First().transform;
                            Vector3 c=body.position;
                            float[] distances=mesh.vertices.Select(v=>{
                                var d=skin.transform.TransformPoint(v)-c;
                                float y=Vector3.Dot(d,body.up);
                                return 1000*Mathf.Max(Mathf.Abs(y)-.05f,(d-y*body.up).magnitude-.019f);
                            }).ToArray();
                            Debug.Log($"HS21 mesh {tag} {skin.name} {distances.Min():F3} mm {distances.Count(v=>v<0)}/{distances.Length}");
                            Assert.GreaterOrEqual(distances.Min(),0f);
                            UnityEngine.Object.Destroy(mesh);
                        }
                    }
                    if((mode==0&&i==107||mode==3&&(i==107||i==160||i==251))&&offset==0&&yaw==0){
                        lab.RenderViews();
                        for(int j=0;j<3;j++){
                            var prev=RenderTexture.active;
                            RenderTexture.active=(RenderTexture)lab.View(j);
                            var tx=new Texture2D(600,600,TextureFormat.RGB24,false);
                            tx.ReadPixels(new Rect(0,0,600,600),0,0);tx.Apply();
                            File.WriteAllBytes(Path.Combine(output,tag+"_"+i+"_"+j+".png"),tx.EncodeToPNG());
                            RenderTexture.active=prev;UnityEngine.Object.Destroy(tx);
                        }
                    }
                }
                if(mode==3&&yaw==0){
                    foreach(var x in new[]{lab.Row.EL,lab.Row.G,lab.Row.RH}){
                        Assert.IsTrue(x.geometry_valid);
                        Assert.Greater(x.object_m.y,.09f);
                        Assert.IsFalse(x.grip);
                        Assert.Less(x.height_mm,1f);
                    }
                }
                Debug.Log("HS21 sampled "+tag);
            }
            lab.InitialYaw=0;lab.InitialOffset=.25f;
            lab.Restart(SyncClip.Cylinder);
            for(int i=1;i<300;i++){
                lab.Advance();
                foreach(var f in new[]{lab.Row.EL,lab.Row.G,lab.Row.RH})
                    Assert.False(f.grip||f.lifted||f.contact);
            }
            lab.Restart(SyncClip.Fault);
            lab.Seek(96);
            Assert.True(lab.Trial.Stopped);
            lab.InitialOffset=0;
            lab.Restart(SyncClip.Cylinder);
            Assert.False(lab.Trial.Stopped||lab.Row.RH.grip||lab.Row.EL.grip||lab.Row.G.grip);
            Assert.AreEqual(0,lab.Row.seq);
        }

        [UnityTest] public IEnumerator Wearable()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            var lab=UnityEngine.Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
            var method=Type.GetType("Neuralife.G2.HandSyncFit, Neuralife.InspireG2.Editor",true).GetMethod("Sample");
            for(int k=0;k<3;k++)
            {
                var driver=lab.Worn;
                float[] a=PoseLibrary.OpenPose(driver),b=PoseLibrary.FistPose(driver);
                driver.SetControls(a.Select((v,i)=>Mathf.Lerp(v,b[i],k*.5f)).ToArray());
                var json=(string)method.Invoke(null,new object[]{driver,lab.Garment});
                File.WriteAllText("BuildOutput/HandSync/fit-"+k+".json",json);
                Debug.Log("HS03 fit "+k+" "+json);
                StringAssert.Contains("30325",json);
                yield return null;
            }
        }
    }
}
#endif
