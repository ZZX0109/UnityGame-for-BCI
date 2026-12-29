using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public sealed class WrapReturnTests
    {
        // Drive the ordinary session with hand commands. Do not write a load
        // position, establish grip by fiat, or move the tray or wrist base.
        static Row LandAndOpen(float lateral, out Session run, out int next, bool free=false)
        {
            var model = Mechanism.Load();
            var rig = new Session(model);
            var cfg = new Setup { movable=true, freeReturn=free, fixture=Fixture.Cylinder, wrap=true,
                thickness=.100f, diameter=.038f, mass=.060f, friction=.85f };
            Row row=null;
            var open = new float[13];
            int frame = 0;
            void Move(float[] q, int steps)
            {
                for (int i=0; i<steps; i++)
                {
                    double time = frame * .025;
                    row = rig.Run(new Sample { source="MANUAL", time=time, frame=frame++, manual=q },
                        time, false, cfg);
                }
            }
            Move(open,32);
            var closed = GraspPose.Wrap(model,cfg);
            cfg.request="Wrap";
            Move(closed,75);
            Assert.IsTrue(row.motion.grip && row.motion.supported);
            Assert.IsFalse(WrapReturnCheck.Measure(row).Known);
            cfg.handGoal = new Vector3(-.023f,lateral,.059f);
            Move(closed,106);
            Assert.IsTrue(row.motion.grip && !row.motion.supported);
            cfg.handGoal = new Vector3(-.023f,lateral,0);
            Move(closed,84);
            Assert.IsTrue(row.motion.grip && row.motion.supported);
            cfg.request="Release";
            Move(open,46);
            Assert.IsTrue(!row.motion.grip && row.motion.supported);
            run = rig;
            next = frame;
            return row;
        }

        [TestCase(.073f, true)]
        [TestCase(.09f, false)]
        [TestCase(.10f, false)]
        [TestCase(.12f, false)]
        [TestCase(.15f, false)]
        public void PalmEndpointAgainstObservedReturn(float lateral, bool conflict)
        {
            var landed = LandAndOpen(lateral, out var run, out int frame);
            var cfg = landed.setup.Copy();
            var position = landed.motion.position;
            var readout = WrapReturnCheck.Measure(landed);
            Assert.That(readout.Known, Is.True);
            Assert.AreEqual(conflict, readout.Blocked);
            Assert.AreEqual(!conflict, readout.PalmClear);
            if (conflict)
            {
                Assert.AreEqual(5, readout.Pad);
                Assert.That(readout.GapM, Is.EqualTo(-.006f).Within(.00002f));
            }
            // Compare against physical feedback, even for a rejected preview.
            cfg.handGoal = Vector3.zero;
            var open = new float[13];
            Row last = null;
            for (int i=0; i<116; i++)
            {
                double time = frame * .025;
                last = run.Run(new Sample { source="MANUAL", time=time, frame=frame++, manual=open },
                    time, false, cfg);
            }
            Assert.IsTrue(last.motion.supported && !last.motion.grip);
            Assert.Less(Vector3.Distance(position,last.motion.position), .0002f);
            if (conflict) Assert.Greater(last.motion.hand.magnitude,.00015f);
            else Assert.Less(last.motion.hand.magnitude,.00015f);
            TestContext.WriteLine(System.FormattableString.Invariant(
                $"lateral={lateral:R} pad={readout.Pad} gap={readout.GapM:R} measured={last.motion.hand.magnitude:R}"));
        }

        [TestCase(.073f,true)]
        [TestCase(.10f,false)]
        public void FreeWristReturnsWithoutDraggingLoad(float lateral,bool rotate)
        {
            var landed=LandAndOpen(lateral,out var run,out var frame,true);
            var cfg=landed.setup.Copy();
            var rest=landed.motion.position;
            var worldCenter=ContactGeometry.Center(cfg)+rest;
            cfg.handGoal=Vector3.zero;
            Row last=landed;
            float worst=float.PositiveInfinity;
            if(rotate){
                TestContext.WriteLine($"object {worldCenter.ToString("F6")} hand {last.motion.hand.ToString("F6")}");
                foreach(var pad in last.feedback.contacts)
                    TestContext.WriteLine($"{pad.finger} {pad.part} {pad.center.ToString("F6")} {pad.radius:F6}");
            }
            for(int i=0;i<70;i++)
            {
                double t=frame*.025;
                float prior=last.motion.pitchRad;
                last=run.Run(new Sample{source="MANUAL",time=t,frame=frame++,manual=new float[13]},t,false,cfg);
                var m=last.motion;
                Assert.True(m.supported&&!m.grip&&last.feedback.valid);
                Assert.Less(Vector3.Distance(rest,m.position),.0002f);
                Assert.LessOrEqual(Mathf.Abs(prior-m.pitchRad),.03001f);
                Assert.LessOrEqual(Mathf.Abs(m.pitchRad),25f*Mathf.Deg2Rad);
                Assert.True(m.Valid(last.feedback,last.target,cfg));
                foreach(var pad in last.feedback.contacts)
                {
                    float gap=ContactGeometry.Distance(m.hand+m.Attitude*pad.center,cfg,worldCenter,pad.radius,out _,out _);
                    worst=Mathf.Min(worst,gap);
                    Assert.That(gap,Is.EqualTo(pad.gap).Within(.000002f));
                    Assert.GreaterOrEqual(gap,-ContactGeometry.Touch);
                }
            }
            TestContext.WriteLine($"return y={lateral:R} wrist={last.motion.hand.magnitude:R} pitchRad={last.motion.pitchRad:R} minGap={worst:R}");
            Assert.Less(last.motion.hand.magnitude,.00015f);
            Assert.AreEqual(rotate,Mathf.Abs(last.motion.pitchRad)>.01f);
            Assert.AreEqual(rotate,WrapReturnCheck.Measure(last).Blocked);
        }

        [Test]
        public void StaleReleaseMissingZoneAndFalseGoalCannotAuthorizeReturn()
        {
            Assert.IsFalse(WrapReturnCheck.Measure(null).Known);
            var row = LandAndOpen(.073f, out _, out _);
            row.setup.handGoal = new Vector3(0,.15f,0);
            Assert.IsTrue(WrapReturnCheck.Measure(row).Blocked);
            row.feedback.stamp -= .025;
            Assert.IsFalse(WrapReturnCheck.Measure(row).Known);
            row.feedback.stamp = row.input.time;
            row.feedback.zones[7].valid = false;
            Assert.IsFalse(WrapReturnCheck.Measure(row).Known);
            row.feedback.zones[7].valid = true;
            row.feedback.contacts[5].center.x = float.NaN;
            Assert.IsFalse(WrapReturnCheck.Measure(row).Known);
        }
    }
}
