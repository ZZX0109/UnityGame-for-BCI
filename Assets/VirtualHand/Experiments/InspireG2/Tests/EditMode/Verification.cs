using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
namespace Neuralife.G2.Tests
{
    public class Verification
    {
        Mechanism m;
        string root="Results/InspireG2/";
        [SetUp]public void Init(){m=Mechanism.Load();Directory.CreateDirectory(root);}
        [Test]public void Topology()
        {
            Assert.AreEqual(18,m.nodes.Count(l=>l.drive>=0));Assert.AreEqual(5,m.nodes.Count(l=>l.follower));
            Assert.AreEqual(1,m.configIndex[10]);Assert.AreEqual(12,m.configIndex[0]);
            var sorted=m.names.OrderBy(x=>Array.IndexOf(m.names,x)*7%13).ToArray();
            var fk=new FK(m);fk.Set(new float[13]);var open=fk.pad.ToArray();
            Assert.AreEqual(.24306f,open[1].z,.0001f);Assert.Greater(fk.normal[1].x,.99f);
            for(int d=0;d<13;d++)
            {
                var v=new float[13];v[d]=m.hi[d];fk.Set(v);
                var round=m.ByName(sorted,sorted.Select(n=>v[Array.IndexOf(m.names,n)]).ToArray());
                CollectionAssert.AreEqual(v,round);
                for(int i=0;i<5;i++)Assert.AreEqual(new[]{4,3,2,2,1,1,4,3,2,1,0,0,0}[d]==i,Vector3.Distance(open[i],fk.pad[i])>1e-5f);
                if(d==5||d==3)Assert.Less(fk.pad[d==5?1:2].y,open[d==5?1:2].y);
                foreach(var n in m.nodes.Where(l=>l.drive>=0))
                {
                    Assert.That(n.Read(v),Is.InRange(n.lower-.000001f,n.upper+.000001f));
                    Assert.AreEqual(n.drive==d,n.Read(v)!=0);
                }
            }
            for(int i=6;i<=9;i++)Assert.AreEqual(1.568f/1.1232f,m.hi[i],1e-6f);
        }
        [Test]public void BadFrames()
        {
            var a=new Retarget(m);
            Action<Sample>[] bad={s=>s.side="Left",s=>s.points=null,s=>s.valid=new bool[0],s=>s.valid[5]=false,s=>s.valid[10]=false,
                s=>s.points[2].x=float.NaN,s=>s.points[7]=s.points[22],s=>s.points[12]=s.points[0],
                s=>{Array.Clear(s.valid,0,26);s.valid[0]=true;},s=>s.fault="pause"};
            foreach(var b in bad)
            {
                a.Reset();var x=Inputs.Clip(1);b(x);
                Assert.IsNull(a.Map(x,.025,true).q);Assert.True(a.Map(Inputs.Clip(2),.05,true).valid);
                Assert.False(a.Map(Inputs.Clip(2),.05,true).valid);
                Assert.False(a.Map(Inputs.Clip(1),.05,true).valid);
                Assert.False(a.Map(Inputs.Clip(3),.3,true).valid);
            }
            a.Reset();Assert.AreEqual(0,a.Map(Inputs.Human(0,0,-.2f,0),0,false).q[4]);
            var p=Inputs.Human(0,0,.6f);a.Reset();var u=a.Map(p,0,true);
            var q=Inputs.Human(1,.025,.6f);for(int i=0;i<26;i++)q.points[i]=Quaternion.Euler(32,17,-25)*q.points[i]+Vector3.one;
            a.Reset();var v=a.Map(q,.025,true);
            for(int i=0;i<13;i++)Assert.AreEqual(u.q[i],v.q[i],.005);
            var h=Inputs.Human(2,.05,.6f);h.points[9].y+=.0001f;
            var w=a.Map(h,.05,true);for(int i=0;i<13;i++)Assert.Less(Mathf.Abs(w.q[i]-v.q[i]),.16f);
        }
        [Test]public void Database()
        {
            var a=new Retarget(m);int n=0;
            for(int j=0;j<6;j++)
            {
                a.Reset();
                var text=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Replays/db8/db8_S1_"+Recording.Files[j]+".jsonl"));
                Assert.Throws<InvalidOperationException>(()=>Recording.Mirror(text,false));
                var frames=Recording.Mirror(text,true);
                Assert.AreEqual(Recording.Frames[j],frames.Length);
                foreach(var f in frames){Assert.True(m.Legal(a.Map(f,f.time,false).q));n++;}
            }
            Assert.AreEqual(1750,n);
        }
        [Test]public void GeometricProbes()
        {
            var b=new Bench(m);
            for(int i=0;i<8;i++)
            {
                var f=b.Tick(new Target{valid=true,q=new float[13]},i*.025,new Setup{fixture=Fixture.Probe,probe=i});
                for(int j=0;j<8;j++)Assert.AreEqual(i==j,f.zones[j].level>0);
                Assert.False(f.bilateral);
            }
        }
        [Test]public void StopsAndFaults()
        {
            var fk=new FK(m);
            float Trial(Fixture fixture,float width)
            {
                var s=new Session(m);var c=new Setup{fixture=fixture,thickness=width};Row r=null;
                for(int j=0;j<140;j++)
                    r=s.Run(new Sample{frame=j,time=j*.025,source="MANUAL",manual=Inputs.Pinch(Mathf.Clamp01((j-30)/80f))},j*.025,false,c);
                fk.Set(r.feedback.q);TestContext.WriteLine(fixture+" "+width+" gap "+fk.Gap+" "+string.Join("/",r.feedback.zones.Select(z=>z.state)));
                Assert.AreEqual(fixture==Fixture.Foam,r.feedback.bilateral);
                if(fixture==Fixture.Missing)Assert.False(r.feedback.zones[1].valid);
                if(fixture==Fixture.OneSide)Assert.AreEqual(1,r.feedback.zones.Take(2).Count(z=>z.level>0));
                return fk.Gap;
            }
            Trial(Fixture.Air,.02f);Trial(Fixture.Missing,.026f);Trial(Fixture.OneSide,.026f);
            Assert.Greater(Trial(Fixture.Foam,.036f)-Trial(Fixture.Foam,.017f),.01f);
            var b=new Bench(m);var setup=new Setup{delay=.05f,stall=true};
            var x=new Target{valid=true,q=m.hi};
            Assert.AreEqual(0,b.Tick(x,0,setup).q[0]);for(int j=1;j<50;j++)b.Tick(x,.025*j,setup);
            Assert.AreEqual(m.hi[0]*.5f,b.current[0],1e-5);
            setup.dropEvery=1;Assert.IsNull(b.Tick(x,2,setup).q);setup.offline=true;Assert.False(b.Tick(x,3,setup).valid);
            for(int i=0;i<8;i++)for(int j=0;j<8;j++){float t=0;Assert.AreEqual(i==j?"start":"idle",Bench.Measure(true,i==j?1:0,.01f,ref t).state);}
        }
        [Test]public void FiveLevels()
        {
            var a=new Retarget(m);var fk=new FK(m);float last=1;
            for(int n=0;n<280;n++)
            {
                var s=Inputs.Clip(n);var y=a.Map(s,s.time,true);
                if(n%56!=55)continue;
                fk.Set(y.q);TestContext.WriteLine("gap "+fk.Gap);Assert.Less(fk.Gap,last-.004f);last=fk.Gap;
            }
        }
        [Test]public void SyntheticContactPairsAndRecompute()
        {
            var file=root+"synthetic-contact.jsonl";
            using(var w=new StreamWriter(file))
            for(int n=0;n<25;n++)foreach(var side in new[]{"Left","Right"})
            {
                var s=Inputs.Human(n,n*.025,n/24f);
                w.WriteLine(JsonUtility.ToJson(new Pair{frame=n,time=s.time,receivedTime=s.time,side=side,valid=s.valid,
                    tracked=s.points.Select(p=>new Pose(side=="Left"?Vector3.Scale(p,new Vector3(-1,1,1)):p,Quaternion.identity)).ToArray()}));
            }
            var clip=Recording.Contact(file);Assert.AreEqual(25,clip.Length);
            Assert.AreEqual("Right",clip[0].side);
            var ret=new Retarget(m);
            foreach(var s in clip)Assert.True(ret.Map(s,s.time,true).valid);
            var temp=Path.GetTempFileName();
            try
            {
                File.WriteAllLines(temp,File.ReadLines(file).Take(3));
                Assert.Throws<InvalidDataException>(()=>Recording.Contact(temp));
            }
            finally{File.Delete(temp);}
            var a=new Session(m);string trace=root+"points.jsonl";
            using(var w=new StreamWriter(trace))
            for(int n=0;n<480;n++)
            {
                var s=Inputs.Clip(n);
                var row=a.Run(s,s.time,true,new Setup());
                row.code=Environment.GetEnvironmentVariable("G2_SHA");row.session="points-480";row.inputHash="analytic-v1";
                w.WriteLine(JsonUtility.ToJson(row));
            }
            var b=new Session(m);
            foreach(var row in Recording.Load(trace,m))
            {
                var r=b.Run(row.input,row.input.time,true,row.setup);
                Assert.AreEqual(row.target.valid,r.target.valid);
                if(r.target.valid)for(int j=0;j<13;j++)Assert.AreEqual(row.target.q[j],r.target.q[j],1e-5f);
            }
        }
        [Serializable]class Pair
        {
            public string side,source="SYNTHETIC_CONTACT";public bool[] valid;public Pose[] tracked;
            public int frame;public double time,receivedTime;
        }
        [Test]public void Compare()
        {
            using(var w=new StreamWriter(root+"ab.csv"))
            {
                w.WriteLine("method,frame,desired,gap,microseconds,limits,status,mode,source,input_hash,"+string.Join(",",m.names));
                foreach(bool opt in new[]{false,true})
                {
                    var a=new Retarget(m);var fk=new FK(m);
                    for(int i=0;i<960;i++)
                    {
                        var s=Inputs.Clip(i,i<480);long t=Stopwatch.GetTimestamp();
                        var y=a.Map(s,s.time,opt);double us=(Stopwatch.GetTimestamp()-t)*1e6/Stopwatch.Frequency;
                        if(y.valid)fk.Set(y.q);
                        w.WriteLine(FormattableString.Invariant($"{(opt?"B":"A")},{i},{y.desired:R},{(y.valid?fk.Gap:-1):R},{us:F3},{y.limits},{y.reason},{y.algorithm},{s.source},{Recording.InputHash(s)},")+
                            (y.valid?string.Join(",",y.q.Select(q=>q.ToString("R",System.Globalization.CultureInfo.InvariantCulture))):new string(',',12)));
                    }
                }
            }
        }
        [Test]public void RecordReplay()
        {
            string path=root+"sample.jsonl";var s=new Session(m);
            using(var w=new StreamWriter(path))
            for(int j=0;j<360;j++)
            {
                var v=new Sample{time=j*.025,frame=j,source="MANUAL",manual=Inputs.Pinch(Mathf.Clamp01(Mathf.Min((j-40)/95f,(290-j)/85f)))};
                if(j>=295&&j<305)v.fault="lost";
                var r=s.Run(v,v.time,true,new Setup{fixture=Fixture.Foam,offline=j>=320&&j<335});
                r.session="fixture";r.code=Environment.GetEnvironmentVariable("G2_SHA");r.inputHash="pinch-v1";w.WriteLine(JsonUtility.ToJson(r));
            }
            var rows=Recording.Load(path,m);
            Assert.AreEqual(360,rows.Length);
            Assert.True(rows.Any(x=>x.feedback.bilateral));Assert.True(rows.Any(x=>x.feedback.zones[0].state=="release"));
            var replay=new Session(m);
            foreach(var r in rows)
            {
                var v=replay.Run(r.input,r.input.time,r.optimize,r.setup);
                Assert.AreEqual(v.target.valid,r.target.valid);Assert.AreEqual(v.feedback.valid,r.feedback.valid);
                CollectionAssert.AreEqual(r.feedback.zones.Select(z=>z.state),v.feedback.zones.Select(z=>z.state));
                if(v.feedback.valid)for(int i=0;i<13;i++)Assert.AreEqual(r.feedback.q[i],v.feedback.q[i],1e-5);
            }
        }
    }
}
