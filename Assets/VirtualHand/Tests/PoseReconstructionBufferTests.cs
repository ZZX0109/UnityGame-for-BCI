using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H04-021: deterministic pose reconstruction across partial tracking
    /// loss. The provenance lattice (has_pose / valid / measured / provenance)
    /// stays separate; loss never relabels data; segments are explicit.
    /// </summary>
    public class PoseReconstructionBufferTests
    {
        static TrackedJointSample[] Samples(int count, float x, bool valid)
        {
            var s = new TrackedJointSample[count];
            for (int i = 0; i < count; i++)
                s[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = new Pose(new Vector3(x, 0, 0), Quaternion.identity),
                    IsValid = valid,
                };
            return s;
        }

        [Test]
        public void FreshPush_PreservesProvenanceLattice()
        {
            var b = new PoseReconstructionBuffer();
            Assert.IsTrue(b.Push(SeatedHandSide.Left, Samples(26, 0.1f, true), 1.0, "device", 1, measured: true));

            var snap = b.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(26, snap.Length);
            Assert.IsTrue(snap[0].HasPose);
            Assert.IsTrue(snap[0].Valid);
            Assert.IsTrue(snap[0].Measured, "measured survives verbatim");
            Assert.AreEqual("device", snap[0].Provenance);
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.HeldCurrentSegment, snap[0].Origin);
        }

        [Test]
        public void PartialLoss_InvalidJointsReplayLastValid_OthersStayFresh()
        {
            var b = new PoseReconstructionBuffer();
            b.Push(SeatedHandSide.Left, Samples(26, 0.1f, true), 1.0, "device", 1, true);

            // frame 2: joints 0..9 drop (invalid), 10..25 stay valid
            var frame = Samples(26, 0.2f, true);
            for (int i = 0; i < 10; i++) frame[i].IsValid = false;
            b.Push(SeatedHandSide.Left, frame, 2.0, "device", 2, true);

            var snap = b.Snapshot(SeatedHandSide.Left);
            // the lost joints replay their last VALID pose (x=0.1)
            Assert.AreEqual(0.1f, snap[0].Pose.position.x, 1e-6f,
                "a lost joint replays the last valid sample, never fabricates");
            Assert.IsTrue(snap[0].HasPose, "has_pose stays true: a trusted sample exists");
            Assert.IsTrue(snap[0].Valid, "valid reflects the replayed sample's validity");
            // the surviving joints show the fresh pose (x=0.2)
            Assert.AreEqual(0.2f, snap[15].Pose.position.x, 1e-6f);
        }

        [Test]
        public void NeverValidJoint_StaysHasPoseFalse_NeverFabricated()
        {
            var b = new PoseReconstructionBuffer();
            var frame = Samples(26, 0.1f, true);
            frame[5].IsValid = false;   // joint 5 has NEVER been valid
            b.Push(SeatedHandSide.Left, frame, 1.0, "device", 1, true);

            var snap = b.Snapshot(SeatedHandSide.Left);
            Assert.IsFalse(snap[5].HasPose, "no trusted sample exists: has_pose stays false");
            Assert.IsFalse(snap[5].Valid);
            Assert.IsFalse(snap[5].Measured);
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.NeverValid, snap[5].Origin);
            Assert.AreEqual(string.Empty, snap[5].Provenance);
        }

        [Test]
        public void MeasuredFlag_IsPreservedVerbatim_NotDerivedFromValidity()
        {
            var b = new PoseReconstructionBuffer();
            // a valid but NOT measured sample (prediction-provenance stream)
            b.Push(SeatedHandSide.Left, Samples(26, 0.1f, true), 1.0, "prediction", 1, measured: false);

            var snap = b.Snapshot(SeatedHandSide.Left);
            Assert.IsTrue(snap[0].Valid);
            Assert.IsFalse(snap[0].Measured, "valid and measured are separate axes");
            Assert.AreEqual("prediction", snap[0].Provenance, "provenance survives verbatim");
        }

        [Test]
        public void SegmentSwitch_LabelsHeldCrossSegment()
        {
            var b = new PoseReconstructionBuffer();
            b.Push(SeatedHandSide.Left, Samples(26, 0.1f, true), 1.0, "device-a", 1, true);
            b.Push(SeatedHandSide.Left, Samples(26, 0.1f, true), 2.0, "device-a", 2, true);

            b.ResetSegment();
            Assert.AreEqual(1, b.Segment);

            // after the switch the new source only reaches joints 20..25
            var frame = Samples(26, 0.5f, false);
            for (int i = 20; i < 26; i++) frame[i].IsValid = true;
            b.Push(SeatedHandSide.Left, frame, 3.0, "device-b", 3, true);

            var snap = b.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(0.1f, snap[0].Pose.position.x, 1e-6f,
                "a joint the new source has not reached holds the previous segment's pose");
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.HeldPreviousSegment, snap[0].Origin,
                "held-across-segment is labelled, never relabelled as fresh");
            Assert.AreEqual(0.5f, snap[22].Pose.position.x, 1e-6f,
                "a joint the new source reached shows the new pose");
        }

        [Test]
        public void StaleSequence_Refused_BufferUntouched()
        {
            var b = new PoseReconstructionBuffer();
            b.Push(SeatedHandSide.Left, Samples(26, 0.1f, true), 1.0, "device", 5, true);

            Assert.IsFalse(b.Push(SeatedHandSide.Left, Samples(26, 0.9f, true), 2.0, "device", 4, true),
                "a stale sequence is refused");

            var snap = b.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(0.1f, snap[0].Pose.position.x, 1e-6f, "the buffer is untouched after a refusal");
        }

        [Test]
        public void WrongSampleCount_Refused()
        {
            var b = new PoseReconstructionBuffer();
            Assert.IsFalse(b.Push(SeatedHandSide.Left, Samples(25, 0.1f, true), 1.0, "device", 1, true));
            Assert.IsFalse(b.Push(SeatedHandSide.Left, null, 1.0, "device", 2, true));
        }

        [Test]
        public void Determinism_SamePushes_SameSnapshots()
        {
            var a = new PoseReconstructionBuffer();
            var b = new PoseReconstructionBuffer();
            foreach (var buf in new[] { a, b })
            {
                buf.Push(SeatedHandSide.Right, Samples(26, 0.1f, true), 1.0, "device", 1, true);
                var frame = Samples(26, 0.2f, true);
                frame[3].IsValid = false;
                buf.Push(SeatedHandSide.Right, frame, 2.0, "device", 2, true);
                buf.ResetSegment();
            }

            var sa = a.Snapshot(SeatedHandSide.Right);
            var sb = b.Snapshot(SeatedHandSide.Right);
            for (int i = 0; i < 26; i++)
            {
                Assert.AreEqual(sa[i].HasPose, sb[i].HasPose);
                Assert.AreEqual(sa[i].Origin, sb[i].Origin);
                Assert.AreEqual(sa[i].Pose.position.x, sb[i].Pose.position.x, 1e-6f);
            }
        }
    }
}
