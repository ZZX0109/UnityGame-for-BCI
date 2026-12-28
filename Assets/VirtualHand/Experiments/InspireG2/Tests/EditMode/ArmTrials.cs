using NUnit.Framework;
using System;
using System.Linq;
using System.Globalization;
using System.IO;
using UnityEngine;
using UFrame=UnityEngine.Pose;
namespace Neuralife.G2.Tests
{
    public class ArmTrials
    {
        [SetUp] public void EnsureOutput()=>Directory.CreateDirectory(D);
        static string D => (Environment.GetEnvironmentVariable("NL_ARM_TRIALS") ?? "Results/InspireG2")
            + Path.DirectorySeparatorChar;
        static Setup Config()
        {
            var s=AdaptiveGrip.Config(0,.044f,new Vector3(-.016f,-.042f,0));
            s.arm=true;s.armQ=DexArm.Seed();return s;
        }
        [Test] public void ImpossibleFlangeDoesNotDisturbSeed()
        {
            var a = new DexArm();
            var q = DexArm.Seed();
            var initial = (float[])q.Clone();
            var target = a.FK(q);
            target.position += Vector3.right * 2;
            int iterations = 0;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 256; i++)
            {
                Array.Copy(initial, q, 7);
                if (a.Solve(target, q)) Assert.Fail("Outside link envelope");
                iterations += a.iterations;
            }
            timer.Stop();
            Debug.Log($"ArmOutside checks=256 iterations={iterations} ms={timer.Elapsed.TotalMilliseconds:F3}");
            Assert.AreEqual(0, iterations);
            CollectionAssert.AreEqual(initial, q);
            Assert.Greater(a.residual, 0f);
        }

        [Test] public void ReachBoundPreservesLegalPosesAtMovingBase()
        {
            var a = new DexArm();
            var random = new System.Random(1228);
            var q = new float[7];
            for (int n = 0; n < 1024; n++)
            {
                a.root = new UFrame(new Vector3(.23f, -.16f, .51f), Quaternion.Euler(n, n * .25f, -15f));
                for (int k = 0; k < q.Length; k++)
                {
                    var link = a.model.joints[k];
                    q[k] = n < 128 ? ((n & (1 << k)) == 0 ? link.lo : link.hi)
                                   : Mathf.Lerp(link.lo, link.hi, (float)random.NextDouble());
                }
                var pose = a.FK(q);
                Assert.True(a.Solve(pose, q), "Rejected legal sample " + n);
                Assert.Less(a.ReachExcessM, .000002f);
            }
        }

        [Test] public void FixedChain()
        {
            var a=new DexArm{root=UFrame.identity};
            Assert.Less((a.mount.position-new Vector3(0,0,-.0365f)).magnitude,1e-7f);
            void Compare(float[] q,Vector3 mm,Quaternion rot)
            {
                var p=a.FK(q);float e=(1000*p.position-mm).magnitude,w=DexArm.Angle(p.rotation,rot);
                TestContext.WriteLine($"FK {e} mm {w} deg");Assert.Less(e,.1f);Assert.Less(w,.1f);
            }
            Compare(new float[7],new Vector3(0,-261.59878f,-362.231722f),new Quaternion(.70643378f,.70643378f,-.0308434f,.0308434f));
            Compare(new[]{-.55f,-.24f,.32f,-1.2f,.38f,.42f,-.29f},new Vector3(441.065538f,-270.580577f,-20.742295f),
                new Quaternion(.33413402f,.61372884f,.1457843f,.70031301f));
            Compare(new[]{.25f,-.8f,-.35f,-.64f,.12f,-.4f,.22f},new Vector3(118.800953f,-626.787671f,-105.351644f),
                new Quaternion(.44166372f,.74412889f,.00468432f,.50118202f));
            for(int i=0;i<7;i++)
            {
                var q=new float[7];var u=a.FK(q);
                var axis=a.axes[i];q[i]=.01f;
                var v=a.FK(q);
                Assert.Less((DexArm.Log(v.rotation*Quaternion.Inverse(u.rotation))-axis*.01f).magnitude,.000002f);
                var j=a.model.joints[i];
                foreach(float k in new[]{j.lo,j.hi})
                {
                    q[i]=k;Assert.True(a.model.Legal(q));q[i]+=Mathf.Sign(k)*.001f;Assert.False(a.model.Legal(q));
                }
            }
            var zero=new float[7];var singular=a.FK(zero);
            singular.position+=Vector3.right*.001f;
            a.Solve(singular,zero);
            Assert.True(a.model.Legal(zero)&&float.IsFinite(a.residual)&&a.iterations<=48);
        }

