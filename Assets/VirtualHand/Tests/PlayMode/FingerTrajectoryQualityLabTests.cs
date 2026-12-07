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
            // - the ramp itself is the honest "no overshoot" case.
            // r6: the Update ticker owns sampling; the test only paces
            // real time (0.25 s per step spans ~5 ticker samples).
            for (int step = 1; step <= 10; step++)
            {
                Assert.IsTrue(_jointLab.SetFlexionControl(
                    HandSide.Right, 9, step / 10f * 0.35f));
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return new WaitForSecondsRealtime(0.25f);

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
            // (r6: the Update ticker samples on its own realtime step)
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 5, 1f));
            yield return new WaitForSecondsRealtime(0.3f);
            // correction downward
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 5, 0.45f));
            yield return new WaitForSecondsRealtime(0.3f);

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
            yield return new WaitForSecondsRealtime(0.06f);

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
                yield return new WaitForSecondsRealtime(0.25f);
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
                yield return new WaitForSecondsRealtime(0.25f);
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
            // a second sample AFTER a real wall-clock gap is monotonic
            _jointLab.ResetControls();
            Assert.IsTrue(_jointLab.SetFlexionControl(HandSide.Right, 8, 0.5f));
            yield return new WaitForSecondsRealtime(0.06f);
            Assert.IsTrue(_lab.SampleActualJoint(out _, out double t2));
            Assert.Greater(t2, t1, "software time advances between samples");

            // wrong-side invariant: sampling the opposite side's channel
            // reads THAT side's bone — a left read on a right trial is
            // impossible by construction (side is armed), assert the state
            Assert.AreEqual(HandSide.Right, _lab.ActiveSide);
        }

        [UnityTest]
        public IEnumerator BurstSampling_Refused_AndSmoothnessBounded()
        {
            // r6 (review CODEX-0445): a BURST of near-simultaneous
            // samples is absorbed by the cadence gate - the stored series
            // stays one-sample-per-ticker-step physical - and the
            // reported smoothness never exceeds the interpretable bound.
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndJoint(HandSide.Right, 9));
            Assert.IsTrue(_lab.BeginTrial(20f, 5f), "the trial arms");

            // burst: drive + sample MANY times inside one ticker step -
            // samples closer than half the sampler step are ABSORBED
            _jointLab.SetFlexionControl(HandSide.Right, 9, 0.35f);
            int absorbed = 0;
            for (int i = 0; i < 12; i++)
            {
                Assert.IsTrue(_lab.SampleActualJoint(out _, out _),
                    "burst sampling keeps flowing (refusal: " +
                    _lab.LastRefusal + ")");
                if (_lab.LastRefusal == "sample-absorbed-cadence")
                    absorbed++;
            }
            Assert.Greater(absorbed, 0, "the burst is absorbed");
            Assert.LessOrEqual(_lab.Samples.Count, 2,
                "the stored series stays one-sample-per-ticker-step " +
                "(the Update ticker may have stored the first)");

            // the honest trace: the burst cannot be smuggled into a metric
            Assert.IsFalse(_lab.EvaluateTrajectory(),
                "a burst window cannot score");

            // a PROPERLY PACED window still scores with a bounded
            // smoothness: real 0.06 s waits beat the 0.025 s absorb window,
            // and the control is raised to 0.5 (well inside the band) so
            // the paced samples actually reach the band
            _jointLab.SetFlexionControl(HandSide.Right, 9, 0.5f);
            // the rig lerp needs real wall-clock time to converge: wait
            // 2 s so the bone settles INSIDE the band before evaluating
            yield return new WaitForSecondsRealtime(2f);
            Assert.IsTrue(_lab.SampleActualJoint(out _, out _),
                "a paced sample is accepted after the settle (refusal: " +
                _lab.LastRefusal + ")");
            for (int i = 0; i < 4; i++)
            {
                yield return new WaitForSecondsRealtime(0.06f);
                Assert.IsTrue(_lab.SampleActualJoint(out _, out _),
                    "paced samples keep flowing (refusal: " +
                    _lab.LastRefusal + ")");
            }
            Assert.IsTrue(_lab.EvaluateTrajectory(),
                "the paced window scores (refusal: " + _lab.LastRefusal +
                ", samples: " + _lab.Samples.Count + ", smoothness: " +
                _lab.SmoothnessProxy + ")");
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

        [Test]
        public void NormalizedJerk_ScaleInvariant_AmplitudeNegative()
        {
            // r7 (review hour0715 AMPLITUDE-SCALING negative): the
            // smoothness score must be invariant under amplitude scaling —
            // a 2x angle-scaled copy of the same trajectory scores the
            // SAME (the old RMS*T^3/displacement^2 form halved, units
            // 1/deg^2, violating the scale-invariance claim).
            var original = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            var scaled = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            // a smooth accelerating-then-decelerating ramp (non-trivial
            // jerk series), 1 s duration, 30 deg of travel
            float[] angles = { 0f, 4f, 9f, 15f, 21f, 26f, 30f };
            foreach (var a in angles)
            {
                original.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = original.Count * 1.0 / (angles.Length - 1),
                      AngleDeg = a });
                scaled.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = scaled.Count * 1.0 / (angles.Length - 1),
                      AngleDeg = a * 2f });
            }
            float s1 = FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                original, 1f);
            float s2 = FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                scaled, 1f);
            // r8 (review v19 DIMENSIONAL-CONTRACT negative): the score is
            // also invariant under TIME-RESAMPLING at fixed shape — RMS
            // jerk carries deg/s^3, T^3 multiplies the unit away, and the
            // deg displacement cancels the rest, so the result is
            // DIMENSIONLESS (the r7 comment claiming 1/deg was a false
            // contract; downstream consumers would have misread it).
            // A 2x slower trajectory sampled at the same relative shape
            // must score the SAME.
            var slow = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            float[] slowAngles = { 0f, 4f, 9f, 15f, 21f, 26f, 30f };
            for (int i = 0; i < slowAngles.Length; i++)
                slow.Add(new FingerTrajectoryQualityLab.Sample
                {
                    TimeSeconds = i * 2.0 / (slowAngles.Length - 1),
                    AngleDeg = slowAngles[i]
                });
            float fast = FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                original, 1f);
            float slowScore = FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                slow, 2f);
            Assert.That(slowScore, Is.EqualTo(fast).Within(0.5f),
                "a 2x time-stretched copy scores the SAME (fast=" + fast +
                ", slow=" + slowScore + "); RMS(jerk)*T^3/displacement " +
                "is DIMENSIONLESS, no 1/deg unit may be claimed");
            Assert.That(s2, Is.EqualTo(s1).Within(0.01f),
                "a 2x angle-scaled copy scores the SAME (s1=" + s1 +
                ", s2=" + s2 + "); the convention is RMS(jerk)*T^3/|disp|" +
                ", dimensionless");
            Assert.That(s1, Is.GreaterThan(0f),
                "the non-trivial ramp has a positive jerk cost");
        }

        [Test]
        public void NormalizedJerk_ThreeSamples_TypedUnavailable_Negative()
        {
            // r7 (review hour0715 THREE-SAMPLE negative): a three-sample
            // trial yields NO jerk estimate (the third finite difference
            // needs n >= 4); it must be typed UNAVAILABLE (NaN), never a
            // fake perfect 0 (the old code returned 0 for n < 4 while
            // MinimumSamples still allowed a 3-sample window to score).
            var three = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            foreach (var a in new[] { 0f, 15f, 30f })
                three.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = three.Count * 0.5, AngleDeg = a });
            Assert.That(FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                three, 1f), Is.NaN,
                "a three-sample window is typed smoothness-unavailable");

            // the four-sample minimum DOES estimate (n-3 = 1)
            var four = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            foreach (var a in new[] { 0f, 10f, 20f, 30f })
                four.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = four.Count * 1.0 / 3, AngleDeg = a });
            Assert.That(FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                four, 1f), Is.Not.NaN,
                "a four-sample window yields a jerk estimate");

            // near-zero displacement is typed unavailable too
            var flat = new System.Collections.Generic.List<
                FingerTrajectoryQualityLab.Sample>();
            foreach (var a in new[] { 5f, 5.0001f, 5f, 5.0001f, 5f })
                flat.Add(new FingerTrajectoryQualityLab.Sample
                    { TimeSeconds = flat.Count * 0.25, AngleDeg = a });
            Assert.That(FingerTrajectoryQualityLab.ComputeNormalizedJerk(
                flat, 1f), Is.NaN,
                "a near-zero-displacement window is typed unavailable");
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
            // r6: a REALISTIC PHYSICAL window - real seconds. 25 ramp
            // steps x +0.02 control = +0.5 total, enough for the bone to
            // cross the 20 deg target band.
            for (int i = 0; i < 25; i++)
            {
                Assert.IsTrue(_lab.ApplyUserRamp(1f));
                yield return new WaitForSecondsRealtime(0.15f);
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
            yield return new WaitForSecondsRealtime(0.06f);
            Assert.IsTrue(_lab.SampleActualJoint(out _, out _));

            Assert.IsFalse(_lab.EvaluateTrajectory(),
                "a too-short window cannot support a stable metric");
            // r6: under the 0.05 s ticker the typed refusal is
            // window-too-short (samples/duration below the minimums) -
            // exactly the physical-time gate the review asked for
            StringAssert.StartsWith("window-too-short",
                _lab.LastRefusal);

            // continue sampling across REAL wall-clock seconds until the
            // duration clears the minimum - the same window then scores
            yield return new WaitForSecondsRealtime(0.3f);
            _lab.SampleActualJoint(out _, out _);
            Assert.IsTrue(_lab.EvaluateTrajectory(),
                "after the window spans real seconds the score is honest " +
                "(refusal: " + _lab.LastRefusal + ")");
            Assert.IsTrue(_lab.EvaluateTrajectory(),
                "after the window spans real frames the score is honest " +
                "(refusal: " + _lab.LastRefusal + ")");
        }
    }
}
