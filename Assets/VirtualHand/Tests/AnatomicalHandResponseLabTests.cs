using NUnit.Framework;
using Neuralife.VirtualHand.Control.Synergy;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class AnatomicalHandResponseLabTests
    {
        static readonly int[] Triangle = { 0, 1, 2 };

        static float[] PackRotations(params Quaternion[] rotations)
        {
            var packed = new float[rotations.Length * 4];
            for (int i = 0; i < rotations.Length; i++)
            {
                int offset = i * 4;
                packed[offset] = rotations[i].x;
                packed[offset + 1] = rotations[i].y;
                packed[offset + 2] = rotations[i].z;
                packed[offset + 3] = rotations[i].w;
            }
            return packed;
        }

        [Test]
        public void MotionTrace_ControlErrorUsesFinitePairsAndDeclaresItsDenominator()
        {
            var target = new float[20];
            var applied = new float[20];
            var perChannel = new float[20];
            target[0] = 1f;
            target[1] = 0.5f;
            target[2] = float.NaN;
            applied[0] = 0.5f;
            applied[1] = 0.5f;

            bool valid = AnatomicalHandResponseLab.TryComputeControlError(
                target, applied, perChannel, out float rms, out int denominator);

            Assert.That(valid, Is.True);
            Assert.That(denominator, Is.EqualTo(19), "the NaN pair must not enter the denominator");
            Assert.That(rms, Is.EqualTo(Mathf.Sqrt(0.25f / 19f)).Within(1e-6f));
            Assert.That(perChannel[0], Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(perChannel[1], Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void MotionTrace_NonTargetPositionDisplacementUsesFiniteWristLocalBonePairs()
        {
            var baseline = new[]
            {
                Vector3.zero,
                Vector3.zero,
                Vector3.zero,
                Vector3.zero,
            };
            var current = new[]
            {
                new Vector3(9f, 0f, 0f), // selected target bone: excluded
                new Vector3(0.3f, 0f, 0f),
                new Vector3(0f, 0.4f, 0f),
                new Vector3(float.NaN, 0f, 0f), // finite-pair gate: excluded
            };
            var baselineValid = new[] { true, true, true, true };
            var currentValid = new[] { true, true, true, true };
            var targetMask = new[] { true, false, false, false };

            bool valid = AnatomicalHandResponseLab.TryComputeNonTargetBonePositionDisplacement(
                baseline, baselineValid, current, currentValid, targetMask,
                out float rmsUnityUnits, out int denominator);

            Assert.That(valid, Is.True);
            Assert.That(denominator, Is.EqualTo(2));
            Assert.That(rmsUnityUnits, Is.EqualTo(Mathf.Sqrt(0.125f)).Within(1e-6f),
                "RMS is over per-bone Euclidean displacements, excluding the selected bone and non-finite pair");
        }

        [Test]
        public void MotionTrace_NonTargetPositionDisplacementRefusesEmptyOrMismatchedDenominators()
        {
            var baseline = new[] { Vector3.zero, Vector3.zero };
            var current = new[] { Vector3.one, Vector3.one };
            var valid = new[] { true, true };
            bool computed = AnatomicalHandResponseLab.TryComputeNonTargetBonePositionDisplacement(
                baseline, valid, current, valid, new[] { true, true },
                out float allTargetRms, out int allTargetDenominator);
            Assert.That(computed, Is.False);
            Assert.That(allTargetRms, Is.Zero);
            Assert.That(allTargetDenominator, Is.Zero,
                "an all-target whole-hand sample has no non-target denominator and must not report a fabricated zero");

            computed = AnatomicalHandResponseLab.TryComputeNonTargetBonePositionDisplacement(
                baseline, valid, new[] { Vector3.one }, new[] { true }, new[] { false, false },
                out float mismatchedRms, out int mismatchedDenominator);
            Assert.That(computed, Is.False);
            Assert.That(mismatchedRms, Is.Zero);
            Assert.That(mismatchedDenominator, Is.Zero);
        }

        [Test]
        public void MotionTrace_BoneOriginLinearVelocityUsesFiniteWristLocalPairs()
        {
            float[] previous =
            {
                0f, 0f, 0f,
                1f, 0f, 0f,
                float.NaN, 0f, 0f,
            };
            float[] current =
            {
                1f, 0f, 0f,
                1f, 2f, 0f,
                5f, 0f, 0f,
            };
            bool[] valid = { true, true, true };

            bool computed = AnatomicalHandResponseLab.TryComputeBoneOriginLinearVelocity(
                previous, valid, current, valid, 0.5d,
                out float rmsUnityUnitsPerSecond, out int denominator);

            Assert.That(computed, Is.True);
            Assert.That(denominator, Is.EqualTo(2),
                "the non-finite bone pair must be excluded from the denominator");
            Assert.That(rmsUnityUnitsPerSecond,
                Is.EqualTo(Mathf.Sqrt(10f)).Within(1e-6f));
            Assert.That(AnatomicalHandResponseLab.TryComputeBoneOriginLinearVelocity(
                previous, valid, current, valid, 0d, out _, out int zeroDeltaDenominator),
                Is.False);
            Assert.That(zeroDeltaDenominator, Is.Zero);
        }

        [Test]
        public void MotionTrace_BoneOriginLinearAccelerationUsesNonuniformIntervals()
        {
            float[] previousPrevious =
            {
                0f, 0f, 0f,
                0f, 0f, 0f,
            };
            float[] previous =
            {
                0.25f, 0f, 0f,
                1f, 0f, 0f,
            };
            float[] current =
            {
                2.25f, 0f, 0f,
                2f, 0f, 0f,
            };
            bool[] previousPreviousValid = { true, false };
            bool[] previousValid = { true, true };
            bool[] currentValid = { true, true };

            bool computed = AnatomicalHandResponseLab.TryComputeBoneOriginLinearAcceleration(
                previousPrevious, previousPreviousValid,
                previous, previousValid, current, currentValid,
                0.5d, 1d, out float rmsUnityUnitsPerSecondSquared,
                out int denominator);

            Assert.That(computed, Is.True);
            Assert.That(denominator, Is.EqualTo(1),
                "only the bone with three valid positions enters the acceleration denominator");
            Assert.That(rmsUnityUnitsPerSecondSquared,
                Is.EqualTo(2f).Within(1e-6f),
                "acceleration uses the midpoint interval between nonuniform sample rates");
            Assert.That(AnatomicalHandResponseLab.TryComputeBoneOriginLinearAcceleration(
                previousPrevious, new[] { false, false },
                previous, previousValid, current, currentValid,
                0.5d, 1d, out _, out int missingTripleDenominator), Is.False);
            Assert.That(missingTripleDenominator, Is.Zero);
        }

        [Test]
        public void MotionTrace_BoneLocalAngularVelocityUsesShortestQuaternionArc()
        {
            float[] previous = PackRotations(
                Quaternion.Euler(0f, 0f, 170f),
                Quaternion.identity,
                new Quaternion(0f, 0f, 0f, 0f),
                new Quaternion(float.NaN, 0f, 0f, 1f));
            float[] current = PackRotations(
                Quaternion.Euler(0f, 0f, -170f),
                new Quaternion(0f, 0f, 0f, -1f),
                Quaternion.identity,
                Quaternion.identity);

            bool computed = AnatomicalHandResponseLab.TryComputeBoneLocalAngularVelocity(
                previous, current, 0.5d,
                out float rmsDegreesPerSecond, out int denominator);

            Assert.That(computed, Is.True);
            Assert.That(denominator, Is.EqualTo(2),
                "zero and non-finite quaternions are excluded while sign-equivalent identity is valid");
            Assert.That(rmsDegreesPerSecond,
                Is.EqualTo(Mathf.Sqrt(800f)).Within(1e-3f),
                "170 to -170 degrees is a 20-degree shortest arc, not a 340-degree turn");
            Assert.That(AnatomicalHandResponseLab.TryComputeBoneLocalAngularVelocity(
                previous, current, 0d, out _, out int zeroDeltaDenominator), Is.False);
            Assert.That(zeroDeltaDenominator, Is.Zero);
        }

        [Test]
        public void MotionTrace_BoneLocalAngularVelocityRetainsTinyPerFrameRotation()
        {
            float[] previous = PackRotations(Quaternion.identity);
            float[] current = PackRotations(Quaternion.Euler(0f, 0f, 0.005f));

            bool computed = AnatomicalHandResponseLab.TryComputeBoneLocalAngularVelocity(
                previous, current, 0.0005d,
                out float rmsDegreesPerSecond, out int denominator);

            Assert.That(computed, Is.True);
            Assert.That(denominator, Is.EqualTo(1));
            Assert.That(rmsDegreesPerSecond, Is.EqualTo(10f).Within(0.02f),
                "small local rotations must survive when the quaternion w component rounds near one");
        }

        [Test]
        public void MotionTrace_BoneLocalAngularAccelerationUsesNonuniformIntervals()
        {
            float[] previousPrevious = PackRotations(
                Quaternion.identity, new Quaternion(0f, 0f, 0f, 0f));
            float[] previous = PackRotations(
                Quaternion.Euler(0f, 0f, 10f), Quaternion.identity);
            float[] current = PackRotations(
                Quaternion.Euler(0f, 0f, 50f), Quaternion.identity);

            bool computed = AnatomicalHandResponseLab.TryComputeBoneLocalAngularAcceleration(
                previousPrevious, previous, current, 0.5d, 1d,
                out float rmsDegreesPerSecondSquared, out int denominator);

            Assert.That(computed, Is.True);
            Assert.That(denominator, Is.EqualTo(1),
                "only the bone with three valid parent-relative rotations enters the denominator");
            Assert.That(rmsDegreesPerSecondSquared,
                Is.EqualTo(80f / 3f).Within(1e-3f),
                "angular acceleration uses successive shortest-arc rates and their midpoint spacing");
            Assert.That(AnatomicalHandResponseLab.TryComputeBoneLocalAngularAcceleration(
                previousPrevious, previous, current, 0.5d, 0d,
                out _, out int invalidIntervalDenominator), Is.False);
            Assert.That(invalidIntervalDenominator, Is.Zero);
        }

        [Test]
        public void MotionTrace_ControlSlewRateUsesNormalizedControlPerSecond()
        {
            var previous = new float[20];
            var current = new float[20];
            var rateByChannel = new float[20];
            var validByChannel = new bool[20];
            previous[1] = 0.5f;
            current[0] = 0.5f;
            current[1] = 0.5f;
            previous[2] = float.NaN;

            bool valid = AnatomicalHandResponseLab.TryComputeControlRate(
                previous, current, 0.5d, rateByChannel, validByChannel,
                out float rmsPerSecond, out int denominator);

            Assert.That(valid, Is.True);
            Assert.That(denominator, Is.EqualTo(19));
            Assert.That(rmsPerSecond, Is.EqualTo(Mathf.Sqrt(1f / 19f)).Within(1e-6f));
            Assert.That(rateByChannel[0], Is.EqualTo(1f).Within(1e-6f));
            Assert.That(validByChannel[2], Is.False, "the NaN pair must not enter the rate denominator");
            Assert.That(AnatomicalHandResponseLab.TryComputeControlRate(
                previous, current, 0d, rateByChannel, validByChannel, out _, out _), Is.False,
                "a zero-duration interval cannot produce a control rate");
        }

        [Test]
        public void MotionTrace_JitterProxyUsesThreeFramesAndFiniteSecondDifferences()
        {
            var previousRate = new float[20];
            var currentRate = new float[20];
            var previousValid = new bool[20];
            var currentValid = new bool[20];
            for (int i = 0; i < 20; i++)
            {
                previousValid[i] = true;
                currentValid[i] = true;
                currentRate[i] = 2f;
            }
            previousValid[3] = false;

            bool valid = AnatomicalHandResponseLab.TryComputeControlJitterProxy(
                previousRate, previousValid, 0.25d, currentRate, currentValid, 0.25d,
                out float rmsPerSecondSquared, out int denominator);

            Assert.That(valid, Is.True);
            Assert.That(denominator, Is.EqualTo(19));
            Assert.That(rmsPerSecondSquared, Is.EqualTo(8f).Within(1e-6f));
            Assert.That(AnatomicalHandResponseLab.TryComputeControlJitterProxy(
                previousRate, previousValid, 0d, currentRate, currentValid, 0.25d,
                out _, out _), Is.False,
                "the jitter proxy needs two positive adjacent frame intervals");
        }

        [Test]
        public void ManualSynergyBasisProducesBoundedTwentyControlPose()
        {
            TextAsset asset = Resources.Load<TextAsset>("Control/H15SyntheticBasis");
            Assert.That(asset, Is.Not.Null);

            var basis = HandSynergyBasis.Load(asset);
            var decoder = new HandSynergyDecoder(basis);
            var decoded = decoder.Decode(new[] { 1.8f, -1.4f, 1.3f, -1.1f }, null, 0f);

            Assert.That(basis.Rank, Is.EqualTo(4));
            Assert.That(basis.IsSynthetic, Is.True);
            Assert.That(decoded.FinalOutput, Has.Length.EqualTo(HandSynergyBasis.ControlCount));
            for (int i = 0; i < decoded.FinalOutput.Length; i++)
                Assert.That(decoded.FinalOutput[i], Is.InRange(0f, 1f), "control " + i);
        }

        [Test]
        public void ResponseCaptureRoundTripsManualSynergyProvenance()
        {
            var expected = new AnatomicalHandResponseLab.InputCapture
            {
                selectedSource = "Manual",
                selectedSourceId = "anatomical-hand-lab.manual",
                controlMode = "MANUAL_SYNERGY",
                hasManualSynergyInput = true,
                manualSynergyBasisRank = 4,
                manualSynergyBasisSynthetic = true,
                manualSynergyBasisSha256 = new string('A', 64),
                manualSynergyCoefficients = new[] { 1.8f, -1.4f, 1.3f, -1.1f },
            };

            var actual = JsonUtility.FromJson<AnatomicalHandResponseLab.InputCapture>(
                JsonUtility.ToJson(expected));

            Assert.That(actual.selectedSource, Is.EqualTo("Manual"));
            Assert.That(actual.selectedSourceId, Is.EqualTo("anatomical-hand-lab.manual"));
            Assert.That(actual.controlMode, Is.EqualTo("MANUAL_SYNERGY"));
            Assert.That(actual.hasManualSynergyInput, Is.True);
            Assert.That(actual.manualSynergyBasisRank, Is.EqualTo(4));
            Assert.That(actual.manualSynergyBasisSynthetic, Is.True);
            Assert.That(actual.manualSynergyBasisSha256, Has.Length.EqualTo(64));
            Assert.That(actual.manualSynergyCoefficients, Is.EqualTo(expected.manualSynergyCoefficients));
        }

        [Test]
        public void CompareMeshPoints_ReportsVertexMotionAndBoundaryStrain()
        {
            Vector3[] rest =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
            };
            Vector3[] posed =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1.1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
            };

            var result = AnatomicalHandResponseLab.CompareMeshPoints(rest, posed, Triangle);

            Assert.That(result.Valid, Is.True, result.Failure);
            Assert.That(result.OpenBoundaryEdgeCount, Is.EqualTo(3));
            Assert.That(result.OpenBoundaryVertexCount, Is.EqualTo(3));
            Assert.That(result.DisplacementMaxM, Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(result.EdgeStrainAbsMax, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(result.AreaStrainAbsMax, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(result.BoundaryEdgeStrainAbsMax, Is.EqualTo(result.EdgeStrainAbsMax).Within(1e-6f));
        }

        [Test]
        public void CompareMeshPoints_RigidTranslationDoesNotInventEdgeOrAreaStrain()
        {
            Vector3[] rest =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
            };
            Vector3 shift = new Vector3(0.1f, -0.2f, 0.3f);
            Vector3[] moved = { rest[0] + shift, rest[1] + shift, rest[2] + shift };

            var result = AnatomicalHandResponseLab.CompareMeshPoints(rest, moved, Triangle);

            Assert.That(result.Valid, Is.True, result.Failure);
            Assert.That(result.DisplacementRmsM, Is.EqualTo(shift.magnitude).Within(1e-5f));
            Assert.That(result.EdgeStrainAbsMax, Is.LessThan(1e-6f));
            Assert.That(result.AreaStrainAbsMax, Is.LessThan(1e-6f));
        }

        [TestCase(2)]
        [TestCase(3)]
        public void CompareMeshPoints_RejectsMismatchedOrOutOfRangeTopology(int badIndex)
        {
            Vector3[] points =
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up,
            };
            int[] triangles = badIndex == 2 ? new[] { 0, 1, 0, 2 } : new[] { 0, 1, 3 };

            var result = AnatomicalHandResponseLab.CompareMeshPoints(points, points, triangles);

            Assert.That(result.Valid, Is.False);
            Assert.That(result.Failure, Is.Not.Empty);
        }
    }
}
