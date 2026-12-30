using System;
using System.IO;
using System.Linq;
using UnityEngine;
using NUnit.Framework;
using Neuralife.Integration;

public class Arm7ArmTests
{
    static string Root=>Arm7Tests.Root;
    [TestCase(0)][TestCase(1)][TestCase(2)] public void ShoulderToHand(int size)
    {
        string suffix=size==1?"":size==0?"-S":"-L";
        using var log=new StreamWriter(Path.Combine(Root,"mount-error"+suffix+".csv"));
        using var budget=new StreamWriter(Path.Combine(Root,"render-cost"+suffix+".csv"));
        budget.WriteLine("side,level,triangles,renderers,materials");
        log.WriteLine("side,i,shoulderMm,elbowMm,wristMm,axisDot,upperMm,foreMm,FKupperDeg,FKforeDeg,railMm,fault");
        var q=new float[20];
        foreach(string side in new[]{"left","right"}){
            var run=Arm7Run.Solve(side);
            for(int lod=2;lod>=0;lod--){
                using var p=new BWearPreview(side=="left",lod,size,true);
                p.Linkage.Detail=true;
                var m=p.Linkage;Vector3 prev=default;
                foreach(var f in run.Rows){
                    H39Motion.Pose(11,q);
                    p.ReplayArm(f,q);
                    p.Station=4;
                    var before=p.BoneState();
                    m.Update(5,false,true);
                    if(f.index==0)budget.WriteLine($"{side},{lod},{m.Triangles},{m.Draws},{m.Items.Values.Where(x=>x.enabled).Select(x=>x.sharedMaterial).Distinct().Count()}");
                    if(lod>0)break;
                    var s=m.Upper.position;var e=m.Fore.position;var w=p.Wrist.position;
                    float Error(string name,Vector3 refPoint)=>1000*Vector3.Distance(m.Items["A39 "+name].transform.position,refPoint);
                    float a=Error("proximal",s+m.ElbowAxis*.086f),b=Error("flexion",e+m.ElbowAxis*.068f);
                    float c=Error("palm",m.Centre+m.Frame*new Vector3(0,.007f,-.036f));
                    float dot=f.index==0?1:Vector3.Dot(prev,m.ElbowAxis);prev=m.ElbowAxis;
                    float up=Vector3.Angle(e-s,Arm7Export.Unity(f.Joint(1)));
                    float low=Vector3.Angle(w-e,Arm7Export.Unity(f.Joint(2)-f.Joint(1)));
                    log.WriteLine(FormattableString.Invariant($"{side},{f.index},{a:R},{b:R},{c:R},{dot:R},{(e-s).magnitude*1000:R},{(w-e).magnitude*1000:R},{up:R},{low:R},{m.RailStroke:R},{m.Fault}"));
                    if(f.index%50==0){
                        p.Render(7,false);H39Tests.Photo(p,side+suffix+"-arm-"+f.index);
                        p.Groups=f;p.Render(7,false);H39Tests.Photo(p,side+suffix+"-groups-"+f.index);p.Groups=null;
                        p.Station=6;p.Render(8,true);
                        Assert.Less(Error("palm",m.WristPort),.01f);
                    }
                    CollectionAssert.AreEqual(before,p.BoneState());
                    Assert.Greater(dot,.8f);Assert.Less(Mathf.Max(a,b,c),2);Assert.Less(Mathf.Max(up,low),.1f);
                    Assert.IsEmpty(m.Fault);
                    m.Clear();
                }
            }
        }
    }
}
