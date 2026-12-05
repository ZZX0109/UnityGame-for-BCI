// GLM-H09-110: geometric grasp policy tests. Same-direction multi-finger
// touches that satisfy the coordinator's combination rules must be rejected
// by the geometric gate; real thumb-opposed sets must pass.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    public class GeometricGraspPolicyTests
    {
        static FingerContactEvent Contact(FingerContactFinger finger,
            FingerContactRegion region, Vector3 point, Vector3 normal,
            int objectId = 7)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Contact,
                Hand = FingerContactHand.Right,
                Finger = finger,
                ObjectId = objectId,
                Point = point,
                Normal = normal,
                Time = 1.0,
                Sequence = 1,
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

        [Test]
        public void ThumbOpposedTipPinch_IsGrasp()
        {
            // Thumb and index squeeze the same volume from opposite sides.
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.True,
                "a real opposed tip pinch must pass the geometric gate");
            Assert.That(candidate.RegionPattern, Is.EqualTo(GraspRegionPattern.TipsOnly));
            Assert.That(candidate.OppositionScore,
                Is.GreaterThanOrEqualTo(GeometricGraspPolicy.MinOppositionScore));
            Assert.That(candidate.Refusal, Is.Null);
        }

        [Test]
        public void SameDirectionParallelFingers_AreRejected()
        {
            // Index + middle stroke the object from the SAME side with the
            // SAME region: the combination rule would say "two fingers", the
            // geometry says nobody is squeezing.
            var set = Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.forward),
                Contact(FingerContactFinger.Middle, FingerContactRegion.Tip,
                    new Vector3(0.02f, 0f, 0.04f), Vector3.forward));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.False,
                "same-direction parallel fingers must not count as a grasp");
            Assert.That(candidate.RegionPattern,
                Is.EqualTo(GraspRegionPattern.SameDirectionParallel));
            Assert.That(candidate.Refusal, Does.Contain("same-direction"));
        }

        [Test]
        public void ThumbAndSameDirectionFinger_IsRejected()
        {
            // Thumb touches but the finger agrees with it instead of opposing:
            // no squeeze, the combination alone admits it.
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.forward),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.02f, 0f, 0.03f), Vector3.forward));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.False,
                "a thumb+finger pair with agreeing normals is not a squeeze");
            Assert.That(candidate.OppositionScore,
                Is.LessThan(GeometricGraspPolicy.MinOppositionScore));
        }

        [Test]
        public void PowerWrap_MixedRegions_IsGrasp()
        {
            // Thumb opposes while phalanges wrap: tips AND phalanges mixed.
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.DistalPhalanx,
                    new Vector3(0.06f, 0f, 0f), Vector3.left),
                Contact(FingerContactFinger.Middle, FingerContactRegion.MiddlePhalanx,
                    new Vector3(0.07f, 0f, 0.01f), Vector3.left));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.True,
                "a mixed-region opposed wrap must pass");
            Assert.That(candidate.RegionPattern, Is.EqualTo(GraspRegionPattern.Mixed));
        }

        [Test]
        public void LegacyTraceWithoutRegion_Abstains()
        {
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Unknown,
                    new Vector3(0f, 0f, 0f), Vector3.right),
                Contact(FingerContactFinger.Index, FingerContactRegion.Unknown,
                    new Vector3(0.05f, 0f, 0f), Vector3.left));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.RegionPattern, Is.EqualTo(GraspRegionPattern.Unknown),
                "legacy traces without region data abstain honestly");
            Assert.That(candidate.IsGrasp, Is.False,
                "an abstaining pattern is not a confirmed grasp");
        }

        [Test]
        public void SingleFingerContact_IsRejected()
        {
            var set = Set(
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.forward));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.False);
            Assert.That(candidate.Refusal, Does.Contain("fewer than 2"));
        }

        [Test]
        public void DifferentObjectContacts_AreExcluded()
        {
            // One contact belongs to another object: it must not inflate the
            // opposition score of this object's candidate.
            var set = Set(
                Contact(FingerContactFinger.Thumb, FingerContactRegion.Tip,
                    new Vector3(0f, 0f, 0f), Vector3.right, objectId: 7),
                Contact(FingerContactFinger.Index, FingerContactRegion.Tip,
                    new Vector3(0.05f, 0f, 0f), Vector3.left, objectId: 99));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.IsGrasp, Is.False,
                "contacts of another object must be excluded from the geometry");
            Assert.That(candidate.Fingers.Count, Is.EqualTo(1));
        }
    }
}
