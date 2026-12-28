using UnityEngine;
using NUnit.Framework;
using System.Linq;
using System.Globalization;
using System.IO;
using static UnityEngine.Mathf;

namespace Neuralife.G2.Tests
{
    public class SolidTrials
    {
        public static Row[] Trial(string name,Mechanism m)
        {
            var s=DexterityWorld.Config(name=="roll"?Arena.Roll:name=="drum"?Arena.Drum:name=="impact"?Arena.Impact:
                name=="box"?Arena.Box:name=="block"?Arena.PalmBox:name=="wrap"?Arena.PalmDrum:Arena.Palm);
            var rows=new Row[160];var pose=new DexterousPose(m);
            var engine=new Session(m);
            for(int i=0;i<rows.Length;i++)
            {
                float u=SmoothStep(0,1,Clamp01((i-39)/48f));
                bool rotate=name=="turn"||name=="wrap"||name=="block";
                var q=DexterityWorld.HandScene(s.arena)?pose.Command(Vector3.up*(name=="shift"?.006f*u:0),
                    Quaternion.AngleAxis(rotate?18*u:0,pose.TurnAxis(s.arena)),name=="open"?.010f*Clamp01((i-39)/10f):0):new float[13];
                var row=engine.Run(new Sample{source="MANUAL",time=i*.025,frame=i,manual=q},i*.025,true,s);
                row.code=System.Environment.GetEnvironmentVariable("G2_SHA");row.session="offline-"+name;
                rows[i]=row;
            }
            return rows;
        }
        static string Fields(string name,Row row)
        {
            var f=row.solid;
            string N(float x)=>x.ToString("R",CultureInfo.InvariantCulture);
            string V(Vector3 v)=>N(v.x)+","+N(v.y)+","+N(v.z);
            string Q(Quaternion k)=>N(k.x)+","+N(k.y)+","+N(k.z)+","+N(k.w);
            return string.Join(",",name,row.input.frame,row.input.time.ToString("R",CultureInfo.InvariantCulture),V(f.wrist),Q(f.wristQ),
                V(f.item.p),Q(f.item.q),V(f.v),V(f.omega),f.mask,f.ground?1:0,f.wall?1:0,f.peer?1:0,N(f.pen),
                V(f.impulse),V(f.twist),V(f.other.p),string.Join(",",row.feedback.q.Select(N)));
        }
        [TestCase("shift")][TestCase("turn")][TestCase("still")][TestCase("open")]
        [TestCase("wrap")][TestCase("block")][TestCase("roll")][TestCase("drum")]
        [TestCase("impact")][TestCase("box")]
        public void Dynamics(string name)
        {
            var m=Mechanism.Load();var rows=Trial(name,m);
            var a=rows[39].solid;var b=rows[119].solid;
            float delta=(b.item.p-a.item.p).magnitude;
            float angle=Quaternion.Angle(a.item.q,b.item.q);
            TestContext.WriteLine($"{name}: net={delta*1000}mm rotation={angle} peakPen={rows.Max(row=>row.solid.pen)*1000}mm");
            double prev=-1;
            foreach(var row in rows)
            {
                Recording.Validate(row,m,prev);prev=row.input.time;
                Assert.That(row.solid.wrist,Is.EqualTo(Vector3.zero));
                Assert.AreEqual(0,Quaternion.Angle(row.solid.wristQ,Quaternion.identity));
                Assert.Less(row.solid.pen,.004f);
            }
            if(name=="shift"||name=="turn"||name=="still"||name=="block"||name=="wrap")
            {
                Assert.True(rows.All(row=>row.solid.mask==7&&!row.solid.ground&&!row.solid.wall));
                if(name=="shift"){Assert.Greater(b.item.p.y-a.item.p.y,.005f);Assert.Less(angle,2);}
                else if(name=="still"){Assert.Less(angle,1);Assert.Less(delta,.0001f);}
                else {Assert.Greater(angle,15);Assert.Less(delta,.003f);}
            }
            else if(name=="open")
            {
                Assert.True(rows.Skip(40).Any(row=>row.solid.mask==0&&row.solid.v.z<-.1f));
                Assert.True(b.ground&&b.mask==0);
            }
            else if(name=="impact")Assert.True(rows.Any(r=>r.solid.peer)&&rows.Any(r=>r.solid.wall));
            else if(name=="box")Assert.True(b.ground&&b.omega.magnitude<.1f);
            else Assert.True(rows.Skip(5).Take(70).All(r=>r.solid.ground&&r.solid.omega.magnitude>5&&
                (r.solid.v+Vector3.Cross(r.solid.omega,Vector3.back*.018f)).magnitude<.001f));
        }
        [Test] public void RejectNonPhysicalRecordsAndCommands()
        {
            var m=Mechanism.Load();var first=Trial("shift",m)[0];
            void Bad(System.Action<Row> change)
            {
                var row=JsonUtility.FromJson<Row>(JsonUtility.ToJson(first));
                change(row);
                Assert.Throws<InvalidDataException>(()=>Recording.Validate(row,m,-1));
            }
            Bad(r=>r.solid.wrist.x=.0001f);Bad(r=>r.solid.wristQ=Quaternion.Euler(0,.01f,0));
            Bad(r=>r.solid.item.q=default);Bad(r=>r.solid.item.p.z=float.NaN);
            Bad(r=>r.setup.handGoal.y=.1f);Bad(r=>r.setup.spin=1);Bad(r=>r.setup.mass=0);
            Bad(r=>r.input.source="OPENXR_RIGHT");Bad(r=>r.solid.mask=0);Bad(r=>r.solid.peer=true);
            first.solid.wristQ=new Quaternion(0,0,0,-1);Recording.Validate(first,m,-1);
            var pose=new DexterousPose(m);
            Assert.Throws<System.ArgumentException>(()=>pose.Command(Vector3.right,Quaternion.identity));
            Assert.Throws<System.ArgumentException>(()=>pose.Command(Vector3.zero,default));
        }
        [Test] public void OfflineLossAndZeroFrictionCannotKeepAnObjectByCommand()
        {
            var m=Mechanism.Load();
            foreach(bool lost in new[]{false,true})
            {
                var s=DexterityWorld.Config(Arena.Palm);
                var engine=new Session(m);Row row=null;
                for(int i=0;i<90;i++)
                {
                    if(i==32){if(lost)s.offline=true;else s.friction=0;}
                    var input=new Sample{source="MANUAL",time=i*.025,frame=i,manual=DexterousPose.Neutral()};
                    row=engine.Run(input,input.time,true,s);
                    if(i==31)Assert.AreEqual(7,row.solid.mask);
                    if(i>=32&&lost){Assert.AreEqual(0,row.solid.mask);Assert.False(row.feedback.valid);}
                    Recording.Validate(row,m,-1);
                }
                Assert.Less(row.solid.item.p.z,.10f);
            }
        }
        [Test] public void FreeSpinAndOffAxisResponseAreNotDrivenByTheTimeline()
        {
            var m=Mechanism.Load();var cfg=DexterityWorld.Config(Arena.Roll);
            cfg.friction=0;cfg.spin=0;
            var w=new DexterityWorld(m,cfg);var q=new float[13];
            for(int i=0;i<36;i++)
            {
                var x=w.Advance(q,q,cfg,.025f,true);
                Assert.Less(x.omega.magnitude,.001f);Assert.AreEqual(.3f,x.v.y,1e-5f);
            }
            cfg.launch=0;cfg.spin=13;
            var spin=new DexterityWorld(m,cfg);var r=spin.Advance(q,q,cfg,.025f,true);
            Assert.AreEqual(13,r.omega.x,.001f);Assert.AreEqual(0,r.v.y,1e-6f);
            cfg.launch=.5f;
            Assert.Throws<System.ArgumentException>(()=>spin.Advance(q,q,cfg,.025f,true));
        }
        [TestCase(Arena.Palm)][TestCase(Arena.PalmDrum)][TestCase(Arena.PalmBox)]
        public void RepeatedReversalAndHold(Arena mode)
        {
            var model=Mechanism.Load();var s=DexterityWorld.Config(mode);
            var engine=new Session(model);var ik=new DexterousPose(model);
            Vector3 start=default;Quaternion first=default;
            float min=0,max=0,worst=0,drift=0,turn=0;
            for(int i=0;i<720;i++)
            {
                float phase=i<40||i>=520?0:(i-40)*PI/80;
                var q=ik.Command(Vector3.up*(.0034f*Sin(phase)),
                    Quaternion.AngleAxis(13*Sin(phase),ik.TurnAxis(mode)));
                worst=Max(worst,ik.Residual);
                var x=engine.Run(new Sample{source="MANUAL",manual=q,time=i*.025,frame=i},i*.025,true,s).solid;
                Assert.AreEqual(7,x.mask,$"frame {i}");
                Assert.False(x.wall||x.ground);
                if(i==39){start=x.item.p;first=x.item.q;}
                if(i>=40)
                {
                    float d=x.item.p.y-start.y;min=Min(min,d);max=Max(max,d);
                    turn=Max(turn,Quaternion.Angle(first,x.item.q));
                    if(i>=560)drift=Max(drift,(x.item.p-start).magnitude);
                }
            }
            TestContext.WriteLine($"{mode} range {min*1000}..{max*1000} mm, peak rotation {turn} deg, return error {drift*1000} mm, max finger residual {worst*1000} mm");
            Assert.Less(min,-.0025f);Assert.Greater(max,.0025f);Assert.Greater(turn,10);
            Assert.Less(worst,.00015f);Assert.Less(drift,.0007f);
        }
        [Test] public void Export()
        {
            var m=Mechanism.Load();
            string dir="Results/InspireG2";Directory.CreateDirectory(dir);
            using(var csv=new StreamWriter(dir+"/dexterity.csv"))
            {
                csv.WriteLine("trial,frame,time,wx,wy,wz,wrx,wry,wrz,wrw,px,py,pz,qx,qy,qz,qw,vx,vy,vz,ox,oy,oz,mask,ground,wall,peer,pen,ix,iy,iz,tx,ty,tz,bx,by,bz,"+
                    string.Join(",",Enumerable.Range(0,13).Select(j=>"j"+j)));
                foreach(string name in new[]{"shift","turn","still","open","roll","drum","impact","box","block","wrap"})
                {
                    var rows=Trial(name,m);
                    if(name!="block"&&name!="wrap")foreach(var row in rows)csv.WriteLine(Fields(name,row));
                    string folder=dir+"/dexterity";Directory.CreateDirectory(folder);
                    string path=folder+"/"+name+".jsonl";
                    File.WriteAllLines(path,rows.Select(row=>JsonUtility.ToJson(row)));
                    var played=Recording.Load(path,m);
                    var engine=new Session(m);
                    float maxPos=0,maxAngle=0;
                    foreach(var r in played)
                    {
                        var fresh=engine.Recompute(r,true);
                        maxPos=Max(maxPos,(fresh.solid.item.p-r.solid.item.p).magnitude);
                        var delta=fresh.solid.item.q*Quaternion.Inverse(r.solid.item.q);
                        maxAngle=Max(maxAngle,2*Atan2(new Vector3(delta.x,delta.y,delta.z).magnitude,Abs(delta.w))*Rad2Deg);
                        if(name=="impact")Assert.Less((fresh.solid.other.p-r.solid.other.p).magnitude,.00005f);
                    }
                    TestContext.WriteLine($"{name} replay error {maxPos*1000}mm {maxAngle}deg");
                    Assert.Less(maxPos,.00005f);Assert.Less(maxAngle,.1f);
                    if(name=="turn")
                    {
                        string temp=folder+"/"+System.Guid.NewGuid()+".csv";
                        Recording.Csv(temp,played);
                        Assert.AreEqual(1+160*13,File.ReadLines(temp).Count());
                        Assert.True(File.ReadLines(temp).First().EndsWith("solid_json"));
                        File.Copy(temp,folder+"/turn-export.csv",true);
                        File.Delete(temp);
                    }
                }
            }
        }
    }
}
