using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;

public class ArmCompareTests
{
    static string Root=>Arm7Tests.Root;
    static string F(double x)=>x.ToString("R",CultureInfo.InvariantCulture);
    static string Header=>"id,ms,strength,kind,method,hash,success,reason,enter,exit,assistMs,limitMs,unionMs,peak,rms,p95,commonPeak,commonRms,overshoot,loss,drop,release,completed,endMs,segments,channelPeak,traceHash";
    static double[] Errors(List<BCup.Tick> path)=>path.Where(t=>t.request.Length>0).Select(t=>(double)(1000*Vector3.Distance(t.hand,t.goal))).ToArray();
    static string Segments(List<BCup.Tick> path)
    {
        int start=-1;var text=new StringBuilder();
        foreach(var t in path){
            bool intervention=t.reason=="recovery_limit"||t.aid.sqrMagnitude>1e-16f||t.assist.Any(v=>Mathf.Abs(v)>1e-8f);
            if(intervention&&start<0)start=t.ms;
            if(start>=0&&!intervention){text.Append($"{start}-{t.ms}|");start=-1;}
        }
        if(start>=0)text.Append($"{start}-{path.Last().ms+10}");
        return text.ToString();
    }
    static void Record(StreamWriter file,string id,int dt,float strength,string kind,ArmTrials run,bool save)
    {
        int n=Math.Min(Errors(run.paths[2]).Length,Errors(run.paths[3]).Length);
        double Rms(double[] e)=>Math.Sqrt(e.Average(v=>v*v));
        for(int k=0;k<4;k++){
            var path=run.paths[k];var m=run.scores[k];var errors=Errors(path);var view=errors.Take(n).ToArray();
            var peaks=new float[20];float overshoot=0;
            for(int i=0;i<path.Count;i++){
                var t=path[i];if(t.request.Length==0)continue;
                for(int j=0;j<20;j++)peaks[j]=Math.Max(peaks[j],Math.Abs(t.request[j]-t.q[j]));
                if(i>0){var old=t.goal-path[i-1].hand;overshoot=Mathf.Max(overshoot,1000*Vector3.Dot(t.hand-t.goal,old.normalized));}
                if(k==3&&(t.open||t.released))Assert.IsTrue(t.aid==Vector3.zero&&t.assist.All(v=>v==0)&&t.reason!="recovery_limit");
            }
            string hash="";
            if(save||kind=="normal"||id.StartsWith("old")){
                byte[] bytes=Encoding.UTF8.GetBytes(string.Join("\n",path.Select(t=>JsonUtility.ToJson(t))));
                hash=BCup.Digest(bytes);
                if(save&&k>=2)File.WriteAllBytes(Path.Combine(Root,id+"-"+k+".ndjson"),bytes);
            }
            file.WriteLine(string.Join(",",new object[]{id,dt,F(strength),kind,ArmTrials.Policies[k],run.Hash,m.complete,m.outcome,
                m.enter,m.exit,m.totalMs,m.limitMs,m.interventionMs,F(errors.Max()),F(Rms(errors)),
                F(errors.OrderBy(x=>x).ElementAt((int)Math.Ceiling(errors.Length*.95)-1)),F(view.Max()),F(Rms(view)),F(overshoot),
                path.Count(t=>!t.open&&t.lost!=0),m.outcome=="lost_support",path.FindIndex(t=>t.held&&t.open),
                path.FindIndex(t=>t.complete),path.Last().ms,Segments(path),string.Join("|",peaks.Select(v=>F(v))),hash}));
        }
    }
    [Test] public void Historical()
    {
        using var file=new StreamWriter(Path.Combine(Root,"paired-80.csv"));file.WriteLine(Header);
        int count=0;
        foreach(int dt in new[]{10,20,25,50})
        foreach(float s in new[]{.195f,.285f,.375f,.465f,.555f,.645f,.735f,.825f,.915f,.995f})
        foreach(int i in new[]{0,1}){
            var study=BStudy.Example(i,60,s,dt);string kind=i==1?"pause":"normal";
            var run=ArmTrials.Run(study.Input,s,kind,2170,2480);
            for(int k=0;k<3;k++){
                Assert.AreEqual(study.paths[k].Count,run.paths[k].Count);
                for(int j=0;j<study.paths[k].Count;j++)
                    if(JsonUtility.ToJson(study.paths[k][j])!=JsonUtility.ToJson(run.paths[k][j]))Assert.Fail($"{dt}/{s}/{i}/{k}/{j}");
            }
            Record(file,"old"+count++,dt,s,kind,run,false);
        }
    }
    [Test] public void Frozen()
    {
        if(Environment.GetEnvironmentVariable("ARM7_SCORE")!="1")Assert.Ignore("Separate sealed holdout run");
        bool second=Environment.GetEnvironmentVariable("ARM7_BANK")=="2";
        string folder=Path.Combine(Environment.GetEnvironmentVariable("ARM7_HOME"),second?"Bank2":"Frozen");
        Assert.AreEqual(second?"92a56e3138d50cf11827c0f549804afd13c290bd8a7dd0aec5f219094cb31eaa":"5bfb908e19a8302965280ea18649cae6803ce80478b7b109c6e03748e95af477",BCup.Digest(File.ReadAllBytes(Path.Combine(folder,"manifest.csv"))));
        using var file=new StreamWriter(Path.Combine(Root,"holdout-new.csv"));file.WriteLine(Header);
        using var fault=new StreamWriter(Path.Combine(Root,"fault.csv"));fault.WriteLine(Header);
        int count=0;
        foreach(string line in File.ReadAllLines(Path.Combine(folder,"manifest.csv")).Skip(1)){
            var x=line.Split(',');var raw=File.ReadAllBytes(Path.Combine(folder,x[0]+".json"));
            Assert.AreEqual(x[8],BCup.Digest(raw));
            float strength=float.Parse(x[2],CultureInfo.InvariantCulture);
            var run=ArmTrials.Run(raw,strength,x[4],int.Parse(x[6]),int.Parse(x[7]));
            bool normal=count++<120;Record(normal?file:fault,x[0],int.Parse(x[1]),strength,x[4],run,true);
            if(!normal){
                var t=run.paths[3].Last();
                Assert.False(t.complete,x[0]);Assert.True(t.aid.sqrMagnitude==0&&t.assist.All(v=>v==0)&&t.reason!="recovery_limit",x[0]);
            }
        }
        Assert.AreEqual(150,count);
    }
    [Test] public void Contribution()
    {
        using var file=new StreamWriter(Path.Combine(Root,"contributions.csv"));
        file.WriteLine("ms,phase,axis,raw,ownPrev,demand,request,delivered,removed,gain,reason,lagMm,offMm,slip,open");
        void Log(BCup.Tick t,AdaptiveV2 model){
            for(int i=0;i<23;i++){
                var a=model.axes[i];
                file.WriteLine(FormattableString.Invariant($"{t.ms},{t.phase},{i},{a.raw:R},{a.own:R},{a.demand:R},{a.request:R},{a.delivered:R},{a.removed:R},{a.gain:R},{a.why},{model.LagMm:R},{model.OffMm:R},{t.slip:R},{t.open}"));
            }
        }
        var trial=ArmTrials.Run(BWearSample.Capture(),.55f,"pause",2170,2480,Log);
        Assert.AreEqual(225,trial.scores[2].enter);Assert.AreEqual(248,trial.scores[2].exit);
        File.WriteAllText(Path.Combine(Root,"stall.json"),"{\"V1\":"+JsonUtility.ToJson(trial.scores[2])+",\"V2\":"+JsonUtility.ToJson(trial.scores[3])+"}");
        File.WriteAllText(Path.Combine(Root,"slip.json"),JsonUtility.ToJson(ArmTrials.Run(BWearSample.Capture(false,50),.995f,"pause",2170,2480).scores[3]));
    }
}
