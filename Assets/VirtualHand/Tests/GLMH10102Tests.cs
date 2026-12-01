using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H10-102 targeted EditMode tests: single-hand sphere/cylinder
    /// rotate and flip scenario layer. Deterministic; caller-supplied
    /// simulated observations only.
    /// </summary>
    public class GLMH10102Tests
    {
        [Test]
        public void BeginRotate_OncePerObject()
        {
            var rt = new GLMH10102Runtime();
            Assert.IsTrue(rt.BeginRotate(1, isSphere: false, 1.0));
            Assert.IsFalse(rt.BeginRotate(1, isSphere: false, 1.1), "double begin is refused");
            rt.EndRotate(1, 1.2);
            Assert.IsTrue(rt.BeginRotate(1, isSphere: true, 1.3), "after end, a new scenario may start");
        }

        [Test]
        public void CylinderRotation_AccumulatesSigned()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(2, isSphere: false, 1.0);

            Assert.IsTrue(rt.Rotate(2, 0.5f, 1.1));
            Assert.IsTrue(rt.Rotate(2, 0.25f, 1.2));
            Assert.IsTrue(rt.Rotate(2, -0.1f, 1.3));
            Assert.AreEqual(0.65f, rt.CumulativeRotation(2), 1e-5f, "rotation is signed and accumulates");
            Assert.AreEqual(3, rt.Log.Count - 1, "three rotate lines after rotate_ready");
        }

        [Test]
        public void FlipPast90Degrees_ThenRestore()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(3, isSphere: true, 1.0);

            Assert.IsTrue(rt.Tilt(3, Mathf.PI / 2f, 1.1), "tilt accepted");
            Assert.AreEqual(ObjectOrientation.Flipped, rt.Log[rt.Log.Count - 1].Orientation);
            StringAssert.Contains("flip_complete", rt.Log[rt.Log.Count - 1].Reason);

            // Further tilt while flipped: no duplicate flip line.
            rt.Tilt(3, Mathf.PI * 0.75f, 1.2);
            int linesAfterFlip = rt.Log.Count;
            rt.Tilt(3, Mathf.PI, 1.3);
            Assert.AreEqual(linesAfterFlip, rt.Log.Count, "already flipped: no duplicate flip line");

            // Back under 90°: restore is logged.
            rt.Tilt(3, Mathf.PI / 4f, 1.4);
            StringAssert.Contains("flip_restored", rt.Log[rt.Log.Count - 1].Reason);
            Assert.AreEqual(ObjectOrientation.Restored, rt.Log[rt.Log.Count - 1].Orientation);
        }

        [Test]
        public void Tilt_ClampedToPi()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(4, isSphere: true, 1.0);
            rt.Tilt(4, Mathf.PI * 1.5f, 1.1);
            Assert.AreEqual(Mathf.PI, rt.FlipAngle(4), 1e-5f, "tilt clamps at pi");
            rt.Tilt(4, -1f, 1.2);
            Assert.AreEqual(0f, rt.FlipAngle(4), 1e-5f, "negative tilt clamps at 0");
        }

        [Test]
        public void NotHeld_Refused()
        {
            var rt = new GLMH10102Runtime();
            Assert.IsFalse(rt.Rotate(9, 1f, 1.0));
            Assert.IsFalse(rt.Tilt(9, 1f, 1.0));
        }

        [Test]
        public void NonFinite_Throws()
        {
            var rt = new GLMH10102Runtime();
            rt.BeginRotate(5, isSphere: false, 1.0);
            Assert.Throws<System.ArgumentException>(() => rt.Rotate(5, float.NaN, 1.1));
            Assert.Throws<System.ArgumentException>(() => rt.Tilt(5, float.PositiveInfinity, 1.1));
        }
    }
}
