using NUnit.Framework;
using UnityEngine;
using StreetCrossing.Integration;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Covers the pure parts of the low-rate XR-vs-skeleton hand telemetry: the
    /// 1 Hz cadence gate (no spam), number formatting (no NaN/∞ leakage) and the
    /// per-side line shape. These invariants are the regression surface for the
    /// diagnostics; the sampling itself runs on-device inside StreetTrackedHands.
    /// </summary>
    public class HandDiagnosticsFormatTests
    {
        // ------------------------------------------------------------------
        // Cadence: exactly one line per second, no drift, no spam
        // ------------------------------------------------------------------

        [Test]
        public void Due_EmitsAtMostOncePerInterval()
        {
            double last = 100.0;
            Assert.IsFalse(HandDiagnosticLog.Due(100.5, last, 1.0), "half a second is too soon");
            Assert.IsFalse(HandDiagnosticLog.Due(100.99, last, 1.0));
            Assert.IsTrue(HandDiagnosticLog.Due(101.0, last, 1.0), "the interval boundary is due");
        }

        [Test]
        public void Due_NeverEmitsBeforeTheFirstInterval()
        {
            // The first call must be due immediately (last = -inf), so a lab session
            // logs its first sample without waiting for a warm-up period.
            Assert.IsTrue(HandDiagnosticLog.Due(0.0, double.NegativeInfinity, 1.0));
        }

        [Test]
        public void Due_InvalidRateNeverFires()
        {
            Assert.IsFalse(HandDiagnosticLog.Due(10.0, 0.0, 0.0), "zero rate must not spam");
            Assert.IsFalse(HandDiagnosticLog.Due(10.0, 0.0, -1.0), "negative rate must not spam");
        }

        [Test]
        public void IntervalSeconds_OneHertzIsOneSecond()
        {
            Assert.AreEqual(1.0, HandDiagnosticLog.IntervalSeconds(1.0), 1e-9);
            Assert.AreEqual(0.5, HandDiagnosticLog.IntervalSeconds(2.0), 1e-9);
        }

        // ------------------------------------------------------------------
        // Formatting: compact, culture-stable, NaN-safe
        // ------------------------------------------------------------------

        [Test]
        public void Format_MarksUnmeasurableValuesAsNA()
        {
            Assert.AreEqual("NA", HandDiagnosticLog.F(float.NaN));
            Assert.AreEqual("NA", HandDiagnosticLog.F(float.PositiveInfinity));
            Assert.AreEqual("NA", HandDiagnosticLog.F(float.NegativeInfinity));
        }

        [Test]
        public void Format_RoundsToTwoDecimalsInvariantly()
        {
            Assert.AreEqual("0.00", HandDiagnosticLog.F(0f));
            Assert.AreEqual("0.50", HandDiagnosticLog.F(0.5f));
            Assert.AreEqual("1.00", HandDiagnosticLog.F(1f));
            Assert.AreEqual("90.00", HandDiagnosticLog.F(90.001f));
        }

        // ------------------------------------------------------------------
        // Line shape: the fields a device session must contain
        // ------------------------------------------------------------------

        [Test]
        public void Line_ContainsSourceValidCountCurlControlsTargetAndError()
        {
            var sample = new StreetTrackedHands.HandDiagnosticsSample
            {
                Source = StreetTrackedHands.InputSource.OpticalHandTracking,
                ValidJointCount = 25,
                ThumbCurl = 0.1f, IndexCurl = 0.9f, MiddleCurl = 0.8f,
                RingCurl = float.NaN, LittleCurl = 0f,
                HasWristTarget = true,
                WristTarget = new Vector3(1f, 2f, 3f),
                HasWristBone = true,
                WristBonePosition = new Vector3(1.03f, 2f, 3f),
                HasPalmSample = true,
                TrackedPalm = Quaternion.identity,
                PalmAngleErrorDeg = 7.5f,
                RenderedControls = new[] { 0f, 0.25f, 1f }
            };

            string line = HandDiagnosticLog.Line('L', ref sample);

            StringAssert.StartsWith("L: src=OpticalHandTracking", line);
            StringAssert.Contains("valid=25", line);
            StringAssert.Contains("curl=[0.10,0.90,0.80,NA,0.00]", line);
            StringAssert.Contains("ctl=[0.00,0.25,1.00]", line);
            StringAssert.Contains("tgt=(1.00,2.00,3.00)", line);
            StringAssert.Contains("wrist=(1.03,2.00,3.00)", line);
            StringAssert.Contains("dPos=0.03", line);
            StringAssert.Contains("dPalm=7.50deg", line);
        }

        [Test]
        public void Line_UnmeasuredPalmAndMissingBoneAreMarkedNA()
        {
            var sample = new StreetTrackedHands.HandDiagnosticsSample
            {
                Source = StreetTrackedHands.InputSource.NaturalRest,
                HasWristTarget = true,
                WristTarget = Vector3.zero
            };

            string line = HandDiagnosticLog.Line('R', ref sample);

            StringAssert.StartsWith("R: src=NaturalRest", line);
            StringAssert.Contains("wrist=none", line);
            StringAssert.Contains("dPos=NA", line);
            StringAssert.Contains("palm=none", line);
            StringAssert.Contains("dPalm=NA", line);
        }

        [Test]
        public void Line_NullControlArrayIsMarkedNone()
        {
            var sample = new StreetTrackedHands.HandDiagnosticsSample
            {
                Source = StreetTrackedHands.InputSource.Controller,
                HasWristTarget = true,
                WristTarget = Vector3.zero
            };

            string line = HandDiagnosticLog.Line('L', ref sample);

            StringAssert.Contains("ctl=[none]", line);
        }

        [Test]
        public void Line_SidesCarryTheirOwnLetter()
        {
            var sample = new StreetTrackedHands.HandDiagnosticsSample
            {
                Source = StreetTrackedHands.InputSource.NaturalRest,
                HasWristTarget = true,
                WristTarget = Vector3.zero
            };

            StringAssert.StartsWith("L:", HandDiagnosticLog.Line('L', ref sample));
            StringAssert.StartsWith("R:", HandDiagnosticLog.Line('R', ref sample));
        }
    }
}
