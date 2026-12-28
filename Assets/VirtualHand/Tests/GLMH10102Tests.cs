// Archived rotation observer for offline regression only. Never drives scene ownership.
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using System;
using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H10-102 targeted EditMode tests: single-hand sphere/cylinder
    /// rotate and flip scenario layer. Deterministic; caller-supplied
    /// simulated observations only.
    /// </summary>
    public class GLMH10102Tests
    {
        /// <summary>Rework r2: builds the authoritative GraspAcquired transition BeginRotate requires.</summary>
        private static GraspTransition Acquired(int objectId, FingerContactHand hand = FingerContactHand.Left)
        {
            return new GraspTransition
            {
                Type = GraspTransitionType.GraspAcquired, ObjectId = objectId,
                OwnerHand = hand, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Thumb, FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = 1.0, TransitionSequence = 1,
            };
        }

        private static bool Begin(GLMH10102Runtime rt, int objectId, bool isSphere)
            => rt.BeginRotate(objectId, isSphere, 1.0, Acquired(objectId));
        [Test]
        public void BeginRotate_OncePerObject()
        {
            var rt = new GLMH10102Runtime();
            Assert.IsTrue(rt.BeginRotate(1, isSphere: false, time: 1.0, acquireTransition: Acquired(1)));
            Assert.IsFalse(rt.BeginRotate(1, isSphere: false, time: 1.1, acquireTransition: Acquired(1)), "double begin is refused");
            rt.EndRotate(1, 1.2);
            Assert.IsTrue(rt.BeginRotate(1, isSphere: true, time: 1.3, acquireTransition: Acquired(1)), "after end, a new scenario may start");
        }

        [Test]
        public void CylinderRotation_AccumulatesSigned()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(2, isSphere: false, time: 1.0, acquireTransition: Acquired(2));

            Assert.IsTrue(rt.Rotate(2, 0.5f, Quaternion.identity, 1.1));
            Assert.IsTrue(rt.Rotate(2, 0.25f, Quaternion.identity, 1.2));
            Assert.IsTrue(rt.Rotate(2, -0.1f, Quaternion.identity, 1.3));
            Assert.AreEqual(0.65f, rt.CumulativeRotation(2), 1e-5f, "rotation is signed and accumulates");
            Assert.AreEqual(3, rt.Log.Count - 1, "three rotate lines after rotate_ready");
        }

        [Test]
        public void FlipPast90Degrees_ThenRestore()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(3, isSphere: true, time: 1.0, acquireTransition: Acquired(3));

            Assert.IsTrue(rt.Tilt(3, Mathf.PI / 2f, 1.1), "tilt accepted");
            Assert.AreEqual(ObjectOrientation.Flipped, rt.Log[rt.Log.Count - 1].Orientation);
            StringAssert.Contains("flip_complete", rt.Log[rt.Log.Count - 1].Reason);

            // Further tilt while flipped: no duplicate flip line.
            rt.Tilt(3, Mathf.PI * 0.75f, 1.2);
            int linesAfterFlip = rt.Log.Count;
            rt.Tilt(3, Mathf.PI, 1.3);
            Assert.AreEqual(linesAfterFlip, rt.Log.Count, "already flipped: no duplicate flip line");

            // Back under 90°: restore is logged.
            rt.Tilt(3, Mathf.PI / 4f, 1.4);
            StringAssert.Contains("flip_restored", rt.Log[rt.Log.Count - 1].Reason);
            Assert.AreEqual(ObjectOrientation.Restored, rt.Log[rt.Log.Count - 1].Orientation);
        }

        [Test]
        public void Tilt_ClampedToPi()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(4, isSphere: true, time: 1.0, acquireTransition: Acquired(4));
            rt.Tilt(4, Mathf.PI * 1.5f, 1.1);
            Assert.AreEqual(Mathf.PI, rt.FlipAngle(4), 1e-5f, "tilt clamps at pi");
            rt.Tilt(4, -1f, 1.2);
            Assert.AreEqual(0f, rt.FlipAngle(4), 1e-5f, "negative tilt clamps at 0");
        }

        [Test]
        public void NotHeld_Refused()
        {
            var rt = new GLMH10102Runtime();
            Assert.IsFalse(rt.Rotate(9, 1f, Quaternion.identity, 1.0));
            Assert.IsFalse(rt.Tilt(9, 1f, 1.0));
        }

        [Test]
        public void NonFinite_Throws()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(5, isSphere: false, time: 1.0, acquireTransition: Acquired(5));
            Assert.Throws<System.ArgumentException>(() => rt.Rotate(5, float.NaN, Quaternion.identity, 1.1));
            Assert.Throws<System.ArgumentException>(() => rt.Tilt(5, float.PositiveInfinity, 1.1));
        }
        // ------------------------------------------------------------------
        // Rework r2: owner-transition gate + angular error accounting
        // ------------------------------------------------------------------

        [Test]
        public void R2_BeginRotate_WithoutConfirmedTransition_IsRefused()
        {
            var rt = new GLMH10102Runtime();
            // A raw caller claim without an authoritative GraspAcquired.
            var forged = Acquired(9);
            forged.Type = GraspTransitionType.GraspMaintained;
            Assert.IsFalse(rt.BeginRotate(9, isSphere: false, 1.0, forged),
                "non-acquire transitions cannot open a rotation scenario");
            Assert.IsFalse(rt.BeginRotate(9, isSphere: false, 1.0,
                new GraspTransition { Type = GraspTransitionType.GraspAcquired, ObjectId = 8, HasOwner = true }),
                "an object-id mismatch is refused");
        }

        [Test]
        public void R2_AngularError_CylinderComputed_SphereUnobservable()
        {
            var cyl = new GLMH10102Runtime();
            cyl.BeginRotate(1, isSphere: false, 1.0, Acquired(1));
            cyl.Rotate(1, 0.7f, Quaternion.identity, 1.1);
            Assert.AreEqual(0.3f, cyl.AngularError(1, 1.0f), 1e-5f,
                "cylinder long-axis twist has a computable angular error");

            var sph = new GLMH10102Runtime();
            sph.BeginRotate(2, isSphere: true, 1.0, Acquired(2));
            sph.Rotate(2, 0.7f, Quaternion.identity, 1.1);
            Assert.AreEqual(0f, sph.AngularError(2, 1.0f), 1e-5f,
                "sphere orientation about the axis is UNOBSERVABLE (labelled; error defined 0)");
        }

        [Test]
        public void R2_RotateCarriesActualPalmRelativeRotation()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(6, isSphere: false, 1.0, Acquired(6));
            var pose = Quaternion.Euler(0f, 30f, 0f);
            Assert.IsTrue(rt.Rotate(6, Mathf.PI / 6f, pose, 1.1));
            Assert.AreEqual(pose, rt.LastPalmRelativeRotationOf(6),
                "the actual palm-relative orientation is ledgered, not a raw float");
        }
        // ---- r3 rework: authoritative stream binding ----

        /// <summary>
        /// r3 review: once an authority source is bound, BeginRotate only
        /// accepts transitions the Host ACTUALLY published — a fabricated
        /// struct can never mark held.
        /// </summary>
        [Test]
        public void Rework3_BoundAuthority_FabricatedTransitionRefused()
        {
            var rt = new GLMH10102Runtime();
            var published = new List<GraspTransition>(); // the Host queue stand-in
            rt.BindAuthoritySource(() => {
                var copy = published.ToArray();
                published.Clear();
                return copy;
            });

            // no authority pumped: a fabricated GraspAcquired is refused
            Assert.IsFalse(rt.BeginRotate(1, isSphere: false, time: 1.0, acquireTransition: Acquired(1)),
                "fabricated transitions cannot mark held after binding");

            // pump a REAL published acquisition for object 1: now admitted
            published.Add(Acquired(1));
            Assert.AreEqual(1, rt.PumpAuthority(), "the published transition is consumed");
            Assert.IsTrue(rt.BeginRotate(1, isSphere: false, time: 1.1, acquireTransition: Acquired(1)),
                "the Host-published transition arms exactly one BeginRotate");
        }

        /// <summary>
        /// r3: the armed authority is ONE-SHOT — after a successful
        /// BeginRotate the spent transition cannot arm a second begin.
        /// </summary>
        [Test]
        public void Rework3_ArmedAuthority_IsOneShot()
        {
            var rt = new GLMH10102Runtime();
            var queue = new List<GraspTransition> { Acquired(1) };
            rt.BindAuthoritySource(() => { var c = queue.ToArray(); queue.Clear(); return c; });

            rt.PumpAuthority();
            Assert.IsTrue(rt.BeginRotate(1, isSphere: false, time: 1.0, acquireTransition: Acquired(1)));
            rt.EndRotate(1, 1.5);

            // the armed id was spent: a second begin needs a NEW publication
            Assert.IsFalse(rt.BeginRotate(1, isSphere: false, time: 1.6, acquireTransition: Acquired(1)),
                "the armed authority is one-shot");

            queue.Add(Acquired(1));
            rt.PumpAuthority();
            Assert.IsTrue(rt.BeginRotate(1, isSphere: false, time: 1.7, acquireTransition: Acquired(1)),
                "a newly published acquisition re-arms");
        }

        /// <summary>
        /// r3: without binding (isolated synthetic mode), the legacy
        /// explicit-transition path still works — the restriction applies
        /// only after a source is bound.
        /// </summary>
        [Test]
        public void Rework3_UnboundLegacyPath_Preserved()
        {
            var rt = new GLMH10102Runtime();
            Assert.IsTrue(rt.BeginRotate(1, isSphere: false, time: 1.0, acquireTransition: Acquired(1)),
                "isolated synthetic mode keeps the legacy explicit path");
        }

        [Test]
        public void R4_CumulativeRotation_IsCanonicalQuaternionComposition()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            var q1 = Quaternion.Euler(0f, 90f, 0f);
            var q2 = Quaternion.Euler(0f, 180f, 0f);
            Assert.IsTrue(rt.Rotate(1, 1.5f, q1, 1.1));
            Assert.IsTrue(rt.Rotate(1, 1.5f, q2, 1.2));

            var cumulative = rt.CumulativeRotationQuaternionOf(1);
            // Rotation INVARIANT check: the composed canonical Quaternion
            // must rotate the Y axis exactly 270 degrees (90+180). Euler
            // reads are representation-dependent, so compare the rotation
            // action on a vector instead.
            var rotated = cumulative * Vector3.forward;
            var expected = Quaternion.Euler(0, 270f, 0) * Vector3.forward;
            Assert.IsTrue((rotated - expected).magnitude < 1e-4f,
                "the cumulative rotation is composed from canonical palm-relative Quaternion samples");
            Assert.AreEqual(3.0f, rt.CumulativeRotation(1), 1e-4f);
        }

        [Test]
        public void R4_SphereAngle_IsTypedUnobservable()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(2, isSphere: true, 1.0, Acquired(2));

            float error;
            var verdict = rt.TryComputeAngularError(2, 1.5f, out error);
            Assert.AreEqual(GLMH10102Runtime.AngleObservability.Unobservable, verdict,
                "a sphere's axis rotation is typed UNOBSERVABLE, not a silent zero");
            Assert.IsTrue(float.IsNaN(error), "no numeric error is implied for an unobservable angle");

            var verdictForeign = rt.TryComputeAngularError(999, 1.5f, out error);
            Assert.AreEqual(GLMH10102Runtime.AngleObservability.NotHeld, verdictForeign);

            // Cylinder is observable and computes the real error.
            Assert.IsTrue(rt.BeginRotate(3, isSphere: false, 1.5, Acquired(3)));
            Assert.IsTrue(rt.Rotate(3, 1.0f, Quaternion.identity, 1.6));
            var verdictCyl = rt.TryComputeAngularError(3, 2.5f, out error);
            Assert.AreEqual(GLMH10102Runtime.AngleObservability.Observable, verdictCyl);
            Assert.AreEqual(1.5f, error, 1e-4f);
        }

        [Test]
        public void R4_ContactPhases_AreRecordedOnCompletionOutput()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(4, isSphere: false, 1.0, Acquired(4));
            Assert.IsTrue(rt.Rotate(4, 1.2f, Quaternion.Euler(0, 45f, 0), 1.2));
            rt.RecordContactPhase(4, "in_palm", 1.5);

            var phases = rt.ContactPhasesOf(4);
            Assert.GreaterOrEqual(phases.Count, 3, "on_fingertip, twisting, in_palm recorded");
            Assert.AreEqual("on_fingertip", phases[0].Phase);
            Assert.AreEqual(1.0, phases[0].EnteredTimeSeconds, 1e-9);
            Assert.AreEqual("twisting", phases[1].Phase);
            Assert.AreEqual(1.2, phases[1].EnteredTimeSeconds, 1e-9);
            Assert.AreEqual(1.2, phases[0].ExitedTimeSeconds, 1e-9, "the previous phase closed when the next opened");
            Assert.AreEqual("in_palm", phases[phases.Count - 1].Phase);
        }

        // ------------------------------------------------------------------
        // Rework r5: absolute-sample rotation semantics
        // ------------------------------------------------------------------

        [Test]
        public void R5_AbsoluteSamples_NinetyThen180_Yields180Not270()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            // ABSOLUTE palm-relative samples: the object is observed at 90°
            // then at 180°. The cumulative twist must be the DERIVED delta
            // between consecutive samples (90° + 90° = 180°), NOT the sum of
            // the sample values as if they were increments (270°).
            var q1 = Quaternion.Euler(0f, 90f, 0f);
            var q2 = Quaternion.Euler(0f, 180f, 0f);
            // r8: the default entry has no baseline — the identity witness
            // frame establishes it (0 travel), then the deltas measure.
            Assert.IsTrue(rt.RotateFromSample(1, Quaternion.identity, 1.05, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, q1, 1.1, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, q2, 1.2, "device-1"));

            Assert.AreEqual(Mathf.PI, rt.CumulativeRotation(1), 1e-4f,
                "90° then 180° absolute samples yield a 180° cumulative twist, not 270°");
            var cumulative = rt.CumulativeRotationQuaternionOf(1);
            var rotated = cumulative * Vector3.forward;
            var expected = Quaternion.Euler(0, 180f, 0) * Vector3.forward;
            Assert.IsTrue((rotated - expected).magnitude < 1e-4f,
                "the composed quaternion carries the actual absolute orientation");
        }

        [Test]
        public void R5_QAndMinusQ_YieldIdenticalDeltas()
        {
            var rtA = new GLMH10102Runtime();
            var rtB = new GLMH10102Runtime();
            rtA.BeginRotate(1, isSphere: false, 1.0, Acquired(1));
            rtB.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            var q1 = Quaternion.Euler(0f, 90f, 0f);
            var q2 = Quaternion.Euler(0f, 180f, 0f);
            // Same physical sample delivered to both runtimes, but the
            // second runtime receives -q (the same rotation, sign-flipped).
            Assert.IsTrue(rtA.RotateFromSample(1, q1, 1.1, "d"));
            Assert.IsTrue(rtA.RotateFromSample(1, q2, 1.2, "d"));
            Assert.IsTrue(rtB.RotateFromSample(1, new Quaternion(-q1.x, -q1.y, -q1.z, -q1.w), 1.1, "d"));
            Assert.IsTrue(rtB.RotateFromSample(1, new Quaternion(-q2.x, -q2.y, -q2.z, -q2.w), 1.2, "d"));

            Assert.AreEqual(rtA.CumulativeRotation(1), rtB.CumulativeRotation(1), 1e-4f,
                "q and -q samples are the same rotation: derived deltas must be identical");
            var qa = rtA.CumulativeRotationQuaternionOf(1);
            var qb = rtB.CumulativeRotationQuaternionOf(1);
            Assert.IsTrue(Mathf.Abs(Quaternion.Dot(qa, qb)) > 1f - 1e-4f,
                $"the composed quaternions are equal up to global sign; qa={qa} qb={qb} " +
                $"cumA={rtA.CumulativeRotation(1)} cumB={rtB.CumulativeRotation(1)}");
        }

        [Test]
        public void R5_StaleOrDuplicateSample_IsRefusedWithoutDoubleCount()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            var q1 = Quaternion.Euler(0f, 90f, 0f);
            var q2 = Quaternion.Euler(0f, 180f, 0f);
            // r8: identity witness baseline first (0 travel).
            Assert.IsTrue(rt.RotateFromSample(1, Quaternion.identity, 1.05, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, q1, 1.1, "device-1"));
            // Duplicate time: refused.
            Assert.IsFalse(rt.RotateFromSample(1, q2, 1.1, "device-1"),
                "a sample with a non-newer time is refused");
            // Rewound time: refused.
            Assert.IsFalse(rt.RotateFromSample(1, q2, 1.05, "device-1"),
                "a rewound sample is refused");
            // Cross-source epoch: refused (lineage gate).
            Assert.IsFalse(rt.RotateFromSample(1, q2, 1.3, "device-2"),
                "a sample from a different source epoch is refused");

            Assert.AreEqual(Mathf.PI / 2f, rt.CumulativeRotation(1), 1e-4f,
                "refused samples never touched the cumulative ledger");
        }

        [Test]
        public void R6_FirstSampleOlderThanAcquire_IsRefused()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            // r6: the empty-epoch seed ARMS the gate, it does not bypass it —
            // the first sample must still be strictly newer than the acquire.
            var q = Quaternion.Euler(0f, 90f, 0f);
            Assert.IsFalse(rt.RotateFromSample(1, q, 0.9, "device-1"),
                "a sample older than the acquire is causally impossible");
            Assert.IsFalse(rt.RotateFromSample(1, q, 1.0, "device-1"),
                "a sample at the acquire time is a duplicate, not new");
            Assert.AreEqual(0f, rt.TraveledArcOf(1), 1e-6f,
                "refused samples never touch the ledger");
            Assert.IsTrue(rt.RotateFromSample(1, q, 1.05, "device-1"),
                "the first strictly-newer sample is admitted (it becomes the baseline)");
        }

        [Test]
        public void R6_ZeroNormQuaternion_AndEmptyEpoch_AreRefused()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            var zero = new Quaternion(0f, 0f, 0f, 0f);
            Assert.Throws<ArgumentException>(() =>
                rt.RotateFromSample(1, zero, 1.1, "device-1"),
                "a zero-norm quaternion is not a rotation");
            Assert.Throws<ArgumentException>(() =>
                rt.RotateFromSample(1, Quaternion.identity, 1.1, ""),
                "an empty source epoch has no lineage");
            Assert.Throws<ArgumentException>(() =>
                rt.RotateFromSample(1, Quaternion.identity, 1.1, null),
                "a null source epoch has no lineage");
            Assert.AreEqual(0f, rt.TraveledArcOf(1), 1e-6f,
                "thrown samples never touch the ledger");
        }

        [Test]
        public void R6_BackTwist_NetCancels_TraveledArcDoesNot()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            // Forward 90°, then back to identity, then forward again: the
            // signed net angle returns near its value while the traveled arc
            // keeps growing — the two stories are distinct.
            var q1 = Quaternion.Euler(0f, 90f, 0f);
            var qBack = Quaternion.identity;
            // r8: identity witness baseline first (0 travel).
            Assert.IsTrue(rt.RotateFromSample(1, Quaternion.identity, 1.05, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, q1, 1.1, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, qBack, 1.2, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, q1, 1.3, "device-1"));

            // Absolute samples take the SHORTEST path: +90, then back to
            // identity is a -90 delta, then +90 again. Signed net: +90-90+90.
            Assert.AreEqual(Mathf.PI / 2f, rt.CumulativeRotation(1), 1e-3f,
                "signed net: +90 -90 +90 (shortest-path deltas)");
            Assert.AreEqual(3f * Mathf.PI / 2f, rt.TraveledArcOf(1), 1e-3f,
                "traveled arc: |+90| + |-90| + |+90| = 270 — the arc never cancels");
        }

        [Test]
        public void R6_TraveledArc_MonotoneUnderCancellation()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            // Absolute samples: yaw 270 IS yaw -90 (shortest path, q/-q
            // canonical); then 180 is another -90 delta. Signed net = -180,
            // traveled arc = 90+90 = 180 — the arc never cancels.
            var q270 = Quaternion.Euler(0f, 270f, 0f);
            var qBack180 = Quaternion.Euler(0f, 180f, 0f);
            // r8: identity witness baseline first (0 travel).
            Assert.IsTrue(rt.RotateFromSample(1, Quaternion.identity, 1.05, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, q270, 1.1, "device-1"));
            Assert.IsTrue(rt.RotateFromSample(1, qBack180, 1.2, "device-1"));

            Assert.AreEqual(-Mathf.PI, rt.CumulativeRotation(1), 1e-3f,
                "signed net angle: -90 -90 = -180 (deltas carry direction)");
            Assert.AreEqual(2f * Mathf.PI - Mathf.PI, rt.TraveledArcOf(1), 1e-3f,
                "traveled arc: |-90| + |-90| = 180");
        }

        [Test]
        public void R5_ScalarPathRefusedOnceSamplesDrive()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));
            Assert.IsTrue(rt.Rotate(1, 1.5f, Quaternion.identity, 1.05), "the scalar path works while no samples exist");
            Assert.IsTrue(rt.RotateFromSample(1, Quaternion.Euler(0f, 90f, 0f), 1.1, "d"));
            // Mixing a synthesized delta into a sample-driven story is refused.
            Assert.IsFalse(rt.Rotate(1, 1.5f, Quaternion.identity, 1.2),
                "the scalar path must not corrupt a sample-driven rotation ledger");
        }

        // ---- r7 (hb-20261202-1613): real initial pose, swing/twist
        // decomposition, orthogonal-axis control --------------------------

        [Test]
        public void R7_InitialPoseSeed_NoFalseFirstSegmentTravel()
        {
            var rt = new GLMH10102Runtime();
            // A NON-neutral held pose: 90 deg about Y at grasp time.
            var initial = Quaternion.Euler(0f, 90f, 0f);
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1), initial);

            // The first sample EQUALS the initial pose: zero displacement —
            // the old identity seed would have booked a full 90 deg of
            // phantom twist from the object's own initial orientation.
            Assert.IsTrue(rt.RotateFromSample(1, initial, 1.1, "d"));
            Assert.AreEqual(0f, rt.CumulativeRotation(1), 1e-4f,
                "a static non-neutral object must not accrue first-segment travel");

            // A subsequent real 90 deg twist still reads correctly from
            // the actual-pose seed.
            Assert.IsTrue(rt.RotateFromSample(
                1, Quaternion.Euler(0f, 180f, 0f), 1.2, "d"));
            Assert.AreEqual(Mathf.PI / 2f, rt.CumulativeRotation(1), 1e-4f);
        }

        [Test]
        public void R7_PureSwingAboutX_ContributesZeroTwist()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));

            // Pure 90 deg rotation about the palm X axis (⊥ twist axis Y):
            // the decomposition routes ALL of it to swing.
            // r8: identity witness baseline first (0 travel).
            Assert.IsTrue(rt.RotateFromSample(1, Quaternion.identity, 1.05, "d"));
            Assert.IsTrue(rt.RotateFromSample(
                1, Quaternion.Euler(90f, 0f, 0f), 1.1, "d"));
            Assert.AreEqual(0f, rt.CumulativeRotation(1), 1e-4f,
                "swing about X must not enter the twist ledger");
            Assert.AreEqual(Mathf.PI / 2f, rt.SwingDisplacementOf(1), 1e-4f,
                "the swing displacement carries the X rotation");
            Assert.AreEqual(1, rt.OrthogonalAxisEventsOf(1),
                "the sample is an orthogonal-axis control observation");
        }

        [Test]
        public void R7_SignedTwist_StillCorrect_AfterDecomposition()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));
            // r8: identity witness baseline first (0 travel).
            rt.RotateFromSample(1, Quaternion.identity, 1.05, "d");
            rt.RotateFromSample(1, Quaternion.Euler(0f, 90f, 0f), 1.1, "d");
            rt.RotateFromSample(1, Quaternion.Euler(0f, 30f, 0f), 1.2, "d");
            // +90 then back -60 = +30 deg net, arc 150 deg.
            Assert.AreEqual(Mathf.PI / 6f, rt.CumulativeRotation(1), 1e-4f,
                "signed net twist survives the swing/twist decomposition");
            Assert.AreEqual(Mathf.PI / 2f + Mathf.PI / 3f,
                rt.TraveledArcOf(1), 1e-4f, "traveled arc: 90 + 60 deg = 150 deg");
            Assert.AreEqual(0, rt.OrthogonalAxisEventsOf(1),
                "pure-Y samples are never orthogonal-axis events");
            Assert.AreEqual(0f, rt.SwingDisplacementOf(1), 1e-4f);
        }

        [Test]
        public void R7_Sphere_RemainsAxisFree()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(2, isSphere: true, 1.0, Acquired(2));
            // r8: identity witness baseline first (0 travel).
            rt.RotateFromSample(2, Quaternion.identity, 1.05, "d");
            rt.RotateFromSample(2, Quaternion.Euler(90f, 0f, 0f), 1.1, "d");
            Assert.AreEqual(Mathf.PI / 2f, rt.CumulativeRotation(2), 1e-4f,
                "a sphere is axis-free: every displacement is twist");
        }

        // ---- r8 (v3 spec): default-entry baseline behavior ----------------

        [Test]
        public void R8_DefaultEntry_Static45Cylinder_TwoFrames_NoTravel()
        {
            var rt = new GLMH10102Runtime();
            // DEFAULT entry: no seed. The held cylinder sits at a non-neutral
            // 45 deg pose and does not move between its two samples.
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));
            var pose = Quaternion.Euler(0f, 45f, 0f);
            Assert.IsTrue(rt.RotateFromSample(1, pose, 1.1, "d"),
                "the first legal sample establishes the baseline");
            Assert.IsTrue(rt.RotateFromSample(1, pose, 1.2, "d"));
            Assert.AreEqual(0f, rt.CumulativeRotation(1), 1e-5f,
                "a static non-neutral object accrues zero net twist under the default entry");
            Assert.AreEqual(0f, rt.TraveledArcOf(1), 1e-5f,
                "and zero traveled arc: the baseline frame contributes 0 by construction");
        }

        [Test]
        public void R8_InvalidFirstSample_Refuses_BaselineUntouched()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1));
            // An invalid FIRST sample (zero quaternion) throws and must NOT
            // establish the baseline; a later legal sample still measures
            // correctly from itself.
            Assert.Throws<ArgumentException>(() => rt.RotateFromSample(
                1, default(Quaternion), 1.1, "d"));
            var pose = Quaternion.Euler(0f, 45f, 0f);
            Assert.IsTrue(rt.RotateFromSample(1, pose, 1.2, "d"),
                "a legal sample after the invalid one becomes the baseline");
            Assert.IsTrue(rt.RotateFromSample(1, pose, 1.3, "d"));
            Assert.AreEqual(0f, rt.CumulativeRotation(1), 1e-5f,
                "the refused sample did not poison the baseline");
        }

        [Test]
        public void R8_SeededEntry_Real90Delta_StillMeasured()
        {
            var rt = new GLMH10102Runtime();
            // SEEDED entry keeps the r7 contract: the seed IS the baseline,
            // so a real 90 deg relative rotation measures exactly 90 deg.
            var seed = Quaternion.Euler(0f, 45f, 0f);
            rt.BeginRotate(1, isSphere: false, 1.0, Acquired(1), seed);
            Assert.IsTrue(rt.RotateFromSample(1, seed, 1.1, "d"));
            Assert.AreEqual(0f, rt.CumulativeRotation(1), 1e-4f,
                "a sample equal to the seed moves nothing");
            Assert.IsTrue(rt.RotateFromSample(
                1, Quaternion.Euler(0f, 135f, 0f), 1.2, "d"));
            Assert.AreEqual(Mathf.PI / 2f, rt.CumulativeRotation(1), 1e-4f,
                "the seeded path still measures the true 90 deg relative rotation");
        }
    }
}
