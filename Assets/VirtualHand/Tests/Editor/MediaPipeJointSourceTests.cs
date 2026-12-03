using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-021 targeted EditMode tests: the 21-to-26 MediaPipe mapping
    /// with explicit provenance boundaries, declared calibration, and the
    /// ITrackedJointSource seam behavior. Software-only — no MediaPipe
    /// package, camera, or device is involved.
    /// </s    summary>
    public class MediaPipeJointSourceTests
    {
        static Vector3[] Landmarks21()
        {
            // Deterministic non-degenerate landmark set: wrist at origin,
            // fingertips on a grid, metacarpals between.
            var l = new Vector3[21];
            l[0] = new Vector3(0f, 0f, 0f);                 // wrist
            for (int i = 1; i < 21; i++)
                l[i] = new Vector3(
                    -0.05f + (i % 4) * 0.03f,
                    0.02f * (i / 4),
                    -0.02f + i * 0.004f);
            return l;
        }

        static Matrix4x4 Identity => Matrix4x4.identity;

        // ---- mapping contract ---------------------------------------------

        [Test]
        public void MapLandmarks_Produces26Slots_WithMeasuredJointsValid()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            Assert.AreEqual(26, mapped.Length);

            // Wrist (id 1) is measured from landmark 0.
            Assert.IsTrue(mapped[0].IsValid);
            Assert.AreEqual(1, mapped[0].JointId);
            Assert.AreEqual(0f, mapped[0].Pose.position.x, 1e-5f);

            // Index MCP (id 8) is measured from landmark 5.
            Assert.IsTrue(mapped[7].IsValid);
            Assert.AreEqual(8, mapped[7].JointId);

            // Thumb tip (id 5) is measured from landmark 4.
            Assert.IsTrue(mapped[4].IsValid);
            Assert.AreEqual(5, mapped[4].JointId);
        }

        [Test]
        public void Palm_IsKinematicInference_FromWristAndMiddleMcp()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            // Palm (id 2, slot 1) is the declared inference joint.
            Assert.IsTrue(mapped[1].IsValid);
            Assert.AreEqual(2, mapped[1].JointId);

            Vector3 wrist = mapped[0].Pose.position;
            Vector3 middleProximal = mapped[12].Pose.position; // joint 13
            Vector3 expected = Vector3.Lerp(wrist, middleProximal, 0.35f);
            Assert.AreEqual(expected.x, mapped[1].Pose.position.x, 1e-5f);
            Assert.AreEqual(expected.y, mapped[1].Pose.position.y, 1e-5f);
        }

        [Test]
        public void ProvenanceMap_NeverClaimsInferenceAsDevice()
        {
            // r2: every MEASURED landmark is a device estimate by
            // definition — the inference boundary lives at the JOINT level
            // (Palm + the four metacarpals), not the landmark level.
            for (int i = 0; i < 21; i++)
                Assert.AreEqual(LandmarkProvenance.DeviceEstimate,
                    MediaPipeJointSource.LandmarkProvenanceMap[i],
                    $"landmark {i} must stay a device estimate");
        }

        // ---- r2 (hb-20261203 review): per-slot provenance, corrected
        // official-ID mapping, identity/finite gates ----

        [Test]
        public void R2_PerSlotProvenance_Measured21_Inferred5_InvalidNull()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(
                Landmarks21(), Identity, 1f, SeatedHandSide.Left, 0.8f);
            Assert.AreEqual(26, mapped.Provenance.Length);

            // The 21 measured slots carry DEVICE_ESTIMATE...
            foreach (var jointId in MediaPipeJointSource.LandmarkToJointId)
                Assert.AreEqual(LandmarkProvenance.DeviceEstimate,
                    mapped.Provenance[jointId - 1],
                    $"measured joint {jointId} must be DEVICE_ESTIMATE");

            // ...the 5 declared inference slots carry KINEMATIC_INFERENCE...
            foreach (var jointId in MediaPipeJointSource.InferredJointIds)
            {
                Assert.AreEqual(LandmarkProvenance.KinematicInference,
                    mapped.Provenance[jointId - 1],
                    $"inferred joint {jointId} must be KINEMATIC_INFERENCE");
                Assert.IsTrue(mapped.Samples[jointId - 1].IsValid,
                    "an inferred slot is still a valid sample");
            }

            // ...and EVERY slot is now declared: no slot is left unnamed.
            for (int i = 0; i < 26; i++)
                Assert.IsNotNull(mapped.Provenance[i], $"slot {i + 1} must declare provenance");
        }

        [Test]
        public void R2_OfficialIdMapping_ThumbTipIs6_LittleTipIs26()
        {
            // r2 corrected mapping, spot-checked against the official layout:
            // thumb CMC→Metacarpal(3), thumb Tip→Tip(6), little Tip→26.
            Assert.AreEqual(3, MediaPipeJointSource.LandmarkToJointId[1]);
            Assert.AreEqual(6, MediaPipeJointSource.LandmarkToJointId[4]);
            Assert.AreEqual(26, MediaPipeJointSource.LandmarkToJointId[20]);
            Assert.AreEqual(21, MediaPipeJointSource.LandmarkToJointId.Length,
                "all 21 landmarks map to exactly one joint each");

            var l = Landmarks21();
            var mapped = MediaPipeJointSource.MapLandmarks(l, Identity, 1f);
            Assert.IsTrue(mapped[25].IsValid, "little Tip (26) is measured");
            Assert.AreEqual(26, mapped[25].JointId);
            Assert.AreEqual(l[20].x, mapped[25].Pose.position.x, 1e-5f);
            Assert.IsTrue(mapped[2].IsValid, "thumb Metacarpal (3) is measured");
            Assert.AreEqual(3, mapped[2].JointId);
        }

        [Test]
        public void R2_InferredMetacarpals_LerpFromWristToEachFingerProximal()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            // Index metacarpal (7): lerp wrist→index Proximal(8) by 0.35.
            Vector3 expected = Vector3.Lerp(
                mapped[0].Pose.position, mapped[7].Pose.position, 0.35f);
            Assert.AreEqual(expected.x, mapped[6].Pose.position.x, 1e-5f);
            Assert.AreEqual(expected.y, mapped[6].Pose.position.y, 1e-5f);
            // Little metacarpal (22): lerp wrist→little Proximal(23).
            Vector3 expectedLittle = Vector3.Lerp(
                mapped[0].Pose.position, mapped[22].Pose.position, 0.35f);
            Assert.AreEqual(expectedLittle.x, mapped[21].Pose.position.x, 1e-5f);
        }

        [Test]
        public void R2_NonFiniteLandmarkOrCalibration_IsRefused()
        {
            var bad = Landmarks21();
            bad[7] = new Vector3(float.NaN, 0f, 0f);
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(bad, Identity, 1f));

            var inf = Landmarks21();
            inf[3] = new Vector3(0f, float.PositiveInfinity, 0f);
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(inf, Identity, 1f));

            var badCal = Matrix4x4.identity;
            badCal.m03 = float.NaN;
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(Landmarks21(), badCal, 1f));
        }

        [Test]
        public void R2_HandednessAndConfidence_AreTypedOutputs_AndGated()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(
                Landmarks21(), Identity, 1f, SeatedHandSide.Right, 0.73f);
            Assert.AreEqual(SeatedHandSide.Right, mapped.Handedness);
            Assert.AreEqual(0.73f, mapped.Confidence, 1e-6f);

            // Identity gate: Unspecified handedness is refused.
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(
                    Landmarks21(), Identity, 1f, SeatedHandSide.Unspecified, 0.5f));
            // Confidence gate: out of 0..1 or non-finite is refused.
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(
                    Landmarks21(), Identity, 1f, SeatedHandSide.Left, 1.2f));
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(
                    Landmarks21(), Identity, 1f, SeatedHandSide.Left, float.NaN));
        }

        [Test]
        public void R2_SourceGates_UnspecifiedSide_BadConfidence_BadClock()
        {
            var go = new GameObject("mpR2");
            try
            {
                Vector3[] served = Landmarks21();
                var source = new MediaPipeJointSource(
                    side => new MediaPipeObservation { Landmarks = served, Confidence = 0.5f },
                    go.transform, 1f,
                    clock: () => 1.0,
                    trackingOriginId: "o", inputSource: "software-replay");

                // Unspecified side declares no hand: nothing is served.
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Unspecified, out _),
                    "an Unspecified side is refused at the seam");

                // A non-finite declared clock is refused before serving.
                var badClockSource = new MediaPipeJointSource(
                    side => new MediaPipeObservation { Landmarks = served, Confidence = 0.5f },
                    go.transform, 1f,
                    clock: () => double.NaN,
                    trackingOriginId: "o", inputSource: "software-replay");
                Assert.IsFalse(badClockSource.TryGetJoints(SeatedHandSide.Left, out _),
                    "a non-finite clock never serves a frame");

                // An out-of-range confidence is refused.
                var badConfidence = new MediaPipeJointSource(
                    side => new MediaPipeObservation { Landmarks = served, Confidence = 1.5f },
                    go.transform, 1f,
                    clock: () => 1.0,
                    trackingOriginId: "o", inputSource: "software-replay");
                Assert.IsFalse(badConfidence.TryGetJoints(SeatedHandSide.Left, out _),
                    "an out-of-range confidence is refused at the seam");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Scale_AppliesExplicitMetres()
        {
            var l = Landmarks21();
            var identity = MediaPipeJointSource.MapLandmarks(l, Identity, 1f);
            var scaled = MediaPipeJointSource.MapLandmarks(l, Identity, 2f);

            Vector3 a = identity[7].Pose.position;   // index MCP
            Vector3 b = scaled[7].Pose.position;
            Assert.AreEqual(a.x * 2f, b.x, 1e-4f);
            Assert.AreEqual(a.y * 2f, b.y, 1e-4f);
            Assert.AreEqual(a.z * 2f, b.z, 1e-4f);
        }

        [Test]
        public void WrongLandmarkCount_IsRejected()
        {
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(new Vector3[20], Identity, 1f));
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(null, Identity, 1f));
        }

        [Test]
        public void NonPositiveScale_IsRejected()
        {
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 0f));
            Assert.Throws<ArgumentException>(() =>
                MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, float.NaN));
        }

        // ---- calibration --------------------------------------------------

        [Test]
        public void Calibrate_AppliesDeclaredRigidTransform()
        {
            var mapped = MediaPipeJointSource.MapLandmarks(Landmarks21(), Identity, 1f);
            var rot = Quaternion.Euler(0f, 90f, 0f);
            var offset = new Vector3(1f, 2f, 3f);
            var calibrated = MediaPipeJointSource.Calibrate(mapped, offset, rot);

            // Wrist: rotate (0,0,0) then translate = exactly the offset.
            Assert.AreEqual(offset, calibrated[0].Pose.position);
            // A non-zero point rotates: (1,0,0) rotated 90° about Y → (0,0,-1).
            Vector3 before = mapped[7].Pose.position;
            Vector3 expected = rot * before + offset;
            Assert.AreEqual(expected.x, calibrated[7].Pose.position.x, 1e-4f);
            Assert.AreEqual(expected.z, calibrated[7].Pose.position.z, 1e-4f);
        }

        // ---- ITrackedJointSource seam ---------------------------------------

        [Test]
        public void Source_ServesMappedSamples_ThroughTheSeam()
        {
            Vector3[]? served = Landmarks21();
            double now = 123.5;
            var go = new GameObject("mpCam");
            try
            {
                var source = new MediaPipeJointSource(
                    side => served,
                    go.transform, 1f,
                    clock: () => now,
                    trackingOriginId: "mediapipe-cpu-replay",
                    inputSource: "software-replay");

                Assert.IsTrue(source.IsRunning);
                Assert.AreEqual("mediapipe-cpu-replay", source.TrackingOriginId);
                Assert.AreEqual("software-replay", source.InputSource);

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out var samples));
                Assert.AreEqual(26, samples.Length);
                Assert.IsTrue(samples[0].IsValid);
                Assert.AreEqual(now, source.Timestamp, 1e-9);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Source_UntrackedHand_ReturnsFalse_WithoutThrowing()
        {
            var go = new GameObject("mpCam2");
            try
            {
                var source = new MediaPipeJointSource(
                    (Func<SeatedHandSide, MediaPipeObservation?>)(side => null), // hand not tracked
                    go.transform, 1f,
                    clock: () => 1.0,
                    trackingOriginId: "mediapipe-cpu-replay",
                    inputSource: "software-replay");
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out var samples));
                Assert.AreEqual(0, samples.Length);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Stop_EndsTheStream()
        {
            var go = new GameObject("mpCam3");
            try
            {
                var source = new MediaPipeJointSource(
                    side => Landmarks21(), go.transform, 1f,
                    clock: () => 1.0,
                    trackingOriginId: "o", inputSource: "software-replay");
                source.Stop();
                Assert.IsFalse(source.IsRunning);
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
            // ---- r3 (hb-20261203 review): observed-vs-requested handedness,
        // observation identity + monotonic observation gate ----

        [Test]
        public void R3_RightObservationToLeftRequest_IsRefusedNeverRelabelled()
        {
            var go = new GameObject("mpR3");
            try
            {
                double now = 1.0;
                var source = new MediaPipeJointSource(
                    side => new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(),
                        Confidence = 0.9f,
                        ObservedHandedness = SeatedHandSide.Right, // service says RIGHT
                        ObservationId = "obs-1",
                        ObservationTimeSeconds = now,
                    },
                    go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");

                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "a right-hand observation is NEVER relabelled into a Left request");
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "the observed side serves normally");
                Assert.AreEqual(SeatedHandSide.Right, source.LastHandedness);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R3_EmptyObservationId_AndDuplicateOrRegressingTime_AreRefused()
        {
            var go = new GameObject("mpR3b");
            try
            {
                double now = 5.0;
                var source = new MediaPipeJointSource(
                    side => new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(),
                        Confidence = 0.9f,
                        ObservedHandedness = side,
                        ObservationId = "", // unnamed observation
                        ObservationTimeSeconds = now,
                    },
                    go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "an unnamed observation can never be audited");

                // Monotonic gate: duplicate (same t) and regressing (older t)
                // observation stamps are refused; a strictly newer one admits.
                double t = 10.0;
                var src2 = new MediaPipeJointSource(
                    side => new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(),
                        Confidence = 0.9f,
                        ObservedHandedness = side,
                        ObservationId = "obs",
                        ObservationTimeSeconds = t,
                    },
                    go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");
                Assert.IsTrue(src2.TryGetJoints(SeatedHandSide.Left, out _), "first admits");
                Assert.IsFalse(src2.TryGetJoints(SeatedHandSide.Left, out _),
                    "a DUPLICATE observation stamp is a replay: refused");
                t = 9.0;
                Assert.IsFalse(src2.TryGetJoints(SeatedHandSide.Left, out _),
                    "a REGRESSING observation stamp is refused");
                t = 10.5;
                Assert.IsTrue(src2.TryGetJoints(SeatedHandSide.Left, out _),
                    "a strictly newer observation admits");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R3_ProvenanceMask_IsDefensiveCopyOnContract()
        {
            var go = new GameObject("mpR3c");
            try
            {
                double now = 1.0;
                var source = new MediaPipeJointSource(
                    side => new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(),
                        Confidence = 0.9f,
                        ObservedHandedness = side,
                        ObservationId = "obs",
                        ObservationTimeSeconds = now,
                    },
                    go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out var samples));

                // The mask is 26 slots, fully declared, and mutating the
                // served array cannot rewrite the adapter's evidence.
                var mask = source.LastProvenance;
                Assert.AreEqual(26, mask.Length);
                Assert.IsNotNull(mask[0], "slot 1 declares provenance");
                mask[0] = "TAMPERED";
                Assert.AreNotEqual("TAMPERED", source.LastProvenance[0],
                    "the served mask is a defensive copy: tampering cannot rewrite it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// r3 adversarial family: BOTH hands tracked, each observation
        /// declaring its own observed side and its own monotonic stamp — each
        /// side must serve from ITS OWN observation, never cross-contaminated.
        /// </summary>
        [Test]
        public void R3_MultiHand_BothServesStayOnTheirOwnObservation()
        {
            var go = new GameObject("mpR3d");
            try
            {
                var handed = new Dictionary<SeatedHandSide, MediaPipeObservation>
                {
                    [SeatedHandSide.Left] = new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(), Confidence = 0.9f,
                        ObservedHandedness = SeatedHandSide.Left,
                        ObservationId = "obs-L", ObservationTimeSeconds = 3.0,
                    },
                    [SeatedHandSide.Right] = new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(), Confidence = 0.9f,
                        ObservedHandedness = SeatedHandSide.Right,
                        ObservationId = "obs-R", ObservationTimeSeconds = 4.0,
                    },
                };
                var source = new MediaPipeJointSource(
                    (System.Func<SeatedHandSide, MediaPipeObservation?>)(side => handed[side]),
                    go.transform, 1f, clock: () => 9.0,
                    trackingOriginId: "mp", inputSource: "software-replay");

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out var left));
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out var right));
                Assert.AreEqual(26, left.Length);
                Assert.AreEqual(26, right.Length);

                // the monotonic ledger is PER SIDE: re-serving the left hand
                // with the SAME stamp stays refused even though the right
                // side advanced in between.
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "the left ledger is independent: the same left stamp is still a replay");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
            // ---- r4 (hb-20261203 review): overflow, clock watermark,
        // identity validation, typed SYNTHETIC provenance ----

        [Test]
        public void R4_FiniteInputOverflowingTransform_Throws()
        {
            var go = new GameObject("mpR4");
            try
            {
                // A finite landmark (1e30 m after scale) times a finite
                // 1e20-scale matrix overflows float - the transformed
                // output must be finite-checked, never IsValid=true.
                var big = Landmarks21();
                big[7] = new Vector3(1e33f, 0f, 0f);
                var huge = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                    new Vector3(1e20f, 1e20f, 1e20f));
                Assert.Throws<ArgumentException>(() =>
                    MediaPipeJointSource.MapLandmarks(big, huge, 1f,
                        SeatedHandSide.Left, 1f),
                    "a transformed overflow is refused, never emitted valid");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R4_RegressingConsumerClock_BilateralReads_NeverPublishBackward()
        {
            var go = new GameObject("mpR4b");
            try
            {
                double now = 10.0;
                MediaPipeObservation obsFor(SeatedHandSide side) => new MediaPipeObservation
                {
                    Landmarks = Landmarks21(),
                    Confidence = 0.9f,
                    ObservedHandedness = side,
                    ObservationId = side + "-obs",
                    ObservationTimeSeconds = side == SeatedHandSide.Left ? 1.0 : 2.0,
                    IdentityProvenance = MediaPipeIdentityProvenance.ServiceObserved,
                };
                var source = new MediaPipeJointSource(
                    side => obsFor(side), go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _));
                Assert.AreEqual(10.0, source.Timestamp, 1e-9);

                // The consumer clock REGRESSES on the right read: the frame
                // is refused and the public Timestamp never moves backward.
                now = 9.0;
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a regressed consumer clock is refused on bilateral reads");
                Assert.AreEqual(10.0, source.Timestamp, 1e-9,
                    "the published Timestamp never regresses");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R4_EmptyIdentities_AreRefusedAtConstruction()
        {
            var go = new GameObject("mpR4c");
            try
            {
                Assert.Throws<ArgumentException>(() => new MediaPipeJointSource(
                    side => (MediaPipeObservation?)null, go.transform, 1f,
                    clock: () => 1.0, trackingOriginId: "", inputSource: "s"));
                Assert.Throws<ArgumentException>(() => new MediaPipeJointSource(
                    side => (MediaPipeObservation?)null, go.transform, 1f,
                    clock: () => 1.0, trackingOriginId: "mp", inputSource: "  "));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R4_CompatPath_TypedSyntheticEcho()
        {
            var go = new GameObject("mpR4d");
            try
            {
                double now = 1.0;
                MediaPipeObservation? captured = null;
                var source = new MediaPipeJointSource(
                    side => Landmarks21(), go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _));
                Assert.AreEqual(SeatedHandSide.Left, source.LastHandedness,
                    "the compat echo declares the requested side");
                // The typed provenance keeps the synthetic identity apart:
                // downstream READS the tag through the typed surface -
                // the compat path's identity is SyntheticEcho, never a
                // service observation.
                Assert.AreEqual(MediaPipeIdentityProvenance.SyntheticEcho,
                    source.LastProviderFrame.IdentityProvenance,
                    "downstream reads the typed identity class of the served frame");
                Assert.IsNotNull(source.LastProvenance, "mask served");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---- r5 (hb-20261203 review + arbitration ruling) -------------------

        [Test]
        public void R5_RefusedFrame_PublishesNothing()
        {
            // F4: a refused frame must not write LastProviderFrame /
            // LastHandedness / LastConfidence, and out samples stays empty.
            var go = new GameObject("mpR5f4");
            try
            {
                double now = 10.0;
                long obsSeq = 1;
                MediaPipeObservation ObsFor(SeatedHandSide side) => new MediaPipeObservation
                {
                    Landmarks = Landmarks21(),
                    Confidence = 0.9f,
                    ObservedHandedness = side,
                    ObservationId = side + "-obs-" + obsSeq,
                    ObservationTimeSeconds = 100.0 + obsSeq++,
                    IdentityProvenance = MediaPipeIdentityProvenance.ServiceObserved,
                };
                var source = new MediaPipeJointSource(
                    side => ObsFor(side), go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");

                // First read admits and publishes the typed record.
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out var first));
                Assert.IsNotNull(source.LastProviderFrame);
                Assert.AreEqual(10.0, source.LastProviderFrame.ConsumerTimestamp, 1e-9);
                Assert.AreEqual(MediaPipeIdentityProvenance.ServiceObserved,
                    source.LastProviderFrame.IdentityProvenance);

                // A REGRESSED consumer clock refuses the next read...
                now = 9.0;
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out var refused));
                // ...and NOTHING observable moved: samples empty, record and
                // echo channels still show the first admitted frame.
                Assert.AreEqual(0, refused.Length, "a refused read serves zero samples");
                Assert.AreEqual(10.0, source.LastProviderFrame.ConsumerTimestamp, 1e-9,
                    "the typed record still shows the last ADMITTED frame");
                Assert.AreEqual(SeatedHandSide.Left, source.LastHandedness,
                    "LastHandedness is untouched by a refusal");
                Assert.AreEqual(10.0, source.Timestamp, 1e-9);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R5_RefusalKeepsLedger_StaleReplayStillRefused()
        {
            // F5: a refusal must NOT clear the per-side monotonic ledger -
            // after Left@obs=5 is accepted, a refusal on Right must leave
            // the ledger intact so a replayed Left@obs=3 is still refused.
            var go = new GameObject("mpR5f5");
            try
            {
                double now = 10.0;
                MediaPipeObservation ObsFor(SeatedHandSide side, double obsTime) =>
                    new MediaPipeObservation
                    {
                        Landmarks = Landmarks21(),
                        Confidence = 0.9f,
                        ObservedHandedness = side,
                        ObservationId = side + "-obs",
                        ObservationTimeSeconds = obsTime,
                        IdentityProvenance = MediaPipeIdentityProvenance.ServiceObserved,
                    };
                double leftObsTime = 5.0;
                var source = new MediaPipeJointSource(
                    side => ObsFor(side, side == SeatedHandSide.Left ? leftObsTime : 2.0),
                    go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "Left@obs=5 admits");

                // The right read hits the cross-side clock regression...
                now = 9.0;
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "the regressed right read is refused");
                // ...and the LEFT ledger survives the refusal.
                now = 11.0;
                leftObsTime = 3.0; // STALE replay for the left side
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "a stale replay (obs=3 < accepted 5) stays refused after a refusal");
                StringAssert.Contains("replay", source.LastNote,
                    "the refusal is the typed monotonic-gate refusal");

                // A FRESH left observation still admits (ledger only blocks <=).
                leftObsTime = 6.0;
                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "a forward left observation admits after the refused replay");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R5_ClockZero_FirstFrameArmsTheBilateralGate()
        {
            // F6: the gate is armed by an explicit flag, not a !=0 sentinel -
            // a first frame at clock 0 still arms it, so a second read at
            // clock -1 can never publish a backward Timestamp.
            var go = new GameObject("mpR5f6");
            try
            {
                double now = 0.0;
                MediaPipeObservation ObsFor(SeatedHandSide side) => new MediaPipeObservation
                {
                    Landmarks = Landmarks21(),
                    Confidence = 0.9f,
                    ObservedHandedness = side,
                    ObservationId = side + "-obs",
                    ObservationTimeSeconds = 1.0,
                    IdentityProvenance = MediaPipeIdentityProvenance.ServiceObserved,
                };
                var source = new MediaPipeJointSource(
                    side => ObsFor(side), go.transform, 1f, clock: () => now,
                    trackingOriginId: "mp", inputSource: "software-replay");

                Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _),
                    "the first frame at clock 0 admits");
                Assert.AreEqual(0.0, source.Timestamp, 1e-9);

                now = -1.0; // regressed consumer clock
                Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                    "a read at clock -1 after a frame at clock 0 is refused: 0 is a real watermark");
                Assert.AreEqual(0.0, source.Timestamp, 1e-9,
                    "the published Timestamp never regresses below 0");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
