using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-022 targeted EditMode tests: the Ultraleap adapter's mm→m
    /// conversion, declared Leap-frame transform, lifecycle semantics
    /// (duplicate subsystem, service missing, one hand, reconnect) and the
    /// ITrackedJointSource seam. Software-only; no Leap service involved.
    /// </summary>
    public class UltraleapJointSourceTests
    {
        static UltraleapJointSource.LeapHand LeapHandRight(string handedness = "right")
        {
            var joints = new Vector3[25];
            for (int i = 0; i < 25; i++)
                joints[i] = new Vector3(i * 10f, 300f + i, i * 5f); // mm
            return new UltraleapJointSource.LeapHand
            {
                Handedness = handedness,
                JointPositionsMm = joints,
                WristPositionMm = joints[0],
                ElbowPositionMm = null, // arm absent
                FrameId = 77,
            };
        }

        static Matrix4x4 Identity => Matrix4x4.identity;

        [Test]
        public void MapHand_ConvertsMillimetresToMetres()
        {
            var hand = LeapHandRight();
            var samples = UltraleapJointSource.MapHand(hand, Identity);
            Assert.AreEqual(26, samples.Length);

            // Joint slot 5 (thumb tip, id 5) sampled from joints[4]:
            // 40 mm → 0.04 m.
            Assert.IsTrue(samples[4].IsValid);
            Assert.AreEqual(0.04f, samples[4].Pose.position.x, 1e-5f);
        }

        [Test]
        public void MapHand_AppliesDeclaredLeapFrameTransform()
        {
            var hand = LeapHandRight();
            var rot = Quaternion.Euler(0f, 180f, 0f);
            var shift = Matrix4x4.TRS(new Vector3(0f, 1f, 0f), rot, Vector3.one);
            var samples = UltraleapJointSource.MapHand(hand, shift);

            // joints[0] = (0,300,0) mm → (0,0.3,0) m, rotated 180° about Y
            // (x,z negate) then +1 y: (0,1.3,0).
            Assert.AreEqual(0f, samples[0].Pose.position.x, 1e-5f);
            Assert.AreEqual(1.3f, samples[0].Pose.position.y, 1e-5f);
            Assert.AreEqual(0f, samples[0].Pose.position.z, 1e-5f);
        }

        [Test]
        public void UnprovidedJoints_StayInvalid_NothingInvented()
        {
            var hand = LeapHandRight();
            var samples = UltraleapJointSource.MapHand(hand, Identity);
            // The 26-joint contract's non-Leap slots (spread/palm-adjacent
            // ids like 6,7 and 24,25) carry no Leap measurement: invalid,
            // not invented.
            Assert.IsFalse(samples[5].IsValid, "slot 6 (id 6) has no Leap source");
            Assert.IsFalse(samples[23].IsValid, "slot 24 (id 24) has no Leap source");
        }

        [Test]
        public void InvalidHandedness_IsRejected()
        {
            var hand = LeapHandRight("both");
            Assert.Throws<ArgumentException>(() =>
                UltraleapJointSource.MapHand(hand, Identity));
        }

        [Test]
        public void WrongJointCount_IsRejected()
        {
            var hand = LeapHandRight();
            hand.JointPositionsMm = new Vector3[24];
            Assert.Throws<ArgumentException>(() =>
                UltraleapJointSource.MapHand(hand, Identity));
        }

        // ---- lifecycle ----------------------------------------------------

        [Test]
        public void StartStop_LifecycleAndDuplicateSubsystemRefusal()
        {
            var go = new GameObject("ulCam");
            try
            {
                var source = new UltraleapJointSource(
                    side => LeapHandRight(), Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");

                Assert.IsTrue(source.Start(), "first Start binds");
                Assert.IsFalse(source.Start(), "a second binding while active is refused");
                StringAssert.Contains("duplicate", source.LastNote);

                Assert.IsTrue(source.IsRunning);
                source.Stop();
                Assert.IsFalse(source.IsRunning);
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "after Stop the stream is closed");

                Assert.IsTrue(source.Start(), "reconnect via Start");
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out var samples));
                Assert.AreEqual(26, samples.Length);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ServiceMissing_ReturnsFalse_TypedNote()
        {
            var source = new UltraleapJointSource(
                side => null, Identity, clock: () => 1.0,
                trackingOriginId: "ul-replay", inputSource: "software-replay");
            source.Start();
            Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out var samples));
            StringAssert.Contains("missing", source.LastNote);
        }

        [Test]
        public void OneHandOnly_OtherSideReturnsFalse()
        {
            // Only the right hand is tracked (provider null for left).
            var source = new UltraleapJointSource(
                side => side == SeatedHandSide.Right ? LeapHandRight() : (UltraleapJointSource.LeapHand?)null,
                Identity, clock: () => 2.0,
                trackingOriginId: "ul-replay", inputSource: "software-replay");
            source.Start();
            Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _));
            Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                "the untracked hand reports false without affecting the tracked one");
            Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                "the tracked hand keeps serving");
        }

        [Test]
        public void ArmAbsent_IsDeclaredAbsence_NoCrash()
        {
            var hand = LeapHandRight();
            hand.ElbowPositionMm = null; // arm not in view
            var samples = UltraleapJointSource.MapHand(hand, Identity);
            // Wrist/palm remain valid; nothing arm-derived was invented.
            Assert.IsTrue(samples[0].IsValid);
            Assert.IsTrue(samples[1].IsValid);
        }

        [Test]
        public void SeamContract_FieldsFlowThrough()
        {
            var go = new GameObject("ulCam2");
            try
            {
                double now = 42.0;
                var source = new UltraleapJointSource(
                    side => LeapHandRight(), Identity, clock: () => now,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();
                Assert.AreEqual("ul-replay", source.TrackingOriginId);
                Assert.AreEqual("software-replay", source.InputSource);
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _));
                Assert.AreEqual(now, source.Timestamp, 1e-9);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
