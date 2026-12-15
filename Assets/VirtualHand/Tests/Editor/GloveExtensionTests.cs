using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;

public class GloveExtensionTests
{
    const string Samples="evidence/GLM-GLOVE-REHAB/SecondPass/Imports/";
    const SeatedHandSide R=SeatedHandSide.Right,L=SeatedHandSide.Left;
    static GloveFrame Pose(double t,params float[] v)
    {
        var f=GloveFrame.Neutral(R,t,GloveProvenance.Preset,"desktop");
        f.Bend=v.Length==1?Enumerable.Repeat(v[0],5).ToArray():v;
        f.Sequence=(long)(t*1000)+1;f.ReceivedS=t;f.Role="Manual";
        return f;
    }
    [TestCase(Exercise.Finger)][TestCase(Exercise.Opposition)]
    public void T01_TargetOnly(Exercise task)
    {
        var s=new ExerciseSession(new SessionInfo{hand=R,task=task});
        s.Accept(Pose(0,0));
        for(int i=1;i<=70;i++)s.Accept(Pose(i*.02,1));
        Assert.AreEqual(Phase.Approach,s.Stage);
        s.Accept(Pose(1.42,0));
        for(int i=72;i<140;i++)s.Accept(Pose(i*.02,.9f,task==Exercise.Finger?.1f:.88f,.03f,.04f,.02f));
        for(int i=140;i<210;i++)s.Accept(Pose(i*.02,0));
        Assert.AreEqual(1,s.Done);
        Assert.AreEqual("below_target",s.Ledger.Rows[0].outcome);
        if(task==Exercise.Finger)Assert.AreEqual(.1,s.Ledger.Rows.Last().spill,1e-5);
    }
    [Test] public void T02_CupSlips()
    {
        var s=new ExerciseSession(new SessionInfo{hand=R,task=Exercise.Cup});
        int t=0;
        void Run(float value,int ticks){for(int i=0;i<ticks;i++)s.Accept(Pose(++t*.02,value));}
        Run(0,3);Run(.66f,23);Run(1,10);Assert.AreEqual(Phase.Hold,s.Stage);
        Run(1,10);Assert.AreEqual(Phase.Approach,s.Stage);Assert.AreEqual("slip",s.Ledger.Rows[0].outcome);
        Run(.66f,25);Run(.35f,7);Run(.66f,36);Assert.AreEqual(Phase.Release,s.Stage);
        Run(.66f,200);Assert.AreEqual(0,s.Done);Run(0,130);Assert.AreEqual(1,s.Done);
    }
    [Test] public void T03_IndependentClocks()
    {
        var s=new ExerciseSession(new SessionInfo{hand=R,task=Exercise.Both});
        var a=Pose(0,0);var b=a.Clone();b.Hand=L;b.Mirror=true;s.Accept(a,b);
        Assert.IsFalse(s.HasPair);b.Mirror=false;s.Accept(a,b);
        Assert.IsTrue(s.HasPair);
        s.Accept(Pose(.1,1),b);Assert.IsFalse(s.HasPair);
        s.Accept(Pose(.2,1));Assert.AreEqual(0,s.Ledger.JointHold);
        s.Info.kind=InputKind.Mirror;s.Accept(a,b);Assert.IsFalse(s.HasPair);
    }
    [Test] public void T04_Imports()
    {
        ObservationImport Read(string rows,bool grouped=false)=>ObservationImport.Read(new StringReader((grouped?ObservationImport.Extended:ObservationImport.Header)+"\n"+rows));
        using var src=File.OpenText(Samples+"01-glove.csv");
        var sample=ObservationImport.Read(src);Assert.AreEqual(4,sample.Rows);Assert.AreEqual(1,sample.Missing);
        Assert.IsFalse(sample.Five);Assert.IsTrue(float.IsNaN(sample.Points[2].values[0]));
        Assert.IsTrue(sample.Points[3].discontinuity);Assert.AreEqual(2,sample.At(44000));
        Assert.AreEqual("CLOSE",Read("synthetic,capture,L,1,1,0,event,state,hand,CLOSE,1").Points.Single().action);
        Assert.AreEqual("仅执行反馈",Read("offline,actuator,L,1,1,0,whole,normalized,hand,0.7,1").Scope);
        string full=string.Join("\n",new[]{"thumb","index","middle","ring","little"}.Select((d,i)=>$"synthetic,capture,R,1,{i+1},1230,bend,normalized,{d},0.3,1,1,31"));
        Assert.IsTrue(Read(full,true).Five);
        foreach(string bad in new[]{full.Replace("little","thumb"),full.Replace("synthetic","device?"),full.Replace("bend","unknown"),full.Replace("0.3","NaN"),full.Substring(0,full.LastIndexOf('\n'))})
            Assert.Throws<InvalidDataException>(()=>Read(bad,true));
    }
    [Test] public void T06_SoftwareOnly()
    {
        using var output=new StringWriter();
        var trace=new ObservationTimeline(output,"demo",2);
        bool Emit(int id,SignalType type,double time)=>trace.Receive(id,type,time,time,1,GloveProvenance.Preset,0);
        Assert.IsTrue(Emit(1,SignalType.Permission,0));Assert.IsFalse(Emit(1,SignalType.Permission,.02));
        Assert.IsTrue(Emit(1,SignalType.Acknowledgement,.09));Assert.IsFalse(Emit(1,SignalType.Movement,.1));
        trace.Tick(1.2);Assert.AreEqual(RequestState.Expired,trace.State);
        Assert.IsTrue(Emit(2,SignalType.Permission,1.3));Assert.IsTrue(Emit(2,SignalType.Cancel,1.4));
        Assert.IsFalse(Emit(2,SignalType.Acknowledgement,1.5));StringAssert.Contains("rejected,demo,2",output.ToString());
    }
    [Test] public void X01_NoWristNoTransport()
    {
        var s=new ExerciseSession(new SessionInfo{hand=R,contact=true,kind=InputKind.Standard});
        for(int i=0;i<301;i++)s.Accept(Pose(i*.02,(i/80)%2));
        Assert.AreEqual(0,s.Done);Assert.AreEqual(Phase.Open,s.Stage);
        Assert.IsFalse(Enum.GetNames(typeof(ContactSupport.Evidence)).Contains("Held"));
    }
    [Test] public void R03_Accelerated()
    {
        var info=new SessionInfo{hand=R,kind=InputKind.Manual,source="desktop",smoothing=.35f,version=SessionFiles.Schema,id=Guid.NewGuid().ToString("N")};
        var s=new ExerciseSession(info);var pipe=new ObservationPipeline(info.smoothing);
        var raw=new GloveFrame[2];var processed=new GloveFrame[2];
        var zero=new float[5];var left=new float[20];var right=new float[20];var bounded=new float[5];
        var metrics=new GlovePerformanceAnalyzer(R,GloveProvenance.Preset);
        long initial=GC.GetTotalMemory(true),peak=initial;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        using var w=new PracticeLog("BuildOutput/Stress",s);
        var costs=new long[108000];var all=new long[costs.Length];
        for(int i=0;i<costs.Length;i++)
        {
            long start=timer.ElapsedTicks;
            var f=Pose(i/60d,(i%180)<53?.92f:0f);raw[1]=f;metrics.Observe(f);
            var v=processed[1]=pipe.Process(f,null,0);
            ObservationPipeline.Present(v.Bend,null,Exercise.Ball,bounded,right);
            var reason=s.Ingest(v,null);
            costs[i]=timer.ElapsedTicks-start;
            w.Write(f.TimeS,reason,raw,processed,zero,v.Bend,false,left,right,pipe.Smooth);
            all[i]=timer.ElapsedTicks-start;
            if(i%120==0)peak=Math.Max(peak,GC.GetTotalMemory(false));
        }
        var m=metrics.Build();
        w.Finish(new Summary{count=s.Done,seconds=1800,end="stress",match=info.Match,rawSpan=m.Rom,pairs=m.ValidPairs,samples=m.FrameCount});
        timer.Stop();
        using var timeline=new Timeline(w.Folder);timeline.Advance(1801);
        Assert.IsTrue(timeline.Verified);Assert.AreEqual(costs.Length,w.Count);Assert.AreEqual(0,s.Done);
        double ms=1000d/System.Diagnostics.Stopwatch.Frequency;
        string Stats(long[] a){Array.Sort(a);return string.Join("/",new[]{50,95,99}.Select(p=>(ms*a[a.Length*p/100]).ToString("F5")));}
        var bytes=Directory.GetFiles(w.Folder).Sum(f=>new FileInfo(f).Length);
        UnityEngine.Debug.Log($"ACCEL frames={w.Count} wall_ms={timer.ElapsedMilliseconds} cpu_sample_ms={Stats(costs)} cpu_total_ms={Stats(all)} write_max_ms={w.MaxWriteTicks*ms:F4} managed={initial}/{peak} bytes={bytes} audit={timeline.Verified}");
    }
    [Test] public void B16_UnavailableAndSynchronized()
    {
        for(int n=0;n<3;n++)
        {
            var a=new GlovePerformanceAnalyzer(R,GloveProvenance.Preset);
            for(int i=0;i<33;i++)
            {
                float v=i/32f;
                a.Observe(n==0?Pose(i,0):n==1?Pose(i,v,0,0,0,0):Pose(i,v));
            }
            var metrics=a.Build();
            if(n==2){Assert.AreEqual(10,metrics.ValidPairs);Assert.AreEqual(0,metrics.Individuation,1e-5);}
            else {Assert.AreEqual(0,metrics.ValidPairs);Assert.IsTrue(float.IsNaN(metrics.Individuation));Assert.IsNotEmpty(metrics.Exclusion);}
        }
    }
    [Test] public void T03_MissingTransient()
    {
        var s=new ExerciseSession(new SessionInfo{hand=R,task=Exercise.Both});
        void Pair(double time,float value)
        {
            var a=Pose(time,value);var b=a.Clone();b.Hand=L;
            s.Ingest(a,b);
        }
        Pair(0,0);Pair(.05,1);Pair(.15,1);
        Assert.AreEqual(Phase.Hold,s.Stage);
        s.Ingest(Pose(.155,0),null);
        Pair(.2,1);
        Assert.AreEqual(Phase.Approach,s.Stage);Assert.AreEqual(0,s.Held);
        var stream=new ReadOnlyGlove("desktop");stream.Connect();
        var feedback=Pose(0,1);feedback.Role="actuator";feedback.Provenance=GloveProvenance.Measured;
        Assert.IsFalse(stream.Submit(feedback));Assert.AreEqual(0,stream.Pending);
    }
    [Test] public void X03_IndependentPredictions()
    {
        const string path=Samples+"02-eeg.jsonl";
        var c=PredictionPreview.Load(path);
        Assert.AreEqual("CLOSE",PredictionPreview.At(c,4.1).Action);
        Assert.IsNull(PredictionPreview.At(c,3.8));
        var g=PredictionPreview.Load(Samples+"03-grip.jsonl");
        double? Compare(string run,bool sync)=>PredictionPreview.Difference(g,"synthetic","DEMO01","SIM",run,"T0","R",sync,.1,.12f);
        Assert.AreEqual(.2,Compare("R01",true).Value,1e-6);
        Assert.IsNull(Compare("R02",true));Assert.IsNull(Compare("R01",false));
        var rows=File.ReadAllLines(path);
        var file=Path.Combine("BuildOutput","reference.jsonl");
        foreach(string label in new[]{"OPEN","CLOSE"})
        {
            File.WriteAllLines(file,rows.Select(r=>r.Replace("prediction","reference").Replace("REST",label)));
            Assert.Throws<IOException>(()=>PredictionPreview.Load(file));
            Assert.AreEqual("REST",PredictionPreview.At(c,0).Action);
        }
        File.WriteAllLines(file,rows.Reverse());Assert.Throws<IOException>(()=>PredictionPreview.Load(file));
    }
}
