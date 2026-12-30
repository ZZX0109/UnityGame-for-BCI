using System.IO;
using System.Linq;
using UnityEngine;
using Neuralife.Integration;
using NUnit.Framework;
public class Arm7ProtectionTests
{
    [Test] public void VerifiedInputOnly()
    {
        var raw=BWearSample.Capture();
        var pair=BCup.Compare(raw,new BFit{subject="replay"},.55f,"local");
        var run=ArmTrials.Verified(pair,raw);
        Assert.AreEqual(551,run.paths[3].Count);Assert.AreEqual(pair.sha256,run.Hash);
        Assert.AreEqual(0,BStudy.First(pair.none,run.paths[0])<0?0:1);
        raw[0]^=1;Assert.Throws<InvalidDataException>(()=>ArmTrials.Verified(pair,raw));
    }
    [Test] public void OpenAndReverse()
    {
        using var report=new StreamWriter(Path.Combine(Arm7Tests.Root,"release.csv"));
        report.WriteLine("requestedMs,firstInputMs,observedMs,phase,held,aid,limit,outcome,activeReverse");
        foreach(int trigger in new[]{150,750,950,1250,1600,2250,2870,3380,3870,4400}){
            var d=JsonUtility.FromJson<DualPanel.Snapshot>(System.Text.Encoding.UTF8.GetString(BWearSample.Capture()));
            foreach(var x in d.recorded.Where(x=>x.ms>=trigger)){x.command="OPEN";BHandRig.Gesture(0,x.controls);}
            var run=ArmTrials.Run(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(d)),.35f,"normal",0,0);
            var first=d.recorded.First(x=>x.ms>=trigger).ms;
            var t=run.paths[3].First(x=>x.ms>=first);
            Assert.AreEqual(first,t.sourceMs);Assert.Less(t.ms-first,10);
            var v=new AdaptiveV2();
            v.Begin(300,6,31,true,false,false,.0036f,Vector3.right*.007f,Vector3.right*.03f,Vector3.zero,Vector3.zero);
            v.Next(0,.05f,.01f,.03f,0,-.02f,true,out float active,out float aid);
            Assert.Zero(aid);Assert.AreEqual(-.02f,active);Assert.IsFalse(v.Limited);
            Assert.IsTrue(t.open&&t.aid==Vector3.zero&&t.assist.All(x=>x==0)&&t.reason!="recovery_limit");
            report.WriteLine($"{trigger},{first},{t.ms},{t.phase},{t.held},{t.aid.magnitude},{t.reason},{run.scores[3].outcome},{active}");
        }
    }
}
