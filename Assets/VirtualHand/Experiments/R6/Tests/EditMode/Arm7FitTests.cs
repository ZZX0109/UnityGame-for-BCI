using System;
using System.IO;
using System.Linq;
using UnityEngine;
using NUnit.Framework;
using Neuralife.Integration;
using static System.FormattableString;

public class Arm7FitTests
{
    static string Root=>Arm7Tests.Root;
    static readonly int[] Poses={0,1,2,3,4,5,10,12,6,7,9,11,13};
    public static void Set(BWearPreview p,int id,float t,float[] q)
    {
        var a=new float[20];var b=new float[20];
        H39Motion.Pose(id==13?11:0,a);H39Motion.Demonstration(id,b);
        float u=Mathf.SmoothStep(0,1,Mathf.Min(t,1-t)*2.5f);
        for(int j=0;j<20;j++)q[j]=Mathf.Lerp(a[j],b[j],u);
        p.Animate(0,0,0,q,Quaternion.identity);
        p.ShapeByPose(1,new[]{true,true,true},true,q,0);
    }
    [Test] public void SixFits()
    {
        using var tips=new StreamWriter(Path.Combine(Root,"tips.csv"));
        tips.WriteLine("side,size,pose,index,thumbIndexMm,thumbMiddleMm,thumbLittleMm,padCenterMm,cable0,cable1,cable2");
        using var log=new StreamWriter(Path.Combine(Root,"arm7-joints.csv"));
        using var summary=new StreamWriter(Path.Combine(Root,"poses.csv"));
        summary.WriteLine("side,size,pose,count,failedFrames,peakCableDeltaMm,handMm,returnMm,peakStepUs");
        log.WriteLine("side,size,pose,i,finger,valid,reason,inputDeg,lengthErrMm,closureMm,axisDeg,slideMm,padDeg,spreadDeg,mcpDeg,ipDeg,cableMm");
        var q=new float[20];int failed=0;
        foreach(bool left in new[]{false,true})for(int size=0;size<3;size++){
            string tag=(left?"L":"R")+","+"SML"[size];
            using var p=new BWearPreview(left,0,size,true);p.FineHand(true);
            var m=p.Linkage;m.Detail=true;
            foreach(int id in Poses){
                int invalid=0;float max=0,step=0;Vector3 start=default;float length=0;
                var watch=new System.Diagnostics.Stopwatch();
                for(int i=0;i<=100;i++){
                    Set(p,id,i/100f,q);
                    watch.Restart();m.Update(5);watch.Stop();
                    step=Mathf.Max(step,(float)watch.Elapsed.TotalMilliseconds*1000);
                    if(i==0){start=m.Fingers[1,3].position;length=1000*Vector3.Distance(start,m.Palm.position);}
                    if(m.Fault!="")invalid++;
                    float Distance(int f)=>Vector3.Distance(m.Fingers[f,3].position,m.Fingers[4,3].position)*1000;
                    float PadMm(){
                        int target=id==7?1:0;
                        Vector3 Pad(int f)=>Vector3.Lerp(m.Fingers[f,2].position,m.Fingers[f,3].position,id==9&&f==0?.25f:.82f);
                        return 1000*Vector3.Distance(Pad(4),Pad(target));
                    }
                    tips.WriteLine(Invariant($"{tag},{id},{i},{Distance(0):R},{Distance(1):R},{Distance(3):R},{PadMm():R},{m.CableMm[0]:R},{m.CableMm[1]:R},{m.CableMm[2]:R}"));
                    foreach(float d in m.CableTravelMm)max=Mathf.Max(max,Mathf.Abs(d));
                    for(int j=0;j<4;j++){
                        var ch=m.Chains[j];float axis=0;
                        if(ch.Valid){
                            var pin=m.Items["D"+j+" P0"].transform.forward;
                            foreach(var part in ch.Ids){
                                var dir=m.Items["H39_"+part.ToString("00")].transform.right;
                                axis=Mathf.Max(axis,Vector3.Angle(pin,dir));
                            }
                        }
                        log.WriteLine(Invariant($"{tag},{id},{i},{j},{ch.Valid},{ch.Fault},{ch.Angle:R},{ch.LengthError:R},{ch.HoleError:R},{axis:R},{ch.Stroke:R},{ch.Residual:R},{m.ThumbSpread:R},{m.ThumbMcp:R},{m.ThumbFlex:R},{m.CableMm[0]:R}"));
                    }
                    if(Environment.GetEnvironmentVariable("ARM7_MESH")=="1"&&(i==20||i==50||i==0&&id==0)){
                        p.Prop=id==11?2:0;
                        H39DeliveryTests.Geometry(p,$"{tag.Replace(",","")}-{id:D2}-{i:D3}");
                    }
                    m.Clear();
                }
                float drift=1000*Vector3.Distance(start,m.Fingers[1,3].position);
                summary.WriteLine(Invariant($"{tag},{id},101,{invalid},{max:R},{length:R},{drift:R},{step:R}"));failed+=invalid;
            }
        }
        Assert.Zero(failed,"unsupported closure or slide");
    }
    [Test] public void Wear551()
    {
        using var p=new BWearPreview(playerFit:true);
        using var log=new StreamWriter(Path.Combine(Root,"wear551.csv"));
        log.WriteLine("ms,pads,holdId,outcome,oldBoneDeltaMm,newBoneDeltaMm,oldGapMm,newClosureMm,valid");
        var path=BStudy.Example(0).paths[2];Assert.AreEqual(551,path.Count);
        var mesh=new Mesh();
        try{
            foreach(var t in path){
                p.Pose(t.q,t.wrist);var before=p.BoneState();Assert.Greater(before.Length,20);
                float Error()=>p.BoneState().Zip(before,(a,b)=>1000*Vector3.Distance(a.GetColumn(3),b.GetColumn(3))).Max();
                p.Render(1,false,false);float old=Error();var gap=p.BoxGapMm(mesh);
                p.Linkage.Update(5);float next=Error();
                log.WriteLine(Invariant($"{t.ms},{t.pads},{t.holdId},{t.fault},{old:R},{next:R},{gap:R},{p.Linkage.Chains.Max(x=>x.HoleError):R},{p.Linkage.Fault==""}"));
                Assert.Zero(old+next);p.Linkage.Clear();
            }
        }finally{BWearPreview.Release(mesh);}
        Assert.True(path.Last().complete);
    }
    [Test] public void Inspection()
    {
        using var p=new BWearPreview(playerFit:true);p.Sample(0);
        foreach(int station in new[]{0,1,2,3,8,9}){
            p.Station=station;
            foreach(int mode in new[]{0,1,5}){
                p.Render(mode,false);H39Tests.Photo(p,$"view-{station}-{mode}");
            }
        }
        var m=p.Linkage;m.ShowRuler=true;
        p.Render(5,false);H39Tests.Photo(p,"ruler");
        var pos=m.Items["H39_03"].transform.position;
        float mm=0;
        for(int i=0;i<10;i++)mm+=m.Items["10mm "+i].transform.lossyScale.z*1000;
        File.WriteAllText(Path.Combine(Root,"ruler.txt"),mm.ToString("R"));
        Assert.Less(Mathf.Abs(mm-100),.1f);
        p.Exploded=true;p.OnlyStock=true;p.Render(5,false);H39Tests.Photo(p,"exploded");
        Assert.Greater(Vector3.Distance(pos,m.Items["H39_03"].transform.position),.01f);
        p.Exploded=p.OnlyStock=false;p.Render(5,false);
        Assert.Less(Vector3.Distance(pos,m.Items["H39_03"].transform.position),1e-6);
    }
    [Test] public void ReimportRetainsPivotsMaterialsAndReferences()
    {
        const string folder="Assets/VirtualHand/Experiments/R6/";
        var paths=new[]{"Arm7Review.prefab","Resources/H39Fit.bytes","Resources/H39L0.bytes",
            "Resources/H39L1.bytes","Resources/H39L2.bytes","Resources/BWearStudio.shader","Resources/BWearRig.asset"};
        var ids=paths.Select(x=>UnityEditor.AssetDatabase.AssetPathToGUID(folder+x)).ToArray();
        Assert.True(ids.All(x=>!string.IsNullOrWhiteSpace(x)));
        using var file=new StreamWriter(Path.Combine(Root,"reimport.csv"));
        file.WriteLine("pass,resource,guid,activeObjects");
        string[] original=null;
        for(int step=0;step<3;step++){
            if(step>0)foreach(var path in paths)
                UnityEditor.AssetDatabase.ImportAsset(folder+path,UnityEditor.ImportAssetOptions.ForceUpdate);
            var prefab=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(folder+paths[0]);
            Assert.IsNotNull(prefab.GetComponent<Arm7Desk>());
            using var p=new BWearPreview(playerFit:true);
            p.Sample(0);p.Linkage.Detail=true;p.Linkage.Update(5,false,true);
            var active=p.Linkage.Items.Where(x=>x.Value.enabled).OrderBy(x=>x.Key).ToArray();
            Assert.Greater(active.Length,100);
            var current=active.Select(x=>x.Key+" "+x.Value.transform.localToWorldMatrix.ToString("F6")+" "+
                x.Value.sharedMaterial.shader.name+" "+x.Value.sharedMaterial.color.ToString("F4")).ToArray();
            if(step==0)original=current;else CollectionAssert.AreEqual(original,current);
            for(int i=0;i<paths.Length;i++){
                Assert.AreEqual(ids[i],UnityEditor.AssetDatabase.AssetPathToGUID(folder+paths[i]));
                file.WriteLine($"{step},{paths[i]},{ids[i]},{current.Length}");
            }
        }
    }
}
