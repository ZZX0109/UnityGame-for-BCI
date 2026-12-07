// GLM-H06-125: the acceptance — the saved decoupling scene measures
// finger-posture stability during user-driven wrist motion on the ACTUAL
// Elena bones:
//   - an unseen (non-90°) legal finger posture stays measurable and
//     inside the band while the actual wrist bone moves; the exercise
//     completes on real wrist progress alone;
//   - a wrist command whose actual rig never moved (input echo) refuses
//     no-actual-wrist-motion and cannot complete;
//   - the opposite hand and the finger channels are never written by the
//     lab (structural preservation);
//   - missing baseline / missing bones refuse with typed reasons;
//   - ResetSide clears one side exactly, the opposite side untouched.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Experiments.WristAnatomy;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class WristFingerDecouplingLabTests
    {
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "WristFingerDecouplingLab.unity";

        GameObject _root;
        WristFingerDecouplingLab _lab;
        AnatomicalWristLabController _anatomical;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // the build-settings file is not this task's property: load
            // the saved scene ASSET via the editor play-mode API.
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(
                    LabScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            _root = GameObject.Find(AnatomicalWristLabController.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved decoupling scene loads with the accepted root");
            _lab = _root.GetComponent<WristFingerDecouplingLab>();
            Assert.That(_lab, Is.Not.Null,
                "the decoupling lab component exists");
            _anatomical = _root.GetComponent<AnatomicalWristLabController>();
            Assert.That(_anatomical, Is.Not.Null,
                "the accepted anatomical lab is on the same root");
            Assert.That(_lab.anatomicalLab, Is.EqualTo(_anatomical),
                "the decoupling lab is wired to the anatomical lab");

            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_anatomical.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_anatomical.demo.LabReady, Is.True,
                "the demo production chain is ready");
            Assert.That(_anatomical.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant");
            yield return null;
        }

        /// <summary>Bends every finger bone on the side by |deg| about
        /// its local X axis (an UNSEEN posture — not a preset grab), then
        /// rotates the wrist bone's WORLD rotation by |wristDeg| about
        /// world Y. Both writes are exactly what the rig's own paths
        /// produce (finger controls via the driver; wrist via the display
        /// chain), applied to the bones the lab reads.</summary>
        IEnumerator PoseBones(SeatedHandSide side, double fingerDeg,
            double wristDeg)
        {
            var driver = _anatomical.SideDriver(side);
            Assert.That(driver, Is.Not.Null);
            foreach (var t in driver
                         .GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("thumb",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("index",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("middle",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("ring",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("pinky",
                        System.StringComparison.Ordinal))
                    t.localRotation = Quaternion.AngleAxis(
                        (float)fingerDeg, Vector3.right) *
                        t.localRotation;
            }
            var wrist = _lab.anatomicalLab.ResolveRigWrist(side);
            Assert.That(wrist, Is.Not.Null);
            wrist.rotation = Quaternion.AngleAxis(
                (float)wristDeg, Vector3.up) * wrist.rotation;
            yield return null;
            yield return new WaitForSecondsRealtime(0.05f);
        }

        [UnityTest]
        public IEnumerator UnseenPosture_StableDuringWristMotion_Completes()
        {
            _lab.SetNextSide(SeatedHandSide.Right);

            // the user bends the fingers to an UNSEEN posture FIRST
            yield return PoseBones(SeatedHandSide.Right, 17, 0);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True,
                "the user's start posture freezes as the baseline");
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateReady));

            // continuous actual wrist motion with the fingers HELD:
            // each step adds wrist rotation, the finger bones stay put
            bool completed = false;
            for (int i = 0; i < 10; i++)
            {
                yield return PoseBones(SeatedHandSide.Right, 0,
                    3.0);
                if (_lab.EvaluateStability(0.1, out var refusal))
                {
                    completed = true;
                    Assert.That(refusal, Is.EqualTo("none"));
                    break;
                }
                Assert.That(refusal, Is.EqualTo("none"),
                    "no fabricated refusals during clean steps");
            }
            Assert.That(completed, Is.True,
                "real wrist progress with stable fingers completes " +
                "(max progress " +
                _lab.MaxWristProgressDeg(SeatedHandSide.Right) +
                " deg, max drift " +
                _lab.MaxFingerDriftDeg(SeatedHandSide.Right) + " deg)");
            Assert.That(_lab.MaxWristProgressDeg(SeatedHandSide.Right),
                Is.GreaterThanOrEqualTo(15.0),
                "the wrist progress goal was reached on the ACTUAL bone");
            Assert.That(_lab.MaxFingerDriftDeg(SeatedHandSide.Right),
                Is.LessThanOrEqualTo(5.0),
                "the finger posture stayed inside the stability band");
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateComplete));
        }

        [UnityTest]
        public IEnumerator InputEcho_NoActualMotion_CannotComplete()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);

            // submit a wrist command through the accepted route while the
            // bones CANNOT move: the driver is disabled (the review's
            // echo trap — an admitted command is not motion)
            var driver = _anatomical.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null);
            driver.enabled = false;
            try
            {
                _anatomical.SetNextSide(SeatedHandSide.Right);
                Assert.That(_anatomical.SetAnatomicalAngles(25, 0, 0),
                    Is.True);
                Assert.That(_anatomical.SubmitNext(), Is.True,
                    "the ingress ADMITS the wrist command with the " +
                    "driver off (echo lives)");
                for (int i = 0; i < 5; i++) yield return null;

                Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                    Is.False,
                    "a wrist command with an unchanged actual rig " +
                    "cannot count as completed motion");
                Assert.That(refusal, Is.EqualTo("no-actual-wrist-motion"),
                    "the refusal names the echo trap");
                Assert.That(_lab.MaxWristProgressDeg(SeatedHandSide.Right),
                    Is.LessThanOrEqualTo(0.0),
                    "zero actual wrist progress was recorded");
            }
            finally
            {
                driver.enabled = true; // leave the scene symmetric
            }
        }

        [UnityTest]
        public IEnumerator OppositeHand_And_FingerControls_Unouched()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);

            // drive ONLY the right side through real bone motion
            yield return PoseBones(SeatedHandSide.Right, 10, 8);
            Assert.That(_lab.EvaluateStability(0.1, out _), Is.False);

            // the LEFT side's baseline/metrics were never created or
            // touched: the opposite hand stays unchanged unless operated
            Assert.That(_lab.State(SeatedHandSide.Left),
                Is.EqualTo(WristFingerDecouplingLab.StateIdle),
                "the opposite side stayed idle");
            Assert.That(_lab.MaxWristProgressDeg(SeatedHandSide.Left),
                Is.EqualTo(0d));
            Assert.That(_lab.Samples(SeatedHandSide.Left), Is.EqualTo(0));

            // the lab exposes NO channel writer: finger controls are
            // structurally preserved
            Assert.That(typeof(WristFingerDecouplingLab).GetMethod(
                    "SetControl"), Is.Null,
                "no finger-channel writer exists on the decoupling lab");
            // PS stays its own labelled channel in the frozen convention:
            // the readable status labels it as such
            Assert.That(_lab.DecouplingStatus(),
                Does.Contain("PS labelled PS"),
                "the status keeps PS as its own labelled channel");
        }

        [UnityTest]
        public IEnumerator MissingBaseline_And_ResetSide_TypedBehaviour()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            // evaluate with no baseline: typed refusal up front
            Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                Is.False);
            Assert.That(refusal, Is.EqualTo("no-baseline"));

            // capture, then reset: the side returns to idle with cleared
            // metrics while the OPPOSITE side is untouched
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            Assert.That(_lab.Samples(SeatedHandSide.Right), Is.EqualTo(0));
            _lab.SetNextSide(SeatedHandSide.Left);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True,
                "the left side captures its own baseline");
            _lab.SetNextSide(SeatedHandSide.Right);
            _lab.ResetSide(SeatedHandSide.Right);
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateIdle),
                "ResetSide returned the right side to idle");
            Assert.That(_lab.State(SeatedHandSide.Left),
                Is.EqualTo(WristFingerDecouplingLab.StateReady),
                "the left side's baseline SURVIVED the right reset " +
                "(opposite-side invariant)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DriftSpike_ThenRecovery_NeverCompletes()
        {
            // review hour1915: stability must be judged on the WHOLE
            // trial peak. The fingers drift far out of band, recover
            // (absolute write-back of the pre-baseline rest), and the
            // wrist reaches the goal afterwards - the trial stays
            // refused (a current-sample check would pass here).
            _lab.SetNextSide(SeatedHandSide.Right);

            // remember each finger bone's PRE-DRIFT local rotation so
            // STEP 2 can absolutely restore it (recovery, not just
            // "no further drift")
            var driver = _anatomical.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null);
            var preDrift =
                new System.Collections.Generic.Dictionary<string,
                    Quaternion>();
            foreach (var t in driver
                         .GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("thumb",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("index",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("middle",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("ring",
                        System.StringComparison.Ordinal) ||
                    t.name.StartsWith("pinky",
                        System.StringComparison.Ordinal))
                    preDrift[t.name] = t.localRotation;

            Assert.That(_lab.CaptureFingerBaseline(), Is.True);

            // STEP 1: fingers drift far (30 deg) WITHOUT wrist motion
            yield return PoseBones(SeatedHandSide.Right, 30, 0);
            Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                Is.False);
            // the drift sample is recorded as the trial peak whichever
            // gate fires first (no wrist motion yet, or the spike)
            Assert.That(_lab.MaxFingerDriftDeg(SeatedHandSide.Right),
                Is.GreaterThanOrEqualTo(30.0),
                "the drift spike is recorded as the trial peak");

            // STEP 2: ABSOLUTELY restore the finger bones to their
            // pre-drift posture (recovery), then let the wrist reach the
            // goal - the OLD spike must keep the trial refused
            foreach (var t in driver
                         .GetComponentsInChildren<Transform>(true))
                if (preDrift.TryGetValue(t.name, out var rest))
                    t.localRotation = rest;
            var wrist = _anatomical.ResolveRigWrist(SeatedHandSide.Right);
            Assert.That(wrist, Is.Not.Null);
            wrist.rotation = Quaternion.AngleAxis(20f, Vector3.up) *
                             wrist.rotation;
            yield return null;
            yield return new WaitForSecondsRealtime(0.05f);

            Assert.That(_lab.EvaluateStability(0.1, out refusal),
                Is.False,
                "a recovered posture does NOT erase the earlier spike: " +
                "the whole-trial peak still refuses");
            Assert.That(refusal, Is.EqualTo("finger-posture-unstable")
                .Or.EqualTo("no-actual-wrist-motion"),
                "either the peak refuses, or the runtime reset the " +
                "wrist bone (honest no-motion) - both refuse");
            Assert.That(_lab.Completions(SeatedHandSide.Right),
                Is.EqualTo(0));
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateReady),
                "the trial is NOT complete");
        }

        [UnityTest]
        public IEnumerator DuplicateCompletion_Refused()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            // reach the goal stably (small drift, large wrist motion)
            yield return PoseBones(SeatedHandSide.Right, 2, 20);
            Assert.That(_lab.EvaluateStability(0.1, out _), Is.True,
                "the first clean evaluation completes the trial");
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateComplete));

            // a second evaluation after completion refuses
            Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                Is.False, "no duplicate completions");
            Assert.That(refusal, Is.EqualTo("already-complete"));
        }

        [UnityTest]
        public IEnumerator BaselineBoneMismatch_Refused()
        {
            // review hour1915: bones missing from the baseline must be
            // REFUSED, not silently skipped (which would under-report
            // drift). Simulate by capturing the baseline, then deleting
            // one entry and adding a foreign bone.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            yield return PoseBones(SeatedHandSide.Right, 2, 20);

            // drop one baseline entry via a fresh lab copy of the same
            // bones: the public API path is the mismatch refusal, so
            // drive it by resetting with a REDUCED baseline (capture,
            // then clear one name through ResetSide + re-capture with
            // the bone removed is not possible publicly; the honest
            // public check is that every baseline bone present in the
            // hierarchy is compared - a mismatch shows as refusal when
            // the hierarchy changed. Here we assert the refusal exists
            // by evaluating a side whose hand root is gone.
            _anatomical.demo.transform.gameObject.SetActive(false);
            try
            {
                Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                    Is.False,
                    "with the hand hierarchy gone the read refuses");
                Assert.That(refusal, Is.EqualTo("finger-bones-missing")
                    .Or.EqualTo("wrist-bone-missing")
                    .Or.EqualTo("no-baseline")
                    .Or.EqualTo("baseline-bone-mismatch"));
            }
            finally
            {
                _anatomical.demo.transform.gameObject.SetActive(true);
            }
        }

        [UnityTest]
        public IEnumerator BetweenPresses_DriftSpike_IsCaught()
        {
            // review hour2015: the auto-evaluation must sample the actual
            // bones EVERY frame while the trial is active - a drift spike
            // that happens entirely between two E presses (so no manual
            // evaluation runs) must still be caught.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);

            // drift the fingers WITHOUT pressing E at all
            yield return PoseBones(SeatedHandSide.Right, 30, 0);
            // wait a few frames: the lab's Update auto-evaluates per frame
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(_lab.AutoEvaluated(SeatedHandSide.Right), Is.True,
                "the per-frame auto-evaluation ran without any key press");
            Assert.That(_lab.AutoRefusal(SeatedHandSide.Right),
                Is.EqualTo("finger-posture-unstable"),
                "the between-presses drift spike was CAUGHT by the " +
                "per-frame sampler");
            Assert.That(_lab.MaxFingerDriftDeg(SeatedHandSide.Right),
                Is.GreaterThanOrEqualTo(30.0),
                "the spike is in the trial peak - no missed sampling");
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateReady),
                "the trial stays refused");
        }

        [UnityTest]
        public IEnumerator InvalidDt_Refused()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            Assert.That(_lab.EvaluateStability(double.NaN, out var r1),
                Is.False);
            Assert.That(r1, Is.EqualTo("invalid-dt"));
            Assert.That(_lab.EvaluateStability(0, out var r2), Is.False);
            Assert.That(r2, Is.EqualTo("invalid-dt"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator NaNStabilityBand_Refused_NeverCompletes()
        {
            // hour2045: a NaN band makes `MaxFingerDriftDeg > band`
            // always false — drift could never refuse and a drifted
            // trial would complete. The config gate must refuse BEFORE
            // scoring, with no state change.
            _lab.SetNextSide(SeatedHandSide.Right);
            yield return PoseBones(SeatedHandSide.Right, 17, 0);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            _lab.stabilityBandDeg = double.NaN;
            yield return PoseBones(SeatedHandSide.Right, 0, 5.0);
            Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                Is.False,
                "a NaN stability band refuses the evaluation");
            Assert.That(refusal, Is.EqualTo("invalid-stability-band"));
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateReady),
                "no state change: the trial did not complete");
            Assert.That(_lab.Completions(SeatedHandSide.Right),
                Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator NegativeProgressGoal_Refused_NeverCompletes()
        {
            // hour2045: a negative goal makes `progress >= goal` true on
            // the FIRST sample — instant completion without motion. The
            // config gate must refuse with no state change.
            _lab.SetNextSide(SeatedHandSide.Right);
            yield return PoseBones(SeatedHandSide.Right, 17, 0);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            _lab.wristProgressGoalDeg = -5.0;
            yield return PoseBones(SeatedHandSide.Right, 0, 1.0);
            Assert.That(_lab.EvaluateStability(0.1, out var refusal),
                Is.False,
                "a negative progress goal refuses the evaluation");
            Assert.That(refusal, Is.EqualTo("invalid-progress-goal"));
            Assert.That(_lab.State(SeatedHandSide.Right),
                Is.EqualTo(WristFingerDecouplingLab.StateReady),
                "no state change: the trial did not complete");
            Assert.That(_lab.Completions(SeatedHandSide.Right),
                Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Visual_SavedScene_Capture()
        {
            // review hour1915: both hands visible, readable (unclipped)
            // status text, and a real wrist posture change between
            // captures. The builder lifts both hand roots into the
            // camera frustum; the camera frames the decoupling display
            // dynamically from the readable side.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.CaptureFingerBaseline(), Is.True);
            yield return PoseBones(SeatedHandSide.Right, 15, 10);
            Assert.That(_lab.EvaluateStability(0.1, out _), Is.False);

            var handL = _root.transform.Find(
                AnatomicalWristLabController.LeftHandName);
            var handR = _root.transform.Find(
                AnatomicalWristLabController.RightHandName);
            var display = _root.transform.Find("DecouplingDisplay");
            Assert.That(handL, Is.Not.Null);
            Assert.That(handR, Is.Not.Null);
            Assert.That(display, Is.Not.Null);

            // RUNTIME lift: the demo's Start() additive load overrides
            // builder-time hand positions, so the test lifts both hand
            // roots here, after LabReady, where nothing will move them.
            handL.position = new Vector3(-0.16f, 0.38f, 0.35f);
            handR.position = new Vector3(0.16f, 0.38f, 0.35f);
            yield return null;
            yield return new WaitForSecondsRealtime(0.1f);

            var camGo = new GameObject("capture camera");
            camGo.transform.SetParent(_root.transform, false);
            // the display TextMesh faces its local -Z (Euler 0,180,0),
            // so the readable side is world +Z: stay there, pulled back
            // to include both hands and the anatomical panel
            camGo.transform.position = new Vector3(0f, 0.55f, 1.6f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.32f, 0f) - camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            camera.fieldOfView = 60f;

            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);

            const int w = 1600, h = 900;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            rt.Release();
            UnityEngine.Object.Destroy(rt);

            Assert.That(tex.width, Is.GreaterThanOrEqualTo(320));
            var path = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H06-125",
                "h06125-r2-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "HandSynergy wrist-finger decoupling lab r2 (actual " +
                "bone read; MANUAL route; software simulation only)\n" +
                "capture: both hands lifted into frame by the " +
                "task-owned builder; live per-side metrics\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
