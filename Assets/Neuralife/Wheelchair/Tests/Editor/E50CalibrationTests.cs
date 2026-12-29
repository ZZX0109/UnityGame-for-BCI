using System;
using System.IO;
using System.Globalization;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class E50CalibrationTests
    {
        const float Dt=.02f;
        const string Row="session,simulated,physics_us,20000,20000,True,5,.2,.3,,,.1,12,1,0,2,axle_xz,flat";

        static E50Series Parse(params string[] rows)
            => E50Series.Read(new StringReader(E50Series.Header+"\n"+string.Join("\n",rows)));

        [Test]
        public void PublishedPairUsesExplicitClockShift()
        {
            string dir=Path.Combine(Application.dataPath,"..","Docs","Wheelchair","E50");
            using var fa=File.OpenText(Path.Combine(dir,"ExampleSynthetic.csv"));
            using var fb=File.OpenText(Path.Combine(dir,"ExamplePartialSynthetic.csv"));
            var a=E50Series.Read(fa);
            var b=E50Series.Read(fb);
            Assert.AreEqual(0,a.Compare(b,0,0).Pairs);
            var d=a.Compare(b,-100000,0);
            Assert.AreEqual(3,d.Pairs);
            Assert.AreEqual(1,b.GapCount);
            Assert.AreEqual(.001,d.LastPositionM.Value,1e-7);
            Assert.AreEqual(0,d.Speeds);
            Assert.IsNull(b.Samples[1].XAxis);
            Assert.IsNull(b.Samples[2].CommandYaw);
            Debug.Log($"[E50 C4] shift=-100000us tolerance=0 pairs={d.Pairs} gaps={b.GapCount} last={d.LastPositionM:R}m");
        }

        [Test]
        public void CrossConditionAndMixedObservationsFailClosed()
        {
            var baseSeries=Parse(Row);
            Assert.Throws<InvalidDataException>(()=>baseSeries.Compare(Parse(Row.Replace("flat","slope")),0,0));
            string next=Row.Replace("physics_us,20000","physics_us,40000");
            foreach(var change in new[]{next.Replace("flat","slope"),next.Replace("physics_us","camera"),
                next.Replace("axle_xz","seat"),next.Replace("session","other"),next.Replace("simulated","video"),
                next.Replace(",20000,True",",30000,True")})
                Assert.Throws<InvalidDataException>(()=>Parse(Row,change));
            foreach(var bad in new[]{Row.Replace("physics_us",""),Row.Replace("axle_xz"," "),
                Row.Replace("flat",""),Row.Replace(",.2,.3,",",.2,,"),Row.Replace("5,.2","6,.2")})
                Assert.Throws<InvalidDataException>(()=>Parse(bad));
            Assert.Throws<InvalidDataException>(()=>baseSeries.Compare(baseSeries,0,-1));
            Assert.AreEqual(1,baseSeries.Compare(Parse(Row.Replace("True,5","True,4")),0,0).GearConflicts);
        }

        [Test]
        public void InvalidNearestFrameDoesNotHideValidObservation()
        {
            var a=Parse(Row);
            var b=Parse(Row.Replace("True","False"),Row.Replace("physics_us,20000","physics_us,25000"));
            Assert.AreEqual(1,b.InvalidCount);
            Assert.AreEqual(0,a.Compare(b,0,4999).Pairs);
            Assert.AreEqual(1,a.Compare(b,0,5000).Pairs);
            Assert.AreEqual(1,Parse(Row,Row.Replace("physics_us,20000","physics_us,26000")).Compare(b,0,5000).Pairs);
        }

        [Test]
        public void RecordedLeftRadiansMatchRightDegreesInBothDirections()
        {
            var p=WheelchairProfile.E50Preview();
            string output=Path.Combine(Application.temporaryCachePath,"E50-yaw-"+Guid.NewGuid().ToString("N"));
            var scene=new GameObject("Synthetic yaw");
            string folder;
            try
            {
                using(var rec=new TrialRecorder(output,"Desktop",p,.9f,Dt,Vector2.zero))
                {
                    folder=rec.Folder;
                    foreach(float omega in new[]{-1.25f,0,1.25f})
                        rec.Record(new DriveSample{Valid=true},0,omega,.625f,scene.transform,
                            Vector2.zero,true,new DockingTask(),Dt);
                }
                using var stream=File.OpenText(Path.Combine(folder,"motion.csv"));
                var samples=E50Series.Read(stream).Samples;
                var legacy=File.ReadAllLines(Path.Combine(folder,"drive.csv"));
                Assert.AreEqual(3,samples.Count);
                for(int i=0;i<3;i++)
                {
                    var row=legacy[i+1].Split(',');
                    void Pair(int col,float degrees)
                    {
                        float radians=float.Parse(row[col],CultureInfo.InvariantCulture);
                        Assert.AreEqual(-radians*Mathf.Rad2Deg,degrees,1e-4f);
                        Assert.AreEqual(radians,-degrees*Mathf.Deg2Rad,1e-6f);
                    }
                    Pair(6,samples[i].CommandYaw.Value);
                    Pair(8,samples[i].YawRate.Value);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(scene);
                if(Directory.Exists(output)) Directory.Delete(output,true);
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void PreviewResponseMatrix(int gear)
        {
            var p=WheelchairProfile.E50Preview();
            p.gear=gear;
            var d=new DifferentialDrive(p);
            float cap=p.forward*p.speedRatios[gear-1], yawCap=p.yawDeg*p.turnRatios[gear-1];
            string root=Environment.GetEnvironmentVariable("NEURALIFE_CHAIR_REPORT");
            if(!string.IsNullOrEmpty(root))Directory.CreateDirectory(Path.Combine(root,"Calibration"));
            using var output=string.IsNullOrEmpty(root)?null:new StreamWriter(Path.Combine(root,"Calibration",$"gear-{gear}.csv"));
            output?.WriteLine("source,profile,period_us,gear,step,phase,stick_x,stick_y,valid,age_s,confirm,authorized,v_m_s,right_deg_s");
            int step=0;
            void Run(string phase,Vector2 axis,int n=1,bool valid=true,double age=0,bool confirm=false)
            {
                for(int j=0;j<n;j++)
                {
                    d.Tick(axis,valid,age,confirm,false,Dt);
                    output?.WriteLine(FormattableString.Invariant($"simulated,{p.revision},20000,{gear},{step},{phase},{axis.x:R},{axis.y:R},{valid},{age:R},{confirm},{d.Authorized},{d.Speed:R},{-d.Omega*Mathf.Rad2Deg:R}"));
                    step++;
                    Assert.LessOrEqual(Mathf.Abs(d.Speed),cap+.00001f);
                    if(!d.Authorized){Assert.AreEqual(0,d.Speed);Assert.AreEqual(0,d.Omega);}
                }
            }
            void Arm()
            {
                Run("neutral_confirm",Vector2.zero,confirm:true);
                Assert.IsTrue(d.Authorized);
            }
            var diagonal=new Vector2(.1f,.1f);
            Assert.Greater(diagonal.magnitude,p.deadzone);
            Run("diagonal_confirm_denied",diagonal,confirm:true);
            Assert.IsFalse(d.Authorized);
            Arm();
            Run("diagonal_axis_deadzone",diagonal,3);
            Assert.AreEqual(0,d.Speed);
            Assert.AreEqual(0,d.Omega);
            Run("forward",Vector2.up,80);
            Assert.AreEqual(cap,d.Speed,1e-5f);
            Run("reverse_brake",Vector2.down);
            Assert.AreEqual(cap-p.braking*Dt,d.Speed,1e-5f);
            Run("reverse",Vector2.down,100);
            Assert.AreEqual(-p.reverse*p.speedRatios[gear-1],d.Speed,1e-5f);
            Run("pivot",Vector2.right,50);
            Assert.AreEqual(0,d.Speed);
            Assert.AreEqual(yawCap,-d.Omega*Mathf.Rad2Deg,1e-4f);
            Run("arc",new Vector2(.55f,.75f),65);
            Assert.Greater(d.Speed,0);Assert.Less(d.Omega,0);
            Run("s_left",new Vector2(-.7f,.63f),40);
            Assert.Greater(d.Omega,0);
            Run("s_right",new Vector2(.7f,.63f),40);
            Assert.Less(d.Omega,0);
            Run("center",Vector2.zero,64);
            Assert.IsTrue(d.Authorized);Assert.AreEqual(0,d.Speed);Assert.AreEqual(0,d.Omega);
            foreach(string fault in new[]{"invalid","expired","park"})
            {
                Run("resume",Vector2.up,20);
                Assert.Greater(d.Speed,0);
                if(fault=="park")d.Stop();
                Run(fault,Vector2.up,valid:fault!="invalid",age:fault=="expired"?p.timeout+.001:0);
                Assert.IsFalse(d.Authorized);
                Run("held_confirm_denied",Vector2.up,3,confirm:true);
                Assert.IsFalse(d.Authorized);
                Run("center_without_consent",Vector2.zero,2);
                Assert.IsFalse(d.Authorized);
                Arm();
            }
        }
    }
}
