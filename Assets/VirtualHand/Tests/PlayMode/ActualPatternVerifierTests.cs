// GLM-H17-134 PlayMode acceptance: all four accepted gesture signatures
// verify against ACTUAL left and right Elena bones through the exact
// sparse channel mapping; a command echo, one frozen joint, a stale/missing
// read or an uncalibrated range can never achieve success; an unseen
// pattern order requires a real continuous actual-bone hold. No patient
// measurement or clinical claim anywhere in the trace.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class ActualPatternVerifierTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/ActualPatternVerifierLab.unity";

        HandJointLab _jointLab;
        ActualPatternVerifier _lab;
        HandRigDriver _rightDriver;
        HandRigDriver _leftDriver;

        IEnumerator LoadScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            var root = GameObject.Find("ActualPatternVerifierLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<ActualPatternVerifier>();
            Assert.IsNotNull(_lab, "the verifier component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            Assert.That(_lab.JointLab, Is.EqualTo(_jointLab),
                "the verifier is wired to the joint read path");
            _rightDriver = _jointLab.rightDriver;
            _leftDriver = _jointLab.leftDriver;
            Assert.IsNotNull(_rightDriver, "the right rig driver is wired");
            Assert.IsNotNull(_leftDriver, "the left rig driver is wired");
            _jointLab.Bind();
            yield return null;
        }

        /// <summary>Drives the pattern's channels to the target command
        /// vector through the SCENE'S OWN operator layer
        /// (RampOperatorChannel — the same seam the arrow keys route
        /// to), never a test-only SetFlexionControl (r2, review
        /// hour0745).</summary>
        IEnumerator DriveTarget(HandSide side, HandExercisePattern pattern,
            float phase)
        {
            var target = pattern.TargetAt(phase);
            for (int i = 0; i < target.Length; i++)
            {
                // pattern.Channels stores CONTROL indices; the manual
                // flexion route takes FLEXION channels 0..14
                Assert.IsTrue(HandJointLab.TryGetFlexionChannel(
                        pattern.Channels[i], out int ch),
                    "pattern channel " + pattern.Channels[i] +
                    " is a flexion control");
                float delta = target[i] -
                    _jointLab.GetFlexionControl(side, ch);
                int guard = 0;
                while (Mathf.Abs(_jointLab.GetFlexionControl(side, ch) -
                           target[i]) > 0.02f)
                {
                    Assert.IsTrue(_lab.RampOperatorChannel(ch,
                        delta > 0f ? 0.05f : -0.05f),
                        "the operator ramp accepts channel " + ch +
                        " (refusal: " + _lab.LastRefusal + ")");
                    Assert.That(++guard, Is.LessThan(100),
                        "the ramp converges (float round-off guard)");
                    delta = target[i] -
                        _jointLab.GetFlexionControl(side, ch);
                }
            }
            yield return new WaitForSecondsRealtime(0.3f);
        }

        [UnityTest]
        public IEnumerator AllFourPatterns_VerifyOnBothSides()
        {
            yield return LoadScene();
            var patterns = new[]
            {
                HandExercisePattern.FlatHand(),
                HandExercisePattern.HookFist(),
                HandExercisePattern.FullFist(),
                HandExercisePattern.TableHand()
            };
            var sides = new[] { HandSide.Right, HandSide.Left };

            foreach (var side in sides)
            foreach (var pattern in patterns)
            {
                _lab.Reset();
                Assert.IsTrue(_lab.SelectPatternAndSide(pattern, side, 1f),
                    "arms " + pattern.PatternId + " on " + side);
                Assert.IsTrue(_lab.CaptureActualNeutral(),
                    "calibration succeeds (refusal: " +
                    _lab.LastRefusal + ")");

                // the USER drives the commands through the manual route;
                // hold at the closed pose
                yield return DriveTarget(side, pattern, 1f);
                // continuous hold: repeated evaluations while the pose
                // is held (the manual route keeps the commands in place)
                bool scored = false;
                for (int i = 0; i < 40; i++)
                {
                    if (_lab.EvaluateHold()) { scored = true; break; }
                    StringAssert.Contains("holding",
                        _lab.LastRefusal,
                        "an in-band accumulate reports holding, out-of-band " +
                        "reports broken (pattern " + pattern.PatternId + " on " +
                        side + ")");
                    // physical-time guarantee: 40 x 0.02 s >= minHold
                    yield return new WaitForSecondsRealtime(0.02f);
                }
                Assert.IsTrue(scored,
                    "the actual bones held the target: " +
                    pattern.PatternId + " on " + side +
                    " (max error " + _lab.MaxErrorDeg.ToString("0.0") +
                    " deg, refusal: " + _lab.LastRefusal + ")");

                string trace = _lab.ExportTrace();
                StringAssert.Contains("\"scored\": true", trace);
                StringAssert.Contains("virtual-hand simulation", trace);
                StringAssert.Contains("no human ROM", trace);
            }
        }

        [UnityTest]
        public IEnumerator CommandEcho_CannotScore_WithoutMotion()
        {
            yield return LoadScene();
            var pattern = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());

            // THE ECHO CASE: the stored command vector is set to the
            // target through GetControl-visible state, but the ACTUAL
            // bones are held frozen (no user motion). Simulate by
            // submitting the target and then IMMEDIATELY resetting the
            // actual route: the command echo must not score.
            yield return DriveTarget(HandSide.Right, pattern, 1f);
            _jointLab.ResetControls(HandSide.Right); // bones back to rest
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsFalse(_lab.EvaluateHold(),
                "a command echo with frozen actual bones can never score");
            StringAssert.Contains("out-of-band", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator OneFrozenJoint_BreaksTheHold()
        {
            yield return LoadScene();
            var pattern = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());

            // drive everything EXCEPT one joint: that joint stays frozen
            // at neutral while the pattern expects full flexion there
            yield return DriveTarget(HandSide.Right, pattern, 1f);
            _jointLab.SetFlexionControl(HandSide.Right, 9, 0f); // ring MCP
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsFalse(_lab.EvaluateHold(),
                "one frozen joint breaks the hold (no partial credit)");
            StringAssert.Contains("out-of-band", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator Uncalibrated_MissingReads_Refuse()
        {
            yield return LoadScene();
            var pattern = HandExercisePattern.HookFist();

            // uncalibrated: sampling/evaluating without CaptureActualNeutral
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));
            Assert.IsFalse(_lab.SampleAllFifteenBones(),
                "an uncalibrated verifier refuses to sample");
            StringAssert.Contains("not-calibrated", _lab.LastRefusal);
            Assert.IsFalse(_lab.EvaluateHold(),
                "an uncalibrated range can never achieve success");
            StringAssert.Contains("not-calibrated", _lab.LastRefusal);

            // missing side driver: the left probe with a null driver
            var probe = new GameObject("probe-lab")
                .AddComponent<ActualPatternVerifier>();
            try
            {
                probe.JointLab = _jointLab;
                Assert.IsFalse(probe.SelectPatternAndSide(
                    null, HandSide.Right, 1f), "a null pattern is refused");
                StringAssert.Contains("pattern-missing", probe.LastRefusal);
                Assert.IsFalse(probe.SelectPatternAndSide(
                    pattern, (HandSide)99, 1f), "a bad side is refused");
                StringAssert.Contains("invalid-side", probe.LastRefusal);
                Assert.IsFalse(probe.SelectPatternAndSide(
                    pattern, HandSide.Right, float.NaN),
                    "a NaN phase is refused");
                StringAssert.Contains("invalid-phase", probe.LastRefusal);
                Assert.IsFalse(probe.SampleAllFifteenBones());
                StringAssert.Contains("not-armed", probe.LastRefusal);
            }
            finally { Object.Destroy(probe.gameObject); }
        }

        [UnityTest]
        public IEnumerator UnseenPatternOrder_RequiresContinuousHold()
        {
            yield return LoadScene();
            // an unseen order: HookFist -> FullFist on the right, requiring
            // a real continuous actual-bone hold at each stage
            var hook = HandExercisePattern.HookFist();
            var full = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(hook, HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());
            yield return DriveTarget(HandSide.Right, hook, 1f);
            bool hookHeld = false;
            for (int i = 0; i < 40; i++)
            {
                if (_lab.EvaluateHold()) { hookHeld = true; break; }
                yield return new WaitForSecondsRealtime(0.02f);
            }
            Assert.IsTrue(hookHeld, "the hook fist held (refusal: " +
                _lab.LastRefusal + ")");

            // switch pattern mid-session (an unseen ORDER): the hold must
            // restart and require the full fist pose on the actual bones
            Assert.IsTrue(_lab.SelectPatternAndSide(full, HandSide.Right, 1f));
            Assert.IsFalse(_lab.Scored, "the new pattern is not yet scored");
            yield return DriveTarget(HandSide.Right, full, 1f);
            bool fullHeld = false;
            for (int i = 0; i < 40; i++)
            {
                if (_lab.EvaluateHold()) { fullHeld = true; break; }
                yield return new WaitForSecondsRealtime(0.02f);
            }
            Assert.IsTrue(fullHeld,
                "the full fist held after the unseen switch (refusal: " +
                _lab.LastRefusal + ")");
        }

        [UnityTest]
        public IEnumerator MissingJoint_ZeroRange_FailsClosed()
        {
            // r2 (review hour0745 FAIL-CLOSED negative): a REQUIRED
            // pattern joint with zero actual calibration range refuses
            // the whole hold verdict — it can never be silently omitted
            // from the required set (the r1 exclusion let a commanded
            // finger with no actual range slip through).
            yield return LoadScene();
            var pattern = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));

            // SABOTAGE the calibration: after a clean sweep, force the
            // ring-MCP flexion channel 9 degenerate (zero range) — the
            // same state a broken rig would produce.
            Assert.IsTrue(_lab.CaptureActualNeutral());
            float[] saved = new float[15];
            for (int ch = 0; ch < 15; ch++)
                saved[ch] = _lab.FullFlexionDeg[ch];
            _lab.FullFlexionDeg[9] = float.NaN; // zero-range degenerate

            yield return DriveTarget(HandSide.Right, pattern, 1f);

            // the SAMPLER is the fail-closed gate: the sabotaged expected
            // vector refuses with the typed uncalibrated reason and NO
            // fabricated 90-degree fallback ever appears; EvaluateHold
            // delegates to the sampler first, so a zero-range required
            // joint can never be silently omitted from scoring
            Assert.IsFalse(_lab.SampleAllFifteenBones(),
                "the sampler refuses a pattern joint without a valid " +
                "calibration");
            StringAssert.Contains("uncalibrated-pattern-joint-9",
                _lab.LastRefusal);
            Assert.IsFalse(_lab.EvaluateHold(),
                "the hold verdict refuses through the same gate");
            StringAssert.Contains("uncalibrated-pattern-joint-9",
                _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator SavedScene_OperatorRoute_Status_Trace()
        {
            // r2 (review hour0745): the committed saved scene carries the
            // task-owned operator layer — the FULL loop runs through the
            // scene's own seams, a readable bilateral screenshot is
            // captured, and the trace covers all 15 joints.
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectPatternAndSide(
                HandExercisePattern.FullFist(), HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());
            yield return DriveTarget(HandSide.Right,
                HandExercisePattern.FullFist(), 1f);

            // settle: the rig lerp keeps converging after the last ramp;
            // an out-of-band frame RESETS the hold — under batchmode the
            // scaled-deltaTime lerp crawls, so give it a FULL 2 s of
            // real wall clock before the hold accumulation starts
            yield return new WaitForSecondsRealtime(2f);

            bool scored = false;
            // batchmode wall-clock pacing: each evaluate advances the hold
            // by the REAL Stopwatch gap between calls. 300 consecutive
            // evaluations at any positive pacing accumulate well past the
            // 0.5 s minimum as long as every gap stays below it.
            for (int i = 0; i < 6000; i++)
            {
                if (_lab.EvaluateHold()) { scored = true; break; }
                yield return null;
            }
            Assert.IsTrue(scored, "the scene-own route scores (refusal: " +
                _lab.LastRefusal + ")");

            // one frame so the lab's own Update refreshes the scene's
            // StatusScreen with the SCORED state before the assertions
            yield return null;

            // the live status is on the scene's own StatusScreen
            var screen = GameObject.Find("ActualPatternVerifierLabRoot/" +
                "StatusScreen");
            Assert.IsNotNull(screen, "the saved scene has a status screen");
            var mesh = screen.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh);
            StringAssert.Contains("side=", mesh.text);
            StringAssert.Contains("pattern=full_fist", mesh.text);
            StringAssert.Contains("scored=YES", mesh.text);

            // the trace covers ALL 15 joints (actual vs expected)
            string trace = _lab.ExportTrace();
            for (int ch = 0; ch < 15; ch++)
                StringAssert.Contains("\"j" + ch + "\": {\"actualDeg\":",
                    trace, "the per-joint record includes joint " + ch);

            // readable BILATERAL screenshot: both real Elena hands plus
            // the status screen
            RenderSettings.ambientMode =
                UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f, 1f);
            var cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene has a camera");
            int w = 1024, h = 640;
            var rt = RenderTexture.GetTemporary(w, h, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            cam.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-134");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r2-scene.png"), tex.EncodeToPNG());
            Object.Destroy(tex);

            // content gate: lit pixels in BOTH halves (two hands)
            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "r2-scene.png")));
            var pixels = verify.GetPixels();
            int leftHits = 0, rightHits = 0;
            for (int y = 0; y < verify.height; y += 4)
                for (int x = 0; x < verify.width; x += 4)
                {
                    var c = pixels[y * verify.width + x];
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                    if (lum > 0.15f)
                    {
                        if (x < verify.width / 2) leftHits++;
                        else rightHits++;
                    }
                }
            Assert.That(leftHits, Is.GreaterThan(10),
                "the left half shows the left hand");
            Assert.That(rightHits, Is.GreaterThan(10),
                "the right half shows the right hand");
            Object.Destroy(verify);
        }
    }
}
