using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Wheelchair.Tests
{
    public class E50ResponseTests
    {
        const float Dt=.02f;
        static DifferentialDrive Ready(WheelchairProfile p)
        {
            var drive=new DifferentialDrive(p);
            drive.Tick(Vector2.zero,true,0,true,false,Dt);
            Assert.IsTrue(drive.Authorized);
            return drive;
        }

        static float Push(DifferentialDrive d,Vector2 stick,int count,bool slow=false)
        {
            float distance=0;
            for(int i=0;i<count;i++)
            {
                d.Tick(stick,true,0,false,slow,Dt);
                distance+=d.Speed*Dt;
            }
            return distance;
        }

        [TestCase(1,.15f)]
        [TestCase(3,.39f)]
        [TestCase(5,.60f)]
        public void PreviewGearsAndReverseBrake(int gear,float cap)
        {
            var p=WheelchairProfile.E50Preview();
            p.gear=gear;
            var d=Ready(p);
            Push(d,Vector2.up,80);
            Assert.AreEqual(cap,d.Speed,1e-5);
            Push(d,Vector2.down,1);
            Assert.AreEqual(cap-.016f,d.Speed,1e-5);
            Push(d,Vector2.down,100);
            Assert.AreEqual(-cap/2,d.Speed,1e-5);
            Push(d,Vector2.down,40,true);
            Assert.LessOrEqual(Mathf.Abs(d.Speed),Mathf.Min(.15f,cap/2)+1e-5f);
        }

        [Test]
        public void InvalidNormalizedAxisDoesNotMove()
        {
            var d=Ready(WheelchairProfile.E50Preview());
            d.Tick(new Vector2(1.1f,0),true,0,false,false,Dt);
            Assert.IsFalse(d.Authorized);
            Assert.AreEqual(0,d.Omega);
        }

        [Test]
        public void PreviewCenterRollsButInvalidOrStoppedDisarms()
        {
            var p=WheelchairProfile.E50Preview();
            var d=Ready(p);
            Push(d,Vector2.up*.12f,20);
            Assert.AreEqual(0f,d.Speed);
            Push(d,Vector2.up*.56f,70);
            Assert.AreEqual(.6f*Mathf.Pow(.5f,1.35f),d.Speed,1e-5);
            Push(d,Vector2.up,80);
            Assert.AreEqual(.21904f,Push(d,Vector2.zero,38),1e-5);
            Assert.AreEqual(0f,d.Speed);
            Assert.IsTrue(d.Authorized);
            Push(d,Vector2.up,8);
            d.Tick(Vector2.up,true,.25,false,false,Dt);
            Assert.AreEqual(0f,d.Speed);
            Assert.IsFalse(d.Authorized);
            d.Tick(Vector2.up,true,0,true,false,Dt);
            Assert.IsFalse(d.Authorized);
            d.Tick(Vector2.zero,true,0,true,false,Dt);
            Assert.IsTrue(d.Authorized);
            p.gear=0;
            Push(d,Vector2.up,1);
            Assert.IsFalse(d.Authorized);
            Assert.AreEqual(0f,d.Speed);
        }

        [Test]
        public void PreviewTurnRampsAndCoastsToRest()
        {
            var d=Ready(WheelchairProfile.E50Preview());
            float yaw=0;
            for(int i=0;i<141;i++)
            {
                Push(d,i<129 ? Vector2.right : Vector2.zero,1);
                yaw-=d.Omega*Mathf.Rad2Deg*Dt;
                if (i==0) Assert.AreEqual(-3.5f,d.Omega*Mathf.Rad2Deg,1e-4);
            }
            Assert.AreEqual(90.3f,yaw,.002f);
            Assert.AreEqual(0f,d.Omega);
        }

        [Test]
        public void GearReplayAndProfileGuard()
        {
            var p=WheelchairProfile.E50Preview();
            var go=new GameObject("simulation sample");
            string root=Path.Combine(Application.temporaryCachePath,"E50-"+Guid.NewGuid().ToString("N"));
            string dir;
            try
            {
                using(var log=new TrialRecorder(root,"Desktop",p,.9f,Dt,Vector2.zero))
                {
                    dir=log.Folder;
                    foreach(int gear in new[] {5,3})
                    {
                        p.gear=gear;
                        log.Record(new DriveSample {Valid=true,Axis=Vector2.up},.4f,-.3f,.5f,
                            go.transform,Vector2.zero,true,new DockingTask(),Dt);
                    }
                }
                Assert.IsTrue(TrialReplay.IsE50(dir));
                Assert.AreEqual(5,TrialReplay.InitialGear(dir));
                var fresh=WheelchairProfile.E50Preview();
                var rep=new TrialReplay(dir,fresh,Vector2.zero,Dt);
                rep.Next(null,null);
                Assert.AreEqual(5,fresh.gear);
                rep.Next(null,null);
                Assert.AreEqual(3,fresh.gear);
                using(var f=File.OpenText(Path.Combine(dir,"motion.csv")))
                {
                    var s=E50Series.Read(f);
                    Assert.AreEqual("simulated",s.Source);
                    Assert.AreEqual(.4f,s.Samples[0].CommandSpeed);
                    Assert.AreEqual(.2f,s.Samples[0].Speed);
                    Assert.Greater(s.Samples[0].YawRate.Value,0);
                }
                fresh.gear=5;
                fresh.speedRatios[0]=.1f;
                Assert.Throws<InvalidDataException>(()=>new TrialReplay(dir,fresh,Vector2.zero,Dt));
                File.AppendAllText(Path.Combine(dir,"motion.csv"),"broken");
                Assert.Throws<InvalidDataException>(()=>new TrialReplay(dir,WheelchairProfile.E50Preview(),Vector2.zero,Dt));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                if (Directory.Exists(root)) Directory.Delete(root,true);
            }
        }

        [TestCase("Indoor3/40202fff363b42ef9bd1b7cf5938e282",726)]
        [TestCase("Indoor3/997ebe74ca8d4e37ac45a6ddc96b97cc",446)]
        [TestCase("Docking/14b8184b2b334eedb38edf1524b1310b",421)]
        [TestCase("Docking/95dccf72f41945d4b32753e5faf39f1c",716)]
        public void LegacyArchiveKeepsFullProfileCheck(string trial,int count)
        {
            string dir="evidence/Wheelchair/"+trial;
            var profile=new WheelchairProfile();
            var target=new Vector2(1.47f,4.5f);
            Assert.AreEqual(count,new TrialReplay(dir,profile,target,Dt).Count);
            profile.track+=.001f;
            Assert.Throws<InvalidDataException>(()=>new TrialReplay(dir,profile,target,Dt));
            Assert.Throws<InvalidDataException>(()=>new TrialReplay(dir,WheelchairProfile.E50Preview(),target,Dt));
        }

        const string Observation="run,video,camera,100,20000,True,,,,0.5,,,,1,2,359,axle_xz,flat";
        static E50Series Parse(params string[] rows)
            => E50Series.Read(new StringReader(E50Series.Header+"\n"+string.Join("\n",rows)));

        [Test]
        public void OfflineMissingFieldsClockGapsAndWrappedHeading()
        {
            var a=Parse(Observation,Observation.Replace(",100,",",60100,").Replace("True","False"));
            Assert.AreEqual(1,a.GapCount);
            Assert.AreEqual(1,a.InvalidCount);
            Assert.IsNull(a.Samples[0].XAxis);
            Assert.IsNull(a.Samples[0].Speed);
            Assert.AreEqual(.5f,a.Samples[0].CommandSpeed);
            var b=Parse(Observation.Replace(",100,",",300,").Replace(",359,",",1,"));
            Assert.AreEqual(0,a.Compare(b,0,50).Pairs);
            var diff=a.Compare(b,-200,50);
            Assert.AreEqual(1,diff.Pairs);
            Assert.AreEqual(4,diff.HeadingSq);
            Assert.AreEqual(0,diff.Speeds);
            Assert.IsNull(E50Series.Difference.Rms(diff.SpeedSq,diff.Speeds));
        }

        [Test]
        public void RejectClockUnitAndCoordinateErrors()
        {
            Assert.Throws<InvalidDataException>(()=>Parse(Observation,Observation.Replace(",100,",",90,")));
            Assert.Throws<InvalidDataException>(()=>Parse(Observation,Observation));
            Assert.Throws<InvalidDataException>(()=>Parse(Observation.Replace(",1,2,",",,2,")));
            Assert.Throws<InvalidDataException>(()=>Parse(Observation.Replace("359","NaN")));
            Assert.Throws<InvalidDataException>(()=>E50Series.Read(new StringReader(
                E50Series.Header.Replace("x_m","x_mm")+"\n"+Observation)));
        }

        [Test]
        public void RejectMixedSourcesAndUnmatchedReferences()
        {
            var next=Observation.Replace(",100,",",20100,");
            Assert.Throws<InvalidDataException>(()=>Parse(Observation,next.Replace("video","device")));
            Assert.Throws<InvalidDataException>(()=>Parse(Observation,next.Replace("camera","other")));
            Assert.Throws<InvalidDataException>(()=>Parse(Observation.Replace("video","unknown")));
            var original=Parse(Observation);
            var other=Parse(Observation.Replace("axle_xz","front_wheel"));
            Assert.Throws<InvalidDataException>(()=>original.Compare(other,0,0));
        }
    }
}
