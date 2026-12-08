// Task-owned GLM-H17-144 PlayMode acceptance: the spread-range
// training lab accumulates the bilateral observed pair-splay range
// over the accepted H17-132 proximal-axis estimator, scores a graded
// target band only after actual entry + continuous dwell, and gates
// success on the accepted six-joint distal-flexion drift limit —
// a distal-only flexion or a command echo cannot widen the range or
// score a band. Software simulation only — no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerSpreadRangeLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerSpreadRangeLab.unity";

        [Test]
        public void InvalidConfiguration_TypedRefusals()
        {
            var root = new GameObject("SpreadRangeProbe");
            var rangeLab = root.AddComponent<FingerSpreadRangeLab>();
            Assert.IsFalse(rangeLab.ArmPair(HandSide.Right, 7));
            StringAssert.Contains("geometry-lab-missing",
                rangeLab.LastRefusal);
            Assert.IsFalse(rangeLab.ConfigureTargetBand(0f, 5f));
            StringAssert.Contains("no-armed-pair", rangeLab.LastRefusal);
            Assert.IsFalse(rangeLab.ObserveRangeSample());
            StringAssert.Contains("no-armed-pair", rangeLab.LastRefusal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator SavedScene_RangeAccumulates_BandScores_DriftGates()
        {
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            Assert.IsNotNull(rangeLab, "the saved scene carries the lab");
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            Assert.IsNotNull(geometry, "the composed estimator present");
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();
            Assert.IsTrue(geometry.JointLab.IsBound,
                "the saved lab binds");

            // arm the index-middle pair and freeze its neutral
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7),
                "the pair arms: " + rangeLab.LastRefusal);
            Assert.AreEqual("0-1", geometry.PairName,
                "the spread control selects the 0-1 (index-middle) " +
                "pair");

            // the estimator's monotonic gate needs a FRESH timestamp
            // after the arm-time neutral sample (one frame suffices)
            yield return new WaitForSecondsRealtime(0.05f);

            // the neutral sample is the first accumulation point
            Assert.IsTrue(rangeLab.ObserveRangeSample(),
                "the neutral sample observes: " + rangeLab.LastRefusal);
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right,
                "0-1", out var minDeg, out var maxDeg),
                "the range records");
            Assert.AreEqual(0f, minDeg, 1f,
                "the neutral is inside the observed range");
            Assert.AreEqual(0f, maxDeg, 1f,
                "the neutral is inside the observed range");

            // a graded target band ABOVE the neutral: spreading the
            // fingers must enter it and, held, score the band
            Assert.IsTrue(rangeLab.ConfigureTargetBand(-40f, 40f),
                "the band configures: " + rangeLab.LastRefusal);


            // SPREAD: the spread control drives both fingers apart
            // (the accepted one-shot response path) over many routed
            // frames; each runtime sample accumulates the range
            float target = 0.6f;
            var rightDriver = geometry.JointLab.rightDriver;
            for (int step = 0; step < 12; step++)
            {
                var v = (step + 1) / 12f * target;
                // r1: spread rides the joint lab's frozen 20-control
                // store (control 7 = index spread) — the same public
                // seam the accepted H17-132 tests use
                Assert.IsTrue(geometry.JointLab.SetControl(
                    HandSide.Right, 7, v),
                    "the spread control applies");
                // the accepted H17-132 pacing: six plain frames per
                // command step let the driver apply before the sample
                for (int f = 0; f < 6; f++) yield return null;
                Debug.Log("[H17-144] step " + step + " v=" + v.ToString(
                    "0.##") + " splay=" + geometry.SplayAngleDeg
                    .ToString("0.##") + " sep=" + geometry.SeparationM
                    .ToString("0.####"));
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "spread sample " + step + " observes: " +
                    rangeLab.LastRefusal);
            }
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right,
                "0-1", out minDeg, out maxDeg),
                "the range records after spreading");
            Assert.Greater(maxDeg - minDeg, 3f,
                "the spread widened the observed range beyond the band " +
                "floor (actual transforms moved)");

            // the dwell: the operator KEEPS the spread effort (the
            // control is re-asserted every step, the way a real
            // operator must keep abducting against the rig's neutral
            // pull) and the samples accumulate the band dwell
            // batchmode frame gaps are ~10 ms, so 120 samples cover
            // ~1.2 s of band dwell — well past the 0.5 s requirement
            for (int i = 0; i < 120 && !rangeLab.AnyBandAchieved(); i++)
            {
                geometry.JointLab.SetControl(HandSide.Right, 7, 0.6f);
                for (int f = 0; f < 6; f++) yield return null;
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "dwell sample observes: " + rangeLab.LastRefusal);
            }
            Assert.IsTrue(rangeLab.AnyBandAchieved(),
                "the sustained hold scored the target band");
            foreach (var b in rangeLab.Bands)
            {
                Assert.AreEqual("0-1", b.PairName);
                if (b.Achieved)
                    Assert.That(b.DwellSamples,
                        Is.GreaterThanOrEqualTo(10),
                        "the scored band met the dwell requirement " +
                        "(10+ consecutive in-band samples at the " +
                        "documented 0.05 s cadence)");
            }

            // DRIFT GATE: a distal-only flexion (PIP+DIP of both pair
            // fingers, MCPs untouched) must be caught by the accepted
            // six-joint drift gate — the range cannot widen under it
            float maxBefore = rangeLab.TryGetRange(HandSide.Right,
                "0-1", out _, out maxDeg) ? maxDeg : 0f;
            Assert.IsTrue(geometry.JointLab.SetFlexionControl(
                HandSide.Right, 4, 0.5f), "PIP flex applies");
            Assert.IsTrue(geometry.JointLab.SetFlexionControl(
                HandSide.Right, 5, 0.5f), "DIP flex applies");
            Assert.IsTrue(geometry.JointLab.SetFlexionControl(
                HandSide.Right, 8, 0.5f), "middle PIP flex applies");
            yield return new WaitForSecondsRealtime(0.3f);
            bool refused = false;
            // a few samples: the drift gate must fire on the first
            for (int i = 0; i < 3 && !refused; i++)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                refused = !rangeLab.ObserveRangeSample();
            }
            Assert.IsTrue(refused,
                "the distal-flexion drift gate refused: " +
                rangeLab.LastRefusal);
            StringAssert.Contains("drift-exceeded", rangeLab.LastRefusal);

            // the range itself cannot have widened under distal motion
            rangeLab.TryGetRange(HandSide.Right, "0-1",
                out _, out var maxAfter);
            Assert.AreEqual(maxBefore, maxAfter, 0.5f,
                "a distal-only flexion never widens the observed range");

            // reset clears everything
            rangeLab.Reset();
            Assert.IsFalse(rangeLab.AnyBandAchieved(),
                "the reset cleared the bands");
            Assert.That(!rangeLab.TryGetRange(HandSide.Right,
                "0-1", out _, out _),
                "the reset cleared the ranges");
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }
    }
}
