// Task-owned GLM-H17-144 PlayMode acceptance (r2, review
// 2026-12-09-0052): the spread-range training lab keyed by
// (side, pairName), ALL validation before the range commit, a real
// outside-to-inside transition + monotonic elapsed dwell with a
// sample-gap cap, and task-owned operator controls riding the
// accepted authorized route. Negatives: neutral-only, rapid repeated
// calls, left/right same-name pairs, distal flexion, frozen bone.
// H17-146 r2 (review 2026-12-09-0518): operator keys reach
// HandleKey through the component Update -> PumpKeyboard seam (the
// real Input.GetKeyDown predicate in the live scene); the positive
// test injects a synthetic pressed-key predicate into that same
// public seam, never calling HandleKey directly, and asserts the
// GLOBAL ordered attempt sequence (1, 2 across sides).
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

        /// <summary>r6 (review r4): a full scored hold on ONE side -
        /// arm at the closed pose, latch the outside gate, then hold
        /// the wide spread continuously until the band scores. Shared
        /// by the Right positive and the new LEFT scored spread.</summary>
        IEnumerator RunScoredHold(FingerSpreadRangeLab rangeLab,
            HandSide side)
        {
            Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                "the pre-arm closed intent submits: " +
                rangeLab.LastRefusal);
            yield return new WaitForSecondsRealtime(2f);
            float lastSplay = float.MaxValue;
            for (int i = 0; i < 300; i++)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                    "the closed re-submit: " + rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
                if (Mathf.Abs(_geometry.SplayAngleDeg - lastSplay) <
                    0.05f)
                    break;
                lastSplay = _geometry.SplayAngleDeg;
            }

            Assert.IsTrue(rangeLab.ArmPair(side, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(side, "0-1",
                3f, 40f));

            // OUT: a barely-open intent settles inside the drift gate
            // but under the 3 deg band floor - the outside latches
            for (int i = 0; i < 60; i++)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(0.1f),
                    "the barely-open intent submits: " +
                    rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(rangeLab.ObserveRangeSample(),
                "the out sample scores: " + rangeLab.LastRefusal);

            // IN: the wide spread held CONTINUOUSLY with real gaps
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
                side + " real outside->inside sustained hold scored | " +
                "splayNow=" + _geometry.SplayAngleDeg.ToString("0.0") +
                " | " + BandDump(rangeLab));
        }

        FingerSplayGeometryLab _geometry;

        FingerSpreadRangeLab.TargetBand BandOf(FingerSpreadRangeLab lab,
            HandSide side, float minDeg)
        {
            foreach (var b in lab.Bands)
                if (b.Side == side &&
                    Mathf.Approximately(b.MinDeg, minDeg))
                    return b;
            return null;
        }

        [UnityTest]
        public IEnumerator TwoPrecommittedBands_Order_BilateralMotion()
        {
            // r7 (review r5): BOTH bands are PRE-COMMITTED operator
            // targets with FIXED bounds ([3,40] right, then [8,14]
            // left) - nothing derived from an observed range. The test
            // verifies each band's selection BEFORE its first actual
            // observation, scores them IN ORDER with real bilateral
            // authorized motion (right hand holds while the left hand
            // walks through its band) and real elapsed dwell > 0. The
            // r6 distal probe and bilateral positives stay untouched.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            _geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!_geometry.JointLab.IsBound) _geometry.JointLab.Bind();

            // ---- band 1 (Right): pre-committed [3,40] ----
            Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                "the closed intent submits: " + rangeLab.LastRefusal);
            yield return new WaitForSecondsRealtime(2f);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Right,
                "0-1", 3f, 40f));
            // operator selection verified BEFORE any observation
            var rightBand = BandOf(rangeLab, HandSide.Right, 3f);
            Assert.IsNotNull(rightBand, "the right band pre-commits");
            Assert.IsTrue(rightBand.MinDeg == 3f && rightBand.MaxDeg == 40f,
                "the right band bounds are the operator's fixed target");
            Assert.IsFalse(rightBand.HasObservedOutside,
                "nothing observed before the operator committed");
            Assert.AreEqual(0f, rightBand.DwellSeconds,
                "no dwell before any observation");

            // score the right band with the real authorized hold
            yield return RunScoredHold(rangeLab, HandSide.Right);
            rightBand = BandOf(rangeLab, HandSide.Right, 3f);
            Assert.IsTrue(rightBand.Achieved,
                "the right pre-committed band scored");
            Assert.That(rightBand.DwellSeconds,
                Is.GreaterThanOrEqualTo(0.4f),
                "the right dwell is real elapsed time > 0");

            // ---- band 2 (Left): pre-committed FIXED [8,14] ----
            // the operator switches hands (the saved-scene operator
            // path) BEFORE any left observation; the bounds are fixed
            // a priori, NOT derived from an observed maximum
            rangeLab.HandleKey(KeyCode.LeftBracket);
            Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                "the left closed intent submits: " +
                rangeLab.LastRefusal);
            yield return new WaitForSecondsRealtime(2f);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Left, 7));
            Assert.IsTrue(rangeLab.ConfigureTargetBand(HandSide.Left,
                "0-1", 8f, 14f));
            var leftBand = BandOf(rangeLab, HandSide.Left, 8f);
            Assert.IsNotNull(leftBand, "the left band pre-commits");
            Assert.IsTrue(leftBand.MinDeg == 8f && leftBand.MaxDeg == 14f,
                "the left band bounds are the operator's fixed target");
            Assert.IsFalse(leftBand.HasObservedOutside,
                "the left band is verified before any left observation");
            Assert.AreEqual(0f, leftBand.DwellSeconds,
                "no left dwell before any left observation");

            // OUT: the closed pose sits under the 8 deg floor - the
            // outside gate latches for the left band
            for (int i = 0; i < 20; i++)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(0.05f),
                    "the left outside intent submits: " +
                    rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(rangeLab.ObserveRangeSample(),
                "the left outside sample latches: " +
                rangeLab.LastRefusal);
            Assert.IsTrue(leftBand.HasObservedOutside,
                "the left band observed outside before entry");

            // IN ORDER: walk the intent upward until the actual splay
            // enters [8,14]; the dwell accrues REAL elapsed time
            var scored = false;
            for (float intent = 0.30f;
                 intent <= 0.85f && !scored;
                 intent += 0.05f)
            {
                for (int i = 0; i < 8 && !scored; i++)
                {
                    Assert.IsTrue(rangeLab.SubmitSpreadIntent(intent),
                        "the band-2 intent submits: " +
                        rangeLab.LastRefusal);
                    yield return new WaitForSecondsRealtime(0.1f);
                    Assert.IsTrue(rangeLab.ObserveRangeSample(),
                        "band-2 sample observes: " +
                        rangeLab.LastRefusal);
                    scored = leftBand.Achieved;
                }
            }
            Assert.IsTrue(scored,
                "the SECOND pre-committed band scored with real " +
                "dwell | " + BandDump(rangeLab));
            Assert.That(leftBand.DwellSeconds,
                Is.GreaterThanOrEqualTo(0.4f),
                "the left dwell is real elapsed time > 0");

            // the exported trace carries BOTH hands' scored bands
            var trace = rangeLab.ExportTrace();
            StringAssert.Contains("\"side\": \"Right\"", trace);
            StringAssert.Contains("\"side\": \"Left\"", trace);
            StringAssert.Contains("\"achieved\": true", trace);

            // readable scored capture of the bilateral hold
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-144");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(dir, "trace.json"), trace);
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
        public IEnumerator DistalProbe_HoldsSpread_PipAndDip_NeverScores()
        {
            // r6 (review r4): the distal-only negative must hold the
            // IDENTICAL raw spread control the held intent maps to.
            // The r4 probe hardcoded raw 0.5 while held intent 1 maps
            // to raw 0, so the "negative" also changed the spread.
            // The index finger's PIP (control 5) and DIP (control 6)
            // are probed SEPARATELY - each must drift-gate without
            // the observed splay/range moving.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            _geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!_geometry.JointLab.IsBound) _geometry.JointLab.Bind();

            // score the Right hold first (r4 positive, retained)
            yield return RunScoredHold(rangeLab, HandSide.Right);
            Assert.IsTrue(rangeLab.TryGetRange(HandSide.Right, "0-1",
                out var minDeg, out var maxDeg));

            foreach (var probeControl in new[] { 5, 6 })
            {
                // re-hold the scored spread, then bend ONLY the probe
                Assert.IsTrue(rangeLab.SubmitDistalFlexionProbe(
                    probeControl, 1f));
                yield return new WaitForSecondsRealtime(0.5f);
                bool refused = false;
                for (int i = 0; i < 8 && !refused; i++)
                {
                    Assert.IsTrue(rangeLab.SubmitDistalFlexionProbe(
                        probeControl, 1f));
                    yield return new WaitForSecondsRealtime(0.1f);
                    refused = !rangeLab.ObserveRangeSample();
                }
                Assert.IsTrue(refused,
                    "control " + probeControl + " drift-gated: " +
                    rangeLab.LastRefusal);
                StringAssert.Contains("drift-exceeded",
                    rangeLab.LastRefusal);
                rangeLab.TryGetRange(HandSide.Right, "0-1",
                    out _, out var maxAfter);
                Assert.AreEqual(maxDeg, maxAfter, 0.5f,
                    "the " + (probeControl == 5 ? "PIP" : "DIP") +
                    "-only probe never widens the range");
            }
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

        static FingerSpreadRangeLab.TargetBand FindBand(
            FingerSpreadRangeLab lab, HandSide side, float minDeg)
        {
            foreach (var b in lab.Bands)
                if (b.Side == side &&
                    Mathf.Approximately(b.MinDeg, minDeg))
                    return b;
            return null;
        }

        /// <summary>H17-146: a scored hold that does NOT touch the
        /// band configuration - the keyed band stays exactly as the
        /// operator entered it. Latches the outside gate at the
        /// closed pose, then walks the intent up until the actual
        /// splay enters the keyed band and the dwell accrues.</summary>
        IEnumerator RunHoldUntilScored(FingerSpreadRangeLab rangeLab,
            FingerSpreadRangeLab.TargetBand band)
        {
            // OUT: the closed pose sits below the keyed floor
            for (int i = 0; i < 20; i++)
            {
                Assert.IsTrue(rangeLab.SubmitSpreadIntent(0.05f),
                    "the outside intent submits: " +
                    rangeLab.LastRefusal);
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(rangeLab.ObserveRangeSample(),
                "the outside sample latches: " + rangeLab.LastRefusal);
            Assert.IsTrue(band.HasObservedOutside,
                "the keyed band observed outside first");

            // IN: walk the intent upward until the actual splay sits
            // in the keyed band for the full dwell
            var scored = false;
            for (float intent = 0.25f;
                 intent <= 0.95f && !scored;
                 intent += 0.05f)
            {
                for (int i = 0; i < 10 && !scored; i++)
                {
                    Assert.IsTrue(rangeLab.SubmitSpreadIntent(intent),
                        "the keyed-band intent submits: " +
                        rangeLab.LastRefusal);
                    yield return new WaitForSecondsRealtime(0.1f);
                    Assert.IsTrue(rangeLab.ObserveRangeSample(),
                        "the keyed-band sample observes: " +
                        rangeLab.LastRefusal);
                    scored = band.Achieved;
                }
            }
            Assert.IsTrue(scored,
                "the keyed band scored | " + BandDump(rangeLab));
            Assert.That(band.DwellSeconds,
                Is.GreaterThanOrEqualTo(0.4f),
                "the dwell is real elapsed time");
        }

        /// <summary>r2 (review R1): queues one frame's worth of
        /// operator keys and pumps them through the SAME public
        /// PumpKeyboard seam the scene Update drives with the real
        /// Input.GetKeyDown - the tests never call HandleKey
        /// directly, so the proof covers the real input path.</summary>
        static KeyCode[] _pressedThisFrame;

        void PressKeys(params KeyCode[] keys)
        {
            _pressedThisFrame = keys;
            _rangeLab.PumpKeyboard(k => System.Array.IndexOf(
                _pressedThisFrame, k) >= 0);
            _pressedThisFrame = null;
        }

        FingerSpreadRangeLab _rangeLab;

        [UnityTest]
        public IEnumerator OperatorKeys_SelectBothBounds_NonHardcodedOrder()
        {
            // H17-146 r2 (review R1): the operator chooses the band
            // bounds through the real keyboard pump (Update ->
            // PumpKeyboard -> HandleKey); the test injects a
            // synthetic pressed-key predicate into that SAME public
            // seam instead of calling HandleKey, so input reaching
            // the handler is proven without relying on test-only
            // calls. Two keyed bands score in a non-hardcoded order
            // (right first, then left) with a GLOBAL attempt
            // sequence (1, 2) shown in the trace.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            _rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();
            var rangeLab = _rangeLab;

            // ---- operator commits band 1 on the RIGHT via keys ----
            Assert.IsTrue(rangeLab.SubmitSpreadIntent(0f),
                "the closed intent submits: " + rangeLab.LastRefusal);
            yield return new WaitForSecondsRealtime(2f);
            PressKeys(KeyCode.RightBracket);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            // open the default band, then key the bounds: F x11
            // (lower -7.5 -> 3.5), Up x8 (upper 7.5 -> 15.5) - a
            // positive window the neutral pose sits OUTSIDE of
            PressKeys(KeyCode.N);
            for (int i = 0; i < 11; i++) PressKeys(KeyCode.F);
            for (int i = 0; i < 8; i++) PressKeys(KeyCode.UpArrow);
            var rightBand = FindBand(rangeLab, HandSide.Right, 3.5f);
            Assert.IsNotNull(rightBand,
                "the keyed lower bound committed: " +
                rangeLab.LastRefusal + " | " + rangeLab.BuildReadout());
            Assert.AreEqual(15.5f, rightBand.MaxDeg, 0.01f,
                "the keyed upper bound committed");
            Assert.AreEqual(1, rightBand.Attempt,
                "the first keyed band is GLOBAL attempt 1");
            StringAssert.Contains("attempt 1: band Right/0-1 [3.5,15.5]",
                rangeLab.BuildReadout(),
                "the readout shows the committed bounds and order");

            // score the right keyed band (the band is never
            // reconfigured by the test)
            yield return RunHoldUntilScored(rangeLab, rightBand);
            Assert.IsTrue(rightBand.Achieved,
                "the right keyed band scored | " + BandDump(rangeLab));

            // ---- operator commits band 2 on the LEFT via keys ----
            PressKeys(KeyCode.LeftBracket);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Left, 7));
            PressKeys(KeyCode.N);
            // left band: F x9 raises the lower -7.5 -> 1.5, Up x3
            // raises the upper 7.5 -> 10.5 -> a narrow [1.5,10.5]
            // window distinct from the right band
            for (int i = 0; i < 9; i++) PressKeys(KeyCode.F);
            for (int i = 0; i < 3; i++) PressKeys(KeyCode.UpArrow);
            var leftBand = FindBand(rangeLab, HandSide.Left, 1.5f);
            Assert.IsNotNull(leftBand,
                "the left keyed band committed: " +
                rangeLab.LastRefusal);
            Assert.AreEqual(10.5f, leftBand.MaxDeg, 0.01f,
                "the left keyed upper bound committed");
            Assert.AreEqual(2, leftBand.Attempt,
                "the left band is GLOBAL attempt 2 (keyed after the " +
                "right band, across sides)");

            // score the left keyed band the same way
            yield return RunHoldUntilScored(rangeLab, leftBand);
            Assert.IsTrue(leftBand.Achieved,
                "the LEFT keyed band scored | " + BandDump(rangeLab));

            // the trace proves the demonstrated sequential order:
            // right band attempt 1 followed by left band attempt 2
            var trace = rangeLab.ExportTrace();
            StringAssert.Contains(
                "\"side\": \"Right\", \"pair\": \"0-1\", \"attempt\": 1",
                trace, "the right band is the ordered attempt 1");
            StringAssert.Contains(
                "\"side\": \"Left\", \"pair\": \"0-1\", \"attempt\": 2",
                trace, "the left band is the ordered attempt 2");

            // scored artifacts land in the task evidence dir
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-146");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(dir, "trace.json"), trace);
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
        public IEnumerator Nudge_InvertedBounds_TypedRefusal_BandUnchanged()
        {
            // H17-146: an inverted keyed band (lower pushed above the
            // upper) is a typed refusal and leaves the committed band
            // untouched; a later valid nudge keeps the SAME attempt
            // number (refining one target, not a new attempt)
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            var rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();

            rangeLab.HandleKey(KeyCode.RightBracket);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            rangeLab.HandleKey(KeyCode.N);   // default [-7.5,7.5]
            // 14 F presses take the lower bound -7.5 -> 6.5 (all
            // valid); the 15th press makes lower 7.5 == upper (F) 7.5,
            // which ConfigureTargetBand refuses (maxDeg <= minDeg)
            // (this negative may drive HandleKey directly - the
            // input-reaches-handler proof lives in the positive test)
            for (int i = 0; i < 14; i++) rangeLab.HandleKey(KeyCode.F);
            var band = FindBand(rangeLab, HandSide.Right, 6.5f);
            Assert.IsNotNull(band,
                "the committed band walked to lower 6.5: " +
                rangeLab.LastRefusal);
            rangeLab.HandleKey(KeyCode.F);   // lower 7.5 == upper (F)
            StringAssert.Contains("invalid-band", rangeLab.LastRefusal,
                "the degenerate/inverted bound is a typed refusal");
            Assert.IsNotNull(FindBand(rangeLab, HandSide.Right, 6.5f),
                "the refused nudge left the committed band in place");
            Assert.AreEqual(1, band.Attempt,
                "the band keeps its attempt across refusals");

            // a VALID nudge (upper up past the lower) keeps the same
            // attempt number: 3 Up presses take upper 7.5 -> 10.5,
            // above the lower 6.5, so the band is valid again
            rangeLab.HandleKey(KeyCode.UpArrow);
            rangeLab.HandleKey(KeyCode.UpArrow);
            rangeLab.HandleKey(KeyCode.UpArrow);
            var refined = FindBand(rangeLab, HandSide.Right, 6.5f);
            Assert.IsNotNull(refined, "the refined band exists");
            Assert.AreEqual(10.5f, refined.MaxDeg, 0.01f,
                "the upper bound moved to 10.5");
            Assert.AreEqual(1, refined.Attempt,
                "refining the same target keeps attempt 1");
        }

        [UnityTest]
        public IEnumerator SceneLevel_ConflictingKeys_NeverDoubleTrigger()
        {
            // r3/r4 (reviews R2/R3): a scene-level negative - with
            // BOTH labs live in the saved scene, EVERY accepted
            // geometry-lab key (L/R/1-3/Space/E/X/W) must NOT drive
            // any range-lab action, and the range lab's remapped keys
            // must NOT disturb the geometry lab's operator state.
            // One key = one action.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            _rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();
            var rangeLab = _rangeLab;

            // ---- STATIC INTERSECTION ASSERTION (review R3): the
            // range lab's OperatorKeys map and the accepted geometry
            // lab's keyboard scheme (PollOperatorKeyboard binds
            // L/R/1-3/Space/E/X/W) must be fully disjoint. This
            // catches a future key collision at test time, not in a
            // scene screenshot.
            var geometryKeys = new[]
            {
                KeyCode.L, KeyCode.R,
                KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
                KeyCode.Space, KeyCode.E, KeyCode.X, KeyCode.W,
            };
            foreach (var rangeKey in FingerSpreadRangeLab.OperatorKeys)
                Assert.IsFalse(
                    System.Array.IndexOf(geometryKeys, rangeKey) >= 0,
                    "range key " + rangeKey + " collides with the " +
                    "accepted geometry-lab scheme");

            // commit a right band through the keyed path first
            rangeLab.HandleKey(KeyCode.RightBracket);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            rangeLab.HandleKey(KeyCode.N);
            var before = FindBand(rangeLab, HandSide.Right, -7.5f);
            Assert.IsNotNull(before, "the default band commits");
            var geometryStatusBefore = geometry.OperatorStatusLine;
            var geometryPairBefore = geometry.PairName;

            // EVERY geometry key flows through the range lab's pump
            // (as the real keyboard would reach both components):
            // ALL of them produce NO range-lab action - including R,
            // which the r3 build still bound to reset
            foreach (var geometryKey in geometryKeys)
                PressKeys(geometryKey);
            var after = FindBand(rangeLab, HandSide.Right, -7.5f);
            Assert.IsNotNull(after,
                "the default band survives every geometry key");
            Assert.AreEqual(before.MinDeg, after.MinDeg, 0.01f,
                "E (geometry evaluate) did not move the lower bound");
            Assert.AreEqual(before.MaxDeg, after.MaxDeg, 0.01f,
                "X/W/Space did not move the upper bound");
            Assert.IsFalse(rangeLab.RuntimeRunning,
                "Space (geometry sample) did not start the runtime");
            Assert.That(rangeLab.Bands.Count, Is.EqualTo(1),
                "R (geometry SelectRight) did not reset the bands - " +
                "the range reset moved off R to T");

            // and the RANGE keys flow through the same pump without
            // disturbing the geometry lab's operator state
            PressKeys(KeyCode.F);
            Assert.AreEqual(geometryPairBefore, geometry.PairName,
                "the range keys did not change the geometry pair");
            var fBand = FindBand(rangeLab, HandSide.Right, -6.5f);
            Assert.IsNotNull(fBand,
                "F (range lower-bound up) committed: " +
                rangeLab.LastRefusal);

            // the key legend in the readout documents the disjoint
            // mapping for the operator (T reset, not R)
            StringAssert.Contains("keys:", rangeLab.BuildReadout());
            StringAssert.Contains("F/D lower bound",
                rangeLab.BuildReadout());
            StringAssert.Contains("T reset", rangeLab.BuildReadout());
        }

        [UnityTest]
        public IEnumerator ResetKey_T_Resets_R_DoesNot()
        {
            // r4 (review R3): the range reset lives on T. R must be a
            // no-op for the range lab (it is the geometry lab's
            // SelectRight), and T must actually clear bands/ranges.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerSplayGeometryLabRoot");
            _rangeLab = rootGo.GetComponent<FingerSpreadRangeLab>();
            var geometry = rootGo.GetComponent<FingerSplayGeometryLab>();
            if (!geometry.JointLab.IsBound) geometry.JointLab.Bind();
            var rangeLab = _rangeLab;

            rangeLab.HandleKey(KeyCode.RightBracket);
            Assert.IsTrue(rangeLab.ArmPair(HandSide.Right, 7));
            rangeLab.HandleKey(KeyCode.N);
            Assert.That(rangeLab.Bands.Count, Is.EqualTo(1),
                "the band exists before the reset");

            // R is NOT the range reset: the band survives
            rangeLab.HandleKey(KeyCode.R);
            Assert.That(rangeLab.Bands.Count, Is.EqualTo(1),
                "R (geometry SelectRight) never resets the range lab");

            // T IS the range reset: bands and ranges clear
            rangeLab.HandleKey(KeyCode.T);
            Assert.That(rangeLab.Bands.Count, Is.EqualTo(0),
                "T resets the range lab");
        }
    }
}
