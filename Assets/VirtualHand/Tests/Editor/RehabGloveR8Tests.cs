// Rehab glove module r8 acceptance: the training-task state machines
// (grasp/release and single-finger isolation). Pure EditMode —
// constructed frame timelines with known hold arithmetic.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR8Tests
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
        public void GraspTask_FullRepCounts()
        {
            var task = new GloveGraspTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0);
            Assert.AreEqual(GloveTaskState.Waiting, task.State);

            // anchor the clock with an open hand, then squeeze to 0.7:
            // four 0.25s ticks complete the grasp hold
            task.Update(Uniform(0.0, 0f));
            for (var i = 1; i <= 4; i++)
                task.Update(Uniform(i * 0.25, 0.7f));
            Assert.AreEqual(1, task.UnitsCompletedTickForTest());
            Assert.AreEqual(0, task.RepsCompleted);

            // release to 0.1: four more ticks complete the rep
            for (var i = 5; i <= 8; i++)
                task.Update(Uniform(i * 0.25, 0.1f));
            Assert.AreEqual(1, task.RepsCompleted, "one full rep");
            Assert.AreEqual(GloveTaskState.Completed, task.State);
            Assert.AreEqual(1f, task.Progress, 1e-5f);
        }

        [Test]
        public void GraspTask_HoldBrokenResets()
        {
            var task = new GloveGraspTask(SeatedHandSide.Right, reps: 1,
                holdSeconds: 1.0);
            task.Update(Uniform(0.0, 0f));
            // three ticks inside the grasp zone...
            for (var i = 1; i <= 3; i++)
                task.Update(Uniform(i * 0.25, 0.7f));
            Assert.AreEqual(GloveTaskState.Holding, task.State);
            // ...then the grip slips before the hold completes
            task.Update(Uniform(1.0, 0.3f));
            Assert.AreEqual(GloveTaskState.Waiting, task.State);
            Assert.AreEqual(0, task.RepsCompleted);
            // a partial bend is neither grasp nor release: still waiting
            task.Update(Uniform(1.25, 0.4f));
            Assert.AreEqual(GloveTaskState.Waiting, task.State);
            // re-grip must accumulate a full hold from zero
            for (var i = 6; i <= 9; i++)
                task.Update(Uniform(i * 0.25, 0.7f));
            Assert.AreEqual(1, task.UnitsCompletedTickForTest(),
                "the re-grip completes exactly one hold");
        }

        [Test]
        public void SingleFingerTask_FistDoesNotCount()
        {
            var task = new GloveSingleFingerTask(SeatedHandSide.Right,
                holdSeconds: 1.0);
            Assert.AreEqual(GloveFingers.Thumb, task.CurrentFinger);
            // a fist bends the target finger but also all the others
            for (var i = 1; i <= 5; i++)
                task.Update(Uniform(i * 0.25, 0.7f));
            Assert.AreEqual(0, task.Progress, 1e-6f,
                "the isolation ceiling rejects the fist");
            Assert.AreEqual(GloveTaskState.Waiting, task.State);
        }

        [Test]
        public void SingleFingerTask_CyclesThroughAllFingers()
        {
            var task = new GloveSingleFingerTask(SeatedHandSide.Right,
                holdSeconds: 1.0);
            task.Update(Uniform(0.0, 0f)); // clock anchor, open hand
            for (var finger = 0; finger < GloveFingers.Count; finger++)
            {
                Assert.AreEqual(finger, task.CurrentFinger,
                    "fingers are trained in order");
                for (var t = 1; t <= 4; t++)
                {
                    var bend = new float[GloveFingers.Count];
                    bend[finger] = 0.7f;
                    task.Update(Frame(
                        (finger * 4 + t) * 0.25,
                        bend[0], bend[1], bend[2], bend[3], bend[4]));
                }
            }
            Assert.AreEqual(GloveTaskState.Completed, task.State);
            Assert.AreEqual(1f, task.Progress, 1e-6f);
            Assert.AreEqual(GloveFingers.Little, task.CurrentFinger,
                "the pointer clamps on the last finger");
        }

        [Test]
        public void Progress_StaysWithinUnitRange()
        {
            var task = new GloveGraspTask(SeatedHandSide.Right, reps: 2,
                holdSeconds: 1.0);
            var last = 0f;
            task.Update(Uniform(0.0, 0f)); // clock anchor
            for (var i = 1; i <= 16; i++)
            {
                var bend = i <= 4 ? 0.7f : i <= 8 ? 0.1f :
                    i <= 12 ? 0.7f : 0.1f;
                task.Update(Uniform(i * 0.25, bend));
                Assert.GreaterOrEqual(task.Progress, last - 1e-6f,
                    "progress never goes backwards");
                Assert.LessOrEqual(task.Progress, 1f);
                last = task.Progress;
            }
            Assert.AreEqual(1f, task.Progress, 1e-6f,
                "two reps complete the task");
        }

        [Test]
        public void ErrorPaths_ConstructionAndFrames()
        {
            Assert.Throws<ArgumentException>(() =>
                new GloveGraspTask(SeatedHandSide.Right, reps: 0));
            Assert.Throws<ArgumentException>(() =>
                new GloveGraspTask(SeatedHandSide.Right,
                    graspBend: 0.2f, releaseBend: 0.6f),
                "grasp bend must be above release bend");
            Assert.Throws<ArgumentException>(() =>
                new GloveSingleFingerTask(SeatedHandSide.Right,
                    minBend: 0.2f, isolationCeiling: 0.5f),
                "target window must sit above the isolation ceiling");
            Assert.Throws<ArgumentException>(() =>
                new GloveGraspTask(SeatedHandSide.Right, holdSeconds: 0));

            var task = new GloveGraspTask(SeatedHandSide.Right);
            Assert.Throws<ArgumentNullException>(() =>
                task.Update(null));
            var left = Frame(1.0, 0f, 0f, 0f, 0f, 0f);
            left.Hand = SeatedHandSide.Left;
            Assert.Throws<ArgumentException>(() =>
                    task.Update(left),
                "a right-hand task rejects left-hand frames");
            task.Update(Uniform(2.0, 0.7f));
            Assert.Throws<ArgumentException>(() =>
                task.Update(Uniform(1.0, 0.7f)),
                "frames must be sequential in time");
        }
    }

    internal static class GloveTaskTestExtensions
    {
        /// <summary>Test bridge to the protected unit counter — keeps
        /// the public API to behaviour, not bookkeeping.</summary>
        public static int UnitsCompletedTickForTest(
            this GloveTaskBase task) => (int)typeof(GloveTaskBase)
            .GetProperty("UnitsCompleted",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
            .GetValue(task);
    }
}
