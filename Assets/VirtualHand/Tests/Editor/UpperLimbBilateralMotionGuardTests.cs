#if UNITY_EDITOR
using NUnit.Framework;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbBilateralMotionGuardTests
    {
        [Test]
        public void FindsMaximumSafePairFractionAndPreservesDistalRotationTargetsWhenSafe()
        {
            UpperLimbJointAngles startLeft = default;
            UpperLimbJointAngles startRight = default;
            UpperLimbJointAngles goalLeft = default;
            UpperLimbJointAngles goalRight = default;
            for (int dof = 0; dof < 10; dof++)
            {
                goalLeft = goalLeft.With(dof, 100f + dof);
                goalRight = goalRight.With(dof, -60f - dof * 2f);
            }

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                startLeft, startRight, goalLeft, goalRight,
                10f, 8,
                (left, right) => left.shoulderFlexionDeg <= 42f &&
                    right.clavicleAxialRotationDeg >= -100f,
                out float safeFraction, out UpperLimbJointAngles safeLeft,
                out UpperLimbJointAngles safeRight));

            Assert.That(safeFraction, Is.EqualTo(0.42f).Within(0.003f));
            for (int dof = 0; dof < 10; dof++)
            {
                float expectedLeft = dof >= 4 && dof <= 6
                    ? goalLeft.Get(dof) : goalLeft.Get(dof) * safeFraction;
                float expectedRight = dof >= 4 && dof <= 6
                    ? goalRight.Get(dof) : goalRight.Get(dof) * safeFraction;
                Assert.That(safeLeft.Get(dof),
                    Is.EqualTo(expectedLeft).Within(0.001f),
                    "left DOF " + dof);
                Assert.That(safeRight.Get(dof),
                    Is.EqualTo(expectedRight).Within(0.001f),
                    "right DOF " + dof);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void IsolatedSideConstraintDoesNotReduceOppositeArmProgress(bool blockLeft)
        {
            UpperLimbJointAngles goalLeft = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 60f
            };
            UpperLimbJointAngles goalRight = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 60f
            };

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumIndependentSafeTargets(
                default, default, goalLeft, goalRight, 5f, 8,
                (left, right) => blockLeft
                    ? left.shoulderFlexionDeg <= 20f
                    : right.shoulderFlexionDeg <= 20f,
                out float leftSafeFraction, out float rightSafeFraction,
                out UpperLimbJointAngles safeLeft, out UpperLimbJointAngles safeRight));

            if (blockLeft)
            {
                Assert.That(leftSafeFraction, Is.EqualTo(1f / 3f).Within(0.003f));
                Assert.That(rightSafeFraction, Is.EqualTo(1f).Within(0.001f));
                Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(20f).Within(0.1f));
                Assert.That(safeRight.shoulderFlexionDeg, Is.EqualTo(60f).Within(0.01f));
            }
            else
            {
                Assert.That(leftSafeFraction, Is.EqualTo(1f).Within(0.001f));
                Assert.That(rightSafeFraction, Is.EqualTo(1f / 3f).Within(0.003f));
                Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(60f).Within(0.01f));
                Assert.That(safeRight.shoulderFlexionDeg, Is.EqualTo(20f).Within(0.1f));
            }
        }

        [Test]
        public void SharedInterArmConstraintStillLimitsBothTargetsTogether()
        {
            UpperLimbJointAngles goalLeft = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 40f
            };
            UpperLimbJointAngles goalRight = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 40f
            };

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumIndependentSafeTargets(
                default, default, goalLeft, goalRight, 5f, 8,
                (left, right) => left.shoulderFlexionDeg + right.shoulderFlexionDeg <= 60f,
                out float leftSafeFraction, out float rightSafeFraction,
                out UpperLimbJointAngles safeLeft, out UpperLimbJointAngles safeRight));

            Assert.That(leftSafeFraction, Is.EqualTo(0.75f).Within(0.003f));
            Assert.That(rightSafeFraction, Is.EqualTo(0.75f).Within(0.003f));
            Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(30f).Within(0.1f));
            Assert.That(safeRight.shoulderFlexionDeg, Is.EqualTo(30f).Within(0.1f));
        }

        [Test]
        public void ScalesDistalRotationWithThePairWhenItsOwnPathIsUnsafe()
        {
            UpperLimbJointAngles goalLeft = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 60f,
                forearmPronationDeg = 20f,
                wristFlexionDeg = 60f,
                wristDeviationDeg = 10f
            };

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                default, default, goalLeft, default,
                10f, 8,
                (left, right) => left.wristFlexionDeg <= 20f ||
                    left.wristFlexionDeg >= 40f,
                out float safeFraction, out UpperLimbJointAngles safeLeft,
                out _));

            Assert.That(safeFraction, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(safeLeft.wristFlexionDeg, Is.LessThanOrEqualTo(20.1f));
            Assert.That(safeLeft.wristFlexionDeg, Is.LessThan(goalLeft.wristFlexionDeg));
            Assert.That(safeLeft.shoulderFlexionDeg, Is.LessThan(goalLeft.shoulderFlexionDeg));
            Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(goalLeft.shoulderFlexionDeg * safeFraction)
                .Within(0.001f));
        }

        [Test]
        public void KeepsBothStartingTargetsWhenTheStartPairIsUnsafe()
        {
            UpperLimbJointAngles startLeft = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 12f,
                elbowFlexionDeg = 35f
            };
            UpperLimbJointAngles startRight = new UpperLimbJointAngles
            {
                shoulderAbductionDeg = -18f,
                wristDeviationDeg = 6f
            };

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                startLeft, startRight, new UpperLimbJointAngles { shoulderFlexionDeg = 80f },
                new UpperLimbJointAngles { shoulderAbductionDeg = 65f },
                5f, 4, (left, right) => false,
                out float safeFraction, out UpperLimbJointAngles safeLeft,
                out UpperLimbJointAngles safeRight));

            Assert.AreEqual(0f, safeFraction);
            Assert.IsTrue(startLeft.ApproximatelyEquals(safeLeft, 0f));
            Assert.IsTrue(startRight.ApproximatelyEquals(safeRight, 0f));
        }

        [Test]
        public void RejectsInvalidPathInputsBeforeCallingTheEvaluator()
        {
            int evaluationCount = 0;
            UpperLimbBilateralPathSafety evaluator = (left, right) =>
            {
                evaluationCount++;
                return true;
            };
            UpperLimbJointAngles invalid = new UpperLimbJointAngles
            {
                shoulderRotationDeg = float.NaN
            };

            Assert.IsFalse(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                invalid, default, default, default, 1f, 4, evaluator,
                out _, out _, out _));
            Assert.IsFalse(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                default, default, default, default, 0f, 4, evaluator,
                out _, out _, out _));
            Assert.IsFalse(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                default, default, default, default, 1f, -1, evaluator,
                out _, out _, out _));
            Assert.IsFalse(UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets(
                default, default, default, default, 1f, 4, null,
                out _, out _, out _));
            Assert.AreEqual(0, evaluationCount);
        }

        [Test]
        public void CollisionMotionGuardUsesConfiguredToleranceAndHandlesPenetratingStart()
        {
            UpperLimbKinematicPose nearProxyArm = new UpperLimbKinematicPose
            {
                shoulderPositionBodyM = new UnityEngine.Vector3(0.1451f, 0.1f, 0f),
                elbowPositionBodyM = new UnityEngine.Vector3(0.1451f, 0.45f, 0f),
                wristPositionBodyM = new UnityEngine.Vector3(0.1451f, 0.8f, 0f)
            };
            UpperLimbCollisionEvaluation withinTolerance = UpperLimbCollisionEvaluator.Evaluate(
                nearProxyArm, 0.03f, 0.025f, UnityEngine.Vector3.zero,
                new UnityEngine.Vector3(0f, 1f, 0f), 0.12f,
                default, false, 0.005f, 0.005f);
            Assert.AreEqual(UpperLimbCollisionStatus.Contact, withinTolerance.status);
            Assert.That(withinTolerance.minimumClearanceM, Is.EqualTo(-0.0049f).Within(0.000001f));
            Assert.IsTrue(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                withinTolerance, new UpperLimbCollisionEvaluation
                {
                    status = UpperLimbCollisionStatus.Clear,
                    minimumClearanceM = 0.02f
                }));

            nearProxyArm.shoulderPositionBodyM.x = 0.1449f;
            nearProxyArm.elbowPositionBodyM.x = 0.1449f;
            nearProxyArm.wristPositionBodyM.x = 0.1449f;
            UpperLimbCollisionEvaluation beyondEvaluatorTolerance = UpperLimbCollisionEvaluator.Evaluate(
                nearProxyArm, 0.03f, 0.025f, UnityEngine.Vector3.zero,
                new UnityEngine.Vector3(0f, 1f, 0f), 0.12f,
                default, false, 0.005f, 0.005f);
            Assert.AreEqual(UpperLimbCollisionStatus.Penetration, beyondEvaluatorTolerance.status);
            Assert.That(beyondEvaluatorTolerance.minimumClearanceM,
                Is.EqualTo(-0.0051f).Within(0.000001f));

            UpperLimbCollisionEvaluation clearStart = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Clear,
                minimumClearanceM = 0.02f
            };
            UpperLimbCollisionEvaluation toleratedContact = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Contact,
                minimumClearanceM = -0.0049f
            };
            UpperLimbCollisionEvaluation beyondTolerance = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Penetration,
                minimumClearanceM = -0.0051f
            };
            Assert.IsTrue(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                toleratedContact, clearStart));
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                beyondTolerance, clearStart));

            UpperLimbCollisionEvaluation penetratingStart = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Penetration,
                minimumClearanceM = -0.01f
            };
            UpperLimbCollisionEvaluation recovering = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Contact,
                minimumClearanceM = -0.009f
            };
            UpperLimbCollisionEvaluation worsening = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Penetration,
                minimumClearanceM = -0.0102f
            };
            Assert.IsTrue(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                recovering, penetratingStart));
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                worsening, penetratingStart));
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                UpperLimbCollisionEvaluation.NotEvaluated, clearStart));
            toleratedContact.minimumClearanceM = float.NaN;
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                toleratedContact, clearStart));
        }
    }
}
#endif
