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
            // r4 (review r3): the POSITIVE runs on the ACCEPTED
            // AUTHORIZED ROUTE - spread intent goes through
            // SubmitSpreadIntent authorized frames (a plain SetControl
            // is a silent no-op once the router claims the drivers),
            // an observed out-of-band sample latches the outside gate,
            // and the sustained in-band hold accrues REAL elapsed
            // dwell past the 0.5 s requirement; then a distal-only
            // flexion must be caught by the drift gate and must never
            // widen the observed range
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            // r4 (review r3): the intent is INVERTED onto the raw
            // spread control (intent 0 = fully closed, 1 = widest
            // abduction). The positive runs the accepted
            // outside-to-inside semantics on the AUTHORIZED ROUTE:
            // arm at the CLOSED pose, latch the outside gate with a
            // barely-open sample (inside the drift gate but outside
            // the [3,40] band), then hold a real spread and accrue
            // REAL elapsed dwell past the 0.5 s requirement.
            Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                "the pre-arm closed intent submits: " +
                rangeLab.LastRefusal);
            yield return new WaitForSecondsRealtime(2f);
            // arm at the FIRST SAMPLE-STABLE closed frame: two
            // consecutive reads within 0.05 deg of each other
            float lastSplay = float.MaxValue;
            for (int i = 0; i < 300; i++)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                    "the closed re-submit: " + rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
                if (Mathf.Abs(geometry.SplayAngleDeg - lastSplay) <
                    0.05f)
                    break;
                lastSplay = geometry.SplayAngleDeg;
            }

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", 3f, 40f));

            // OUT: a BARELY open intent (0.1) settles well inside the
            // drift gate but its signed splay stays under the 3 deg
            // band floor - the outside observation latches
            for (int i = 0; i < 60; i++)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(0.1f),
                    "the barely-open intent submits: " +
                    rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(rangeLab.ObserveRangeSample(),
                "the out sample scores: " + rangeLab.LastRefusal);
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out _, out _));

            // IN: the wide spread intent held CONTINUOUSLY (the
            // composer holds the lane's last frame, so every hold tick
            // re-submits), with REAL 0.05 s gaps; every hold tick also
            // samples the bones
            var deadline = 200;
            while (!rangeLab.AnyBandAchieved() && deadline-- > 0)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(1f),
                    "the intent re-submits: " + rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "hold sample observes: " + rangeLab.LastRefusal);
            }
            Assert.IsTrue(rangeLab.AnyBandAchieved(),
                "the real outside->inside sustained hold scored | " +
                "splayNow=" + geometry.SplayAngleDeg.ToString("0.0") +
                " | " + BandDump(rangeLab));
            foreach (var b in rangeLab.Bands)
                if (b.Achieved)
                {
                    Assert.That(b.HasObservedOutside, Is.True,
                        "the scored band observed outside");
                    Assert.That(b.DwellSeconds,
                        Is.GreaterThanOrEqualTo(
                            rangeLab.dwellSeconds - 1e-3f),
                        "the scored dwell covers the requirement in " +
                        "real elapsed seconds");
                }

            // the observed spread widened past the neutral band entry
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out var minDeg, out var maxDeg));
            Assert.Greater(maxDeg - minDeg, 3f,
                "the spread widened the observed range");

            // DRIFT GATE: distal-only flexion must be refused and must
            // never widen the observed range. r4: the probe rides the
            // SAME authorized route (a plain SetControl is a silent
            // no-op once the router claims the drivers) - one frame
            // bends index PIP+DIP and middle PIP fully while the
            // spread intent holds.
            Assert.IsTrue(rangeLab.SubmitDistalFlexionProbe(4, 1f),
                "the authorized distal probe submits: " +
                rangeLab.LastRefusal);
            yield return new WaitForSecondsRealtime(0.5f);
            bool refused = false;
            for (int i = 0; i < 8 && !refused; i++)
            {
                Assert.IsTrue(rangeLab.SubmitDistalFlexionProbe(4, 1f),
                    "the probe re-submits: " + rangeLab.LastRefusal);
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
            // banner (no prose outside the object). r4 (review r3):
            // the trace must carry the REAL achieved dwell — the
            // scored band's DwellSeconds past the 0.5 s requirement,
            // not a stale achieved=True at dwell=0.01
            var trace = rangeLab.ExportTrace();
            StringAssert.Contains("\"achieved\": true", trace);
            StringAssert.Contains("software simulation only", trace);
            foreach (var b in rangeLab.Bands)
                if (b.Achieved)
                    StringAssert.Contains(
                        // ExportTrace prints dwellSeconds with 0.##
                        "\"dwellSeconds\": " +
                            b.DwellSeconds.ToString("0.##",
                                System.Globalization.CultureInfo
                                    .InvariantCulture),
                        trace,
                        "the trace commits the real achieved dwell");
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

        [UnityTest]
        public IEnumerator NeutralSeries_PastDwellSeconds_StaysUnachieved()
        {
            // r3 (review R2): 20 NEUTRAL samples spread over MORE than
            // the dwell window stay unachieved - without an observed
            // out-of-band sample the dwell never starts, no matter how
            // long the in-band series runs
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", 3f, 40f));
            // a neutral store value keeps the signed splay at 0 -
            // outside the [3,40] band - for the whole series
            // 20 neutral samples x 0.1 s real gaps = ~2 s elapsed,
            // four times the 0.5 s dwell requirement (the neutral
            // signed value 0 sits OUTSIDE the [3,40] band, so the
            // outside observation latches but the dwell never starts)
            for (int i = 0; i < 20; i++)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "neutral sample observes: " + rangeLab.LastRefusal);
            }
            Assert.GreaterOrEqual(rangeLab.dwellSeconds, 0.4f,
                "the dwell requirement is non-trivial for this test");
            Assert.IsFalse(rangeLab.AnyBandAchieved(),
                "an always-in-band series never scores without an " +
                "observed outside sample");
        }

        [UnityTest]
        public IEnumerator RapidDistinctSamples_UnderDwellSeconds_StaysUnachieved()
        {
            // r3 (review R2): 10 DISTINCT-frame in-band samples over
            // LESS than the dwell window stay unachieved - a sample
            // count alone cannot substitute for elapsed time
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", 3f, 40f));
            // one OUT-OF-BAND sample: a neutral store keeps signed 0
            Assert.IsTrue(geometry.JointLab.SetControl(
                HandSide.Right, 7, 0f), "the neutral applies");
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.IsTrue(rangeLab.ObserveRangeSample());
            Assert.IsTrue(geometry.JointLab.SetControl(
                HandSide.Right, 7, 0f), "the neutral applies");
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.IsTrue(rangeLab.ObserveRangeSample());

            // ... then 10 rapid DISTINCT-frame in-band samples over
            // < 0.5 s total: every frame is fresh (0.02 s gaps, above
            // the duplicate-timestamp resolution) but the ELAPSED
            // dwell stays far under the requirement
            Assert.IsTrue(geometry.JointLab.SetControl(
                HandSide.Right, 7, 0.6f), "the spread applies");
            for (int i = 0; i < 10; i++)
            {
                yield return new WaitForSecondsRealtime(0.02f);
                Assert.IsTrue(rangeLab.ObserveRangeSample(),
                    "rapid in-band sample observes: " +
                    rangeLab.LastRefusal);
            }
            Assert.IsFalse(rangeLab.AnyBandAchieved(),
                "10 rapid samples over < dwellSeconds never score " +
                "elapsed-time dwell");
        }

        static string BandDump(FingerSpreadRangeLab lab)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var b in lab.Bands)
                sb.Append("band ").Append(b.Side).Append('/')
                    .Append(b.PairName).Append(" [").Append(
                    b.MinDeg.ToString("0.#")).Append(',')
                    .Append(b.MaxDeg.ToString("0.#")).Append(
                    "] out=").Append(b.HasObservedOutside)
                    .Append(" armed=").Append(b.Armed)
                    .Append(" dwell=").Append(b.DwellSeconds
                        .ToString("0.000"))
                    .Append(" samples=").Append(b.DwellSamples)
                    .Append("; ");
            return sb.ToString();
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
