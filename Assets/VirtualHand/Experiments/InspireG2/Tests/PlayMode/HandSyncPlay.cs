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
            string dir=Environment.GetEnvironmentVariable("NL_SYNC_TRIALS") ?? "BuildOutput/HandSync/Trials";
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

        [Test]
        public void SdkHistoryRejectsContamination()
        {
            const string start="R2_INTENT,0,PRED\n0,0,REST\n";
            string end="2,200,STOP\n";
            foreach(string bad in new[]{"1,100,HOLD","1,0,CLOSE","3,50,CLOSE","1,201,CLOSE","1,100,OTHER"})
                Assert.Throws<InvalidDataException>(()=>new SdkHistory(start+bad+"\n"+end,"bad"));
            string good=start+"1,100,CLOSE\n"+end;
            Assert.Throws<InvalidDataException>(()=>new SdkHistory(good.Replace("PRED","CUE"),"bad"));
            using var h=new SdkHistory(good,"R09");
            h.Pump(.1);Assert.AreEqual("CLOSE",h.Command);
            h.Pump(.36);Assert.AreEqual("STOP",h.Command);
            Assert.AreEqual("replay_gap",h.Termination);
            using var other=new SdkHistory(good,"R10");
            other.Pump(0);Assert.AreEqual("REST",other.Command);
            other.Cancel("disconnected");other.Pump(.1);
            Assert.AreEqual("STOP",other.Command);
        }

        [Test]
        public void PackageFailureIsAtomicAndRetryable()
        {
            if(!File.Exists("Replays/manifest.json")){
                if(Environment.GetEnvironmentVariable("NL_REQUIRE_EEG")=="1")Assert.Fail("Missing package");
                Assert.Ignore("Requires staged SDK history");
            }
            string tmp=Path.Combine(Application.temporaryCachePath,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            foreach(string name in new[]{"manifest.json","R09.json","R09.csv","R10.csv"})
                File.Copy(Path.Combine("Replays",name),Path.Combine(tmp,name));
            string file=Path.Combine(tmp,"R09.csv");
            Assert.Throws<InvalidDataException>(()=>SdkHistory.Read(file,"R09"));
            string meta=Path.Combine(tmp,"R10.json");
            File.Copy("Replays/R09.json",meta);
            Assert.Throws<InvalidDataException>(()=>SdkHistory.Read(file,"R09"));
            File.Copy("Replays/R10.json",meta,true);
            using(var stream=File.Open(meta,FileMode.Open,FileAccess.Read,FileShare.None))
                Assert.Catch<IOException>(()=>SdkHistory.Read(file,"R09"));
            using(var valid=SdkHistory.Read(file,"R09")){
                valid.Pump(0);valid.Cancel("focus");valid.Pump(0.1);
                Assert.AreEqual("STOP",valid.Command);
            }
            File.AppendAllText(file,"x");
            Assert.Throws<InvalidDataException>(()=>SdkHistory.Read(Path.Combine(tmp,"R10.csv"),"R10"));
            foreach(var name in Directory.GetFiles(tmp))File.Delete(name);
            Directory.Delete(tmp);
        }
        [UnityTest] public IEnumerator SdkElena()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            var lab=UnityEngine.Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
            string output=Environment.GetEnvironmentVariable("NL_RUN")??"BuildOutput/HandSync/SDK";
            Directory.CreateDirectory(output);
            string synth="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,300,HOLD\n3,500,HOLD\n4,700,HOLD\n5,900,HOLD\n6,1100,OPEN\n7,1300,STOP\n";
            foreach(string run in new[]{"SIM","SIM-open","R09","R10"})
            {
                bool sim=run.StartsWith("SIM");
                string file=Path.Combine("Replays",run+".csv");
                if(!sim && !File.Exists(file)){
                    if(Environment.GetEnvironmentVariable("NL_REQUIRE_EEG")=="1")Assert.Fail("Missing "+file);
                    Assert.Ignore("Supply separate Ofner PRED tables for both runs.");
                }
                if(!sim)Assert.Throws<InvalidDataException>(()=>SdkHistory.Read(file,run=="R09"?"R10":"R09"));
                var clip=run=="SIM-open"?synth.Replace("7,1300,STOP","7,1300,OPEN\n8,1500,OPEN\n9,1700,OPEN\n10,1900,STOP"):synth;
                var hist=sim?new SdkHistory(clip,run,true):SdkHistory.Read(file,run);
                lab.Restart(SyncClip.Replay,file,false,hist);
                var tip=lab.Bare.GetComponentsInChildren<Transform>(true).First(v=>v.name.StartsWith("index_03.R_end"));
                var open=tip.position;
                float travel=0;bool captured=false;
                bool closing=false,raised=false,priorGrip=false;
                int cycles=0;
                using var sink=File.CreateText(Path.Combine(output,run+".ndjson"));
                for(int i=0;i<=lab.LastFrame+1;i++){
                    if(i!=0)lab.Advance();
                    var row=lab.Row;
                    sink.WriteLine(row.ToLine());
                    Assert.False(row.device_authorized);
                    Assert.AreEqual("history",row.source);
                    Assert.AreEqual(sim?"preset":"estimated",row.nature);
                    if(lab.Trial.Stopped)break;
                    if(!sim){
                        var el=row.EL;
                        Assert.True(el.geometry_valid && !el.dropped,run+" frame "+i);
                        if(hist.StartMs>=0){
                            closing=true;
                            if(!priorGrip){
                                Assert.Less(Mathf.Abs(el.wrist_m.z),.0001f,run+" premature wrist motion");
                                Assert.Zero(el.object_m.z);
                            }
                        }
                        priorGrip=el.grip;
                        if(el.lifted){
                            Assert.True(closing && el.grip && el.support_frames>=3 && el.palm_support && el.side_wrap && el.height_mm>60);
                            raised=true;
                        }
                        if(closing && hist.StartMs<0){
                            Assert.True(raised && el.released && !el.grip,run+" incomplete CLOSE before "+i);
                            cycles++;
                            closing=raised=false;
                        }
                    }
                    if(i==0)Assert.AreEqual("REST",row.intent);
                    if(sim && i==43)Assert.Greater(Vector3.Distance(tip.position,open),.02f);
                    if(sim && i==49){
                        Assert.AreEqual("OPEN",row.intent);
                        Assert.Zero(row.elena_goal[4]);
                        // Six steps at the existing slew limit must retract the index.
                        Assert.Less(row.elena[4],.6f);
                        Assert.Greater(row.elena[4],.5f);
                    }
                    if(run=="SIM-open" && i==74)Assert.Less(Vector3.Distance(tip.position,open),.0001f);
                    travel=Mathf.Max(travel,Vector3.Distance(tip.position,open));
                    if(row.EL.grip&&!captured){
                        captured=true;lab.RenderViews();
                        var rt=RenderTexture.active;
                        RenderTexture.active=(RenderTexture)lab.View(0);
                        var tx=new Texture2D(600,600,TextureFormat.RGB24,false);
                        tx.ReadPixels(new Rect(0,0,600,600),0,0);tx.Apply();
                        File.WriteAllBytes(Path.Combine(output,run+".png"),tx.EncodeToPNG());
                        RenderTexture.active=rt;UnityEngine.Object.Destroy(tx);
                    }
                }
                if(!sim){
                    Assert.False(closing);
                    Assert.Greater(cycles,0);
                }
                Assert.True(lab.Trial.Stopped);
                Assert.AreEqual("file_stop",hist.Termination);
                Assert.Less(Vector3.Distance(tip.position,open),.0001f);
                Assert.Greater(travel,.02f);
                Debug.Log("SDK21 "+run+" motion_mm="+travel*1000+" events="+(hist.Sequence+1));
            }
            var abort=new SdkHistory(synth,"SIM",true);
            lab.Restart(SyncClip.Replay,null,false,abort);
            for(int i=0;i<18;i++)lab.Advance();
            lab.AbortHistory("focus");
            Assert.AreEqual("focus",lab.Row.termination);
            Assert.True(lab.Trial.Stopped);
            lab.Restart(SyncClip.Open);
            Assert.Null(lab.Trial.History);
            Assert.AreEqual("OPEN",lab.Row.intent);
        }

        // Clip each triangle to the end planes and test its projected disk
        // intersection, including crossings without an interior vertex.
        static int Trim(Vector3[] src,int count,Vector3[] dst,float sign,float half)
        {
            int n=0;
            for(int i=0;i<count;i++){
                Vector3 a=src[i],b=src[(i+1)%count];
                float u=half-sign*a.y,v=half-sign*b.y;
                if(u>0)dst[n++]=a;
                if((u>0)!=(v>0))dst[n++]=a+(b-a)*(u/(u-v));
            }
            return n;
        }
        static bool Surface(StreamWriter output,SkinnedMeshRenderer skin,Transform body,int frame,bool corrected)
        {
            var mesh=new Mesh();
            skin.BakeMesh(mesh,true);
            var vertices=mesh.vertices;
            float half=body.lossyScale.y,r=body.lossyScale.x*.5f;
            int inside=0,hit=0;
            float max=0;
            var inv=Quaternion.Inverse(body.rotation);
            for(int i=0;i<vertices.Length;i++){
                var v=vertices[i]=inv*(skin.transform.TransformPoint(vertices[i])-body.position);
                float depth=Mathf.Min(half-Mathf.Abs(v.y),r-Mathf.Sqrt(v.x*v.x+v.z*v.z));
                if(depth>0){inside++;max=Mathf.Max(depth,max);}
            }
            var a=new Vector3[6];var b=new Vector3[6];var ids=mesh.triangles;
            for(int i=0;i<ids.Length;i+=3){
                for(int j=0;j<3;j++)a[j]=vertices[ids[i+j]];
                int n=Trim(b,Trim(a,3,b,1,half),a,-1,half);
                if(n<3)continue;
                bool pos=true,neg=true,edge=false;
                for(int j=0;j<n;j++){
                    Vector3 p=a[j],q=a[(j+1)%n];p.y=q.y=0;
                    float c=p.x*q.z-q.x*p.z;
                    pos&=c>0;neg&=c<0;
                    Vector3 d=q-p;
                    float u=d.sqrMagnitude==0?0:Mathf.Clamp01(-Vector3.Dot(p,d)/d.sqrMagnitude);
                    edge|=(p+u*d).sqrMagnitude<r*r;
                }
                if(edge||pos||neg)hit++;
            }
            output.WriteLine(FormattableString.Invariant($"{frame},{skin.name},{corrected},{inside},{vertices.Length},{hit},{ids.Length/3},{max*1000}"));
            UnityEngine.Object.Destroy(mesh);
            return inside==0 && hit==0;
        }

        [UnityTest] public IEnumerator VisualOnlyDoesNotChangeGrip()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            var lab=UnityEngine.Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
            var output=Environment.GetEnvironmentVariable("NL_RUN")??"BuildOutput/HandSync/VisualCheck";
            Directory.CreateDirectory(output);
            using var log=File.CreateText(Path.Combine(output,"surface.csv"));
            log.WriteLine("frame,skin,corrected,inside,vertices,hit,triangles,max_mm");
            int measured=0,intersections=0;
            bool dense=Environment.GetEnvironmentVariable("NL_HS_MESH_ALL")=="1";
            int[] checkpoints={0,56,80,107,128,160,220,240,241,250,299};
            var baseline=new string[300];
            lab.WrapMode=3;
            for(int pass=0;pass<2;pass++){
                lab.Restart(SyncClip.Cylinder);
                for(int i=0;i<300;i++){
                    if(i>0)lab.Advance();
                    var r=lab.Row;
                    string key=JsonUtility.ToJson(r.EL)+JsonUtility.ToJson(r.G)+JsonUtility.ToJson(r.RH);
                    if(pass==0){baseline[i]=key;continue;}
                    Assert.AreEqual(baseline[i],key,"Visual toggle changed contact at "+i);
                    if(!dense && !checkpoints.Contains(i))continue;
                    var objects=GameObject.FindObjectsOfType<MeshRenderer>().Where(v=>v.name=="Independent simulated cylinder").ToArray();
                    foreach(bool corrected in new[]{false,true}){
                        lab.RenderViews(corrected);
                        Assert.GreaterOrEqual(objects.Length,2);
                        foreach(var skin in new[]{Neuralife.VirtualHand.RehabGlove.GloveVisualBinder.Body(lab.Bare),lab.Garment}){
                            var body=objects.OrderBy(v=>(v.transform.position-skin.bounds.center).sqrMagnitude).First().transform;
                            bool clear=Surface(log,skin,body,i,corrected);
                            if(corrected){
                                measured++;
                                if(!clear)intersections++;
                            }
                        }
                    }
                }
            }
            log.Flush();
            Assert.AreEqual(2*(dense?300:checkpoints.Length),measured);
            Assert.Zero(intersections,"See surface.csv for all intersecting frames");
        }
        [UnityTest] public IEnumerator WrapEvidence()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            var lab=UnityEngine.Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
            var output=Environment.GetEnvironmentVariable("NL_RUN")??"BuildOutput/HandSync/Sweep";
            Directory.CreateDirectory(output);
            Assert.True(lab.Detailed);
            foreach(var config in new[]{(0,0,0),(1,-4,0),(2,0,0),(2,-3,0),(2,3,0),(2,0,-5),(2,0,5),(3,0,0),(3,-3,0),(3,3,0),(3,0,-5),(3,0,5)})
            {
                var (mode,offset,yaw)=config;
                lab.WrapMode=mode;lab.InitialOffset=offset*.001f;lab.InitialYaw=yaw;
                lab.Restart(SyncClip.Cylinder);
                string tag=mode+"_"+offset+"_"+yaw;
                var lifted=new bool[3];
                var released=new bool[3];
                using var sink=File.CreateText(Path.Combine(output,tag+".sync.ndjson"));
                for(int i=0;i<HandSyncTrial.Frames;i++){
                    if(i>0)lab.Advance();
                    sink.WriteLine(lab.Row.ToLine());
                    if(mode>=2){
                        var traces=new[]{lab.Row.EL,lab.Row.G,lab.Row.RH};
                        for(int j=0;j<traces.Length;j++){
                            var trace=traces[j];
                            Assert.True(trace.geometry_valid && !trace.dropped,tag+" model "+j+" frame "+i);
                            if(trace.thumb_end_contact && (trace.opposed_mask&1)==0)
                                Assert.False(trace.side_wrap || trace.grip);
                            if(trace.lifted)lifted[j]=true;
                            if(trace.released){
                                Assert.True(lifted[j] && !released[j],tag);
                                released[j]=true;
                            }
                            Assert.True(trace.integrated_mm.All(float.IsFinite),tag);
                            if(trace.grip)Assert.True(trace.support_frames>=3 && trace.palm_support && trace.side_wrap,tag);
                            if(trace.lifted)Assert.True(trace.grip && trace.height_mm>60,tag);
                        }
                    }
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
                if(mode>=2){
                    var traces=new[]{lab.Row.EL,lab.Row.G,lab.Row.RH};
                    for(int j=0;j<traces.Length;j++){
                        // The five-channel glove has no independent opposition.
                        // No simulated assisted pre-shape may leak into mode 2.
                        Assert.AreEqual(mode==3?"glove_preposition_only":"off",lab.Row.assist);
                        if(j==1 && mode==2)continue;
                        Assert.True(lifted[j] && released[j],tag+" model "+j);
                        Assert.Greater(traces[j].object_m.y,.09f,tag);
                        Assert.Less(traces[j].height_mm,1f,tag);
                        Assert.False(traces[j].grip,tag);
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
