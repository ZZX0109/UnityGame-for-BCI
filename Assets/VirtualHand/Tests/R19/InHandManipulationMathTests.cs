using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Manipulation;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests.R19
{
    public sealed class InHandManipulationMathTests
    {
        const float PositionToleranceM = 1e-5f;
        const float RotationToleranceDeg = 0.01f;

        [Test]
        public void WorldPointsUseRigidPalmPoseAndIgnoreTransformScale()
        {
            var scaledParent = new GameObject("negative-nonuniform-parent");
            var palmObject = new GameObject("rigid-palm-reference");
            try
            {
                scaledParent.transform.position = new Vector3(1.2f, -0.4f, 0.7f);
                scaledParent.transform.rotation = Quaternion.Euler(-9f, 21f, 7f);
                scaledParent.transform.localScale = new Vector3(-2f, 3f, 0.5f);
                palmObject.transform.SetParent(scaledParent.transform, false);
                palmObject.transform.localPosition = new Vector3(0.08f, -0.03f, 0.11f);
                palmObject.transform.localRotation = Quaternion.Euler(12f, 35f, -18f);

                Transform palmTransform = palmObject.transform;
                var rigidPalm = new Pose(palmTransform.position,
                    palmTransform.rotation);
                Vector3 expected = new Vector3(0.03f, -0.02f, 0.05f);
                Vector3 rigidWorld = rigidPalm.position +
                                     rigidPalm.rotation * expected;

                Assert.That(InHandManipulationMath.TryWorldToPalmPoint(
                    rigidPalm, rigidWorld, out Vector3 actual,
                    out string reason), Is.True, reason);
                Assert.That(Vector3.Distance(actual, expected),
                    Is.LessThan(PositionToleranceM));
                Assert.That(Vector3.Distance(
                        palmTransform.InverseTransformPoint(rigidWorld), expected),
                    Is.GreaterThan(0.01f),
                    "This fixture must prove scaled Transform.InverseTransformPoint " +
                    "is not the metre-safe rigid-pose conversion.");
            }
            finally
            {
                Object.DestroyImmediate(scaledParent);
            }
        }

        [Test]
        public void TwoFingerTranslationMovesObjectWithoutInventingRotation()
        {
            Pose palm = new Pose(new Vector3(-0.2f, 0.3f, 0.8f),
                Quaternion.Euler(8f, -25f, 13f));
            var referencePoints = Points(palm,
                P(FingerContactFinger.Thumb, new Vector3(-0.02f, 0.01f, 0.03f)),
                P(FingerContactFinger.Index, new Vector3(0.02f, 0.01f, 0.03f)));
            Vector3 shift = new Vector3(0.012f, -0.004f, 0.006f);
            var currentPoints = Points(palm,
                P(FingerContactFinger.Thumb, new Vector3(-0.02f, 0.01f, 0.03f) + shift),
                P(FingerContactFinger.Index, new Vector3(0.02f, 0.01f, 0.03f) + shift));

            Assert.That(InHandManipulationMath.TryBuildConstellation(palm,
                referencePoints, false, out InHandConstellation reference,
                out string referenceReason), Is.True, referenceReason);
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm,
                currentPoints, false, out InHandConstellation current,
                out string currentReason), Is.True, currentReason);

            var objectReference = new Pose(new Vector3(0.004f, 0.025f, 0.052f),
                Quaternion.Euler(10f, 20f, 30f));
            Assert.That(InHandManipulationMath.TrySolvePalmRelativeTarget(reference,
                current, objectReference, false, out Pose desired, out string reason),
                Is.True, reason);
            Assert.That(Vector3.Distance(desired.position,
                objectReference.position + shift), Is.LessThan(PositionToleranceM));
            Assert.That(Quaternion.Angle(desired.rotation, objectReference.rotation),
                Is.LessThan(RotationToleranceDeg));
        }

        [Test]
        public void ThreeFingerFrameRecoversClosedFormRigidRotation()
        {
            Pose palm = new Pose(new Vector3(0.4f, 0.2f, -0.3f),
                Quaternion.Euler(-15f, 28f, 9f));
            var localReference = new[]
            {
                P(FingerContactFinger.Thumb, Vector3.zero),
                P(FingerContactFinger.Index, new Vector3(0.04f, 0f, 0f)),
                P(FingerContactFinger.Middle, new Vector3(0f, 0.03f, 0f)),
            };
            Quaternion delta = Quaternion.AngleAxis(62f,
                new Vector3(0.2f, -0.4f, 1f).normalized);
            Vector3 shift = new Vector3(0.009f, -0.006f, 0.004f);
            var localCurrent = new InHandFingerPoint[localReference.Length];
            for (int i = 0; i < localReference.Length; i++)
                localCurrent[i] = P(localReference[i].Finger,
                    shift + delta * localReference[i].WorldPositionM);

            Assert.That(InHandManipulationMath.TryBuildConstellation(palm,
                Points(palm, localReference), true, out InHandConstellation reference,
                out string referenceReason), Is.True, referenceReason);
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm,
                Points(palm, localCurrent), true, out InHandConstellation current,
                out string currentReason), Is.True, currentReason);

            var objectReference = new Pose(new Vector3(0.014f, 0.008f, 0.025f),
                Quaternion.Euler(11f, -7f, 19f));
            Assert.That(InHandManipulationMath.TrySolvePalmRelativeTarget(reference,
                current, objectReference, true, out Pose desired, out string reason),
                Is.True, reason);
            Assert.That(Vector3.Distance(desired.position,
                shift + delta * objectReference.position),
                Is.LessThan(PositionToleranceM));
            Assert.That(Quaternion.Angle(desired.rotation,
                delta * objectReference.rotation), Is.LessThan(RotationToleranceDeg));
        }

        [Test]
        public void PointOrderDoesNotChangeMaximumAreaBasisOrTarget()
        {
            Pose palm = new Pose(new Vector3(0.2f, -0.1f, 0.6f),
                Quaternion.Euler(5f, 31f, -12f));
            var ordered = Points(palm,
                P(FingerContactFinger.Thumb, Vector3.zero),
                P(FingerContactFinger.Index, new Vector3(0.04f, 0f, 0f)),
                P(FingerContactFinger.Middle, new Vector3(0f, 0.035f, 0f)),
                P(FingerContactFinger.Ring, new Vector3(0.002f, 0.002f, 0f)));
            var reordered = new List<InHandFingerPoint>
                { ordered[3], ordered[1], ordered[0], ordered[2] };

            Assert.That(InHandManipulationMath.TryBuildConstellation(palm, ordered,
                true, out InHandConstellation first, out string firstReason),
                Is.True, firstReason);
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm, reordered,
                true, out InHandConstellation second, out string secondReason),
                Is.True, secondReason);

            Assert.That(first.FingerMask, Is.EqualTo(second.FingerMask));
            Assert.That(first.FirstBasisFinger, Is.EqualTo(FingerContactFinger.Thumb));
            Assert.That(first.SecondBasisFinger, Is.EqualTo(FingerContactFinger.Index));
            Assert.That(first.ThirdBasisFinger, Is.EqualTo(FingerContactFinger.Middle));
            Assert.That(second.FirstBasisFinger, Is.EqualTo(first.FirstBasisFinger));
            Assert.That(second.SecondBasisFinger, Is.EqualTo(first.SecondBasisFinger));
            Assert.That(second.ThirdBasisFinger, Is.EqualTo(first.ThirdBasisFinger));
            Assert.That(first.CentroidPalmM, Is.EqualTo(second.CentroidPalmM),
                "Canonical finger sorting must make centroid accumulation exact.");
            Assert.That(Quaternion.Angle(first.RotationPalm, second.RotationPalm),
                Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void DuplicateMissingAndCollinearFingerSetsAreRejected()
        {
            Pose palm = new Pose(Vector3.zero, Quaternion.identity);
            var one = new[] { P(FingerContactFinger.Thumb, Vector3.zero) };
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm, one,
                false, out _, out string oneReason), Is.False);
            Assert.That(oneReason, Is.EqualTo("translation_requires_two_points"));

            var duplicate = new[]
            {
                P(FingerContactFinger.Index, Vector3.zero),
                P(FingerContactFinger.Index, Vector3.right * 0.02f),
            };
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm, duplicate,
                false, out _, out string duplicateReason), Is.False);
            Assert.That(duplicateReason, Is.EqualTo("duplicate_finger"));

            var collinear = new[]
            {
                P(FingerContactFinger.Thumb, Vector3.zero),
                P(FingerContactFinger.Index, Vector3.right * 0.02f),
                P(FingerContactFinger.Middle, Vector3.right * 0.04f),
            };
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm, collinear,
                true, out _, out string collinearReason), Is.False);
            Assert.That(collinearReason, Is.EqualTo("degenerate_constellation"));

            var nonFinite = new[]
            {
                P(FingerContactFinger.Thumb, Vector3.zero),
                P(FingerContactFinger.Index,
                    new Vector3(float.NaN, 0.01f, 0.02f)),
            };
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm, nonFinite,
                false, out _, out string nonFiniteReason), Is.False);
            Assert.That(nonFiniteReason, Is.EqualTo("non_finite_finger_point"));
        }

        [Test]
        public void ContactSetChangeRequiresExplicitRebase()
        {
            Pose palm = new Pose(Vector3.zero, Quaternion.identity);
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm,
                new[]
                {
                    P(FingerContactFinger.Thumb, Vector3.zero),
                    P(FingerContactFinger.Index, Vector3.right * 0.03f),
                }, false, out InHandConstellation reference, out _), Is.True);
            Assert.That(InHandManipulationMath.TryBuildConstellation(palm,
                new[]
                {
                    P(FingerContactFinger.Thumb, Vector3.zero),
                    P(FingerContactFinger.Middle, Vector3.right * 0.03f),
                }, false, out InHandConstellation current, out _), Is.True);

            Assert.That(InHandManipulationMath.TrySolvePalmRelativeTarget(reference,
                current, Pose.identity, false, out _, out string reason), Is.False);
            Assert.That(reason, Is.EqualTo("contact_set_changed"));
        }

        [Test]
        public void QuaternionAngleTreatsWholeNegationAsEquivalent()
        {
            Quaternion value = Quaternion.AngleAxis(137f,
                new Vector3(1f, -2f, 3f).normalized);
            var negated = new Quaternion(-value.x, -value.y, -value.z, -value.w);

            Assert.That(InHandManipulationMath.QuaternionAngleRad(value, negated),
                Is.EqualTo(0f).Within(1e-6f));
        }

        static InHandFingerPoint P(FingerContactFinger finger, Vector3 localPoint) =>
            new InHandFingerPoint(finger, localPoint);

        static List<InHandFingerPoint> Points(Pose palm,
            params InHandFingerPoint[] localPoints)
        {
            var result = new List<InHandFingerPoint>(localPoints.Length);
            for (int i = 0; i < localPoints.Length; i++)
                result.Add(new InHandFingerPoint(localPoints[i].Finger,
                    palm.position + palm.rotation * localPoints[i].WorldPositionM));
            return result;
        }
    }

    public sealed class Stage2GraspCoordinatorPolicyTests
    {
        [Test]
        public void FourNonThumbContacts_CannotColdAcquireOrBecomeReceiver()
        {
            var cold = new BimanualGraspCoordinator();
            ulong sequence = 0;
            const int coldObject = 900;
            foreach (FingerContactFinger finger in NonThumbFingers())
                Assert.That(cold.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Down, finger, coldObject,
                    ++sequence)), Is.Empty);
            Assert.That(cold.TryGetOwner(coldObject, out _), Is.False,
                "FingerCage must never grant cold ownership.");

            var handover = new BimanualGraspCoordinator();
            sequence = 0;
            const int ownedObject = 902;
            handover.ConsumeAuthorizedEvents(Contact(
                FingerContactEventType.Down, FingerContactFinger.Thumb,
                ownedObject, ++sequence));
            handover.ConsumeAuthorizedEvents(Contact(
                FingerContactEventType.Down, FingerContactFinger.Index,
                ownedObject, ++sequence));
            Assert.That(handover.TryGetOwner(ownedObject,
                out FingerContactHand owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Left));

            foreach (FingerContactFinger finger in NonThumbFingers())
                Assert.That(handover.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Down, finger, ownedObject,
                    ++sequence, FingerContactHand.Right)), Is.Empty,
                    "FingerCage must not seed a receiver grasp.");
            Assert.That(handover.TryGetOwner(ownedObject, out owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Left));
        }

        [Test]
        public void PendingReceiver_TakesPriorityOverFingerCageContinuation()
        {
            var coordinator = new BimanualGraspCoordinator();
            ulong sequence = 0;
            const int objectId = 903;
            foreach (FingerContactFinger finger in new[]
                     {
                         FingerContactFinger.Thumb,
                         FingerContactFinger.Index,
                         FingerContactFinger.Middle,
                         FingerContactFinger.Ring,
                         FingerContactFinger.Little,
                     })
                coordinator.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Down, finger, objectId, ++sequence));

            coordinator.ConsumeAuthorizedEvents(Contact(
                FingerContactEventType.Down, FingerContactFinger.Thumb,
                objectId, ++sequence, FingerContactHand.Right));
            IReadOnlyList<GraspTransition> pending =
                coordinator.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Down, FingerContactFinger.Index,
                    objectId, ++sequence, FingerContactHand.Right));
            Assert.That(pending, Has.Length.EqualTo(1));
            Assert.That(pending[0].Type,
                Is.EqualTo(GraspTransitionType.HandoverPending));

            IReadOnlyList<GraspTransition> completed =
                coordinator.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Up, FingerContactFinger.Thumb,
                    objectId, ++sequence));
            Assert.That(completed, Has.Length.EqualTo(1));
            Assert.That(completed[0].Type,
                Is.EqualTo(GraspTransitionType.HandoverCompleted));
            Assert.That(completed[0].OwnerHand,
                Is.EqualTo(FingerContactHand.Right));
            Assert.That(coordinator.TryGetOwner(objectId,
                out FingerContactHand owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Right));
        }

        [Test]
        public void FourNonThumbContacts_KeepOneOwnerUntilCageBreaks()
        {
            var coordinator = new BimanualGraspCoordinator();
            ulong sequence = 0;
            const int objectId = 901;

            foreach (FingerContactFinger finger in new[]
                     {
                         FingerContactFinger.Thumb,
                         FingerContactFinger.Index,
                         FingerContactFinger.Middle,
                         FingerContactFinger.Ring,
                         FingerContactFinger.Little,
                     })
                coordinator.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Down, finger, objectId, ++sequence));

            IReadOnlyList<GraspTransition> transfer =
                coordinator.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Up, FingerContactFinger.Thumb,
                    objectId, ++sequence));

            Assert.That(transfer, Has.Length.EqualTo(1));
            Assert.That(transfer[0].Type,
                Is.EqualTo(GraspTransitionType.GraspMaintained));
            Assert.That(transfer[0].Reason,
                Is.EqualTo(GraspTransitionReason.GraspCompositionChanged));
            Assert.That(transfer[0].Mode, Is.EqualTo(GraspMode.FingerCage));
            Assert.That(transfer[0].HasOwner, Is.True);
            Assert.That(transfer[0].OwnerHand,
                Is.EqualTo(FingerContactHand.Left));
            Assert.That(coordinator.TryGetOwner(objectId,
                out FingerContactHand owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Left));

            IReadOnlyList<GraspTransition> cageBroken =
                coordinator.ConsumeAuthorizedEvents(Contact(
                    FingerContactEventType.Up, FingerContactFinger.Ring,
                    objectId, ++sequence));
            Assert.That(cageBroken, Has.Length.EqualTo(1));
            Assert.That(cageBroken[0].Type,
                Is.EqualTo(GraspTransitionType.GraspReleased));
            Assert.That(coordinator.TryGetOwner(objectId, out _), Is.False,
                "FingerCage must require all four non-thumb contacts.");
        }

        static FingerContactFinger[] NonThumbFingers() => new[]
        {
            FingerContactFinger.Index,
            FingerContactFinger.Middle,
            FingerContactFinger.Ring,
            FingerContactFinger.Little,
        };

        static FingerContactEvent Contact(FingerContactEventType type,
            FingerContactFinger finger, int objectId, ulong sequence,
            FingerContactHand hand = FingerContactHand.Left) =>
            new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = sequence * 0.01d,
                Sequence = sequence,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
    }
}
