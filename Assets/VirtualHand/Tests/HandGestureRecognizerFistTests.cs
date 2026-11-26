using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// Regression for the real PICO gesture failure: optical fists measure only
    /// 0.71–0.79 on ring/little, so the previous all-four >= 0.75 rule rejected
    /// genuine fists. Thresholds now enter at 0.65, release at 0.5, and the
    /// hysteresis is honoured per side. Control vectors below are transcribed from
    /// BuildOutput/VRFix-20261126/diagnostics-full.log HandDiag curl lines.
    /// </summary>
    public class HandGestureRecognizerFistTests
    {
        static float[] Controls(float thumb, float index, float middle, float ring, float little, float spread = 0f)
        {
            // Flexion channels repeat the digit curl; channel 3 stays spread/opposition.
            return new[]
            {
                thumb, thumb, thumb, spread,
                index, index, index, spread,
                middle, middle, middle, spread,
                ring, ring, ring, spread,
                little, little, little, spread
            };
        }

        // Measured open hand: every digit slack (log: curl≈[0.11,0.16,0.19,0.16,0.15]).
        static readonly float[] OpenL = Controls(0.30f, 0.10f, 0.16f, 0.19f, 0.15f);
        // Measured strong left fist: ring/little never reach the old 0.75 rule.
        static readonly float[] FistL = Controls(0.30f, 0.79f, 0.79f, 0.76f, 0.73f);
        // Measured strong right fist.
        static readonly float[] FistR = Controls(0.28f, 0.78f, 0.77f, 0.74f, 0.71f);
        // Point: index extended, the other three curled like a measured fist.
        static readonly float[] PointL = Controls(0.30f, 0.10f, 0.78f, 0.76f, 0.73f);

        GameObject _host;

        HandGestureRecognizer Create()
        {
            _host = new GameObject("gesture test host");
            return _host.AddComponent<HandGestureRecognizer>();
        }

        static void Drive(HandGestureRecognizer r, float[] left, float[] right)
        {
            r.SetSourcePoses(left, right);
            r.TickClassify(0.02f);   // observe transition
            r.TickClassify(0.06f);   // pass the 0.05 s confirm window
            r.TickClassify(0.02f);   // emit on the settled state
        }

        [TearDown]
        public void TearDown()
        {
            if (_host)
                Object.DestroyImmediate(_host);
        }

        [Test]
        public void MeasuredFist_IsRecognizedOnBothSides()
        {
            HandGestureRecognizer r = Create();
            Drive(r, FistL, FistR);

            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type, "left measured fist");
            Assert.AreEqual(HandGestureType.Fist, r.RightGesture.type, "right measured fist");
        }

        [Test]
        public void MeasuredOpenToFistToOpen_SequenceOnBothSides()
        {
            HandGestureRecognizer r = Create();

            Drive(r, OpenL, OpenL);
            Assert.AreEqual(HandGestureType.Open, r.LeftGesture.type);

            Drive(r, FistL, FistR);
            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type, "open -> fist enters at 0.65");
            Assert.AreEqual(HandGestureType.Fist, r.RightGesture.type);

            Drive(r, OpenL, OpenL);
            Assert.AreEqual(HandGestureType.Open, r.LeftGesture.type, "fist -> open releases at 0.5");
            Assert.AreEqual(HandGestureType.Open, r.RightGesture.type);
        }

        [Test]
        public void HysteresisBandKeepsFistWhileCurlStaysAboveExit()
        {
            HandGestureRecognizer r = Create();
            Drive(r, FistL, FistL);
            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type);

            // Drop into the 0.5–0.65 band: below the enter threshold, above the exit.
            float[] band = Controls(0.30f, 0.60f, 0.60f, 0.60f, 0.60f);
            Drive(r, band, band);

            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type,
                "a held fist must not release inside the hysteresis band");
        }

        [Test]
        public void OneFingerExtendedRemainsPoint()
        {
            HandGestureRecognizer r = Create();
            Drive(r, PointL, PointL);

            Assert.AreEqual(HandGestureType.Point, r.LeftGesture.type);
            Assert.AreEqual(HandGestureType.Point, r.RightGesture.type);
        }

        [Test]
        public void SidesAreIndependent_NoCrossHandContamination()
        {
            HandGestureRecognizer r = Create();

            // Left curls into a measured fist while the right stays open.
            Drive(r, FistL, OpenL);

            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type);
            Assert.AreEqual(HandGestureType.Open, r.RightGesture.type,
                "the right hand must not inherit the left hand's fist state");

            // And the right can enter a fist while the left is still holding one.
            Drive(r, FistL, FistR);
            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type);
            Assert.AreEqual(HandGestureType.Fist, r.RightGesture.type);
        }

        [Test]
        public void SubEnterCurlDoesNotBecomeFist()
        {
            HandGestureRecognizer r = Create();

            // Just under the 0.65 enter threshold on the little finger.
            float[] near = Controls(0.30f, 0.70f, 0.70f, 0.70f, 0.63f);
            Drive(r, near, near);

            Assert.AreNotEqual(HandGestureType.Fist, r.LeftGesture.type,
                "0.63 curl is below the enter threshold and must not read as a fist");
        }

        [Test]
        public void OpticalPinchOrderingIsPreserved_FistBeatsPinch_PinchBeatsPoint()
        {
            HandGestureRecognizer r = Create();

            // Optical gap present: tiny gap + curled digits stays Fist (order: fist first).
            Drive(r, FistL, FistL);
            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type);

            // Index extended with a tiny optical gap reads as Pinch, not Point.
            Drive(r, PointL, PointL);
            r.SetOpticalTipGap(SeatedHandSide.Left, 0.05f);
            r.SetOpticalTipGap(SeatedHandSide.Right, 0.05f);
            r.TickClassify(0.02f);
            r.TickClassify(0.06f);
            Assert.AreEqual(HandGestureType.Pinch, r.LeftGesture.type);
            Assert.AreEqual(HandGestureType.Pinch, r.RightGesture.type);
        }

        [Test]
        public void PartialDataStillClearsImmediately()
        {
            HandGestureRecognizer r = Create();
            Drive(r, FistL, FistL);
            Assert.AreEqual(HandGestureType.Fist, r.LeftGesture.type);

            r.SetOpticalTipGap(SeatedHandSide.Left, float.NaN);
            r.TickClassify(0.02f);

            Assert.AreEqual(HandGestureType.None, r.LeftGesture.type,
                "a lost optical observation must clear the gesture immediately");
            Assert.AreEqual(HandGestureType.Fist, r.RightGesture.type,
                "the other side keeps its confirmed gesture");
        }
    }
}
