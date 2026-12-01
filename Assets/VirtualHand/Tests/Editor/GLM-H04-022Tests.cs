using NUnit.Framework;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H04-022: palm-local calibration — rigid transform invariance, bone
    /// length preservation, underdetermined refusal, handedness and replay
    /// determinism. All inputs are synthetic canonical frames.
    /// </summary>
    public class PalmCalibrationProfileTests
    {
        private static Neuralife.VirtualHand.HandTrackingFrame FrameWith(
            Vector3 wrist, Vector3 indexMc, Vector3 littleMc)
        {
            var frame = new Neuralife.VirtualHand.HandTrackingFrame();
            frame.jointPoses = new Pose[27];
            frame.jointValidity = new bool[27];
            for (int i = 0; i < 27; i++)
            {
                frame.jointValidity[i] = false;
            }
            frame.jointPoses[(int)TrackedJoint.Wrist] = new Pose(wrist, Quaternion.identity);
            frame.jointPoses[(int)TrackedJoint.IndexMetacarpal] = new Pose(indexMc, Quaternion.identity);
            frame.jointPoses[(int)TrackedJoint.LittleMetacarpal] = new Pose(littleMc, Quaternion.identity);
            frame.jointValidity[(int)TrackedJoint.Wrist] = true;
            frame.jointValidity[(int)TrackedJoint.IndexMetacarpal] = true;
            frame.jointValidity[(int)TrackedJoint.LittleMetacarpal] = true;
            return frame;
        }

        private static readonly Vector3 Wrist = new Vector3(0.1f, 0.2f, 0.3f);
        private static readonly Vector3 IndexMc = new Vector3(0.03f, 0.0f, 0.0f);
        private static readonly Vector3 LittleMc = new Vector3(0.01f, 0.0f, 0.04f);

        // ------------------------------------------------------------------
        // Estimation
        // ------------------------------------------------------------------

        [Test]
        public void EstimatesOriginScaleAndHandedness()
        {
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out var calibration, out var refusal));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.None, refusal);

            Assert.AreEqual(Wrist, calibration.OriginMeters, "origin is the wrist");
            Assert.AreEqual(SeatedHandSide.Left, calibration.Handedness);

            float expectedSpan = (LittleMc - IndexMc).magnitude;
            Assert.AreEqual(expectedSpan, calibration.PalmSpanMeters, 1e-6f);
            Assert.AreEqual(1f / expectedSpan, calibration.Scale, 1e-4f);
        }

        // ------------------------------------------------------------------
        // Underdetermined refusals
        // ------------------------------------------------------------------

        [Test]
        public void OverlappingLandmarksAreRefusedAsDegenerate()
        {
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + IndexMc); // span == 0
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out _, out var refusal));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.DegeneratePalmSpan, refusal);
        }

        [Test]
        public void InvalidMaskedLandmarksAreRefusedEvenWhenFinite()
        {
            // Three FINITE landmarks, but the validity mask marks them
            // untrusted: estimation must refuse (r1 review: mask ignored).
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            frame.jointValidity[(int)TrackedJoint.Wrist] = false;
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out _, out var refusalWrist));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.MissingWrist, refusalWrist);

            var frame2 = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            frame2.jointValidity[(int)TrackedJoint.LittleMetacarpal] = false;
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame2, SeatedHandSide.Left, out _, out var refusalLittle));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.MissingLittleMetacarpal, refusalLittle);
        }

        [Test]
        public void RotationAboutKnuckleSpanChangesCalibration()
        {
            // Rigid rotation of the whole hand about the knuckle-span axis:
            // the span direction is unchanged, so only the third landmark
            // (wrist) pins the rotation — the calibration MUST differ.
            var frameA = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);

            var rotated = Quaternion.AngleAxis(45f, (LittleMc - IndexMc).normalized)
                * (Wrist - IndexMc);
            // frameB: index/little landmarks unchanged (same span), wrist
            // rotated 45° about the span axis — only the third landmark pins
            // the new rotation.
            var frameB = FrameWith(
                IndexMc + rotated,
                IndexMc,
                IndexMc + (LittleMc - IndexMc));

            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frameA, SeatedHandSide.Left, out var calA, out _));
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frameB, SeatedHandSide.Left, out var calB, out _));

            Assert.That(Quaternion.Angle(calA.RotationWorldToPalm, calB.RotationWorldToPalm),
                Is.GreaterThanOrEqualTo(30f),
                "rotation about the knuckle span must change the calibration");
        }

        [Test]
        public void SpanMapsToLocalXAxisPerDeclaredConvention()
        {
            // Codex r2: the declared convention is span → LOCAL X. Verify by
            // replaying the two knuckle landmarks: their palm-local
            // difference must point along ±X with NO Y/Z component.
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out var calibration, out _));

            Vector3 localIndex = PalmCalibrationProfile.ToPalmLocal(calibration, Wrist + IndexMc);
            Vector3 localLittle = PalmCalibrationProfile.ToPalmLocal(calibration, Wrist + LittleMc);
            Vector3 spanLocal = localLittle - localIndex;

            // |spanLocal| == 1 after normalization (span * scale == 1), so
            // the X projection of a unit-length span must be ~1.
            Assert.That(Mathf.Abs(spanLocal.x), Is.EqualTo(1f).Within(1e-3f),
                "span must project onto local X");
            Assert.That(Mathf.Abs(spanLocal.y), Is.LessThanOrEqualTo(1e-4f), "no local Y component");
            Assert.That(Mathf.Abs(spanLocal.z), Is.LessThanOrEqualTo(1e-4f), "no local Z component");
        }

        [Test]
        public void WristCollinearWithSpanIsDegenerate()
        {
            // Wrist exactly on the span line: the plane (and rotation about
            // the span) is underdetermined — must be refused.
            var frame = FrameWith(
                Wrist + IndexMc,                    // wrist ON the span line
                Wrist + IndexMc,
                Wrist + LittleMc);
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out _, out var refusal));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.DegeneratePalmSpan, refusal);
        }

        [Test]
        public void MalformedMaskIsTypedRefusal()
        {
            // Codex r3: a short validity mask with a complete pose array must
            // be a TYPED refusal, never an IndexOutOfRangeException.
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            frame.jointValidity = new bool[] { true, true, true, true, true, true };
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out _, out var refusal));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.MalformedFrame, refusal);

            // Empty mask: same typed path.
            var empty = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            empty.jointValidity = new bool[] { };
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                empty, SeatedHandSide.Left, out _, out var refusalEmpty));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.MalformedFrame, refusalEmpty);
        }

        [Test]
        public void NonFiniteJointsAreRefused()
        {
            var frame = FrameWith(new Vector3(float.NaN, 0f, 0f), Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out _, out var refusal));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.MissingWrist, refusal);
        }

        [Test]
        public void EmptyJointTableIsRefused()
        {
            var frame = new Neuralife.VirtualHand.HandTrackingFrame();
            Assert.IsFalse(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out _, out var refusal));
            Assert.AreEqual(PalmCalibrationProfile.RefusalReason.MissingWrist, refusal);
        }

        // ------------------------------------------------------------------
        // Rigid-transform invariance (spec metric)
        // ------------------------------------------------------------------

        [Test]
        public void PalmLocalDifferenceIsInvariantUnderWorldTranslation()
        {
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out var calibration, out _));

            var a = new Vector3(0.5f, 0.6f, 0.7f);
            var b = new Vector3(-0.2f, 0.3f, 0.1f);
            var translation = new Vector3(1.5f, -2.0f, 0.7f);

            Assert.IsTrue(PalmCalibrationProfile.IsTranslationInvariant(calibration, a, b, translation),
                "palm-local differences are unchanged by world translation");
        }

        [Test]
        public void BoneLengthsPreservedUpToUniformScale()
        {
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out var calibration, out _));

            // World wrist→indexMetacarpal length vs palm-local replay length.
            float worldLength = (Wrist + IndexMc - Wrist).magnitude;
            Vector3 localWrist = PalmCalibrationProfile.ToPalmLocal(calibration, Wrist);
            Vector3 localIndex = PalmCalibrationProfile.ToPalmLocal(calibration, Wrist + IndexMc);
            float localLength = (localIndex - localWrist).magnitude;

            Assert.AreEqual(worldLength * calibration.Scale, localLength, 1e-5f,
                "bone length preserved up to the uniform scale");
        }

        // ------------------------------------------------------------------
        // Replay determinism
        // ------------------------------------------------------------------

        [Test]
        public void RepeatedReplayIsDeterministic()
        {
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out var calibration, out _));

            var p = new Vector3(0.4f, -0.2f, 0.8f);
            Vector3 first = PalmCalibrationProfile.ToPalmLocal(calibration, p);
            Vector3 second = PalmCalibrationProfile.ToPalmLocal(calibration, p);
            Assert.AreEqual(first, second);
        }

        // ------------------------------------------------------------------
        // Handedness: mirrored palms must not share one frame
        // ------------------------------------------------------------------

        [Test]
        public void LeftAndRightProduceMirroredFrames()
        {
            var frame = FrameWith(Wrist, Wrist + IndexMc, Wrist + LittleMc);
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Left, out var left, out _));
            Assert.IsTrue(PalmCalibrationProfile.TryEstimate(
                frame, SeatedHandSide.Right, out var right, out _));

            // Same origin and span; different rotation (mirrored normal).
            Assert.AreEqual(left.OriginMeters, right.OriginMeters);
            Assert.AreEqual(left.PalmSpanMeters, right.PalmSpanMeters);
            Assert.That(Quaternion.Angle(left.RotationWorldToPalm, right.RotationWorldToPalm),
                Is.GreaterThanOrEqualTo(1f), "handedness must change the frame");
        }
    }
}
