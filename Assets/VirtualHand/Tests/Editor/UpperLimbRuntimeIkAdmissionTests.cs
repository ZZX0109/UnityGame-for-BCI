using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbRuntimeIkAdmissionTests
    {
        [Test]
        public void SharedRuntimeSolvesReachableWristTargetWithCanonicalRadians()
        {
            UpperLimbRuntime runtime = new UpperLimbRuntime();
            UpperLimbRuntimeIkRequest request = ReachableRequest(SeatedHandSide.Left);

            Assert.That(runtime.TrySolveWristTarget(
                request, UpperLimbRomProfile.LabDefault, UpperLimbIkOptions.Default,
                out UpperLimbRuntimeIkSolution solution, out string rejectionReason),
                Is.True, rejectionReason);
            Assert.That(solution.accepted, Is.True);
            Assert.That(solution.diagnostics.status, Is.Not.EqualTo(UpperLimbIkStatus.PositionClamped));
            Assert.That(solution.diagnostics.positionResidualM, Is.LessThan(0.025f));
            Assert.That(solution.jointAnglesRad.shoulderFlexionRad,
                Is.EqualTo(solution.diagnostics.jointAngles.shoulderFlexionDeg * Mathf.Deg2Rad)
                    .Within(0.000001f));
            Assert.That(solution.ToLegacyResult().jointAngles.shoulderFlexionDeg,
                Is.EqualTo(solution.jointAnglesRad.shoulderFlexionRad * Mathf.Rad2Deg)
                    .Within(0.0001f));
        }

        [Test]
        public void SharedRuntimeRejectsUnreachableWristTargetWithoutAcceptedJointVector()
        {
            UpperLimbRuntime runtime = new UpperLimbRuntime();
            UpperLimbRuntimeIkRequest request = ReachableRequest(SeatedHandSide.Left);
            request.wristTargetBodyM = request.geometry.shoulderPositionBodyM + Vector3.forward * 2f;

            Assert.That(runtime.TrySolveWristTarget(
                request, UpperLimbRomProfile.LabDefault, UpperLimbIkOptions.Default,
                out UpperLimbRuntimeIkSolution solution, out string rejectionReason),
                Is.False);
            Assert.That(rejectionReason, Is.Not.Empty);
            Assert.That(solution.accepted, Is.False);
            Assert.That(solution.diagnostics.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped));
            Assert.That(solution.jointAnglesRad.shoulderFlexionRad, Is.EqualTo(0f));
            Assert.That(solution.jointAnglesRad.elbowFlexionRad, Is.EqualTo(0f));
        }

        [Test]
        public void SharedRuntimeRejectsBilateralPairWhenOneArmIsUnreachable()
        {
            UpperLimbRuntime runtime = new UpperLimbRuntime();
            UpperLimbRuntimeIkRequest left = ReachableRequest(SeatedHandSide.Left);
            UpperLimbRuntimeIkRequest right = ReachableRequest(SeatedHandSide.Right);
            right.wristTargetBodyM = right.geometry.shoulderPositionBodyM + Vector3.forward * 2f;

            Assert.That(runtime.TrySolveBilateralWristTargets(
                left, right, UpperLimbRomProfile.LabDefault, UpperLimbIkOptions.Default,
                out UpperLimbRuntimeBilateralIkSolution pair,
                out SeatedHandSide failedSide, out string rejectionReason), Is.False);
            Assert.That(failedSide, Is.EqualTo(SeatedHandSide.Right));
            Assert.That(rejectionReason, Is.Not.Empty);
            Assert.That(pair.accepted, Is.False);
            Assert.That(pair.left.accepted, Is.False);
            Assert.That(pair.right.accepted, Is.False);
            Assert.That(pair.left.jointAnglesRad.shoulderFlexionRad, Is.EqualTo(0f));
            Assert.That(pair.right.jointAnglesRad.shoulderFlexionRad, Is.EqualTo(0f));
            Assert.That(pair.right.diagnostics.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped));
        }

        static UpperLimbRuntimeIkRequest ReachableRequest(SeatedHandSide side)
        {
            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                side, new Vector3(0.24f * sideSign, 0.94f, 0f), 0.30f, 0.26f);
            UpperLimbJointAngles target = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 34f,
                shoulderAbductionDeg = 18f,
                shoulderRotationDeg = 12f,
                elbowFlexionDeg = 62f,
                forearmPronationDeg = -15f,
                wristFlexionDeg = 12f,
                wristDeviationDeg = 8f
            };
            Assert.That(UpperLimbKinematics.TryForward(
                geometry, target, UpperLimbRomProfile.LabDefault,
                out UpperLimbKinematicPose pose, out _), Is.True);
            return new UpperLimbRuntimeIkRequest
            {
                geometry = geometry,
                currentJointAnglesRad = default,
                wristTargetBodyM = pose.wristPositionBodyM,
                wristTargetRotationBody = pose.wristRotationBody
            };
        }
    }
}