        [Test] public void Reference705()
        {
            var a=new DexArm();var q=DexArm.Seed();
            var s=Config();var c=AdaptiveGrip.Center(s);
            var servo=new ArmDrive(s);var panel=new ArmDrive(s);
            int n=0;
            using(var w=new StreamWriter(D+"arm705.csv"))
            {
                w.WriteLine("sample,mm,deg,track_mm,track_deg,clearance_m,q1,q2,q3,q4,q5,q6,q7,a1,a2,a3,a4,a5,a6,a7,manual_mm,manual_deg,m1,m2,m3,m4,m5,m6,m7");
                foreach(string line in File.ReadLines("Tools/InspireG2/arm-targets.csv").Skip(1))
                {
                    var x=line.Split(',').Select(v=>float.Parse(v,CultureInfo.InvariantCulture)).ToArray();
                    Assert.AreEqual(n++,x[0]);
                    var p=new Vector3(x[2],x[3],x[4]);
                    var rot=new Quaternion(x[5],x[6],x[7],x[8]);
                    Assert.True(a.Solve(new UFrame(p-rot*c,rot),q),"frame "+n);
                    var y=a.FK(q);var err=(y.position+y.rotation*c-p).magnitude*1000;
                    var deg=DexArm.Angle(y.rotation,rot);
                    Assert.Less(err,.5f);Assert.Less(deg,.5f);Assert.True(a.model.Legal(q));
                    s.handGoal=p;s.attitude=rot*Quaternion.Inverse(AdaptiveGrip.Basis);
                    var f=servo.Tick(s,.025f,true,null,true);
                    Assert.IsEmpty(f.stop,"frame "+n);
                    var z=panel.Tick(s,.025f,true,null);
                    Assert.IsEmpty(z.stop,"manual frame "+n);
                    w.WriteLine(string.Join(",",new[]{x[0],err,deg,f.positionError*1000,f.angleError,f.distance}
                        .Concat(q).Concat(f.actual).Concat(new[]{z.positionError*1000,z.angleError}).Concat(z.actual).Select(v=>v.ToString("R",CultureInfo.InvariantCulture))));
                }
            }
            Assert.AreEqual(705,n);
        }

        [Test] public void LocksLimitsClearanceAndRecovery()
        {
            var s=Config();var arm=new ArmDrive(s);var q=(float[])arm.actual.Clone();
            ArmState Run()=>arm.Tick(s,.025f,true,null);
            s.handGoal+=Vector3.right*.045f;
            s.armLocks=127;
            for(int i=0;i<20;i++)Assert.AreEqual("all locked",Run().stop);
            CollectionAssert.AreEqual(q,arm.actual);
            s.armLocks=0;s.armJoint=true;s.armQ[2]=4;Assert.AreEqual("joint limit",Run().stop);
            s.armQ=(float[])q.Clone();s.armLocks=1;s.armQ[0]+=.1f;Assert.AreEqual("joint locked",Run().stop);
            s.armJoint=false;s.armLocks=0;s.handGoal=Vector3.right*2;
            Assert.IsTrue(Run().stop.Contains("IK"));
            CollectionAssert.AreEqual(q,arm.actual);
            s.handGoal=AdaptiveGrip.Park(s);
            Assert.IsEmpty(Run().stop);
            for(int i=0;i<7;i++)
            {
                s.armJoint=true;s.armQ=(float[])arm.actual.Clone();s.armQ[i]+=.012f;
                for(int k=0;k<8;k++)Assert.IsEmpty(Run().stop);
                Assert.Less(Mathf.Abs(s.armQ[i]-arm.actual[i]),1e-5f);
            }
            // Use the original fixed base and real servo. J7 would pass through
            // the table if feedback were replaced by the requested angles.
            s=Config();arm=new ArmDrive(s);
            s.armJoint=true;s.armQ=new float[]{-.54f,0,0,0,0,0,0};
            ArmState collision=null;
            for(int k=0;k<160;k++){collision=Run();if(collision.stop!="")break;}
            StringAssert.Contains("table",collision.stop);
            var safe=new ArmState();ArmClearance.Check(arm.chain,s,safe,null);
            Assert.Greater(safe.distance,0);
            s=Config();s.barrier=true;arm=new ArmDrive(s);
            s.handGoal=new Vector3(.024f,.167f,.022f);
            for(int k=0;k<160;k++){collision=Run();if(collision.stop!="")break;}
            StringAssert.Contains("aperture",collision.stop);
            var self=new ArmState();var local=ArmModel.Inverse(arm.chain.palm);
            ArmClearance.Check(arm.chain,s,self,new[]{local.position+local.rotation*arm.chain.links[2].position});
            StringAssert.Contains("hand",self.nearest);Assert.Less(self.distance,0);
        }
        [Test] public void MissingPacketsHaveNoStaleMotion()
        {
            var s=Config();var m=Mechanism.Load();var runner=new Session(m);
            var hand=new AdaptiveGrip(m,s).Next(null);
            Row Step(int i,double t)=>runner.Run(new Sample{source="MANUAL",manual=hand,time=t,frame=i},t,true,s);
            var r=Step(0,0);s.handGoal+=.03f*Vector3.right;
            var gap=Step(1,.30);
            Assert.AreEqual("gap",gap.boundary);Assert.AreEqual("input gap",gap.solid.arm.stop);
            var later=Step(2,.325);
            CollectionAssert.AreEqual(r.solid.arm.actual,later.solid.arm.actual);
            s.armEpoch++;
            Assert.Greater((Step(3,.35).solid.wrist-r.solid.wrist).magnitude,.0001f);
        }
    }
}
