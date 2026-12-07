#if UNITY_EDITOR
using NUnit.Framework;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbBilateralMotionGuardTests
    {
        [Test]
        public void FindsMaximumSafePairFractionAndInterpolatesAllTenChannels()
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
                Assert.That(safeLeft.Get(dof),
                    Is.EqualTo(goalLeft.Get(dof) * safeFraction).Within(0.001f),
                    "left DOF " + dof);
                Assert.That(safeRight.Get(dof),
                    Is.EqualTo(goalRight.Get(dof) * safeFraction).Within(0.001f),
                    "right DOF " + dof);
            }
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
    }
}
#endif
