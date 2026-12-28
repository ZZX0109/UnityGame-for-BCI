using UnityEngine;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Globalization;

namespace Neuralife.G2.Tests
{
    public class SequenceTrials
    {
        static string Fields(string name,string phase,Row row)
        {
            var f=row.solid;
            string N(float x)=>x.ToString("R",CultureInfo.InvariantCulture);
            string V(Vector3 v)=>N(v.x)+","+N(v.y)+","+N(v.z);
            string Q(Quaternion k)=>N(k.x)+","+N(k.y)+","+N(k.z)+","+N(k.w);
            return string.Join(",",name,row.input.frame,row.input.time.ToString("R",CultureInfo.InvariantCulture),phase,V(f.wrist),Q(f.wristQ),
                V(f.item.p),Q(f.item.q),V(f.v),V(f.omega),f.mask,f.ground?1:0,N(f.pen),
                V(f.impulse),V(f.twist),string.Join(",",row.feedback.q.Select(N)));
        }
        [TestCase(false,false,false)][TestCase(true,false,false)][TestCase(false,true,false)][TestCase(false,false,true)]
        public void Run(bool spool,bool recover,bool bead)
        {
            var m=Mechanism.Load();
            var s=DexterityWorld.Config(bead?Arena.Bead:spool?Arena.Spool:Arena.Transfer);
            if(recover){s.spawn=new Vector3(.012f,-.043f,0);s.handGoal=FingerWalk.Park(s);}
            var control=new FingerWalk(m,s.arena);var sim=new Session(m);
            int frame=0;Row row=null;
            var start=FingerWalk.Start(s);
            var to=start+new Vector3(.01f,.085f,0);
            var name=bead?"bead":recover?"reacquire":spool?"spool":"ball";
            string dir="Results/InspireG2";Directory.CreateDirectory(dir);
            var path=dir+"/"+(name=="ball"?"sequence":name);
            using var csv=new StreamWriter(path+".csv");
            using var log=new StreamWriter(path+".jsonl");
            csv.WriteLine("trial,frame,time,phase,wx,wy,wz,wrx,wry,wrz,wrw,px,py,pz,qx,qy,qz,qw,vx,vy,vz,ox,oy,oz,mask,ground,pen,ix,iy,iz,tx,ty,tz,"+
                    string.Join(",",Enumerable.Range(0,13).Select(j=>"j"+j)));
            void Advance(string phase,int n)
            {
                for(int i=0;i<n;i++)
                {
                    s.request=phase;var q=control.Next(row?.solid);
                    var x=new Sample{source="MANUAL",time=frame*.025,frame=frame,manual=q};
                    row=sim.Run(x,x.time,true,s);frame++;
                    row.session="sim-r5-"+name;row.code=Environment.GetEnvironmentVariable("G2_SHA");
                    log.WriteLine(JsonUtility.ToJson(row));
                    csv.WriteLine(Fields(name,phase,row));
                }
                var z=row.solid;
                TestContext.WriteLine($"{phase} {frame} pos {z.item.p:F5} mask {z.mask} ground {z.ground} err {control.Error*1000:F3} {control.fault}");
            }
            Advance("rest",20);
            s.handGoal=start+Vector3.forward*.034f;Advance("approach",45);
            s.handGoal=start;Advance("approach",50);
            control.Grip(true);Advance("grasp",48);
            s.handGoal=start+Vector3.forward*.070f;Advance("lift",58);
            s.handGoal=to+Vector3.forward*.070f;Advance("carry",70);
            control.Goal(5,0);Advance("shift",60);
            control.Goal(0,0);Advance("turn",54);
            control.Goal(0,15);Advance("turn",48);
            int n=spool?2:recover?3:12;
            Assert.IsTrue(control.Walk(n,recover?-1:1));Advance("walk",104*n);
            if(spool){control.Goal(0,0);Advance("center",60);}
            s.handGoal=to;Advance("lower",66);
            control.Grip(false);Advance("release",45);
            s.handGoal=to+Vector3.forward*.08f;Advance("retreat",66);
            Assert.True(row.solid.ground&&row.solid.mask==0);
            Assert.Greater(row.solid.item.p.y-start.y,.07f);
            if(recover)
            {
                var p=row.solid.item.p;
                s.handGoal=p+Vector3.forward*.042f;Advance("realign",43);
                s.handGoal=p;Advance("descend",46);
                control.Grip(true);Advance("regrip",48);
                s.handGoal=p+Vector3.forward*.065f;Advance("relift",60);
                s.handGoal=start+Vector3.forward*.065f;Advance("return",70);
                s.handGoal=start;Advance("lower",65);
                control.Grip(false);Advance("release",45);
                s.handGoal=start+Vector3.forward*.08f;Advance("retreat",66);
                Assert.Less((row.solid.item.p-start).magnitude,.01f);
            }
            log.Close();csv.Close();
            var saved=Recording.Load(path+".jsonl",m);
            var replay=new Session(m);float maxPos=0,maxAngle=0;
            foreach(var rec in saved)
            {
                var other=replay.Recompute(rec,true);
                maxPos=Mathf.Max(maxPos,Vector3.Distance(other.solid.item.p,rec.solid.item.p));
                var d=other.solid.item.q*Quaternion.Inverse(rec.solid.item.q);
                maxAngle=Mathf.Max(maxAngle,2*Mathf.Atan2(new Vector3(d.x,d.y,d.z).magnitude,Mathf.Abs(d.w))*Mathf.Rad2Deg);
            }
            TestContext.WriteLine($"replay: {name} {saved.Length} frames, {maxPos*1000} mm {maxAngle} deg");
            Assert.Less(maxPos,.0001f);Assert.Less(maxAngle,.2f);
            Assert.AreEqual(n,control.Completed);
            Assert.AreEqual(2*n,control.Exchanges);
            Row End(string phase)=>saved.Last(z=>z.setup.request==phase);
            var held=End("carry").solid;
            Assert.Greater(held.item.p.z-start.z,.065f);
            Assert.Greater(held.item.p.y-start.y,.080f);
            Assert.That(End("shift").solid.item.p.y-held.item.p.y,Is.EqualTo(.005f).Within(.0003f));
            float degrees=0;
            var last=End("turn").solid.item.q;
            foreach(var z in saved.Where(z=>z.setup.request=="walk"))
            {
                var f=z.solid;int bits=f.mask&7;
                Assert.True(!f.ground&&(bits==3||bits==5||bits==7));
                Assert.Less((f.wrist-held.wrist).sqrMagnitude,1e-12f);
                if(spool||bead)Assert.True(f.meshContacts>0&&f.triangleChecks>=f.meshContacts);
                var d=f.item.q*Quaternion.Inverse(last);
                degrees+=2*Mathf.Atan2((spool?d.z:d.x)*Mathf.Sign(d.w),Mathf.Abs(d.w))*Mathf.Rad2Deg;
                last=f.item.q;
            }
            Assert.Greater(spool||recover?-degrees:degrees,spool?35:recover?100:360);
            Assert.Less(saved.Max(z=>z.solid.pen),.0015f);
            Assert.AreEqual("",control.fault);
        }
    }
}
