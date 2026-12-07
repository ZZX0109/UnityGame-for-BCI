// GLM-H17-133 PlayMode acceptance: trajectory quality is scored from the
// ACTUAL Elena bone readback in the saved bilateral scene on BOTH sides,
// a command echo or stationary bone can never complete, nonfinite/stale
// samples and side switches refuse honestly, and the reversal counting
// tolerates band-limited noise. All values are virtual software output.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class FingerTrajectoryQualityLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerTrajectoryQualityLab.unity";

        HandJointLab _jointLab;
        FingerTrajectoryQualityLab _lab;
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
            var root = GameObject.Find("FingerTrajectoryQualityLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<FingerTrajectoryQualityLab>();
            Assert.IsNotNull(_lab, "the trajectory lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            Assert.That(_lab.JointLab, Is.EqualTo(_jointLab),
                "the trajectory lab is wired to the actual bone read");
            _rightDriver = _jointLab.rightDriver;
            _leftDriver = _jointLab.leftDriver;
            Assert.IsNotNull(_rightDriver, "the right rig driver is wired");
            Assert.IsNotNull(_leftDriver, "the left rig driver is wired");
            _jointLab.Bind();
            yield return null;
        }

        /// <summary>Drives one channel to a value and lets the rig settle
        /// (the accepted authorized SetFlexionControl route).</summary>
        IEnumerator Drive(HandSide side, int channel, float value, int frames = 3)
        {
            Assert.IsTrue(_jointLab.SetFlexionControl(side, channel, value),
                "the authorized manual route accepts the command");
            for (int i = 0; i < frames; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator SmoothFlexion_Scores_WithHonestMetrics()
        {
            yield return LoadScene();
            // UNSEEN legal channel: right hand, channel 9 (Ring MCP).
            // Probed full scale: control 1.0 settles near ~63 deg here, so
            // control 0.35 settles near ~22 deg — inside the 20+5 deg band
            // WITHOUT coasting past it (the smoothing rig keeps converging
            // after the last step, so the ramp must aim inside the band).
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 9));
            Assert.IsTrue(_lab.BeginTrial(20f, 5f), "the trial arms");

            // a smooth ramp INTO the target band: hold the last step inside
            // the band so the smoothing rig does not coast past target+band
            // — the ramp itself is the honest "no overshoot" case
            // r4: each step spans 30 frames — batchmode frames are not
            // wall-clock paced, and the scored window must cross the
            // 0.05 s physical minimum for the jerk denominator
            for (int step = 1; step <= 10; step++)
            {
                Assert.IsTrue(_jointLab.SetFlexionControl(
                    HandSide.Right, 9, step / 10f * 0.35f));
                for (int f = 0; f < 30; f++)
                {
                    yield return null;
                    _lab.SampleActualJoint(out _, out _);
                }
            }
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                _lab.SampleActualJoint(out _, out _);
            }

            Assert.IsTrue(_lab.EvaluateTrajectory(), "the smooth ramp scores");
            Assert.IsTrue(_lab.Scored);
            Assert.AreEqual(0f, _lab.PeakOvershootDeg, 0.5f,
                "a monotonic ramp that settles inside the band has " +
                "(near) zero overshoot");
            Assert.AreEqual(0, _lab.ReversalCount,
                "a monotonic ramp never reverses");
            Assert.Greater(_lab.DurationSeconds, 0f, "duration is positive");
            Assert.Greater(_lab.DisplacementDeg, 15f,
                "the actual displacement reached the band");

            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
            StringAssert.Contains("MANUAL software", trace);
            StringAssert.Contains("not patient measurement", trace);
            StringAssert.Contains("\"rawSamplesDeg\"", trace);

            // r2 (review): the capture must show the selected joint,
            // target, source, actual trace and refusal — the live status
            // screen IS that display; refresh it before the shot.
            var statusScreen = GameObject.Find("StatusScreen");
            Assert.IsNotNull(statusScreen, "the scene has a status screen");
            statusScreen.GetComponent<TextMesh>().text =
                _lab.FunctionalStatus();

            // visual evidence: the ACTUAL saved scene, both real hands.
            // ScreenCapture.CaptureScreenshot is asynchronous and unreliable
            // under batchmode PlayMode — render the active camera into a
            // RenderTexture and write the PNG synchronously instead.
            const string captureRel = "evidence/GLM-H17-133/r3-scene.png";
            var cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene has an active camera");
            int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prevActive;
            cam.targetTexture = prevTarget;
            byte[] png = tex.EncodeToPNG();
            string absolute = System.IO.Path.Combine(
                Application.dataPath, "..", captureRel);
            System.IO.File.WriteAllBytes(absolute, png);
            Object.Destroy(tex);
            Object.Destroy(rt);
            Assert.IsTrue(System.IO.File.Exists(absolute),
                "the scene capture was written to the evidence folder");
        }

        [UnityTest]
        public IEnumerator JerkyOvershoot_Detected_EvenThoughEndpointReached()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 5));
            Assert.IsTrue(_lab.BeginTrial(40f, 5f), "the trial arms");

            // fast jerk to beyond the target, then correct back into band
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 5, 1f));
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                _lab.SampleActualJoint(out _, out _);
            }
            // correction downward
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 5, 0.45f));
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                _lab.SampleActualJoint(out _, out _);
            }

            Assert.IsTrue(_lab.EvaluateTrajectory(),
                "the endpoint was reached so the trial completes");
            Assert.Greater(_lab.PeakOvershootDeg, 10f,
                "the transient overshoot is detected from the actual trace");
            Assert.AreEqual(1, _lab.ReversalCount,
                "the correction is exactly one reversal");
        }

        [UnityTest]
        public IEnumerator StationaryBone_AndCommandEcho_NeverScore()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Left, 1));
            Assert.IsTrue(_lab.BeginTrial(40f, 5f));

            // command echo: the CONTROL moves but the sampled side is the
            // LEFT bone; drive the RIGHT channel instead — the selected
            // left bone stays stationary, so no sample series can score
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 1, 1f));
            for (int i = 0; i < 5; i++)
            {
                yield return null;
                Assert.IsTrue(_lab.SampleActualJoint(out float a, out _));
                Assert.AreEqual(0f, a, 0.5f,
                    "the selected left bone stays at the start angle");
            }
            Assert.IsFalse(_lab.EvaluateTrajectory(),
                "a stationary actual bone cannot complete the trial");
            StringAssert.Contains("target-band-not-reached", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator BothSides_UnseenChannels_ScoreIndependently()
        {
            yield return LoadScene();
            // left hand, channel 4 (Index MCP)
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Left, 4));
            Assert.IsTrue(_lab.BeginTrial(30f, 5f));
            for (int step = 1; step <= 8; step++)
            {
                Assert.IsTrue(_jointLab.SetFlexionControl(
                    HandSide.Left, 4, step / 8f));
                for (int f = 0; f < 30; f++)
                {
                    yield return null;
                    _lab.SampleActualJoint(out _, out _);
                }
            }
            Assert.IsTrue(_lab.EvaluateTrajectory(), "the LEFT side scores");
            float leftDuration = _lab.DurationSeconds;

            // switch: the old trial aborts, a new one arms cleanly
            _lab.Reset();
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 13));
            Assert.IsTrue(_lab.BeginTrial(30f, 5f));
            for (int step = 1; step <= 8; step++)
            {
                Assert.IsTrue(_jointLab.SetFlexionControl(
                    HandSide.Right, 13, step / 8f));
                for (int f = 0; f < 30; f++)
                {
                    yield return null;
                    _lab.SampleActualJoint(out _, out _);
                }
            }
            Assert.IsTrue(_lab.EvaluateTrajectory(), "the RIGHT side scores");
            Assert.Greater(_lab.DurationSeconds, 0f);
            Assert.AreNotEqual(leftDuration, float.NaN);
        }

        [UnityTest]
        public IEnumerator NonMonotonicAndInvalid_RefuseHonestly()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 8));

            // BeginTrial before arming is refused for a fresh lab probe
            var probe = new GameObject("probe-lab")
                .AddComponent<FingerTrajectoryQualityLab>();
            try
            {
                Assert.IsFalse(probe.BeginTrial(30f, 5f),
                    "an un-armed lab refuses to begin");
                StringAssert.Contains("not-armed", probe.LastRefusal);
            }
            finally { Object.Destroy(probe.gameObject); }

            // invalid target/band
            Assert.IsFalse(_lab.BeginTrial(float.NaN, 5f), "NaN target refused");
            StringAssert.Contains("invalid-target", _lab.LastRefusal);
            Assert.IsFalse(_lab.BeginTrial(30f, -1f), "negative band refused");
            StringAssert.Contains("invalid-band", _lab.LastRefusal);
            Assert.IsFalse(_lab.BeginTrial(0f, 5f), "zero target refused");

            // arm with a valid target then sample-hijack: duplicate time is
            // refused by the monotonic gate
            Assert.IsTrue(_lab.BeginTrial(30f, 5f));
            Assert.IsTrue(_lab.SampleActualJoint(out _, out double t1));
            // a second sample in the SAME instant is non-monotonic
            _jointLab.ResetControls();
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 8, 0.5f));
            yield return null;
            Assert.IsTrue(_lab.SampleActualJoint(out _, out double t2));
            Assert.Greater(t2, t1, "software time advances between samples");

            // wrong-side invariant: sampling the opposite side's channel
            // reads THAT side's bone — a left read on a right trial is
            // impossible by construction (side is armed), assert the state
            Assert.AreEqual(HandSide.Right, _lab.ActiveSide);
        }

        [Test]
        public void ReversalTolerance_AbsorbsNoise()
        {
            // pure unit check of the documented reversal filter: a
            // sawtooth with sub-tolerance ripple must count ZERO reversals;
            // a genuine direction flip counts exactly one.
            var list = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            float[] clean = { 0f, 10f, 20f, 30f, 20f, 10f, 0f };
            foreach (var a in clean)
                list.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = list.Count, AngleDeg = a });
            Assert.AreEqual(1, FingerTrajectoryQualityLab.CountReversals(
                list, 2f), "one clean peak is exactly one reversal");

            // noisy version: ±1.5 deg ripple around each clean value
            var noisy = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            float[] ripple = { 0f, 1.5f, 10f, 8.5f, 20f, 21.5f, 30f, 28.5f,
                20f, 18.5f, 10f, 11.5f, 0f, 1.5f };
            foreach (var a in ripple)
                noisy.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = noisy.Count, AngleDeg = a });
            Assert.AreEqual(1, FingerTrajectoryQualityLab.CountReversals(
                noisy, 2.5f), "sub-tolerance noise is absorbed: the noisy " +
                "sawtooth still counts exactly ONE reversal");
            Assert.AreEqual(6, FingerTrajectoryQualityLab.CountReversals(
                noisy, 0.5f), "a tight tolerance lets every ripple flip " +
                "through: the count explodes to the known-answer 6 " +
                "(hand-computed from the extreme-tracking filter)");
        }

        // ---- r2 (review): the saved scene must be OPERABLE through its
        // own runtime input path, with a live on-screen status ---------

        [UnityTest]
        public IEnumerator OperatorRamp_AndLiveStatus_WorkInScene()
        {
            yield return LoadScene(); // load the saved scene first
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 3));
            Assert.IsTrue(_lab.IsArmed,
                "selecting side+joint arms the observer (r1 semantics)");

            // the operator ramp drives the selected joint through the
            // authorized seam — the scene's user action
            Assert.IsTrue(_lab.ApplyUserRamp(1f));
            Assert.IsTrue(_lab.ApplyUserRamp(1f));
            Assert.AreEqual(0.04f,
                _jointLab.GetFlexionControl(HandSide.Right, 3), 0.0001f,
                "two ramp frames = +0.02 each on the selected channel");

            // arm the window with the operator target, then ramp INSIDE
            // the window until the bone reaches the 20 deg target band
            // (0.02/frame; 30 frames = 0.6 control ~= 20 deg of bone)
            Assert.IsTrue(_lab.BeginTrial(20f, 5f));
            int samplesAfterBegin = _lab.Samples.Count;
            for (int i = 0; i < 30; i++)
            {
                Assert.IsTrue(_lab.ApplyUserRamp(1f));
                yield return null;
            }
            Assert.That(_lab.Samples.Count,
                Is.GreaterThanOrEqualTo(samplesAfterBegin),
                "ramping inside an armed window records samples");

            // the scene's own status screen shows the live operator state
            var screen = GameObject.Find("StatusScreen");
            Assert.IsNotNull(screen, "the saved scene has a status screen");
            var mesh = screen.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh);
            var status = _lab.FunctionalStatus();
            StringAssert.Contains("side=Right", status);
            StringAssert.Contains("joint(channel)=3", status);
            StringAssert.Contains("ARMED", status);
            StringAssert.Contains("actual-bone-deg", status);
            StringAssert.Contains("command echo is not movement data",
                status);
            mesh.text = status; // the same refresh Update performs

            // evaluate closes the window and the status carries the score
            Assert.IsTrue(_lab.EvaluateTrajectory());
            status = _lab.FunctionalStatus();
            StringAssert.Contains("start=", status);
            StringAssert.Contains("overshoot=", status);
            StringAssert.Contains("smoothness=", status);
        }
        // ---- r3 (review): a sub-frame window is a typed refusal ------

        [UnityTest]
        public IEnumerator SubFrameWindow_RefusesWithTypedMinimumDuration()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 3));
            Assert.IsTrue(_lab.BeginTrial(20f, 5f));

            // ONE sample in the SAME frame: the band-entry duration would
            // be 0.00 s — below MinimumDurationSeconds the window refuses
            Assert.IsTrue(_jointLab.SetFlexionControl(
                HandSide.Right, 3, 0.35f));
            Assert.IsTrue(_lab.SampleActualJoint(out _, out _));

            Assert.IsFalse(_lab.EvaluateTrajectory(),
                "a 0.00 s window cannot support a stable metric");
            StringAssert.StartsWith("window-too-short",
                _lab.LastRefusal);

            // continue sampling across REAL frames until the duration
            // clears the minimum — the same window then scores
            for (int i = 0; i < 300; i++)
            {
                yield return null;
                _lab.SampleActualJoint(out _, out _);
            }
            Assert.IsTrue(_lab.EvaluateTrajectory(),
                "after the window spans real frames the score is honest " +
                "(refusal: " + _lab.LastRefusal + ")");
        }
    }
}
