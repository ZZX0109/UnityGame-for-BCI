// GLM-H09-110 r2: geometric grasp policy tests. Spec v2 acceptance: the
// SEVEN candidate modes (TipPinch/PadPinch/LateralPinch/Hook/Cylindrical/
// Spherical/PalmSupport) each carry an independent definition with positive
// and negative examples; integrity gates cover hand identity, episode
// activity (Up/Cancel), object switch, finite/normalized geometry and
// sequence sanity; legacy traces abstain. Same-direction multi-finger
// touches that satisfy the coordinator's combination rules stay rejected.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    public class GeometricGraspPolicyTests
    {
        static int _sequence;

        static FingerContactEvent Contact(FingerContactFinger finger,
            FingerContactRegion region, Vector3 point, Vector3 normal,
            int objectId = 7, FingerContactHand hand = FingerContactHand.Right,
            FingerContactEventType type = FingerContactEventType.Down)
        {
            return new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = point,
                Normal = normal,
                Time = 1.0,
                Sequence = (ulong)++_sequence,
                TruthSource = FingerContactTruthSource.ExternalTruth,
                Region = region,
            };
        }

        static GraspContactSet Set(params FingerContactEvent[] contacts)
        {
            var set = new GraspContactSet { ObjectId = 7 };
            set.Contacts.AddRange(contacts);
            return set;
        }

        // ------------------------------------------------------------------
        // Mode 1: TipPinch
        // ------------------------------------------------------------------

        [Test]
        public void TipPinch_Positive_ThumbOpposedFingerTip_IsGrasp()
        {
            // Thumb and index squeeze the same volume from opposite sides.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.True,
                "a real opposed tip pinch must pass the geometric gate");
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.TipPinch));
            Assert.That(candidate.RegionPattern, Is.EqualTo(GraspRegionPattern.TipsOnly));
            Assert.That(candidate.OppositionScore,
                Is.GreaterThanOrEqualTo(GeometricGraspPolicy.MinOppositionScore));
            Assert.That(candidate.RefusalCode, Is.EqualTo(GraspRefusalCode.None));
        }

        [Test]
        public void TipPinch_Negative_AgreeingTipNormals_IsNotGrasp()
        {
            // Thumb and index tips touch the SAME surface from the SAME side:
            // a two-finger stroke, not a squeeze.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.forward),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.02f, 0f, 0.03f), Vector3.forward)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.None));
            Assert.That(candidate.OppositionScore,
                Is.LessThan(GeometricGraspPolicy.MinOppositionScore));
        }

        // ------------------------------------------------------------------
        // Mode 2: PadPinch
        // ------------------------------------------------------------------

        [Test]
        public void PadPinch_Positive_PadVsPad_IsGrasp()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Pad,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Pad,
                    new Vector3(0.04f, 0f, 0f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.True);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.PadPinch));
        }

        [Test]
        public void PadPinch_Negative_PadVsPadTooFar_IsNotGrasp()
        {
            // Pads on both sides but 0.25 m apart: two independent touches,
            // not one squeeze of a small volume.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Pad,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Pad,
                    new Vector3(0.25f, 0f, 0f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.None));
        }

        // ------------------------------------------------------------------
        // Mode 3: LateralPinch
        // ------------------------------------------------------------------

        [Test]
        public void LateralPinch_Positive_ThumbVsFingerSide_IsGrasp()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Side,
                    new Vector3(0.05f, 0f, 0f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.True,
                "a key pinch (thumb against the lateral side) must pass");
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.LateralPinch));
        }

        [Test]
        public void LateralPinch_Negative_AgreeingSideContact_IsNotGrasp()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.forward),
                Contact(FingerContactFinger.Index, FingerContactRegion.Side,
                    new Vector3(0.02f, 0f, 0.03f), Vector3.forward)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.None));
        }

        // ------------------------------------------------------------------
        // Mode 4: Hook
        // ------------------------------------------------------------------

        [Test]
        public void Hook_Positive_NoThumb_PhalangesAligned_IsGrasp()
        {
            // Flexed digits hang on a handle: no thumb, phalanx contacts,
            // aligned support normals.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0f, 0f, 0f), Vector3.up),
                Contact(FingerContactFinger.Middle, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.01f, 0.03f, 0f), Vector3.up)));

            Assert.That(candidate.IsGrasp, Is.True);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.Hook));
            Assert.That(candidate.OppositionScore, Is.EqualTo(0f),
                "a hook has no thumb: opposition stays 0 and must not be required");
        }

        [Test]
        public void Hook_Negative_UnalignedPhalanges_IsNotGrasp()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0f, 0f, 0f), Vector3.up),
                Contact(FingerContactFinger.Middle, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.01f, 0.03f, 0f), Vector3.right)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.None));
        }

        [Test]
        public void AlignedTipsWithoutThumb_StaysSameDirectionParallel()
        {
            // Aligned TIP touches without a thumb are the false-grasp case:
            // they must NOT be relabelled Hook.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.forward),
                Contact(FingerContactFinger.Middle, FingerContactRegion.Tip,
                    new Vector3(0.02f, 0f, 0.04f), Vector3.forward)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.RegionPattern,
                Is.EqualTo(GraspRegionPattern.SameDirectionParallel));
            Assert.That(candidate.RefusalCode,
                Is.EqualTo(GraspRefusalCode.SameDirectionParallelTouch));
            Assert.That(candidate.Refusal, Does.Contain("same-direction"));
        }

        // ------------------------------------------------------------------
        // Mode 5: Cylindrical
        // ------------------------------------------------------------------

        [Test]
        public void Cylindrical_Positive_ParallelWrapNormals_IsGrasp()
        {
            // Thumb opposes while phalanges wrap along one surface: the
            // classic handle/cylinder body grasp.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.06f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Middle, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.07f, 0f, 0.01f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.True);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.Cylindrical));
            Assert.That(candidate.RegionPattern, Is.EqualTo(GraspRegionPattern.Mixed));
        }

        [Test]
        public void Cylindrical_Negative_OppositionBelowThreshold_IsNotGrasp()
        {
            // Wrap geometry but the thumb agrees with the fingers: no squeeze.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.06f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Middle, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.07f, 0f, 0.01f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.None));
        }

        // ------------------------------------------------------------------
        // Mode 6: Spherical
        // ------------------------------------------------------------------

        [Test]
        public void Spherical_Positive_SpreadNormalsAroundVolume_IsGrasp()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Pad,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.06f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Middle, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.06f, 0.03f, 0f), Vector3.down),
                Contact(FingerContactFinger.Ring, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.06f, 0f, 0.04f), Vector3.back)));

            Assert.That(candidate.IsGrasp, Is.True,
                "thumb + 3 spread fingers wrapped around a volume is spherical");
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.Spherical));
            Assert.That(candidate.NormalSpread,
                Is.GreaterThanOrEqualTo(GeometricGraspPolicy.MinSphericalSpread));
        }

        [Test]
        public void Spherical_Negative_ParallelNormals_ClassifyAsCylindrical()
        {
            // Same finger count but all wrap normals parallel: along-a-surface,
            // not around-a-volume — the cylindrical definition, not spherical.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Pad,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.06f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Middle, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.07f, 0f, 0.01f), Vector3.left),
                Contact(FingerContactFinger.Ring, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.08f, 0f, 0.02f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.True);
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.Cylindrical),
                "parallel wrap normals must NOT read as a spherical grasp");
        }

        // ------------------------------------------------------------------
        // Mode 7: PalmSupport
        // ------------------------------------------------------------------

        [Test]
        public void PalmSupport_Positive_PalmPlusContact_IsGrasp()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.Palm,
                    new Vector3(0f, 0f, 0f), Vector3.up),
                Contact(FingerContactFinger.Middle, FingerContactRegion.Pad,
                    new Vector3(0.02f, 0f, 0.03f), Vector3.up)));

            Assert.That(candidate.IsGrasp, Is.True,
                "object resting on the palm with another contact is palm support");
            Assert.That(candidate.CandidateMode, Is.EqualTo(GraspCandidateMode.PalmSupport));
        }

        [Test]
        public void PalmSupport_Negative_LonePalmContact_IsTooFewFingers()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.Palm,
                    new Vector3(0f, 0f, 0f), Vector3.up)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.RefusalCode,
                Is.EqualTo(GraspRefusalCode.FewerThanTwoFingers));
        }

        // ------------------------------------------------------------------
        // Integrity gates (rework findings)
        // ------------------------------------------------------------------

        [Test]
        public void MixedHands_AreRefused_NotSpliced()
        {
            // 双手交接: both hands touch the same object. One candidate per
            // hand — splicing left and right into one geometry is refused.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right,
                    hand: FingerContactHand.Left),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    hand: FingerContactHand.Right)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.RefusalCode, Is.EqualTo(GraspRefusalCode.MixedHands));
            Assert.That(candidate.Refusal, Does.Contain("each hand separately"));
        }

        [Test]
        public void BimanualHandover_EachHandEvaluatedSeparately_IsGrasp()
        {
            // The same situation, evaluated per hand: both sides form a real
            // TipPinch — this is the correct handover evaluation order.
            var left = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right,
                    hand: FingerContactHand.Left),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    hand: FingerContactHand.Left)));
            var right = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(1f, 0f, 0f), Vector3.left,
                    hand: FingerContactHand.Right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.95f, 0f, 0f), Vector3.right,
                    hand: FingerContactHand.Right)));

            Assert.That(left.IsGrasp, Is.True);
            Assert.That(left.Hand, Is.EqualTo(FingerContactHand.Left));
            Assert.That(left.CandidateMode, Is.EqualTo(GraspCandidateMode.TipPinch));
            Assert.That(right.IsGrasp, Is.True);
            Assert.That(right.Hand, Is.EqualTo(FingerContactHand.Right));
        }

        [Test]
        public void RawPreDebounceContact_IsSkipped_NotScored()
        {
            // FingerContact contract: Contact is the raw detection BEFORE
            // debounce confirmation. Same geometry, but raw Contact instead
            // of Down: the policy must not score pre-debounce touches.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right,
                    type: FingerContactEventType.Contact),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    type: FingerContactEventType.Contact)));

            Assert.That(candidate.IsGrasp, Is.False,
                "raw pre-debounce Contact must not confirm a grasp");
            Assert.That(candidate.RefusalCode,
                Is.EqualTo(GraspRefusalCode.InactiveEpisode));

            // Held (confirmed continuation) stays eligible.
            var held = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right,
                    type: FingerContactEventType.Held),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    type: FingerContactEventType.Held)));
            Assert.That(held.IsGrasp, Is.True,
                "Held is a confirmed continuation and stays eligible");
            Assert.That(held.CandidateMode, Is.EqualTo(GraspCandidateMode.TipPinch));
        }

        [Test]
        public void UpEndedEpisode_DoesNotCount_AsActiveTouch()
        {
            // Thumb's episode ended through the confirmed Up path; only one
            // active finger remains — fewer than the grasp minimum.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right,
                    type: FingerContactEventType.Up),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.RefusalCode,
                Is.EqualTo(GraspRefusalCode.FewerThanTwoFingers),
                "an Up-ended episode is not an active touch");
            Assert.That(candidate.Fingers, Has.No.Member(FingerContactFinger.Thumb));
        }

        [Test]
        public void AllEpisodesEnded_InactiveEpisodeRefusal()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right,
                    type: FingerContactEventType.Up),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    type: FingerContactEventType.Cancel)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.RefusalCode,
                Is.EqualTo(GraspRefusalCode.InactiveEpisode),
                "Up and Cancel both end an episode; neither may confirm a grasp");
        }

        [Test]
        public void ObjectSwitch_CancelEndsTheOldEpisode()
        {
            // DS-H08-001 differential contract: an object switch CANCELs the
            // old episode instead of releasing it. The cancelled finger must
            // not participate in the object-7 candidate afterwards.
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    type: FingerContactEventType.Cancel,
                    objectId: 7)));

            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.Fingers, Has.No.Member(FingerContactFinger.Index));
        }

        [Test]
        public void DifferentObjectContacts_AreExcluded()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right, objectId: 7),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left, objectId: 99)));

            Assert.That(candidate.IsGrasp, Is.False,
                "contacts of another object must be excluded from the geometry");
            Assert.That(candidate.Fingers.Count, Is.EqualTo(1));
        }

        [Test]
        public void LegacyTraceWithoutRegion_Abstains()
        {
            var candidate = GeometricGraspPolicy.EvaluateCandidate(Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Unknown,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Unknown,
                    new Vector3(0.05f, 0f, 0f), Vector3.left)));

            Assert.That(candidate.RegionPattern, Is.EqualTo(GraspRegionPattern.Unknown),
                "legacy traces without region data abstain honestly");
            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.RefusalCode,
                Is.EqualTo(GraspRefusalCode.LegacyRegionUnknown));
        }

        [Test]
        public void NonFinitePointOrNormal_IsRefused()
        {
            var nanNormal = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), new Vector3(float.NaN, 0f, 0f)),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(nanNormal).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry), "NaN normal refused");

            var infinitePoint = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(float.PositiveInfinity, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(infinitePoint).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry), "infinite point refused");
        }

        [Test]
        public void DegenerateAndUnnormalizedNormals_AreRefused()
        {
            // Degenerate: zero-length normal cannot define a contact side.
            var degenerate = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.zero),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(degenerate).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry), "zero normal refused");

            // Unnormalized: magnitude 2 breaks the normalized contract.
            var scaled = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right * 2f),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(scaled).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry),
                "a non-unit normal is refused before any scoring");
        }

        [Test]
        public void BrokenSequencePayload_IsRefused()
        {
            // Sequence 0 breaks the globally monotonic (1-based) contract.
            var zero = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            var zeroed = zero.Contacts[0];
            zeroed.Sequence = 0;
            zero.Contacts[0] = zeroed;
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(zero).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry), "sequence 0 refused");

            // Duplicate sequence breaks exact event ordering.
            var dup = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            var duplicated = dup.Contacts[1];
            duplicated.Sequence = dup.Contacts[0].Sequence;
            dup.Contacts[1] = duplicated;
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(dup).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry), "duplicate sequence refused");
        }

        [Test]
        public void OutOfRangeEnumPayload_IsRefused()
        {
            var badRegion = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            var region99 = badRegion.Contacts[0];
            region99.Region = (FingerContactRegion)99;
            badRegion.Contacts[0] = region99;
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(badRegion).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry),
                "an out-of-range region payload is refused, not silently ignored");

            var badTruth = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            var truth7 = badTruth.Contacts[0];
            truth7.TruthSource = (FingerContactTruthSource)7;
            badTruth.Contacts[0] = truth7;
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(badTruth).RefusalCode,
                Is.EqualTo(GraspRefusalCode.InvalidGeometry),
                "an out-of-range truth source is refused");
        }

        [Test]
        public void Provenance_IsRecorded_NotMergedAway()
        {
            // One EngineCollision thumb plus one ExternalTruth finger: the
            // candidate records both truth sources independently — the gate
            // classifies geometry and never launders provenance.
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));
            var engineThumb = set.Contacts[0];
            engineThumb.TruthSource = FingerContactTruthSource.EngineCollision;
            set.Contacts[0] = engineThumb;

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.True,
                "mixed provenance is recorded, not refused — the gate does not upgrade truth");
            Assert.That(candidate.TruthSources, Does.Contain(FingerContactTruthSource.EngineCollision));
            Assert.That(candidate.TruthSources, Does.Contain(FingerContactTruthSource.ExternalTruth));
        }

        [Test]
        public void LatestSequenceWins_PerFingerEpisode()
        {
            // Two events for the index: a Contact followed by an Up with a
            // higher sequence — the Up wins the episode and the index is out.
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left,
                    type: FingerContactEventType.Up));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.Fingers, Has.No.Member(FingerContactFinger.Index),
                "the highest-sequence event decides the episode state");
            Assert.That(candidate.IsGrasp, Is.False);
        }

        [Test]
        public void EmptyAndNullSets_AreRefused()
        {
            var empty = GeometricGraspPolicy.EvaluateCandidate(Set());
            Assert.That(empty.RefusalCode, Is.EqualTo(GraspRefusalCode.EmptySet));

            var foreignOnly = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right, objectId: 99),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left, objectId: 99));
            Assert.That(GeometricGraspPolicy.EvaluateCandidate(foreignOnly).RefusalCode,
                Is.EqualTo(GraspRefusalCode.EmptySet));

            Assert.Throws<System.ArgumentNullException>(
                () => GeometricGraspPolicy.EvaluateCandidate(null));
        }
    }
}
