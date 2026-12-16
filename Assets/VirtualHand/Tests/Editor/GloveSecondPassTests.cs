using System;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEngine;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;

public class GloveSecondPassTests
{
    const string F="evidence/GLM-GLOVE-REHAB/SecondPass/tests/fixtures/";
    const string G1="evidence/GLM-GLOVE-REHAB/FirstPass/";
    const string Temp="BuildOutput/SecondPassChecks";
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static float Num(string s)=>float.Parse(s,Inv);
    static float[] Five(float v)=>Enumerable.Repeat(v,5).ToArray();
    const SeatedHandSide R=SeatedHandSide.Right;
    static GloveFrame Sample(double t,float bend,long seq)
    {
        var raw=GloveFrame.Neutral(R,t,GloveProvenance.Preset,"desktop");
        raw.Sequence=seq;raw.Role="Manual";raw.ReceivedS=t;raw.Bend=Five(bend);return raw;
    }
    [Test] public void B01_B02_ReadOnly()
    {
        int total=0,count=0;
        foreach(var d in new[]{"Samples","Demo720/Neuralife-Exports","Demo1080/Neuralife-Exports"})
        foreach(var path in Directory.GetDirectories(G1+d))
        {
            using var t=new Timeline(path);
            t.Advance(double.MaxValue);total+=t.Count;count++;
            Assert.IsFalse(t.Verified);
            if(d!="Samples"&&t.Result.count==0)StringAssert.Contains("0/3",BaselinePolicy.Reject(t.Info,t.Result,t.Verified));
        }
        Assert.AreEqual(11,count);Assert.AreEqual(4856,total);
    }
    static string Record(bool gap=false,int hz=60,int repetitions=3,bool finger=false)
    {
        var info=new SessionInfo{hand=R,kind=InputKind.Manual,source="desktop",smoothing=.35f,version=SessionFiles.Schema,id=Guid.NewGuid().ToString("N")};
        if(finger){info.task=Exercise.Finger; info.goal=repetitions=5;}
        var s=new ExerciseSession(info);var pipe=new ObservationPipeline(info.smoothing);
        var raw=new GloveFrame[2];var mapped=new GloveFrame[2];var channels=new float[20];var left=new float[20];
        var metrics=new GlovePerformanceAnalyzer(R,GloveProvenance.Preset);
        using var w=new PracticeLog(Temp,s);
        var ui=Five(0);var blank=Five(0);
        double t=0;int i=0;
        for(int draw=0;s.Done<repetitions&&draw<hz*21;draw++)
        while(i*hz<=draw*120 && s.Done<repetitions)
        {
            t=i/120d;
            if(gap&&i>=113&&i<593)
            {
                s.Break("disconnect");pipe.Reset(1);
                raw[1]=mapped[1]=null;w.Write(t,"disconnect",raw,mapped,blank,ui,false,left,channels,pipe.Smooth);
            }
            else
            {
                var sample=Sample(t,SimulatedGloveSource.Standard(t),i+1);
                if(finger)for(int d=0;d<5;d++)if(d!=(int)(t/4))sample.Bend[d]=0;
                raw[1]=sample;metrics.Observe(sample);mapped[1]=pipe.Process(sample,null,0);
                ui=mapped[1].Bend;ObservationPipeline.Present(ui,null,info.task,new float[5],channels);
                var why=s.Ingest(mapped[1],null);
                w.Write(t,why,raw,mapped,blank,ui,false,left,channels,pipe.Smooth);
            }
            i++;
        }
        var m=metrics.Build();
        w.Finish(new Summary{count=s.Done,seconds=t,interruptions=s.Interruptions,rawSpan=m.Rom,pairs=m.ValidPairs,
            match=info.Match,samples=m.FrameCount,end=s.Done==info.goal?"complete":"ended"});
        return w.Folder;
    }
    [Test] public void LockedSnapshotCanRetryWithoutOverwritingOtherExports()
    {
        string source=Record();
        string root=Path.Combine(Temp,Guid.NewGuid().ToString("N"));
        string dest=Path.Combine(root,"session");
        Directory.CreateDirectory(dest+".part");
        File.WriteAllText(Path.Combine(dest+".part","prior"),"preserve");
        using(File.Open(Path.Combine(source,"result.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            Assert.Catch<IOException>(()=>SessionFiles.ExportSnapshot(source,dest));
        Assert.False(Directory.Exists(dest));
        Assert.AreEqual(1,Directory.GetDirectories(root).Length);
        Assert.AreEqual(dest,SessionFiles.ExportSnapshot(source,dest));
        var first=SessionFiles.Check(dest);
        var second=SessionFiles.ExportSnapshot(source,dest);
        Assert.AreNotEqual(dest,second);
        Assert.AreEqual(first.sessionId,SessionFiles.Check(second).sessionId);
        Assert.AreEqual("preserve",File.ReadAllText(Path.Combine(dest+".part","prior")));
        File.AppendAllText(Path.Combine(source,"poses.csv"),"truncated");
        Assert.Throws<InvalidDataException>(()=>SessionFiles.ExportSnapshot(source,dest));
        Assert.AreEqual(first.sessionId,SessionFiles.Check(dest).sessionId);
    }

    [Test] public void FinishNeverReplacesConcurrentSnapshot()
    {
        var info = new SessionInfo { hand=R, kind=InputKind.Manual, version=SessionFiles.Schema,
            id=Guid.NewGuid().ToString("N") };
        using var log = new PracticeLog(Temp, new ExerciseSession(info));
        Directory.CreateDirectory(log.Folder);
        string prior = Path.Combine(log.Folder, "manifest.json");
        File.WriteAllText(prior, "previous snapshot");
        Assert.Throws<IOException>(() => log.Finish(new Summary { end="ended" }));
        Assert.AreEqual("previous snapshot", File.ReadAllText(prior));
        Assert.IsTrue(File.Exists(Path.Combine(log.Folder + ".part", "manifest.json")));
        Assert.Throws<InvalidDataException>(() => SessionFiles.Check(log.Folder + ".part"));
    }

    [Test] public void SingleFingerDenominator()
    {
        var a=Record(finger:true);var b=Record(finger:true);
        var table=Path.Combine(b,"compare.csv");
        StringAssert.Contains("共 5 轮",BaselinePolicy.Compare(a,b,table));
        var rows=File.ReadAllLines(table).Skip(1).Take(5).ToArray();
        Assert.AreEqual(5,rows.Length);
        foreach(var line in rows)
        {
            var c=line.Split(',');
            Assert.Greater(Num(c[1]),.95);Assert.Greater(Num(c[2]),.95);
            Assert.AreEqual("1",c[4]);Assert.AreEqual("1",c[5]);
        }
    }
    [TestCase(1.2)][TestCase(4.0)]
    public void DistinguishContinuedHoldFromOpening(double duration)
    {
        var s=new ExerciseSession(new SessionInfo{hand=R,kind=InputKind.Manual});
        s.Accept(Sample(0,0,1));
        int n=(int)(duration*60)+1;
        for(int i=1;i<=n;i++)s.Accept(Sample(i/60d,1,i+1));
        s.Accept(Sample((n+1)/60d,.5f,n+2));
        for(int i=n+2;i<=n+62;i++)s.Accept(Sample(i/60d,0,i+1));
        var trial=s.Ledger.Rows.Single();
        Assert.AreEqual(duration,trial.held,1e-6);
        Assert.AreEqual(duration-1,trial.afterQualified,1e-6);
        Assert.AreEqual(1/60d,trial.Opening,1e-6);
        Assert.AreEqual(1,s.Done);
    }
    [Test] public void B03_B04_Comparable()
    {
        var a=Record();var b=Record();
        StringAssert.Contains("共 3 轮",BaselinePolicy.Compare(a,b,Path.Combine(b,"compare.csv")));
        foreach(Action<SessionInfo> change in new Action<SessionInfo>[]{c=>c.subject="other",c=>c.hand=SeatedHandSide.Left,c=>c.task=Exercise.Finger,
            c=>c.calibration="2",c=>c.role="feedback",c=>c.hold=2,c=>c.close=.8f,c=>c.smoothing=.5f,c=>c.mapping="new"})
        {
            var info=new SessionInfo();change(info);
            Assert.IsNotEmpty(BaselinePolicy.Mismatch(info,new SessionInfo()));
        }
    }
    [TestCase(30)][TestCase(60)][TestCase(90)]
    public void B05_B14_B15_Interrupted(int hz)
    {
        using var t=new Timeline(Record(true,hz));t.Advance(60);
        Assert.IsTrue(t.Verified);Assert.AreEqual(3,t.Session.Done);
        Assert.AreEqual(1,t.Session.Interruptions);
        Assert.AreEqual("disconnect",t.Session.Ledger.Rows.First().outcome);
        Assert.IsNotEmpty(BaselinePolicy.Reject(t.Info,t.Result,true));
        t.Info.allowRecovery=true; Assert.IsEmpty(BaselinePolicy.Reject(t.Info,t.Result,true));
    }
    [TestCase("raw")][TestCase("source")][TestCase("tail")][TestCase("events")][TestCase("result")]
    public void B06_B07_Integrity(string change)
    {
        var path=Record();
        var name=change=="result"?"result.json":change=="events"?"events.csv":"samples.csv";
        string file=Path.Combine(path,name);
        string[] lines=File.ReadAllLines(file);
        var cfg=JsonUtility.FromJson<SessionInfo>(File.ReadAllText(Path.Combine(path,"config.json")));
        if(change=="raw"||change=="source")
        {
            var fields=lines[80].Split(',');
            fields[change=="raw"?13:29]=change=="raw"?"0|0|0|0|0":"spoof";
            lines[80]=string.Join(",",fields);
        }
        else if(change=="events"||change=="tail") Array.Resize(ref lines,lines.Length-1);
        else {var r=JsonUtility.FromJson<Summary>(File.ReadAllText(file));r.count=0;lines=new[]{JsonUtility.ToJson(r)};}
        File.WriteAllLines(file,lines);
        void Verify(){using var t=new Timeline(path);t.Advance(60);}
        StringAssert.Contains("摘要",Assert.Throws<InvalidDataException>(Verify).Message);
        SessionFiles.Seal(path,cfg);
        var text=Assert.Throws<InvalidDataException>(Verify).Message;
        Debug.Log("VERIFY "+change+" "+text);
        if(change=="raw")StringAssert.Contains("81 预期 filteredR",text);
    }
    [Test] public void B08_B09_B10_Atomic()
    {
        foreach(var line in File.ReadLines(F+"calibration.csv").Skip(1))
        {
            var r=line.Split(',');
            var path=Path.Combine(Temp,Guid.NewGuid()+".json");
            var f=CalibrationStore.Commit(path,"demo",new FitProfile{key="demo",open=Five(Num(r[1])),closed=Five(Num(r[2])),version="v1"});
            var draft=CalibrationStore.Copy(f);draft.closed=Five(Num(r[3]));draft.version="v2";
            if(r[6]=="1")CalibrationStore.Commit(path,"demo",draft);
            else if(r[4]=="0")Assert.Throws<IOException>(()=>CalibrationStore.Commit(path+"/bad","demo",draft));
            else Assert.Throws<InvalidDataException>(()=>CalibrationStore.Commit(path,"demo",draft));
            var loaded=JsonUtility.FromJson<FitProfile>(File.ReadAllText(path));Assert.AreEqual(Num(r[5]),loaded.closed[0]);
            Assert.AreEqual(Num(r[2]),f.closed[0]);Assert.AreEqual("v1",f.version);
        }
    }
#if UNITY_EDITOR_WIN
    [Test] public void R04_KeepReadOnlyCalibration()
    {
        var file=Path.Combine(Temp,Guid.NewGuid()+".json");
        var f=CalibrationStore.Commit(file,"demo",new FitProfile{key="demo",open=Five(.1f),closed=Five(.9f),version="ok"});
        var bytes=File.ReadAllBytes(file);
        File.SetAttributes(file,FileAttributes.ReadOnly);
        try
        {
            f.version="blocked";
            Assert.Catch<Exception>(()=>CalibrationStore.Commit(file,"demo",f));
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));
        }
        finally{File.SetAttributes(file,FileAttributes.Normal);}
    }
#endif
    [Test] public void B11_Intersection()
    {
        double total=0;var clock=new BimanualClock();
        foreach(string line in File.ReadLines(F+"pair_jitter.csv").Skip(1))
        {var r=line.Split(',');total+=clock.Advance(double.Parse(r[1],Inv),double.Parse(r[2],Inv));}
        Assert.AreEqual(.995,total,.001);Assert.Less(total,1);Assert.Greater(total+clock.Advance(1.04,1.045),1);
    }
    [Test] public void B12_B13_Drain()
    {
        var s=new ReadOnlyGlove("desktop");s.Connect();int n=0;
        var t=new ExerciseSession(new SessionInfo{version=SessionFiles.Schema,id=Guid.NewGuid().ToString("N"),source="desktop",hand=R,kind=InputKind.Sensor,smoothing=1});
        using var log=new PracticeLog(Temp,t);var metric=new GlovePerformanceAnalyzer(R,GloveProvenance.Measured);
        foreach(string line in File.ReadLines(F+"input120.csv").Skip(1))
        {
            var r=line.Split(',');var raw=Sample(double.Parse(r[1],Inv),Num(r[2]),int.Parse(r[0]));
            raw.Provenance=GloveProvenance.Measured;raw.Role="capture";
            Assert.IsTrue(s.Submit(raw));
            if(raw.Sequence%2==0)while(s.TryReadFrame(R,raw.TimeS,out var x))
            {Assert.AreEqual(++n,x.Sequence);if(n==26)Assert.AreEqual(0,x.Bend[0]);
                x.Origin=GloveProvenance.Measured;metric.Observe(x);
                var data=new GloveFrame[]{null,x};var angles=new float[20];
                ObservationPipeline.Present(x.Bend,null,Exercise.Ball,new float[5],angles);
                log.Write(x.TimeS,t.Ingest(x,null),data,data,Five(0),x.Bend,false,new float[20],angles);
            }
        }
        Assert.AreEqual(120,n);
        log.Finish(new Summary{seconds=1,samples=120,match=t.Info.Match,rawSpan=metric.Build().Rom,pairs=metric.Build().ValidPairs,end="ended"});
        using var replay=new Timeline(log.Folder);replay.Advance(2);Assert.AreEqual(120,replay.Count);
        File.Copy(Path.Combine(log.Folder,"samples.csv"),"evidence/GLM-GLOVE-REHAB/SecondPass/tests/drain120.csv",true);
        var b=new ReadOnlyGlove("desktop",2);b.Connect();
        void Send(int i,string expected=null)
        {
            var f=Sample(i,1,i);f.Provenance=GloveProvenance.Measured;f.Role="capture";
            if(i==6)f.ValidMask=1;
            b.Submit(f);
            if(expected!=null)Assert.AreEqual(expected,b.LatestIssue);
        }
        Send(1);Send(1,"duplicate");Send(2);Send(3,"overflow");
        Assert.IsTrue(b.TryReadFrame(R,3,out var v));Assert.AreEqual(1,v.MissingFrom);Assert.AreEqual(2,v.MissingTo);
        Send(5,"missing");Send(4,"order");b.Discard();Send(6,"invalid");
        b.Disconnect();b.Connect();Assert.AreEqual(0,b.Pending);Assert.AreEqual(2,b.Epoch);
    }
    [Test] public void R04_KeepIncomplete()
    {
        var root=Path.Combine(Temp,Guid.NewGuid().ToString("N"));
        var s=new ExerciseSession(new SessionInfo{version=SessionFiles.Schema,id="first"});
        using(var writer=new PracticeLog(root,s))writer.Write(0,"waiting",new GloveFrame[2],new GloveFrame[2],Five(0),Five(0));
        Assert.AreEqual(1,SessionFiles.Recover(root));
        Assert.Throws<InvalidDataException>(()=>SessionFiles.Check(root+"/first.part"));
        Assert.Throws<IOException>(()=>new PracticeLog(root,s));
    }
}