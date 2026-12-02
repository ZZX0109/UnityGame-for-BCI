using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H06-102: fixed segment lengths, elbow pole and reach annulus.
    /// Cross-checks the analytic annulus against the production two-bone
    /// solver's reach classification across many poses, and pins the
    /// annulus (not straight-line scalar) semantics of reach.
    /// </summary>
    public class ArmReachGeometryTests
    {
        private static readonly ArmReachProfile LeftArm =
            ArmReachProfile.Create(SeatedHandSide.Left, 0.30f, 0.27f);

        // ------------------------------------------------------------------
        // Profile validation
        // ------------------------------------------------------------------

        [Test]
        public void ProfileRejectsNonFiniteNonPositiveAndImplausible()
        {
            Assert.IsTrue(ArmReachProfile.Create(SeatedHandSide.Left, 0.30f, 0.27f).IsValid());
            Assert.IsFalse(ArmReachProfile.Create(SeatedHandSide.Left, float.NaN, 0.27f).IsValid(), "NaN upper");
            Assert.IsFalse(ArmReachProfile.Create(SeatedHandSide.Left, 0.30f, float.PositiveInfinity).IsValid(), "infinite lower");
            Assert.IsFalse(ArmReachProfile.Create(SeatedHandSide.Left, 0f, 0.27f).IsValid(), "zero upper");
            Assert.IsFalse(ArmReachProfile.Create(SeatedHandSide.Left, -0.3f, 0.27f).IsValid(), "negative upper");
            Assert.IsFalse(ArmReachProfile.Create((SeatedHandSide)99, 0.30f, 0.27f).IsValid(), "undefined side");
            Assert.IsFalse(ArmReachProfile.Create(SeatedHandSide.Left, 10f, 0.01f).IsValid(), "implausible ratio");
        }

        // ------------------------------------------------------------------
        // Reach annulus semantics — NOT a shoulder-to-wrist straight-line scalar
        // ------------------------------------------------------------------

        [Test]
        public void ReachSetIsAnAnnulusNotAStraightLineDistance()
        {
            var shoulder = new Vector3(0f, 0f, 0f);

            // Straight-line distance == max reach (0.57): reachable boundary.
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(0.57f, 0f, 0f), out var atMax));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.WithinReach, atMax.Status);

            // The reach set is the annulus [0.03, 0.57]: a target at 0.20 m
            // IS reachable while 0.02 m and 0.58 m are not — no single
            // straight-line threshold can express both rejections.
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(0.20f, 0f, 0f), out var midHole));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.WithinReach, midHole.Status,
                "0.20 m lies inside the annulus band");
        }

        [Test]
        public void InnerHoleAndOuterBoundaryAreBothRejected()
        {
            var shoulder = Vector3.zero;
            // |u - l| = 0.03 m: anything closer than 0.03 m is unreachable.
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(0.02f, 0f, 0f), out var tooNear));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.BelowMinimum, tooNear.Status);

            // u + l = 0.57 m: anything farther is unreachable.
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(0.58f, 0f, 0f), out var tooFar));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.AboveMaximum, tooFar.Status);

            // Mid-band is reachable.
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(0.30f, 0f, 0f), out var mid));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.WithinReach, mid.Status);
        }

        [Test]
        public void ReachBoundariesMatchAnalyticFormulas()
        {
            Assert.AreEqual(0.03f, ArmReachGeometry.MinimumReachMeters(LeftArm), 1e-6f,
                "min reach is |u - l|");
            Assert.AreEqual(0.57f, ArmReachGeometry.MaximumReachMeters(LeftArm), 1e-6f,
                "max reach is u + l");
            Assert.AreEqual(0f, ArmReachGeometry.MinimumReachMeters(
                ArmReachProfile.Create(SeatedHandSide.Right, 0.25f, 0.25f)), 1e-6f,
                "equal segments collapse the inner hole to zero");
        }

        // ------------------------------------------------------------------
        // Multi-pose cross-check with the production two-bone solver
        // ------------------------------------------------------------------

        [Test]
        public void MultiPoseCrossCheckAgainstProductionSolver()
        {
            var shoulder = new Vector3(0.18f, -0.28f, 0f);
            int sampled = ArmReachGeometry.SampleReachablePoses(LeftArm, shoulder, 24, out var samples);
            Assert.AreEqual(24, sampled);
            Assert.That(samples.Length, Is.EqualTo(24));

            foreach (var sample in samples)
            {
                bool solverReachable = SeatedArmSolver.TrySolve(
                    shoulder,
                    sample.TargetPositionMeters,
                    LeftArm.UpperArmLengthMeters,
                    LeftArm.LowerArmLengthMeters,
                    SeatedHandSide.Left,
                    Vector3.left,
                    out var solution);

                Assert.IsTrue(solverReachable, "solver must accept mid-band poses");
                Assert.IsTrue(solution.IsReachable, "mid-band pose must be Reachable, not clamped");
                Assert.IsTrue(sample.WithinReach);
            }
        }

        [Test]
        public void BeyondBandPosesAreClampedBySolverExactlyOutsideAnnulus()
        {
            var shoulder = Vector3.zero;
            var beyond = shoulder + new Vector3(0.60f, 0f, 0f); // > 0.57 max reach
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder, beyond, out var classification));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.AboveMaximum, classification.Status);

            Assert.IsTrue(SeatedArmSolver.TrySolve(
                shoulder, beyond, LeftArm.UpperArmLengthMeters, LeftArm.LowerArmLengthMeters,
                SeatedHandSide.Left, Vector3.left, out var solution));
            Assert.IsFalse(solution.IsReachable, "solver must flag beyond-annulus as clamped");
            Assert.AreEqual(SeatedArmReachStatus.ClampedTooFar, solution.ReachStatus);
        }

        // ------------------------------------------------------------------
        // Elbow pole vector
        // ------------------------------------------------------------------

        [Test]
        public void ElbowPoleIsUnitOutwardAndPerpendicularToTargetDirection()
        {
            var shoulder = new Vector3(0.18f, -0.28f, 0f);
            var target = shoulder + new Vector3(0.20f, 0.05f, 0.30f);

            Vector3 poleLeft = ArmReachGeometry.ElbowPoleVectorBodySpace(shoulder, target, SeatedHandSide.Left);
            Vector3 poleRight = ArmReachGeometry.ElbowPoleVectorBodySpace(shoulder, target, SeatedHandSide.Right);

            Assert.AreEqual(1f, poleLeft.magnitude, 1e-5f, "left pole unit");
            Assert.AreEqual(1f, poleRight.magnitude, 1e-5f, "right pole unit");

            Vector3 direction = (target - shoulder).normalized;
            Assert.That(Mathf.Abs(Vector3.Dot(poleLeft, direction)), Is.LessThanOrEqualTo(1e-4f),
                "pole perpendicular to shoulder→target");

            // Left bends outward (−X body side), right outward (+X body side).
            Assert.That(poleLeft.x, Is.LessThanOrEqualTo(0f), "left elbow poles outward-left");
            Assert.That(poleRight.x, Is.GreaterThanOrEqualTo(0f), "right elbow poles outward-right");

            // Deterministic: identical inputs → identical pole.
            Vector3 again = ArmReachGeometry.ElbowPoleVectorBodySpace(shoulder, target, SeatedHandSide.Left);
            Assert.AreEqual(poleLeft, again);
        }

        [Test]
        public void ElbowPoleDegenerateInputsReturnZero()
        {
            var shoulder = new Vector3(0.1f, 0.2f, 0.3f);
            Assert.AreEqual(Vector3.zero, ArmReachGeometry.ElbowPoleVectorBodySpace(shoulder, shoulder, SeatedHandSide.Left),
                "target == shoulder is degenerate");
            Assert.AreEqual(Vector3.zero, ArmReachGeometry.ElbowPoleVectorBodySpace(
                shoulder, shoulder + new Vector3(float.NaN, 0f, 0f), SeatedHandSide.Left), "NaN target");
        }

        // ------------------------------------------------------------------
        // Deterministic sampling
        // ------------------------------------------------------------------

        [Test]
        public void SampledPosesAreDeterministicAndMidBand()
        {
            var shoulder = new Vector3(0.18f, -0.28f, 0f);
            int firstCount = ArmReachGeometry.SampleReachablePoses(LeftArm, shoulder, 8, out var first);
            int secondCount = ArmReachGeometry.SampleReachablePoses(LeftArm, shoulder, 8, out var second);
            Assert.AreEqual(8, firstCount);
            Assert.AreEqual(8, secondCount);
            Assert.That(second.Length, Is.EqualTo(first.Length));
            for (int i = 0; i < first.Length; i++)
            {
                Assert.AreEqual(first[i].TargetPositionMeters, second[i].TargetPositionMeters);
                Assert.IsTrue(first[i].WithinReach);
            }

            Assert.AreEqual(0, ArmReachGeometry.SampleReachablePoses(LeftArm, shoulder, 1, out _),
                "fewer than 2 samples is rejected");
        }

        // ------------------------------------------------------------------
        // Codex r1: finite-shoulder and computed-result rejection + boundary
        // comparison against the production solver
        // ------------------------------------------------------------------

        [Test]
        public void NonFiniteShoulderPositionsAreRejected()
        {
            var shoulder = new Vector3(0.18f, -0.28f, 0f);

            Assert.AreEqual(0, ArmReachGeometry.SampleReachablePoses(
                LeftArm, shoulder + new Vector3(float.NaN, 0f, 0f), 8, out _), "NaN shoulder rejected");
            Assert.AreEqual(0, ArmReachGeometry.SampleReachablePoses(
                LeftArm, new Vector3(float.PositiveInfinity, 0f, 0f), 8, out _), "infinite shoulder rejected");
        }

        [Test]
        public void AnnulusBoundariesMatchProductionSolverStatuses()
        {
            var shoulder = Vector3.zero;
            float max = ArmReachGeometry.MaximumReachMeters(LeftArm);
            float min = ArmReachGeometry.MinimumReachMeters(LeftArm);

            // Outer boundary and beyond.
            Assert.IsTrue(SeatedArmSolver.TrySolve(shoulder, shoulder + new Vector3(max, 0f, 0f),
                LeftArm.UpperArmLengthMeters, LeftArm.LowerArmLengthMeters,
                SeatedHandSide.Left, Vector3.left, out var atMax));
            Assert.IsTrue(atMax.IsReachable, "exactly at max reach must solve as Reachable");

            Assert.IsTrue(SeatedArmSolver.TrySolve(shoulder, shoulder + new Vector3(max + 0.01f, 0f, 0f),
                LeftArm.UpperArmLengthMeters, LeftArm.LowerArmLengthMeters,
                SeatedHandSide.Left, Vector3.left, out var beyondMax));
            Assert.AreEqual(SeatedArmReachStatus.ClampedTooFar, beyondMax.ReachStatus);

            // Inner boundary and below.
            Assert.IsTrue(SeatedArmSolver.TrySolve(shoulder, shoulder + new Vector3(min, 0f, 0f),
                LeftArm.UpperArmLengthMeters, LeftArm.LowerArmLengthMeters,
                SeatedHandSide.Left, Vector3.left, out var atMin));
            Assert.IsTrue(atMin.IsReachable, "exactly at min reach must solve as Reachable");

            Assert.IsTrue(SeatedArmSolver.TrySolve(shoulder, shoulder + new Vector3(min - 0.01f, 0f, 0f),
                LeftArm.UpperArmLengthMeters, LeftArm.LowerArmLengthMeters,
                SeatedHandSide.Left, Vector3.left, out var belowMin));
            Assert.AreEqual(SeatedArmReachStatus.ClampedTooNear, belowMin.ReachStatus);

            // The analytic classification agrees with the solver at every point.
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(max, 0f, 0f), out var cMax));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.WithinReach, cMax.Status);
            Assert.IsTrue(ArmReachGeometry.IsWithinReach(LeftArm, shoulder,
                shoulder + new Vector3(max + 0.01f, 0f, 0f), out var cBeyond));
            Assert.AreEqual(ArmReachGeometry.ArmReachStatus.AboveMaximum, cBeyond.Status);
        }
    }
}
