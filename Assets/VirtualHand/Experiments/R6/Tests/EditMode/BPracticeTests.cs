using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Neuralife.Integration;
using UnityEngine;

public sealed class BPracticeTests
{
    static float[] Pose(float x){
        var q=new float[20];
        for(int i=0;i<20;i+=4){
            q[i]=x;q[i+1]=.8f*x;q[i+2]=.76f*x;q[i+3]=i==0?.5f-.15f*x:.5f;
        }
        return q;
    }
    static DualPanel.Snapshot Fixture(){
        var doc=new DualPanel.Snapshot{session="synthetic-17",revision="fixture",sealedPath=true};
        float Ease(int t,int a,int b)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        for(int t=0;t<=5500;t+=25){
            float x=-.07f*(1-Ease(t,0,600))+.096f*Ease(t,2150,2800)+.064f*Ease(t,4750,5400);
            float y=.05f*(1-Ease(t,0,600))+.065f*(Ease(t,1400,1900)-Ease(t,3100,3650))+.06f*Ease(t,4750,5400);
            float z=.03f*(1-Ease(t,0,600))+.02f*Ease(t,4750,5400);
            float curl=.79f*(Ease(t,600,925)-Ease(t,4100,4400));
            doc.recorded.Add(new DualPanel.InputRow{seq=t/25,ms=t,wrist=new[]{x,y,z},controls=Pose(curl),
                command=t<=600||t>=4100?"OPEN":"CLOSE"});
        }
        return doc;
    }
    static byte[] Bytes(DualPanel.Snapshot s)=>Encoding.UTF8.GetBytes(JsonUtility.ToJson(s));
    [Test] public void SameInputAndNoLookahead(){
        var raw=Bytes(Fixture());var m=new BFit{subject="fixture"};
        var pair=BCup.Compare(raw,m,.55f,"test");
        Assert.AreEqual(BCup.Digest(raw),pair.sha256);
        Assert.Greater(pair.first,0);
        Assert.AreEqual(JsonUtility.ToJson(pair),JsonUtility.ToJson(BCup.Compare(raw,m,.55f,"test")));
        foreach(var r in new[]{pair.none,pair.need}){
            var last=r.Last();
            Debug.Log($"B3 {last.ms} stage {last.phase} loss {last.lost} fault {last.fault} slip {last.slip} completed={last.complete}");
            Assert.IsTrue(r.All(t=>t.sourceMs<=t.ms && t.ms-t.sourceMs<25));
            Assert.IsTrue(r.Any(t=>t.held&&t.holdId==1));
            Assert.IsTrue(!last.complete||last.released&&last.table&&!last.held&&last.settled>=400);
        }
        Assert.IsTrue(pair.none.All(t=>t.aid.sqrMagnitude==0&&t.assist.All(x=>x==0)));
        Assert.IsTrue(pair.need.All(t=>!t.open||t.assist.All(x=>x==0)));
        Assert.IsTrue(pair.need.Last().complete,JsonUtility.ToJson(pair.need.Last()));
    }
    [Test] public void RejectSideGapStopAndInvalid(){
        foreach(var mut in new Action<DualPanel.Snapshot>[]{
            d=>d.stopped=true,d=>d.sealedPath=false,d=>d.missing=true,d=>d.recorded[1].side=1,
            d=>d.recorded[1].seq=2,d=>d.recorded[1].ms=251,d=>d.recorded[1].command="STOP",
            d=>d.recorded[1].rotation=new float[4]}){
            var d=Fixture();mut(d);
            Assert.Throws<InvalidDataException>(()=>BCup.Compare(Bytes(d),new BFit(),.55f,"test"));
        }
    }
    [Test] public void EarlyOpenCannotPass(){
        var d=Fixture();foreach(var row in d.recorded.Where(x=>x.ms>=2000)){
            row.command="OPEN";row.controls=Pose(0);
        }
        var trial=BCup.Compare(Bytes(d),new BFit(),.55f,"test").need.Last();
        Assert.AreEqual("early_release",trial.fault);Assert.IsFalse(trial.complete);
    }
    [Test] public void GeometryMatchesPythonAndFixedLengths(){
        var h=new BHandRig();var m=new BFit();
        h.Update(m,Pose(.79f),Vector3.zero,Quaternion.identity);
        var v=Quaternion.Inverse(BHandRig.Basis)*(h.human[10]-h.human[0]);
        Assert.Less(Vector3.Distance(v,new Vector3(-.031f,.07694f,-.06844f)),.00001f);
        var a=(Vector3[])h.human.Clone();
        m.shift=.003f;m.tilt=-.04f;m.height=0;
        h.Update(m,Pose(.79f),Vector3.zero,Quaternion.identity);
        CollectionAssert.AreEqual(a,h.human);Assert.Less(h.clearance,0);
        for(int j=0;j<20;j++){
            var c=Pose(.5f);
            BHandRig.Solve(m,c,a,false);
            c[j]+=.1f;BHandRig.Solve(m,c,h.human,false);
            int tip=BHandRig.Root[j/4]+3;
            Assert.Greater(Vector3.Distance(a[tip],h.human[tip]),1e-6f);
        }
        m.side=1;m.tilt=0;m.shift=0;m.height=.012f;
        h.Update(m,Pose(.79f),Vector3.zero,Quaternion.identity);
        Assert.AreEqual(.031f,(h.human[10]-h.human[0]).y,1e-6f);
    }
    [Test] public void ParallelAndCrossingCapsules(){
        Vector3 x=Vector3.right,y=Vector3.up;
        Assert.AreEqual(1,BHandRig.Distance(-x,x,y,y+x,out _,out _),1e-6f);
        Assert.AreEqual(0,BHandRig.Distance(-x,x,-y,y,out _,out _),1e-6f);
        Assert.AreEqual(2,BHandRig.Distance(x,x,-x,-x,out _,out _),1e-6f);
    }
    [Test] public void ReportRowAndThreeGloveHypotheses(){
        var m=new BFit();var c=Pose(.5f);
        BPractice.Configuration("right-L-link-open-+0--0.04",m,c);
        var rig=new BHandRig();rig.Update(m,c,Vector3.zero,Quaternion.identity);
        Assert.AreEqual(2,m.size);Assert.Less(rig.clearance,-.004f);
        BPractice.Configuration("left-S-tendon-extend_Index--3-+0.04",m,c);
        Assert.AreEqual(0,c[4]);Assert.AreEqual(1,m.side);
        foreach(int h in new[]{0,1,2}){
            BHandRig.Glove(Enumerable.Repeat(.42f,5).ToArray(),c,h,true);
            Assert.AreEqual(.42f,(c[0]+c[1]+c[2])/3,1e-5f);
        }
        Assert.Throws<ArgumentException>(()=>BHandRig.Glove(new float[4],c,0,false));
    }
    [Test] public void VerifySourceBeforeLoadingResults(){
        var raw=Bytes(Fixture());
        var saved=BCup.Compare(raw,new BFit(),.55f,"runtime",true);
        var check=JsonUtility.FromJson<BCup.Comparison>(JsonUtility.ToJson(saved));
        check.need[0].complete=true;
        var fresh=BCup.ReadVerified(check,raw);
        Assert.IsFalse(fresh.need[0].complete);
        Assert.AreEqual("none / need_observed",fresh.policies);
        Assert.AreEqual(saved.need.Count,fresh.need.Count);
        Assert.AreEqual(saved.first,fresh.first);
        Assert.Throws<InvalidDataException>(()=>BCup.ReadVerified(check,new byte[]{1,2,3}));
        check.sourceSession="wrong";
        Assert.Throws<InvalidDataException>(()=>BCup.ReadVerified(check,raw));
    }
    [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)]
    public void FaultCopiesCannotIssueOrScore(int mode){
        var raw=Bytes(Fixture());
        var original=BCup.Compare(raw,new BFit(),.55f,"runtime");
        var copy=BCup.ReadVerified(original,raw);
        int n=copy.need.FindIndex(t=>t.held&&t.item.y>.025f)+1;
        Assert.Greater(n,1);
        Assert.Throws<InvalidDataException>(()=>BCup.Interrupt(copy,0,mode));
        BCup.Interrupt(copy,n,mode);
        Assert.AreEqual(10*n,copy.failure);
        Assert.IsTrue(original.need.Last().complete);
        Assert.AreEqual("",original.need[n].fault);
        foreach(var trace in new[]{copy.need,copy.none}){
            Assert.IsTrue(trace.Skip(n).All(t=>!t.complete&&t.request.Length==0&&
                t.assist.All(v=>v==0)&&t.aid==Vector3.zero&&t.fault!=""));
        }
        if(mode==3){
            Assert.AreEqual(n+50,copy.need.Count);
            Assert.IsTrue(copy.need.Last().table);
            Assert.IsFalse(copy.need.Last().released);
        }
    }
    [Test] public void BrokenTimeStopsCaptureAndGuardRejectsBadConfiguration(){
        var panel=new DualPanel(0,"test");
        panel.BeginCapture();panel.Advance(float.NaN);panel.Seal();
        Assert.IsTrue(panel.State.stopped);
        Assert.IsFalse(panel.State.sealedPath);
        var m=new BFit();var q=Pose(.5f);
        Assert.Throws<ArgumentException>(()=>BPractice.Configuration("invalid",m,q));
        BPractice.Configuration("right-L-link-open-+0--0.04",m,q);
        Assert.AreEqual(2,m.size);
    }
}
