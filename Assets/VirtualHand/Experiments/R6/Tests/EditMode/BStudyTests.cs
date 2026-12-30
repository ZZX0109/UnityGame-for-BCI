using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using Neuralife.Integration;
using UnityEngine;
using NUnit.Framework;

public class BStudyTests
{
    static string Output=>Environment.GetEnvironmentVariable("B_WEAR_OUT");
    static void Write(string file,string text)
    {
        if(!string.IsNullOrEmpty(Output))File.WriteAllText(Path.Combine(Output,file),text);
    }
    [Test] public void FourCasesWithTwoAdditionalInterruptions()
    {
        var rows=new List<string>{"case,session,input_sha256,fit_sha256,side,stepMs,strength,dwellMs,method,firstChange,enter,exit,assistMs,limitMs,interventionMs,peakWristMm,peakJoint,lostFrames,lossOutsideOpen,lastFrame,complete,outcome"};
        for(int i=0;i<BStudy.Examples.Length;i++)
        {
            var run=BStudy.Example(i);
            if(i==0||i==2)Write("case"+i+".input.json",System.Text.Encoding.UTF8.GetString(run.Input));
            for(int k=0;k<3;k++)
            {
                var m=run.measures[k];var path=run.paths[k];
                int first=BStudy.First(run.paths[0],path);
                rows.Add(FormattableString.Invariant($"{i},{run.Session},{run.Hash},{run.FitHash},R,10,{run.Strength},{run.Dwell},{k},{first},{m.enter},{m.exit},{m.totalMs},{m.limitMs},{m.interventionMs},{m.peakMm:F4},{m.peakChannel:F5},{m.losses},{path.Count(t=>t.lost!=0&&!t.open)},{path.Last().ms/10},{m.complete},{m.outcome}"));
                Write($"case{i}-policy{k}.ndjson",string.Join("\n",path.Select(t=>JsonUtility.ToJson(t))));
            }
        }
        Write("metrics.csv",string.Join("\n",rows)+"\n");
    }
    [Test] public void OldPoliciesReproduceExactlyAndNeverReadBackAssistance()
    {
        var study=BStudy.Example(0);
        var pair=BCup.Compare(study.Input,study.Profile,study.Strength,"control");
        string Dump(List<BCup.Tick> trace)=>string.Join("\n",trace.Select(t=>JsonUtility.ToJson(t)));
        Assert.AreEqual(Dump(pair.none),Dump(study.paths[0]));
        Assert.AreEqual(Dump(pair.need),Dump(study.paths[1]));
        string frozen=JsonUtility.ToJson(pair);
        var manual=BStudy.FromVerified(pair,study.Input,60);
        Assert.AreEqual(frozen,JsonUtility.ToJson(pair));
        Assert.AreEqual(Dump(study.paths[2]),Dump(manual.paths[2]));
        Assert.Throws<InvalidDataException>(()=>BStudy.FromVerified(pair,new byte[]{1},60));
        Assert.IsTrue(study.measures[2].complete);
        Assert.LessOrEqual(study.measures[2].totalMs,study.measures[1].totalMs);
    }
    [TestCase(2,"early_release")][TestCase(3,"timeout")][TestCase(4,"tracking_lost")][TestCase(5,"side")]
    public void RejectInvalidBeforeNextCommand(int sample,string reason)
    {
        var study=BStudy.Example(sample);
        var trace=study.paths[2];var terminal=trace.Last();
        Assert.AreEqual(reason,terminal.fault);Assert.False(terminal.complete);
        Assert.Zero(terminal.aid.sqrMagnitude);Assert.True(terminal.assist.All(v=>v==0));
        if(sample==2){Assert.IsTrue(terminal.open);return;}
        Assert.AreEqual(sample==3?2330:2340,terminal.ms);
        Assert.AreEqual(0,terminal.request.Length);
        Assert.AreEqual(trace[trace.Count-2].item,terminal.item);
        Assert.AreEqual(trace[trace.Count-2].hand,terminal.hand);
    }
    [Test] public void SensitivityOverDistinctStrengthsAndDelays()
    {
        var rows=new List<string>{"strength,dwellMs,scenario,method,enter,exit,totalMs,limitMs,interventionMs,maxErrorMm,padLossOutsideOpen,complete,result"};
        foreach(float s in new[]{.15f,.25f,.40f,.55f,.70f,.85f})
        foreach(int delay in new[]{30,40,60,90,120})
        for(int i=0;i<2;i++)
        {
            var d=BStudy.Example(i,delay,s);
            for(int k=0;k<3;k++)
            {
                var m=d.measures[k];int loss=d.paths[k].Count(t=>t.lost!=0&&!t.open);
                rows.Add(FormattableString.Invariant($"{s},{delay},{i},{k},{m.enter},{m.exit},{m.totalMs},{m.limitMs},{m.interventionMs},{m.peakMm:F4},{loss},{m.complete},{m.outcome}"));
                if(k==2)Assert.IsTrue(d.paths[k].All(t=>!t.open||(t.aid==Vector3.zero&&t.assist.All(v=>v==0))));
            }
        }
        Write("sensitivity.csv",string.Join("\n",rows)+"\n");
    }
    [Test] public void FrozenValidationSetAndBoundedRecovery()
    {
        var rows=new List<string>{"strength,scenario,method,enter,exit,assistMs,limitMs,interventionMs,maxErrorMm,padLossOutsideOpen,complete,result"};
        foreach(float s in new[]{.22f,.32f,.48f,.62f,.78f,.95f})
        for(int i=0;i<2;i++)
        {
            var d=BStudy.Example(i,60,s);
            for(int k=0;k<3;k++)
            {
                var m=d.measures[k];int loss=d.paths[k].Count(t=>t.lost!=0&&!t.open);
                rows.Add(FormattableString.Invariant($"{s},{i},{k},{m.enter},{m.exit},{m.totalMs},{m.limitMs},{m.interventionMs},{m.peakMm:F4},{loss},{m.complete},{m.outcome}"));
                foreach(var t in d.paths[k].Where(t=>t.reason=="recovery_limit"))
                {
                    Assert.AreEqual(2,k);Assert.IsFalse(t.open);
                    for(int axis=0;axis<3;axis++)
                        if(Mathf.Abs(t.active[axis])<=.16f/18+1e-7f)
                            Assert.LessOrEqual(Mathf.Abs(t.active[axis]+t.aid[axis]),.16f/18+1e-7f);
                }
            }
        }
        Write("validation.csv",string.Join("\n",rows)+"\n");
    }
    [Test] public void NoForcedOutcomeWhenStrengthOrTrackingIsMissing()
    {
        var run=BStudy.Example(0,60,0);
        Assert.IsFalse(run.measures[2].complete);
        Assert.Zero(run.measures[2].interventionMs);
        var weak=BStudy.Example(4,60,.15f);
        Assert.Greater(weak.measures[2].interventionMs,0);
        Assert.AreEqual("tracking_lost",weak.paths[2].Last().fault);
        Assert.AreEqual(0,weak.paths[2].Last().request.Length);
        Assert.IsFalse(weak.measures[2].complete);
    }
    [Test] public void AlternateSamplingIntervalAndHeldOutStrengths()
    {
        var rows=new List<string>{"strength,scenario,method,inputSha256,intervalMs,enter,exit,assistMs,limitMs,interventionMs,maxErrorMm,padLossOutsideOpen,complete,result"};
        for(int n=18;n<=98;n+=5)
        for(int i=0;i<2;i++)
        {
            float strength=n/100f;
            var d=BStudy.Example(i,60,strength,20);
            Assert.IsTrue(d.paths.All(p=>p.Count>0&&p.Count<=551));
            for(int k=0;k<3;k++)
            {
                var m=d.measures[k];int loss=d.paths[k].Count(t=>t.lost!=0&&!t.open);
                rows.Add(FormattableString.Invariant($"{strength},{i},{k},{d.Hash},20,{m.enter},{m.exit},{m.totalMs},{m.limitMs},{m.interventionMs},{m.peakMm:F4},{loss},{m.complete},{m.outcome}"));
                Assert.IsTrue(d.paths[k].All(t=>t.sourceMs<=t.ms&&t.ms-t.sourceMs<20));
            }
        }
        Write("heldout20.csv",string.Join("\n",rows)+"\n");
    }
    [Test] public void IndependentCadencesAndStopBoundaries()
    {
        var rows=new List<string>{"sampleMs,strength,scenario,method,inputSha256,fitSha256,enter,exit,assistMs,limitMs,interventionMs,maxErrorMm,peakFrame,padLossOutsideOpen,complete,result"};
        foreach(int cadence in new[]{10,50})
        foreach(float s in new[]{.20f,.30f,.39f,.47f,.50f,.56f,.66f,.76f,.86f,.97f})
        for(int i=0;i<2;i++)
        {
            var d=BStudy.Example(i,60,s,cadence);
            for(int k=0;k<3;k++)
            {
                var m=d.measures[k];var path=d.paths[k];
                if(s==.97f&&cadence==50&&i==0)
                    Write($"coarse-policy{k}.ndjson",string.Join("\n",path.Select(t=>JsonUtility.ToJson(t))));
                int loss=path.Count(t=>t.lost!=0&&!t.open);
                int peak=path.OrderByDescending(t=>(t.goal-t.hand).sqrMagnitude).First().ms/10;
                rows.Add(FormattableString.Invariant($"{cadence},{s},{i},{k},{d.Hash},{d.FitHash},{m.enter},{m.exit},{m.totalMs},{m.limitMs},{m.interventionMs},{m.peakMm:F4},{peak},{loss},{m.complete},{m.outcome}"));
                Assert.That(path.All(t=>t.sourceMs<=t.ms&&t.ms-t.sourceMs<cadence));
                if(k!=2)continue;
                foreach(var t in path)
                {
                    if(t.open)Assert.That(t.aid==Vector3.zero&&t.assist.All(a=>a==0));
                    for(int axis=0;axis<3;axis++)
                        Assert.LessOrEqual(Mathf.Abs(t.aid[axis]),Mathf.Max(0,.16f/18-Mathf.Abs(t.active[axis]))+1e-7f);
                }
            }
        }
        Write("cadences.csv",string.Join("\n",rows)+"\n");
        foreach(int cadence in new[]{10,50})
        {
            var study=BStudy.Example(3,60,.20f,cadence);
            var path=study.paths[2];
            var stop=path.Last();
            Assert.AreEqual("timeout",stop.fault);
            Assert.AreEqual(260,stop.ms-stop.sourceMs);
            Assert.Zero(stop.request.Length);
            Assert.Zero(stop.aid.sqrMagnitude);
            Assert.That(stop.assist.All(a=>a==0));
        }
    }
    [TestCase(0)][TestCase(1)]
    public void DescentDoesNotOverrideVoluntaryRelease(int scenario)
    {
        var d=BStudy.Example(scenario,60,.48f);
        var candidate=d.paths[2];
        Assert.True(d.measures[2].complete);
        Assert.True(candidate.Any(t=>t.phase==7&&t.aid.y<0));
        Assert.IsTrue(candidate.Where(t=>t.open).All(t=>t.aid==Vector3.zero&&t.assist.All(a=>a==0)));
    }
    [Test] public void LagNeedsDwellAndSelfRecoveryReducesAssistance()
    {
        var study=BStudy.Example(1);
        var m=study.measures[2];
        Assert.GreaterOrEqual(m.enter,BStudy.StallFrom/10+study.Dwell/10-1);
        Assert.GreaterOrEqual(m.exit,BStudy.StallTo/10);
        Assert.Less(m.exit,BStudy.StallTo/10+15);
        Assert.Less(m.peakMm,study.measures[0].peakMm);
        var later=BStudy.Example(1,120);
        Assert.Greater(later.measures[2].enter,m.enter);
        foreach(var t in study.paths[2])
        {
            for(int j=0;j<3;j++)Assert.LessOrEqual(Mathf.Abs(t.aid[j]),Mathf.Max(0,.16f/18-Mathf.Abs(t.active[j]))+1e-7f);
            if(t.open){Assert.Zero(t.aid.sqrMagnitude);Assert.IsTrue(t.assist.All(a=>a==0));}
        }
    }
    [Test] public void UnseenStrengthsAcrossAllFourCadences()
    {
        var rows=new List<string>{"sampleMs,strength,scenario,method,inputSha256,fitSha256,enter,exit,assistMs,limitMs,interventionMs,maxErrorMm,padLossOutsideOpen,complete,result"};
        foreach(int cadence in new[]{10,20,25,50})
        foreach(float s in new[]{.195f,.285f,.375f,.465f,.555f,.645f,.735f,.825f,.915f,.995f})
        for(int i=0;i<2;i++)
        {
            var d=BStudy.Example(i,60,s,cadence);
            for(int k=0;k<3;k++)
            {
                var m=d.measures[k];var path=d.paths[k];
                int loss=path.Count(t=>t.lost!=0&&!t.open);
                rows.Add(FormattableString.Invariant($"{cadence},{s},{i},{k},{d.Hash},{d.FitHash},{m.enter},{m.exit},{m.totalMs},{m.limitMs},{m.interventionMs},{m.peakMm:F4},{loss},{m.complete},{m.outcome}"));
                if(k!=2)continue;
                Assert.True(path.All(t=>!t.open||(t.aid==Vector3.zero&&t.assist.All(a=>a==0)&&t.reason!="recovery_limit")));
                Assert.That(path.Last().complete,Is.EqualTo(m.complete));
                if(m.complete)Assert.True(path.Last().released&&path.Last().table&&path.Last().settled>=400);
            }
        }
        Write("holdout.csv",string.Join("\n",rows)+"\n");
    }
    [Test] public void CoarseInputGuardOnlySlowsOutwardMotionUnderSupport()
    {
        var c=new BProgressAid(60);
        c.Begin(7,31,true,false,false,.0034f,Vector3.right);
        Assert.False(c.LimitRecovery(0,.015f));
        c.Begin(7,31,true,false,false,.0036f,Vector3.right);
        Assert.True(c.LimitRecovery(0,.015f));
        Assert.False(c.LimitRecovery(0,-.015f));
        Assert.False(c.LimitRecovery(1,.015f));
        Assert.False(c.LimitRecovery(0,.005f));
        c.Begin(7,31,true,true,false,.0036f,Vector3.right);
        Assert.False(c.LimitRecovery(0,.015f));
        c.Begin(7,7,true,false,false,.0036f,Vector3.right);
        Assert.False(c.LimitRecovery(0,.015f));
        var run=BStudy.Example(0,60,.97f,50);
        Assert.AreEqual("lost_support",run.measures[0].outcome);
        Assert.AreEqual("lost_support",run.measures[1].outcome);
        Assert.Zero(run.measures[2].totalMs);
        Assert.Greater(run.measures[2].limitMs,0);
        Assert.True(run.measures[2].complete);
    }
    [Test] public void StationaryWristRequiresSupportDwellAndEntryError()
    {
        var c=new BProgressAid(60);
        c.Begin(6,15,true,false,false);
        for(int i=0;i<20;i++)Assert.Zero(c.Gain(0,.001f,.001f,0,true));
        Assert.Zero(c.Gain(0,.0005f,.001f,0,true));
        for(int i=0;i<5;i++)Assert.Zero(c.Gain(0,.003f,.003f,0,true));
        Assert.AreEqual(.055f,c.Gain(0,.003f,.003f,0,true),1e-6);
        Assert.AreEqual(.165f,c.Gain(0,.003f,.003f,0,true),1e-6);
        for(int i=0;i<20;i++)Assert.LessOrEqual(c.Gain(0,.003f,.003f,0,true),.55f);
        Assert.Zero(c.Gain(0,-.003f,.003f,0,true));
        Assert.Zero(c.Gain(0,-.003f,-.003f,0,true));
    }
    [Test] public void SupportAndVoluntaryOpenOverrideAnActiveRamp()
    {
        var c=new BProgressAid(60);
        c.Begin(6,15,true,false,false);
        for(int i=0;i<5;i++)Assert.Zero(c.Gain(0,.02f,.02f,0,true));
        Assert.AreEqual(.055f,c.Gain(0,.02f,.02f,0,true),1e-6);
        c.Begin(6,7,true,false,false);
        Assert.Zero(c.Gain(0,.02f,.02f,0,true));
        c.Begin(6,15,true,false,false);
        for(int i=0;i<10;i++)c.Gain(0,.02f,.02f,0,true);
        c.Begin(6,15,true,true,false);
        Assert.Zero(c.Gain(0,.02f,.02f,0,true));
        Assert.Throws<ArgumentOutOfRangeException>(()=>new BProgressAid(15));
    }
}
