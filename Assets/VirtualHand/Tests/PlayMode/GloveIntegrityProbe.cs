#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Collections;
using System.IO;
using System.Reflection;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using System;

public class GloveIntegrityProbe
{
    const string Lab="Assets/VirtualHand/Experiments/RehabGlove/NeuralifeRehabTrainingLab.unity";
    static IEnumerator Enter(){
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Lab,new LoadSceneParameters(LoadSceneMode.Single));
        yield return new WaitForSecondsRealtime(.3f);
    }
    static float[] Five(float x)=>new[]{x,x,x,x,x};
    [UnityTest] public IEnumerator ProtectLoadedEndpoints()
    {
        yield return Enter();
        var h=UnityEngine.Object.FindObjectOfType<GloveHud>();
        var sensor=new ReadOnlyGlove("fixture");sensor.Connect();
        h.UseReadOnly(sensor,Guid.NewGuid().ToString("N"));
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=h.GetType();
        void Call(string name,params object[] args)=>type.GetMethod(name,flags).Invoke(h,args);
        Call("StartFit",false);Call("CompleteFit",Five(.34f));Call("StartFit",true);Call("CompleteFit",Five(.90f));
        Call("LoadFit");
        var path=(string)type.GetProperty("FitFile",flags).GetValue(h);
        var original=File.ReadAllText(path);var version=h.runtime.Fit[1].version;
        Call("StartFit",true);Call("CompleteFit",Five(.56f));
        Debug.Log($"B08 reloaded=.90 candidate=.56 active={h.runtime.Fit[1].closed[0]}");
        Assert.AreEqual(original,File.ReadAllText(path));
        Assert.AreEqual(.90f,h.runtime.Fit[1].closed[0]);
        Assert.AreEqual(version,h.runtime.Fit[1].version);
        Call("StartFit",false);Call("CompleteFit",Five(.2f));
        Call("OnApplicationFocus",false);
        Assert.IsNull(type.GetField("fit",flags).GetValue(h));
        Call("StartFit",false);Call("CompleteFit",Five(.2f));
        UnityEngine.GameObject.Find("Side").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        Assert.IsNull(type.GetField("fit",flags).GetValue(h));
        Assert.AreEqual(original,File.ReadAllText(path));
        h.UseReadOnly(sensor,"independent-left");Call("StartFit",false);Call("CompleteFit",Five(.15f));
        Call("StartFit",true);Call("CompleteFit",Five(.92f));
        var uid=h.runtime.Fit[0].version;
        yield return Enter();
        h=UnityEngine.Object.FindObjectOfType<GloveHud>();
        h.UseReadOnly(sensor,"independent-left");
        UnityEngine.GameObject.Find("Side").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        Assert.AreEqual(uid,h.runtime.Fit[0].version);
    }
    [UnityTest] public IEnumerator ExactInput()
    {
        var s=new ReadOnlyGlove("fixture");s.Connect();int n=0;
        for(int i=0;i<120;i++){
            var f=GloveFrame.Neutral(SeatedHandSide.Right,i/120d,GloveProvenance.Measured,s.Name);
            f.ReceivedS=f.TimeS;f.Sequence=i+1;
            s.Submit(f);
            if(i%2==1)while(s.TryReadFrame(f.Hand,f.TimeS,out _))n++;
        }
        Assert.AreEqual(120,n);
        yield break;
    }
    [UnityTest] public IEnumerator MixedLimits()
    {
        yield return Enter();
        var h=UnityEngine.Object.FindObjectOfType<GloveHud>();
        var r=h.runtime;
        var skin=r.rightDriver.GetComponent<ElenaSkinContactSampler>();
        var f=GloveFrame.Neutral(SeatedHandSide.Right,0,GloveProvenance.Preset,"desktop");
        var session=new ExerciseSession(new SessionInfo{hand=f.Hand,contact=true});
        using var trace=new StreamWriter("BuildOutput/mixed.csv");
        trace.WriteLine("task,other,thumb,index,thumbGap,indexGap,minimum");
        foreach(var task in new[]{Exercise.Ball,Exercise.Opposition})
        {
            h.Stage.Setup(new SessionInfo{hand=f.Hand,contact=true,task=task});
            r.presentation=task;
            float[] a=task==Exercise.Ball?new[]{0,.4f,.55f,.64f,.66f,.67f,.68f,.685f,.69f}:new[]{0,.33f,.42f,.46f,.48f,.49f,.5f,.51f,.52f,.53f,.54f,.55f,.56f};
            float[] b=task==Exercise.Ball?new[]{0,.35f,.56f,.7f,.8f,.835f}:new[]{0,.32f,.44f,.5f,.56f,.6f,.64f,.65f,.66f,.67f,.675f,.68f};
            foreach(float rest in new[]{0f,.4f,1f})
            foreach(float x in a)foreach(float y in b)
            {
                f.Bend[0]=x;f.Bend[1]=y;
                for(int j=2;j<5;j++)f.Bend[j]=rest*(task==Exercise.Ball?(j==2?.752f:j==3?.8424f:.88f):.48f);
                r.Display(f);
                h.Stage.Measure(session,f);
                var pads=h.Stage.Pads;
                Assert.GreaterOrEqual(h.Stage.MinGap,-.5f,$"{task} {rest} {x} {y}");
                trace.WriteLine(FormattableString.Invariant($"{task},{rest},{x},{y},{pads[0].gap},{pads[1].gap},{h.Stage.MinGap}"));
            }
        }
    }
    [UnityTest] public IEnumerator Atlas()
    {
        yield return Enter();
        var h=UnityEngine.Object.FindObjectOfType<GloveHud>();
        var r=h.runtime;
        var skin=r.rightDriver.GetComponent<ElenaSkinContactSampler>();
        var render=skin.skinRenderer;
        var mesh=new Mesh();
        var target=UnityEngine.Object.FindObjectOfType<GraspGeometryTarget>();
        using var data=new BinaryWriter(File.Create("BuildOutput/atlas2.bin"));
        var w=r.rightDriver.transform.parent;
        for(int k=0;k<=152;k++){
            var f=new GloveFrame{Hand=SeatedHandSide.Right,Bend=Five((k%51)/50f)};
            if(k>=51)for(int j=k<102?2:1;j<5;j++)f.Bend[j]=0;
            r.presentation=Exercise.Finger;r.Display(f);
            render.BakeMesh(mesh,true);
            data.Write(mesh.vertexCount);
            foreach(var x in mesh.vertices){
                var p=w.InverseTransformPoint(render.transform.TransformPoint(x))*1000;
                data.Write(p.x);data.Write(p.y);data.Write(p.z);
            }
            if(k==0)foreach(var bone in render.bones) Debug.Log("BONE "+bone.name);
        }
        foreach(var b in render.sharedMesh.boneWeights){data.Write(b.boneIndex0);data.Write(b.weight0);}
        UnityEngine.Object.Destroy(mesh);
    }
}
#endif
