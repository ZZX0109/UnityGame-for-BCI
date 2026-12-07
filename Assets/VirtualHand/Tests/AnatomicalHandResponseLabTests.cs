using NUnit.Framework;
using Neuralife.VirtualHand.Control.Synergy;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class AnatomicalHandResponseLabTests
    {
        static readonly int[] Triangle = { 0, 1, 2 };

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
