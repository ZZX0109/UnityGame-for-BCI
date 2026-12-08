// Task-owned GLM-H17-144 PlayMode acceptance (r2, review
// 2026-12-09-0052): the spread-range training lab keyed by
// (side, pairName), ALL validation before the range commit, a real
// outside-to-inside transition + monotonic elapsed dwell with a
// sample-gap cap, and task-owned operator controls riding the
// accepted authorized route. Negatives: neutral-only, rapid repeated
// calls, left/right same-name pairs, distal flexion, frozen bone.
// Software simulation only — no patient measurement.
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
            Assert.IsFalse(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", 0f, 5f));
            StringAssert.Contains("pair-not-armed", rangeLab.LastRefusal);
            Assert.IsFalse(rangeLab.ObserveRangeSample());
            StringAssert.Contains("no-armed-pair", rangeLab.LastRefusal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator SavedScene_ValidateBeforeCommit_NeutralOnly()
        {
            // r2: a NEUTRAL-ONLY sequence (spread never asserted) must
            // keep the observed range pinned at zero — nothing scores
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7),
                "the pair arms");
            for (int i = 0; i < 6; i++)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "neutral sample observes: " + rangeLab.LastRefusal);
            }
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out var minDeg, out var maxDeg));
            Assert.AreEqual(0f, maxDeg, 1f,
                "neutral-only never widens the observed range");
            Assert.IsFalse(rangeLab.AnyBandAchieved(),
                "nothing scores without a real spread");
        }

        [UnityTest]
        public IEnumerator RapidRepeatedCalls_NeverScore_DwellRestart()
        {
            // r2: RAPID repeated calls inside the band must NOT score —
            // the first in-band call only ARMS the dwell (a real
            // outside-to-inside transition is required) and the
            // duplicate-timestamp gate refuses same-frame re-calls
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7),
                "arm: " + rangeLab.LastRefusal);
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", -40f, 40f));

            // let the estimator clock advance past the scene-load
            // sample (the same cadence the other tests observe)
            yield return new WaitForSecondsRealtime(0.1f);

            // one in-band call: arms only, never scores
            Assert.IsTrue(rangeLab.ObserveRangeSample(),
                "first in-band sample: " + rangeLab.LastRefusal);
            Assert.IsFalse(rangeLab.AnyBandAchieved(),
                "a single in-band call never scores");

            // RAPID same-timestamp re-calls are refused
            Assert.IsFalse(rangeLab.ObserveRangeSample());
            StringAssert.Contains("duplicate-timestamp",
                rangeLab.LastRefusal);
            Assert.IsFalse(rangeLab.AnyBandAchieved(),
                "rapid duplicate calls never score");
        }

        [UnityTest]
        public IEnumerator LeftRight_SameNamePairs_StayDistinct()
        {
            // r2: the SAME pair name on OPPOSITE hands must be two
            // distinct ranges — the side identity is preserved
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            Assert.AreEqual("0-1", geometry.PairName);
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out _, out _), "the RIGHT range exists");

            // re-arm on the LEFT with the same spread control: the
            // (side, pair) key keeps both entries addressable
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Left, 7),
                "the LEFT pair arms: " + rangeLab.LastRefusal);
            Assert.AreEqual(HandSide.Left, geometry.ActiveSide);
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Left, "0-1",
                out _, out _), "the LEFT range exists");
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out _, out _), "the RIGHT range SURVIVES");
            Assert.AreEqual(2, rangeLab.Ranges.Count,
                "two same-name pairs stay distinct");
        }

        [UnityTest]
        public IEnumerator SavedScene_SpreadBandScores_DistalFlexionGates()
        {
            // r2: the POSITIVE — spread, hold inside the band (dwell
            // accrues the monotonic elapsed gap), score; then a
            // distal-only flexion must be caught by the drift gate and
            // must never widen the observed range
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", -40f, 40f));

            // spread through graded steps (the accepted 20-control
            // store seam), sampling as the operator holds each step
            for (int step = 0; step < 12; step++)
            {
                var v = (step + 1) / 12f * 0.6f;
                Assert.IsTrue(geometry.JointLab.SetControl(
                    HandSide.Right, 7, v), "the spread applies");
                for (int f = 0; f < 6; f++) yield return null;
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "spread sample observes: " + rangeLab.LastRefusal);
            }
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out var minDeg, out var maxDeg));
            Assert.Greater(maxDeg - minDeg, 3f,
                "the spread widened the observed range");

            // hold inside the band: the dwell accrues the elapsed gaps
            for (int i = 0; i < 120 && !rangeLab.AnyBandAchieved(); i++)
            {
                geometry.JointLab.SetControl(HandSide.Right, 7, 0.6f);
                for (int f = 0; f < 6; f++) yield return null;
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "dwell sample observes: " + rangeLab.LastRefusal);
            }
            Assert.IsTrue(rangeLab.AnyBandAchieved(),
                "the sustained hold scored the band");
            foreach (var b in rangeLab.Bands)
                if (b.Achieved)
                    Assert.That(b.DwellSamples,
                        Is.GreaterThanOrEqualTo(2),
                        "the scored band accrued multiple in-band " +
                        "samples");

            // DRIFT GATE: distal-only flexion must be refused and must
            // never widen the observed range
            Assert.IsTrue(geometry.JointLab.SetControl(
                HandSide.Right, 4, 0.5f), "PIP flex applies");
            Assert.IsTrue(geometry.JointLab.SetControl(
                HandSide.Right, 5, 0.5f), "DIP flex applies");
            Assert.IsTrue(geometry.JointLab.SetControl(
                HandSide.Right, 8, 0.5f), "middle PIP flex applies");
            yield return new WaitForSecondsRealtime(0.3f);
            bool refused = false;
            for (int i = 0; i < 3 && !refused; i++)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                refused = !rangeLab.ObserveRangeSample();
            }
            Assert.IsTrue(refused, "the drift gate refused: " +
                rangeLab.LastRefusal);
            StringAssert.Contains("drift-exceeded",
                rangeLab.LastRefusal);
            rangeLab.TryGetRange(HandSide.Right, "0-1",
                out _, out var maxAfter);
            Assert.AreEqual(maxDeg, maxAfter, 0.5f,
                "a distal-only flexion never widens the range");

            // readable scored capture: the live readout carries the
            // pair, side, range and refusal state
            var readout = rangeLab.BuildReadout();
            StringAssert.Contains("0-1", readout,
                "the readout shows the pair");
            StringAssert.Contains("Right", readout,
                "the readout shows the side");

            // r2: the machine-readable trace exports pure JSON — the
            // achieved band, the observed range and the software-only
            // banner (no prose outside the object)
            var trace = rangeLab.ExportTrace();
            StringAssert.Contains("\"achieved\": true", trace);
            StringAssert.Contains("software simulation only", trace);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-144");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(dir, "trace.json"), trace);

            // the in-scene readout panel is published, so the capture
            // shows a human-readable scored readout, not a bare hand
            Assert.IsNotNull(rangeLab.readoutLabel,
                "the saved scene wires the readout panel");
            StringAssert.Contains("Right",
                rangeLab.readoutLabel.text);

            // the camera capture shows the scene content (the saved
            // scene's FramingCamera is a scene-level object, not a
            // child of the lab root)
            var cam = rootGo.GetComponentInChildren<Camera>();
            if (cam == null) cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene has a camera");
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24,
                false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            var png = tex.EncodeToPNG();
            System.IO.File.WriteAllBytes(
                System.IO.Path.Combine(dir, "scene.png"), png);
            Assert.Greater(png.Length, 20000L,
                "a content-rich capture dwarfs a flat quad");
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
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
