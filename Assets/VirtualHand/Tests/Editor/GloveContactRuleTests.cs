using System;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEngine;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;

public class GloveContactRuleTests
{
    const string F="evidence/GLM-GLOVE-REHAB/SecondPass/tests/fixtures/";
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    const SeatedHandSide R=SeatedHandSide.Right;
    static float N(string value)=>float.Parse(value,Inv);
    [Test] public void C01_C02_IndependentPaths()
    {
        foreach(string line in File.ReadLines(F+"poses.csv").Skip(1))
        {
            var c=line.Split(',');
            var raw=c.Skip(1).Take(5).Select(N).ToArray();
            float m=ExerciseSession.Mean(raw);
            Assert.AreEqual(N(c[6]),m,1e-6);
            var s=new ExerciseSession(new SessionInfo{hand=R});
            s.Accept(GloveFrame.Neutral(R,0,GloveProvenance.Preset,"desktop"));
            var f=GloveFrame.Neutral(R,.02,GloveProvenance.Preset,"desktop");f.Bend=raw;s.Accept(f);
            Assert.AreEqual(c[8]=="1",s.Stage==Phase.Hold);
            Assert.IsFalse(s.Support.Stable);
        }
    }
    [Test] public void C03_To_C07_RecordedSupport()
    {
        var cases=File.ReadLines(F+"contacts.csv").Skip(1).Select(s=>s.Split(',')).GroupBy(x=>x[0]);
        Assert.AreEqual(9,cases.Count());
        foreach(var trajectory in cases)
        {
            var gate=new ContactSupport();
            bool ever=false;
            foreach(var group in trajectory.GroupBy(a=>a[1]))
            {
                var pads=group.Select(r=>new PadContact{digit=int.Parse(r[3]),target=r[4],gap=N(r[5]),normal=new Vector3(N(r[6]),N(r[7]),N(r[8])).normalized,
                    valid=r[9]=="1",side=R,generation=1}).ToArray();
                gate.Observe(double.Parse(group.Key,Inv)*.001,pads,"A",1,R,false);
                ever|=gate.Stable;
            }
            Debug.Log($"VECTOR {trajectory.Key} stable={ever} reason={gate.Reason}");
            Assert.AreEqual(trajectory.Key=="stable",ever,trajectory.Key);
        }
    }
    static PadContact[] Pads(float gap,int gen=1)
    {
        return Enumerable.Range(0,6).Select(i=>new PadContact{digit=i,target="foam72",generation=gen,side=R,valid=true,
            gap=i>2?8:gap,normal=i==0?Vector3.right:i==1?Vector3.left:new Vector3(-.8f,.6f,0)}).ToArray();
    }
    [Test] public void C08_C09_ReleaseOnce()
    {
        var session=new ExerciseSession(new SessionInfo{hand=R,contact=true});
        int tick=0;
        void Feed(float gap,int times,int gen=1)
        {
            for(int j=0;j<times;j++)
            {
                var f=GloveFrame.Neutral(R,++tick*.02,GloveProvenance.Preset,"desktop");
                session.Sense(f,Pads(gap,gen),gap);session.Accept(f);
            }
        }
        Feed(.5f,60);Assert.AreEqual(Phase.Open,session.Stage);
        Feed(3,3);Feed(.6f,7);
        Assert.AreEqual(Phase.Hold,session.Stage);Assert.AreEqual(0,session.Done);
        Feed(1.2f,28);Feed(.7f,25);Assert.AreEqual(Phase.Release,session.Stage);
        Feed(1.5f,50);Assert.AreEqual(1,session.Done);
        Feed(.5f,30);Feed(.5f,65,2);Feed(3,5,2);Assert.AreEqual(1,session.Done);
        Feed(.5f,60,2);session.Break("disconnect");Feed(3,5,2);Assert.AreEqual(1,session.Done);
        Feed(.5f,4,2);Feed(4,8,2);Assert.AreEqual(1,session.Done);
        Feed(.5f,60,2);Feed(-4,1,2);Feed(4,2,2);Assert.AreEqual(1,session.Done);
    }
    [Test] public void PinchSameObjectOnly()
    {
        var gate=new ContactSupport();var pads=Pads(.2f);pads[2].gap=9;pads[1].normal=Vector3.right;
        gate.Observe(0,pads,"foam72",1,R,true);gate.Observe(.12,pads,"foam72",1,R,true);
        Assert.IsFalse(gate.Stable);
        pads[1].normal=Vector3.left;pads[1].target="different";gate.Observe(.14,pads,"foam72",1,R,true);
        Assert.IsFalse(gate.Stable);
        pads[1].target="foam72";gate.Observe(.18,pads,"foam72",1,R,true);gate.Observe(.3,pads,"foam72",1,R,true);
        Assert.IsTrue(gate.Stable);
        gate.Observe(.6,null,"foam72",1,R,true);Assert.IsFalse(gate.Stable);
    }
}