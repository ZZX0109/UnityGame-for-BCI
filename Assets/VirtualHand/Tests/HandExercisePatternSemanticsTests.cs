using System.Collections.Generic;
using NUnit.Framework;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H17-123: known-answer semantics for the four named therapeutic
    /// gestures. The accepted lab contract (HandJointLab.ControlLabels)
    /// maps flexion channel 14 to the LITTLE finger DIP; AllFingers must
    /// cover it, and hook/full/table gestures must have distinct
    /// anatomical target signatures instead of sharing one scalar.
    /// </summary>
    public class HandExercisePatternSemanticsTests
    {
        const int LittleDip = 14;
        const int IndexMcp = 4, IndexPip = 5, IndexDip = 6;
        const int MiddleMcp = 8, MiddlePip = 9, MiddleDip = 10;
        const int RingMcp = 12, RingPip = 13, RingDip = 14;
        const int LittleMcp = 16, LittlePip = 17, LittleDipChannel = 18;

        static Dictionary<int, float> Closed(HandExercisePattern p)
        {
            var d = new Dictionary<int, float>();
            var t = p.ClosedTarget;
            for (int i = 0; i < p.Channels.Count; i++)
                d[p.Channels[i]] = t[i];
            return d;
        }

        [Test]
        public void AllFourGestures_CoverFlexionChannel14_LittleDip()
        {
            Assert.That(HandExercisePattern.FlatHand().Channels, Does.Contain(LittleDip));
            Assert.That(HandExercisePattern.HookFist().Channels,
                Does.Contain(LittleDip));
            Assert.That(HandExercisePattern.FullFist().Channels,
                Does.Contain(LittleDip));
            Assert.That(HandExercisePattern.TableHand().Channels,
                Does.Contain(LittleDip));
        }

        [Test]
        public void HookFullTable_HaveDistinctClosedSignatures()
        {
            var hook = Closed(HandExercisePattern.HookFist());
            var full = Closed(HandExercisePattern.FullFist());
            var table = Closed(HandExercisePattern.TableHand());

            // hook: MCPs extended, IPs fully flexed
            Assert.That(hook[IndexMcp], Is.EqualTo(0f));
            Assert.That(hook[IndexPip], Is.EqualTo(1f));
            Assert.That(hook[RingDip], Is.EqualTo(1f));
            Assert.That(hook[LittleDipChannel], Is.EqualTo(1f));

            // full fist: EVERY channel fully flexed (incl. MCPs)
            Assert.That(full[IndexMcp], Is.EqualTo(1f));
            Assert.That(full[LittleMcp], Is.EqualTo(1f));
            Assert.That(full[IndexDip], Is.EqualTo(1f));

            // table hand: MCPs half flexed, IPs extended
            Assert.That(table[IndexMcp], Is.EqualTo(0.5f));
            Assert.That(table[IndexPip], Is.EqualTo(0f));
            Assert.That(table[MiddleDip], Is.EqualTo(0f));

            // pairwise distinct signatures on the shared channel list
            Assert.That(hook[IndexMcp], Is.Not.EqualTo(full[IndexMcp]));
            Assert.That(hook[IndexPip], Is.Not.EqualTo(table[IndexPip]));
            Assert.That(full[IndexMcp], Is.Not.EqualTo(table[IndexMcp]));
        }

        [Test]
        public void KnownAnswer_PhaseInterpolation_IsContinuousAndBounded()
        {
            var hook = HandExercisePattern.HookFist();
            var at0 = hook.TargetAt(0f);
            var atHalf = hook.TargetAt(0.5f);
            var at1 = hook.TargetAt(1f);

            for (int i = 0; i < hook.Channels.Count; i++)
            {
                Assert.That(at0[i], Is.EqualTo(hook.OpenTarget[i]));
                Assert.That(at1[i], Is.EqualTo(hook.ClosedTarget[i]));
                // midpoint is the exact average (linear interpolation)
                Assert.That(atHalf[i],
                    Is.EqualTo((hook.OpenTarget[i] + hook.ClosedTarget[i]) / 2f)
                      .Within(1e-6f));
            }

            // out-of-range phases clamp, staying finite and in 0..1
            var clamped = hook.TargetAt(-1f);
            var over = hook.TargetAt(2f);
            for (int i = 0; i < clamped.Length; i++)
            {
                Assert.That(clamped[i], Is.EqualTo(at0[i]));
                Assert.That(over[i], Is.EqualTo(at1[i]));
            }
        }

        [Test]
        public void FingerGroupChannels_MatchAcceptedLabLabels()
        {
            // the accepted labels: Index MCP/PIP/DIP at 4,5,6 ...
            var index = HandExercisePattern.SingleFinger("index");
            CollectionAssert.AreEqual(new[] { 4, 5, 6 }, index.Channels);
            var little = HandExercisePattern.SingleFinger("little");
            CollectionAssert.AreEqual(new[] { 16, 17, 18 }, little.Channels);

            // spread/opposition channels (3,7,11,15,19) stay excluded
            foreach (int c in index.Channels)
                Assert.That(c % 4, Is.Not.EqualTo(3),
                    "no spread channel may enter a flexion pattern");
        }

        [Test]
        public void FlatHand_IsAllZero_StillCoversAllFifteen()
        {
            var flat = HandExercisePattern.FlatHand();
            Assert.That(flat.Channels.Count, Is.EqualTo(15));
            var closed = Closed(flat);
            foreach (var kv in closed)
                Assert.That(kv.Value, Is.EqualTo(0f));
        }
    }
}
