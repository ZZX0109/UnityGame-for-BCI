// Rehab glove module r10 acceptance: the pinch and bimanual task
// engines. Pure EditMode — constructed frame timelines with known hold
// arithmetic, same recipe as r8.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR10Tests
    {
        static GloveFrame Frame(double timeS, SeatedHandSide hand,
            params float[] bend)
        {
            return new GloveFrame
            {
                Hand = hand,
                TimeS = timeS,
                Provenance = GloveProvenance.Preset,
                SourceId = "test",
                Bend = new[]
                {
                    bend[0], bend[1], bend[2], bend[3], bend[4],
                },
            };
        }

        [Test]
        public void PinchTask_ThumbAndIndexHold_CompletesRep()
        {
            var task = new GlovePinchTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0);
            // open hand anchor
            task.Update(Frame(0.0, SeatedHandSide.Right,
                0f, 0f, 0f, 0f, 0f));
            // thumb+index pinch to 0.7, other fingers stay free (here
            // at 0 — a pinch does not require them)
            for (var i = 1; i <= 4; i++)
                task.Update(Frame(i * 0.25, SeatedHandSide.Right,
                    0.7f, 0.7f, 0f, 0f, 0f));
            Assert.AreEqual(GloveTaskState.Completed, task.State);
            Assert.AreEqual(1, task.RepsCompleted);
            Assert.AreEqual(1f, task.Progress, 1e-5f);
        }

        [Test]
        public void PinchTask_IndexAlone_DoesNotCount()
        {
            var task = new GlovePinchTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0);
            task.Update(Frame(0.0, SeatedHandSide.Right,
                0f, 0f, 0f, 0f, 0f));
            // only the index bends — no thumb, no pinch
            for (var i = 1; i <= 4; i++)
                task.Update(Frame(i * 0.25, SeatedHandSide.Right,
                    0f, 0.8f, 0f, 0f, 0f));
            Assert.AreEqual(0, task.RepsCompleted);
            Assert.AreNotEqual(GloveTaskState.Completed, task.State);
        }

        [Test]
        public void PinchTask_ThreeReps_Sequential()
        {
            var task = new GlovePinchTask(SeatedHandSide.Right, reps: 3,
                holdSeconds: 0.5f.ToSeconds());
            // 3 reps: pinch-hold (2 ticks of 0.5s) then open (1 tick),
            // per rep; the open tick exits the zone and resets hold
            var t = 0.0;
            task.Update(Frame(t, SeatedHandSide.Right,
                0f, 0f, 0f, 0f, 0f));
            for (var rep = 0; rep < 3; rep++)
            {
                t += 0.5;
                task.Update(Frame(t, SeatedHandSide.Right,
                    0.8f, 0.8f, 0f, 0f, 0f));
                t += 0.5;
                task.Update(Frame(t, SeatedHandSide.Right,
                    0.8f, 0.8f, 0f, 0f, 0f)); // hold complete
                t += 0.25;
                task.Update(Frame(t, SeatedHandSide.Right,
                    0f, 0f, 0f, 0f, 0f)); // open resets
            }
            Assert.AreEqual(3, task.RepsCompleted);
            Assert.AreEqual(GloveTaskState.Completed, task.State);
        }

        [Test]
        public void BimanualTask_SymmetricHold_CompletesRep()
        {
            var task = new GloveBimanualTask(SeatedHandSide.Right,
                reps: 1, targetBend: 0.6f, symmetryTolerance: 0.15f,
                holdSeconds: 1.0);
            // anchor pair at t=0
            task.Observe(Frame(0.0, SeatedHandSide.Left,
                0f, 0f, 0f, 0f, 0f));
            task.Observe(Frame(0.0, SeatedHandSide.Right,
                0f, 0f, 0f, 0f, 0f));
            // both hands to 0.7 mean, within tolerance; alternating
            // L/R observations accumulate 0.5s of hold per step, so
            // three steps cover the 1.0s hold
            for (var i = 1; i <= 3; i++)
            {
                task.Observe(Frame(i * 0.5, SeatedHandSide.Left,
                    0.7f, 0.7f, 0.7f, 0.7f, 0.7f));
                task.Observe(Frame(i * 0.5, SeatedHandSide.Right,
                    0.7f, 0.7f, 0.7f, 0.7f, 0.7f));
            }
            Assert.AreEqual(1, task.RepsCompleted);
            Assert.AreEqual(GloveTaskState.Completed, task.State);
            Assert.AreEqual(1f, task.Progress, 1e-5f);
        }

        [Test]
        public void BimanualTask_AsymmetryBlocksTheZone()
        {
            var task = new GloveBimanualTask(SeatedHandSide.Right,
                reps: 1, targetBend: 0.6f, symmetryTolerance: 0.15f,
                holdSeconds: 1.0);
            task.Observe(Frame(0.0, SeatedHandSide.Left,
                0f, 0f, 0f, 0f, 0f));
            task.Observe(Frame(0.0, SeatedHandSide.Right,
                0f, 0f, 0f, 0f, 0f));
            // right hand far ahead of the left: outside the tolerance
            for (var i = 1; i <= 4; i++)
            {
                task.Observe(Frame(i * 0.5, SeatedHandSide.Left,
                    0.2f, 0.2f, 0.2f, 0.2f, 0.2f));
                task.Observe(Frame(i * 0.5, SeatedHandSide.Right,
                    0.8f, 0.8f, 0.8f, 0.8f, 0.8f));
            }
            Assert.AreEqual(0, task.RepsCompleted);
            Assert.AreEqual(GloveTaskState.Waiting, task.State,
                "asymmetric work never enters the hold");
        }

        [Test]
        public void BimanualTask_ErrorPaths()
        {
            var task = new GloveBimanualTask(SeatedHandSide.Right);
            Assert.Throws<ArgumentNullException>(() => task.Observe(null));
            Assert.Throws<ArgumentException>(() =>
                new GloveBimanualTask(SeatedHandSide.Right, reps: 0));
            Assert.Throws<ArgumentException>(() =>
                new GloveBimanualTask(SeatedHandSide.Right,
                    symmetryTolerance: -1f));
            Assert.Throws<ArgumentException>(() =>
                new GlovePinchTask(SeatedHandSide.Right, reps: -1));
        }
    }

    internal static class R10TestExtensions
    {
        public static double ToSeconds(this float f) => f;
    }
}
