using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class R18CapabilityFusionTests
    {
        [Test]
        public void AcceptedBatches_FanOutWithoutOwningOrRedrainingHostState()
        {
            var targetObject = new GameObject("fusion-target");
            try
            {
                var target = targetObject.AddComponent<GraspGeometryTarget>();
                target.objectId = 101;
                target.targetId = "sphere-101";
                target.shape = GraspGeometryTarget.SurfaceShape.Sphere;
                target.sphereRadiusM = 0.04f;

                var diagnostics = new ContactGraspAcceptedDiagnostics(
                    new[] { target }, syntheticAperture01: 0.65f);
                diagnostics.ObserveContacts(new[]
                {
                    new FingerContactEvent
                    {
                        Type = FingerContactEventType.Down,
                        Hand = FingerContactHand.Left,
                        Finger = FingerContactFinger.Thumb,
                        ObjectId = 101,
                        Point = Vector3.zero,
                        Normal = Vector3.up,
                        Time = 1d,
                        Sequence = 1,
                        TruthSource = FingerContactTruthSource.InferredContact,
                    },
                });

                diagnostics.ObserveTransitions(new[]
                {
                    new GraspTransition
                    {
                        Type = GraspTransitionType.GraspAcquired,
                        ObjectId = 101,
                        OwnerHand = FingerContactHand.Left,
                        HasOwner = true,
                        ParticipatingFingers = new[]
                        {
                            FingerContactFinger.Thumb,
                            FingerContactFinger.Index,
                        },
                        Mode = GraspMode.Pinch,
                        Reason = GraspTransitionReason.GraspSatisfied,
                        TransitionSequence = 1,
                        TriggeringEventSequence = 1,
                        Time = 1d,
                    },
                });

                Assert.AreEqual(GripShape.PadPinch,
                    diagnostics.LatestGripShape);
                Assert.AreEqual(1, diagnostics.GripVerdicts.Count);
                Assert.IsNotEmpty(diagnostics.GraspPhysicsLog);
                Assert.AreEqual(1, diagnostics.PalmTransferLog.Count);
                Assert.AreEqual(1, diagnostics.FingerGaitLog.Count);
                Assert.AreEqual(HandRole.Operating,
                    diagnostics.BimanualAccountingLog[0].Role);

                diagnostics.ObserveTransitions(new[]
                {
                    new GraspTransition
                    {
                        Type = GraspTransitionType.GraspReleased,
                        ObjectId = 101,
                        OwnerHand = FingerContactHand.Left,
                        HasOwner = false,
                        ParticipatingFingers = new[]
                        {
                            FingerContactFinger.Thumb,
                            FingerContactFinger.Index,
                        },
                        Mode = GraspMode.Pinch,
                        Reason = GraspTransitionReason.OwnerReleased,
                        TransitionSequence = 2,
                        TriggeringEventSequence = 2,
                        Time = 2d,
                    },
                });

                Assert.AreEqual(HandRole.Idle,
                    diagnostics.BimanualAccountingLog[
                        diagnostics.BimanualAccountingLog.Count - 1].Role);
            }
            finally
            {
                Object.DestroyImmediate(targetObject);
            }
        }
    }
}
