// GLM-H08-101 targeted EditMode tests: proxy calibration from declared
// skeleton lengths, atomic refusal, split-finger gaps and provenance.
// Deterministic, synthetic evidence only.
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.H08;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH08101RuntimeTests
    {
        static readonly double[] TipBones = { 0.050, 0.030, 0.032, 0.030, 0.028 };
        static readonly double[] PadBones = { 0.040, 0.025, 0.027, 0.026, 0.024 };

        [Test]
        public void Calibrate_ProducesAllProxyKinds()
        {
            var rt = new GLMH08101Runtime(palmLengthMeters: 0.10);
            var proxies = rt.Calibrate(TipBones, PadBones);
            Assert.AreEqual(11, proxies.Length, "5 tips + 5 pads + 1 palm");
            Assert.AreEqual("fingertip", proxies[0].Kind);
            Assert.AreEqual(6, proxies[0].JointId);
            Assert.AreEqual(0.050 * 0.45, proxies[0].RadiusMeters, 1e-12,
                "tip radius = tipFactor x tip bone length");
            Assert.AreEqual("fingerpad", proxies[5].Kind);
            Assert.AreEqual(5, proxies[5].JointId,
                "proxies[5] is the FIRST fingerpad: thumb distal, joint 5");
            Assert.AreEqual(0.040 * 0.35, proxies[5].RadiusMeters, 1e-12);
            Assert.AreEqual(0.040 * 0.35 * 0.5, proxies[5].PalmarOffsetMeters, 1e-12,
                "the pad offset lifts the sphere toward the palmar side");
            Assert.AreEqual(10, proxies[6].JointId,
                "proxies[6] is the index fingerpad, joint 10");
            Assert.AreEqual(0.025 * 0.35, proxies[6].RadiusMeters, 1e-12);
            Assert.AreEqual("palm", proxies[10].Kind);
            Assert.AreEqual(2, proxies[10].JointId);
            Assert.AreEqual(0.10 * 0.25, proxies[10].RadiusMeters, 1e-12);
            Assert.AreEqual(GLMH08101Provenance.Calibrated, rt.Provenance);
        }

        [Test]
        public void Calibrate_IsAtomic_BadLengthRefusesEverything()
        {
            var rt = new GLMH08101Runtime(palmLengthMeters: 0.10);
            var bad = new[] { 0.050, 0.030, 0.032, 0.030, double.NaN };
            Assert.Throws<ArgumentException>(() => rt.Calibrate(bad, PadBones),
                "a NaN tip bone length refuses the whole calibration");
            Assert.Throws<ArgumentException>(() => rt.Calibrate(TipBones, new double[3]),
                "a wrong-shaped distal array refuses the whole calibration");
            // Provenance untouched by the refusals: nothing was calibrated.
            Assert.AreEqual(GLMH08101Provenance.Declared, rt.Provenance);
        }

        [Test]
        public void Constructor_RefusesNonPositiveFactors()
        {
            Assert.Throws<ArgumentException>(() => new GLMH08101Runtime(0.10, tipFactor: 0.0));
            Assert.Throws<ArgumentException>(() => new GLMH08101Runtime(-1.0));
            Assert.Throws<ArgumentException>(() => new GLMH08101Runtime(double.NaN));
        }

        [Test]
        public void SplitFingerGaps_AreHalfSumOfAdjacentRadii()
        {
            var rt = new GLMH08101Runtime(palmLengthMeters: 0.10);
            var gaps = rt.CalibrateSplitFingerGaps(new[] { 0.010, 0.012, 0.011, 0.010, 0.009 });
            Assert.AreEqual(4, gaps.Length, "one gap per adjacent finger pair");
            Assert.AreEqual((0.010 + 0.012) * 0.5, gaps[0], 1e-12);
            Assert.AreEqual((0.010 + 0.009) * 0.5, gaps[3], 1e-12);
            Assert.Throws<ArgumentException>(() => rt.CalibrateSplitFingerGaps(
                new[] { 0.010, 0.012, 0.011, 0.010, double.PositiveInfinity }));
            Assert.Throws<ArgumentException>(() => rt.CalibrateSplitFingerGaps(new double[3]));
        }
    }
}
