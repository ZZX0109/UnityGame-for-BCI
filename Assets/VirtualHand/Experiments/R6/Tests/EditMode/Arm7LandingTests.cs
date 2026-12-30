using System;
using System.Linq;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;

public class Arm7LandingTests
{
    [Test] public void AnticipateOutwardRiskOnly()
    {
        var model=new AdaptiveV2();
        var desired=new Vector3(.015f,0,0);
        var gap=new Vector3(.0069f,0,0);
        model.Begin(100,6,31,true,false,false,.0029f,gap,desired,desired,Vector3.zero);
        model.Next(0,0,.018f,.018f,0,desired.x,true,out float active,out float aid);
        Assert.Less(active,desired.x);
        Assert.GreaterOrEqual(active,0);
        Assert.IsTrue(model.Limited);
        Assert.LessOrEqual(active+aid,AdaptiveV2.Budget);
        model.Begin(110,6,31,true,true,false,.0039f,gap,desired,desired,Vector3.zero);
        model.Next(0,0,.018f,.018f,0,desired.x,true,out active,out aid);
        Assert.AreEqual(desired.x,active);Assert.AreEqual(0,aid);Assert.IsFalse(model.Limited);
    }
    [Test] public void PreserveIntentionalReleases()
    {
        foreach(int when in new[]{1600,1900,2340,3190,3340}){
            var doc=JsonUtility.FromJson<DualPanel.Snapshot>(Encoding.UTF8.GetString(BWearSample.Capture()));
            foreach(var row in doc.recorded.Where(r=>r.ms>=when))row.command="OPEN";
            var run=ArmTrials.Run(Encoding.UTF8.GetBytes(JsonUtility.ToJson(doc)),.55f,"normal",0,0);
            Assert.AreEqual("early_release",run.scores[3].outcome);
            var end=run.paths[3].Last();
            Assert.IsTrue(end.open&&end.aid.sqrMagnitude==0&&end.assist.All(x=>x==0));
            Assert.IsFalse(end.complete);
        }
    }
    [Test] public void DumpBilateralBones()
    {
        using var log=new StreamWriter(Path.Combine(Arm7Tests.Root,"opposition.csv"));
        log.WriteLine("side,pose,finger,bone,path,x,y,z");
        foreach(bool left in new[]{false,true}){
            using var p=new BWearPreview(left,0,1,true);
            var m=p.Linkage;
            foreach(int id in new[]{0,8}){
                var q=new float[20];H39Motion.Demonstration(id,q);
                p.Animate(0,0,0,q,Quaternion.identity);
                for(int f=0;f<5;f++)for(int j=-2;j<4;j++){
                    var b=j==-2?m.Fingers[f,0].parent.parent:j==-1?m.Fingers[f,0].parent:m.Fingers[f,j];
                    var v=Quaternion.Inverse(m.Frame)*(b.position-m.Palm.position)*1000;
                    log.WriteLine(FormattableString.Invariant($"{left},{id},{f},{j},{b.name},{v.x:R},{v.y:R},{v.z:R}"));
                }
            }
        }
    }
}