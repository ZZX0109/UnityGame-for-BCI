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
        static UltraleapJointSource.LeapHand LeapHandRight(string handedness = "right", long frameId = 77)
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
                FrameId = frameId,
            };
        }

        static Matrix4x4 Identity => Matrix4x4.identity;

        [Test]
        public void MapHand_ConvertsMillimetresToMetres()
        {
            var hand = LeapHandRight();
            var samples = UltraleapJointSource.MapHand(hand, Identity);
            Assert.AreEqual(26, samples.Length);

            // Joint slot 5 (ThumbTip id 6) sampled from joints[4]:
            // 40 mm → 0.04 m.
            Assert.IsTrue(samples[5].IsValid);
            Assert.AreEqual(6, samples[5].JointId);
            Assert.AreEqual(0.04f, samples[5].Pose.position.x, 1e-5f);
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
            // The 26-joint contract's non-Leap slots (ThumbMetacarpal=3,
            // and the four finger METACARPALs 7,12,17,22) carry no Leap
            // measurement: invalid, not invented.
            Assert.IsFalse(samples[2].IsValid, "slot 3 (ThumbMetacarpal) has no Leap source");
            Assert.IsFalse(samples[6].IsValid, "slot 7 (IndexMetacarpal) has no Leap source");
            Assert.IsFalse(samples[11].IsValid, "slot 12 (MiddleMetacarpal) has no Leap source");
            Assert.IsFalse(samples[16].IsValid, "slot 17 (RingMetacarpal) has no Leap source");
            Assert.IsFalse(samples[21].IsValid, "slot 22 (LittleMetacarpal) has no Leap source");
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
                // r2: Start is IDEMPOTENT on the same instance, as documented.
                Assert.IsTrue(source.Start(), "a repeated Start on the running adapter is a no-op success");
                Assert.AreEqual("already-started", source.LastNote);

                Assert.IsTrue(source.IsRunning);
                source.Stop();
                Assert.IsFalse(source.IsRunning);
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "after Stop the stream is closed");

                Assert.IsTrue(source.Start(), "reconnect via Start");
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out var samples));
                Assert.AreEqual(26, samples.Length);
                source.Stop(); // test hygiene: release the authority slot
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
            try
            {
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out var samples));
                StringAssert.Contains("missing", source.LastNote);
            }
            finally
            {
                source.Stop(); // release the authority slot (test hygiene)
            }
        }

        [Test]
        public void OneHandOnly_OtherSideReturnsFalse()
        {
            // Only the right hand is tracked (provider null for left); the
            // tracked side serves ADVANCING service frames (r2: a repeated
            // frame id is a typed stale refusal, so a live hand must advance).
            long frameId = 77;
            var source = new UltraleapJointSource(
                side => side == SeatedHandSide.Right
                    ? LeapHandRight(frameId: frameId++)
                    : (UltraleapJointSource.LeapHand?)null,
                Identity, clock: () => 2.0,
                trackingOriginId: "ul-replay", inputSource: "software-replay");
            source.Start();
            try
            {
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _));
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "the untracked hand reports false without affecting the tracked one");
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "the tracked hand keeps serving (advancing frame id)");
            }
            finally
            {
                source.Stop();
            }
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
                try
                {
                    Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _));
                    Assert.AreEqual(now, source.Timestamp, 1e-9);
                }
                finally
                {
                    source.Stop();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---- r2 (hb-20261203 review): identity, freshness and finite gates ----

        [Test]
        public void R2_DuplicateSubsystem_SecondInstanceRefused_ThenAdmittedAfterStop()
        {
            var go = new GameObject("ulR2a");
            var go2 = new GameObject("ulR2b");
            try
            {
                var first = new UltraleapJointSource(
                    side => LeapHandRight(), Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                var second = new UltraleapJointSource(
                    side => LeapHandRight(), Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");

                Assert.IsTrue(first.Start(), "the first adapter binds");
                Assert.IsFalse(second.Start(), "a SECOND instance cannot bind while one is active");
                Assert.AreEqual("duplicate-subsystem", second.LastNote);

                first.Stop(); // the authority slot is released
                Assert.IsTrue(second.Start(), "after the first stops, the second binds");
                second.Stop(); // test hygiene
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(go2);
            }
        }

        [Test]
        public void R2_HandednessMismatch_IsTypedRefusal()
        {
            var go = new GameObject("ulR2mm");
            try
            {
                // The service reports a RIGHT hand but LEFT is requested.
                var source = new UltraleapJointSource(
                    side => LeapHandRight(), Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();
                try
                {
                    Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                        "a right service frame is never relabelled as left");
                    StringAssert.Contains("handedness-mismatch", source.LastNote);

                    // The matching side still serves.
                    Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                        "the declared-handedness side serves normally");
                }
                finally
                {
                    source.Stop();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R2_DuplicateOrRegressingFrameId_Refused_AdvancingAdmitted()
        {
            var go = new GameObject("ulR2fid");
            try
            {
                long frameId = 100;
                var source = new UltraleapJointSource(
                    side => LeapHandRight(frameId: frameId), Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "the first frame admits");

                frameId = 100; // SAME id: a duplicate service frame
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a duplicate frame id is refused");
                StringAssert.Contains("stale-frame", source.LastNote);

                frameId = 99; // REGRESSING id
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a regressing frame id is refused");

                frameId = 101; // strictly advancing
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a strictly advancing frame id admits");

                // Reconnect: a NEW session disarms the watermark.
                source.Stop();
                source.Start();
                frameId = 100; // below the old ceiling 101
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "after Stop/Start the watermark is disarmed (new session)");
                source.Stop(); // test hygiene
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R2_NonFinitePositionsWristOrClock_Refused()
        {
            var go = new GameObject("ulR2nan");
            try
            {
                var nanJoints = LeapHandRight();
                nanJoints.JointPositionsMm[7] = new Vector3(float.NaN, 0f, 0f);
                var infJoints = LeapHandRight();
                infJoints.JointPositionsMm[3] = new Vector3(0f, float.PositiveInfinity, 0f);
                var nanWrist = LeapHandRight();
                nanWrist.WristPositionMm = new Vector3(0f, 0f, float.NaN);

                var source = new UltraleapJointSource(
                    side => nanJoints, Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a NaN joint position is never served as valid");
                Assert.AreEqual("invalid-frame", source.LastNote);
                source.Stop();

                source = new UltraleapJointSource(
                    side => infJoints, Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "an Infinity joint position is never served as valid");
                source.Stop();

                source = new UltraleapJointSource(
                    side => nanWrist, Identity, clock: () => 1.0,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a NaN optional wrist is never served as valid");
                source.Stop();

                source = new UltraleapJointSource(
                    side => LeapHandRight(), Identity, clock: () => double.NaN,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a non-finite clock never stamps the frame");
                StringAssert.Contains("non-finite-clock", source.LastNote);
                source.Stop();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R2_EmptyIdentitiesAndNonFiniteTransform_RefusedAtConstruction()
        {
            Assert.Throws<ArgumentException>(() => new UltraleapJointSource(
                side => LeapHandRight(), Identity, clock: () => 1.0,
                trackingOriginId: "", inputSource: "software-replay"));
            Assert.Throws<ArgumentException>(() => new UltraleapJointSource(
                side => LeapHandRight(), Identity, clock: () => 1.0,
                trackingOriginId: "ul-replay", inputSource: "   "));
            var bad = Matrix4x4.identity;
            bad.m03 = float.NaN;
            Assert.Throws<ArgumentException>(() => new UltraleapJointSource(
                side => LeapHandRight(), bad, clock: () => 1.0,
                trackingOriginId: "ul-replay", inputSource: "software-replay"));
        }

        [Test]
        public void R2_UnspecifiedSide_IsTypedRefusal()
        {
            var source = new UltraleapJointSource(
                side => LeapHandRight(), Identity, clock: () => 1.0,
                trackingOriginId: "ul-replay", inputSource: "software-replay");
            source.Start();
            try
            {
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Unspecified, out _),
                    "an Unspecified side declares no hand");
                Assert.AreEqual("unspecified-side", source.LastNote);
            }
            finally
            {
                source.Stop();
            }
        }

        // ---- r3 (hb-20261203 review): post-transform finite gate + monotonic timestamp ----

        [Test]
        public void R3_FiniteInputOverflowingTransform_IsRefused()
        {
            // A finite joint near float.MaxValue times a finite large
            // translation overflows MultiplyPoint3x4 to Infinity — the
            // transformed OUTPUT must be finite, or the frame is refused.
            var joints = new Vector3[25];
            for (int i = 0; i < 25; i++)
                joints[i] = new Vector3(i * 10f, 300f + i, i * 5f);
            joints[7] = new Vector3(1e33f, 0f, 0f); // finite mm -> 1e30 m
            var hand = new UltraleapJointSource.LeapHand
            {
                Handedness = "right",
                JointPositionsMm = joints,
                WristPositionMm = joints[0],
                ElbowPositionMm = null,
                FrameId = 1,
            };
            var huge = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(1e20f, 1e20f, 1e20f));
            Assert.Throws<ArgumentException>(() =>
                UltraleapJointSource.MapHand(hand, huge),
                "a finite input whose TRANSFORMED output overflows is refused, never IsValid=true");

            // The optional wrist overflows the same way and is validated.
            var wristHand = new UltraleapJointSource.LeapHand
            {
                Handedness = "right",
                JointPositionsMm = joints,
                WristPositionMm = new Vector3(1e33f, 0f, 0f),
                ElbowPositionMm = null,
                FrameId = 1,
            };
            Assert.Throws<ArgumentException>(() =>
                UltraleapJointSource.MapHand(wristHand, huge),
                "the transformed wrist is validated like every slot");
        }

        [Test]
        public void R3_IncreasingFrameId_RegressingClock_IsRefused()
        {
            var go = new GameObject("ulR3clock");
            UltraleapJointSource source = null;
            try
            {
                double now = 50.0;
                long frameId = 100;
                source = new UltraleapJointSource(
                    side => LeapHandRight(frameId: frameId), Identity, clock: () => now,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _));
                Assert.AreEqual(50.0, source.Timestamp, 1e-9);

                // Frame id INCREASES but the clock REGRESSES: the frame is
                // refused and the published Timestamp never regresses.
                frameId = 101;
                now = 49.0;
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "an increasing frame id cannot publish a regressed timestamp");
                StringAssert.Contains("regressing-clock", source.LastNote);
                Assert.AreEqual(50.0, source.Timestamp, 1e-9,
                    "the published Timestamp stays at the last granted value");

                // A monotonic clock admits normally.
                frameId = 102;
                now = 50.5;
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _));
                Assert.AreEqual(50.5, source.Timestamp, 1e-9);
            }
            finally
            {
                source?.Stop(); // authority-slot hygiene: no leaks across tests
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
            [Test]
        public void R4_OfficialJointBands_NoCrossBandCollisions()
        {
            var hand = LeapHandRight();
            var samples = UltraleapJointSource.MapHand(hand, Identity);

            // Every mapped joint lands strictly inside its OWN official
            // band, and no band-overwriting collision exists: the ring
            // samples are 18..21 (NOT 16..19) and the little samples are
            // 23..26 (NOT 20..23).
            int[] expectedIds =
            {
                1, 2,                    // wrist, palm
                4, 5, 6,                 // thumb Proximal, Distal, Tip
                8, 9, 10, 11,            // index Proximal..Tip
                13, 14, 15, 16,          // middle
                18, 19, 20, 21,          // ring
                23, 24, 25, 26,          // little
            };
            foreach (int jointId in expectedIds)
            {
                Assert.IsTrue(samples[jointId - 1].IsValid,
                    $"joint {jointId} is measured by Leap and valid");
            }

            // The Tip identity is honest: little landmark 20 lands at id 26.
            Assert.AreEqual(26, samples[25].JointId, "little Tip is id 26");
            Assert.AreEqual(21, samples[20].JointId, "ring Tip is id 21");
            Assert.AreEqual(16, samples[15].JointId, "middle Tip is id 16");
            Assert.AreEqual(11, samples[10].JointId, "index Tip is id 11");
            Assert.AreEqual(6, samples[5].JointId, "thumb Tip is id 6");

            // EXACTLY 21 measured slots + 5 declared-absence slots = 26.
            int validCount = 0;
            foreach (var s in samples)
                if (s.IsValid) validCount++;
            Assert.AreEqual(21, validCount,
                "wrist + palm + 19 finger joints measured; 5 metacarpal/CMC slots declared absent");
        }
            [Test]
        public void R5_BilateralReads_NeverPublishBackwardTimestamp()
        {
            // THE REVIEW COUNTEREXAMPLE: Left@clock=50 accepted, then the
            // first Right@clock=1 short-circuits the per-side watermark and
            // publishes Timestamp 50 -> 1 backward. r5: one GLOBAL
            // watermark guards the published Timestamp across both sides.
            var go = new GameObject("ulR5bi");
            UltraleapJointSource source = null;
            try
            {
                double now = 50.0;
                long leftFrameId = 1;
                source = new UltraleapJointSource(
                    side => side == SeatedHandSide.Left
                        ? LeapHandRight("left", frameId: leftFrameId)
                        : LeapHandRight("right", frameId: leftFrameId),
                    Identity, clock: () => now,
                    trackingOriginId: "ul-replay", inputSource: "software-replay");
                source.Start();

                // LEFT at t=50: admitted, publishes 50.
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "the left frame at t=50 admits");
                Assert.AreEqual(50.0, source.Timestamp, 1e-9);

                // RIGHT at t=1 (EARLIER clock, own-side frame id fresh):
                // the cross-side watermark refuses it - the published
                // Timestamp must never regress.
                now = 1.0;
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "the right frame at t=1 is refused: the published Timestamp must not regress");
                StringAssert.Contains("cross-side-clock-regression", source.LastNote);
                Assert.AreEqual(50.0, source.Timestamp, 1e-9,
                    "the published Timestamp stays at 50 (never backward)");

                // A right frame at a MONOTONIC clock admits normally.
                now = 51.0;
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a right frame at a forward clock admits");
                Assert.AreEqual(51.0, source.Timestamp, 1e-9);
            }
            finally
            {
                source?.Stop(); // authority-slot hygiene
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}

