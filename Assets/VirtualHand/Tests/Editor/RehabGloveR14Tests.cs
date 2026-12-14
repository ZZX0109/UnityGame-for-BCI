// Rehab glove module r14 acceptance: the cup-hold task engine —
// target-band hold, over-squeeze/slip boundaries, and the lapse grace
// that distinguishes a grip readjustment from putting the cup down.
// Pure EditMode with constructed timelines.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR14Tests
    {
        static GloveFrame Frame(double timeS, params float[] bend)
        {
            return new GloveFrame
            {
                Hand = SeatedHandSide.Right,
                TimeS = timeS,
                Provenance = GloveProvenance.Preset,
                SourceId = "test",
                Bend = new[]
                {
                    bend[0], bend[1], bend[2], bend[3], bend[4],
                },
            };
        }

        static GloveFrame Uniform(double timeS, float bend) =>
            Frame(timeS, bend, bend, bend, bend, bend);

        [Test]
        public void CupHold_InBandCompletes()
        {
            var task = new GloveCupTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0);
            task.Update(Uniform(0.0, 0.6f)); // anchor in-band
            // a steady 0.6 mean bend is inside the default band
            // [0.45, 0.85] — four 0.25s ticks complete the hold
            for (var i = 1; i <= 4; i++)
                task.Update(Uniform(i * 0.25, 0.6f));
            Assert.AreEqual(1, task.RepsCompleted);
            Assert.AreEqual(GloveTaskState.Completed, task.State);
        }

        [Test]
        public void CupHold_OverSqueeze_ExitsBand()
        {
            var task = new GloveCupTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0);
            task.Update(Uniform(0.0, 0.6f));
            for (var i = 1; i <= 2; i++)
                task.Update(Uniform(i * 0.25, 0.6f));
            // squeeze past the band: the cup deforms, hold decays
            task.Update(Uniform(0.75, 0.95f));
            Assert.AreEqual(GloveTaskState.Holding,
                task.State, "grace keeps the hold alive briefly");
            task.Update(Uniform(1.5, 0.95f));
            Assert.AreEqual(0, task.RepsCompleted,
                "sustained over-squeeze loses the cup");
        }

        [Test]
        public void CupHold_GripReadjust_ToleratedWithinLapse()
        {
            var task = new GloveCupTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0, lapseSeconds: 0.3f);
            task.Update(Uniform(0.0, 0.6f));
            // 0.5s in-band, brief readjust (0.2s < 0.3s lapse), back
            for (var i = 1; i <= 2; i++)
                task.Update(Uniform(i * 0.25, 0.6f));
            task.Update(Uniform(0.75, 0.3f)); // readjust dip
            task.Update(Uniform(0.9, 0.6f));  // re-grip in band
            // the hold decayed during the dip but survived
            Assert.AreEqual(GloveTaskState.Holding, task.State);
            // finish the hold after the readjust
            task.Update(Uniform(1.15, 0.6f));
            task.Update(Uniform(1.4, 0.6f));
            task.Update(Uniform(1.65, 0.6f));
            Assert.AreEqual(1, task.RepsCompleted,
                "a brief readjustment does not put the cup down");
        }

        [Test]
        public void CupHold_SustainedSlip_ResetsHold()
        {
            var task = new GloveCupTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0, lapseSeconds: 0.3f);
            task.Update(Uniform(0.0, 0.6f));
            for (var i = 1; i <= 2; i++)
                task.Update(Uniform(i * 0.25, 0.6f));
            // the hand slips below the band for longer than the grace
            task.Update(Uniform(0.75, 0.1f));
            task.Update(Uniform(1.25, 0.1f));
            Assert.AreEqual(0, task.RepsCompleted);
            Assert.AreEqual(GloveTaskState.Waiting, task.State);
        }

        [Test]
        public void ErrorPaths_Construction()
        {
            Assert.Throws<ArgumentException>(() =>
                new GloveCupTask(SeatedHandSide.Right, reps: 0));
            Assert.Throws<ArgumentException>(() =>
                new GloveCupTask(SeatedHandSide.Right,
                    graspBend: 0.9f, squeezeBend: 0.5f),
                "grasp bend must be below squeeze bend");
            Assert.Throws<ArgumentException>(() =>
                new GloveCupTask(SeatedHandSide.Right,
                    lapseSeconds: -1f));
        }
    }
}
