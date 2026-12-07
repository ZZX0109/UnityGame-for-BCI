// GLM-H17-126 r2: the acceptance — bilateral finger timing scored from
// TWO independent ACTUAL Elena bone reads (the accepted
// HandJointLab.ReadDrivenJoint seam, NOT the stored input command):
//   - a same-frame bilateral bone rise scores reproducibly (shared
//     monotonic clock: identical timestamps, zero artificial lag);
//   - ordered cross-frame rises score alternating in either order;
//   - input echo alone cannot score: with the drivers destroyed the
//     stored controls still change but the frozen bones never cross;
//   - a one-sided rise never completes;
//   - a MIRROR_DERIVED side is display-only: the pair is rejected even
//     when both bones moved;
//   - mode switches clear stale onsets (no duplicate credit);
//   - NaN/negative thresholds and missing bindings refuse with typed
//     reasons;
//   - the trace keeps side/time identity explicit.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class BimanualCoordinationLabTests
    {
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "BimanualCoordinationLab.unity";

        // actual-bone crossing threshold in REST-DEGREES: the index
        // flexion bone must move at least this far from rest
        public const double ThresholdDeg = 20.0;

        BimanualCoordinationLab _lab;
        HandJointLab _joint;
        string _lastCompletion;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(
                    LabScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            var root = GameObject.Find("HandJointLab");
            Assert.That(root, Is.Not.Null,
                "the saved bimanual scene loads with the joint-lab root");
            _lab = root.GetComponent<BimanualCoordinationLab>();
            Assert.That(_lab, Is.Not.Null,
                "the coordination lab component exists");
            _joint = root.GetComponent<HandJointLab>();
            Assert.That(_joint, Is.Not.Null,
                "the accepted joint lab is present");
            Assert.That(_lab.jointLab, Is.EqualTo(_joint),
                "the coordination lab observes the accepted joint lab");
            Assert.That(_joint.IsBound, Is.True,
                "the joint lab is bound to both drivers");
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeSynchronous), Is.True);
            _lastCompletion = null;
        }

        /// <summary>Samples BOTH sides this frame and evaluates. The two
        /// SampleSide calls share one monotonic clock, so same-frame
        /// rises carry identical timestamps.</summary>
        IEnumerator StepBoth()
        {
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Left,
                ThresholdDeg, out _);
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Right,
                ThresholdDeg, out _);
            if (_lab.EvaluateWindow(out var c, out _) &&
                _lastCompletion == null)
                _lastCompletion = c;
            yield return null;
        }

        /// <summary>Drives both sides' flexion channel through the
        /// accepted HandJointLab control path with the SAME held value
        /// for a run of frames (real bones follow), sampling and
        /// scoring every frame.</summary>
        IEnumerator DriveBoth(float value, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                _joint.SetControl(HandSide.Left,
                    _lab.leftChannel, value);
                _joint.SetControl(HandSide.Right,
                    _lab.rightChannel, value);
                yield return StepBoth();
            }
        }

        /// <summary>Drives ONE side's channel (real bones follow) and
        /// samples+scores only that side each frame.</summary>
        IEnumerator DriveOne(BimanualCoordinationLab.SeatedSide side,
            float value, int frames)
        {
            var hs = side == BimanualCoordinationLab.SeatedSide.Left
                ? HandSide.Left : HandSide.Right;
            var ch = side == BimanualCoordinationLab.SeatedSide.Left
                ? _lab.leftChannel : _lab.rightChannel;
            for (int i = 0; i < frames; i++)
            {
                _joint.SetControl(hs, ch, value);
                _lab.SampleSide(side, ThresholdDeg, out _);
                if (_lab.EvaluateWindow(out var c, out _) &&
                    _lastCompletion == null)
                    _lastCompletion = c;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SameFrame_Bilateral_BoneRise_Completes()
        {
            // baseline low, then BOTH sides rise in the SAME frame and
            // hold — the shared clock stamps identical onsets (lag 0)
            yield return DriveBoth(0.05f, 2);
            yield return DriveBoth(0.9f, 5);

            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeSynchronous),
                "both actual bones crossed in the same frame -> " +
                "synchronous completion");
            Assert.That(_lab.Completions, Is.EqualTo(1));
            Assert.That(_lab.LastLagSeconds, Is.EqualTo(0.0).Within(1e-9),
                "same-frame rises share one monotonic timestamp: no " +
                "artificial side lag");
            Assert.That(_lab.Trace, Is.Not.Empty,
                "the side/time trace recorded the completion");
            Assert.That(_lab.LeftActualDeltaDeg,
                Is.GreaterThanOrEqualTo(ThresholdDeg),
                "the left score is backed by a real bone delta");
            Assert.That(_lab.RightActualDeltaDeg,
                Is.GreaterThanOrEqualTo(ThresholdDeg),
                "the right score is backed by a real bone delta");
        }

        [UnityTest]
        public IEnumerator CrossFrame_Rises_Score_Alternating_EitherOrder()
        {
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeAlternating), Is.True);

            // left rises from rest and holds first, then (after a real
            // time gap) right rises: distinct real-bone onsets. Both
            // sides sample LOW first so the rise is a detected
            // transition, not the baseline sample itself.
            yield return DriveBoth(0.05f, 2);
            yield return DriveOne(
                BimanualCoordinationLab.SeatedSide.Left, 0.9f, 3);
            yield return new WaitForSecondsRealtime(0.35f);
            yield return DriveBoth(0.9f, 3);

            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeAlternating),
                "distinct sequential bone onsets complete");
            Assert.That(_lab.LastOrder, Is.EqualTo("left-first"),
                "the alternating order is recorded, side-labelled");
            Assert.That(_lab.LastLagSeconds,
                Is.GreaterThanOrEqualTo(0.3),
                "the onset separation reflects the real frame gap");

            // prove the mirror order: lower both (the down-crossings
            // fire one same-frame pair that is honestly rejected as
            // too-close), then right rises first this time
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeAlternating), Is.True);
            _lastCompletion = null;
            yield return DriveBoth(0.05f, 2);
            yield return DriveOne(
                BimanualCoordinationLab.SeatedSide.Right, 0.9f, 3);
            yield return new WaitForSecondsRealtime(0.35f);
            yield return DriveBoth(0.9f, 3);
            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeAlternating),
                "right-first alternation completes identically");
            Assert.That(_lab.LastOrder, Is.EqualTo("right-first"));
        }

        [UnityTest]
        public IEnumerator Alternating_SameFrame_Rise_Rejected_TooClose()
        {
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeAlternating), Is.True);
            yield return DriveBoth(0.05f, 2);
            // one same-frame bilateral high frame: both onsets share the
            // same monotonic timestamp -> one event, not an alternation
            _joint.SetControl(HandSide.Left, _lab.leftChannel, 0.9f);
            _joint.SetControl(HandSide.Right, _lab.rightChannel, 0.9f);
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Left,
                ThresholdDeg, out _);
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Right,
                ThresholdDeg, out _);
            Assert.That(_lab.EvaluateWindow(out _, out var refusal),
                Is.False,
                "a same-frame bilateral rise is one event, not an " +
                "alternation");
            Assert.That(refusal, Is.EqualTo("onsets-too-close"));
            Assert.That(_lab.Completions, Is.EqualTo(0));
            Assert.That(string.Join(";",
                _lab.Trace), Does.Contain("rejected:too-close"),
                "the typed rejection stays explicit in the trace");
        }

        [UnityTest]
        public IEnumerator InputEcho_WithFrozenBones_NeverScores()
        {
            // settle a below-threshold baseline, then destroy BOTH rig
            // driver components: SetControl keeps succeeding (the stored
            // input changes) but no driver writes the rig, so the
            // ACTUAL Elena bones freeze — the r1 command-echo scoring
            // path must stay dead
            yield return DriveBoth(0.05f, 2);
            Assert.That(_joint.leftDriver, Is.Not.Null);
            Assert.That(_joint.rightDriver, Is.Not.Null);
            UnityEngine.Object.Destroy(_joint.leftDriver);
            UnityEngine.Object.Destroy(_joint.rightDriver);
            yield return null;

            yield return DriveBoth(0.9f, 5);

            Assert.That(_joint.GetControl(HandSide.Left,
                _lab.leftChannel), Is.EqualTo(0.9f).Within(0.01f),
                "the stored input command DID change (the echo path)");
            Assert.That(_lab.LeftActualDeltaDeg,
                Is.LessThan(ThresholdDeg),
                "the actual left bone stayed frozen below threshold " +
                "despite the input change");
            Assert.That(_lab.RightActualDeltaDeg,
                Is.LessThan(ThresholdDeg),
                "the actual right bone stayed frozen despite the " +
                "input change");
            Assert.That(_lab.Completions, Is.EqualTo(0),
                "frozen actual bones can never complete the pair");
            Assert.That(_lab.LastRefusal,
                Is.EqualTo("waiting-for-both-sides"),
                "the honest typed refusal: no real crossing happened");
        }

        [UnityTest]
        public IEnumerator OneSided_NeverCompletes()
        {
            yield return DriveBoth(0.05f, 2);
            yield return DriveOne(BimanualCoordinationLab.SeatedSide.Left,
                0.9f, 8);
            yield return DriveOne(BimanualCoordinationLab.SeatedSide.Left,
                0.9f, 8);
            Assert.That(_lab.EvaluateWindow(out _, out _), Is.False,
                "a one-sided sequence cannot count as a bilateral pair");
            Assert.That(_lab.Completions, Is.EqualTo(0));
            Assert.That(_lab.RightCrossed, Is.False,
                "the right side never crossed");
        }

        [UnityTest]
        public IEnumerator MirrorDerived_DisplayOnly_CannotComplete()
        {
            // mirror-derived: the LEFT display just mirrors the right;
            // both bones move identically, so a naive equality check
            // would score - the lab must refuse on the source label
            _lab.rightSource = BimanualCoordinationLab.SourceMirrorDerived;
            yield return DriveBoth(0.05f, 2);
            yield return DriveBoth(0.9f, 5);
            Assert.That(_lab.LastMirrorRejected, Is.True,
                "a MIRROR_DERIVED side is display-only: the pair was " +
                "rejected although both bones moved");
            Assert.That(_lab.Completions, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ModeSwitch_ClearsStaleOnsets()
        {
            yield return DriveBoth(0.05f, 2);
            yield return DriveOne(BimanualCoordinationLab.SeatedSide.Left,
                0.9f, 3);
            Assert.That(_lab.LeftCrossed, Is.True,
                "the left onset fired");
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeAlternating), Is.True);
            Assert.That(_lab.LeftCrossed, Is.False,
                "the mode switch cleared the stale left onset");
            Assert.That(_lab.EvaluateWindow(out _, out _), Is.False,
                "stale onsets cannot complete the new mode");
        }

        [UnityTest]
        public IEnumerator UnknownMode_And_NullName_Refused()
        {
            Assert.That(_lab.SelectMode("teleport_bimanual"), Is.False);
            Assert.That(_lab.LastRefusal, Does.Contain("unknown-mode"));
            Assert.That(_lab.SelectMode(null), Is.False);
            Assert.That(_lab.LastRefusal, Is.EqualTo("null-mode-name"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator NonFiniteThreshold_Refused()
        {
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Left,
                double.NaN, out var r1);
            Assert.That(r1, Is.EqualTo("invalid-threshold"),
                "a NaN threshold is refused");
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Left,
                -5.0, out var r2);
            Assert.That(r2, Is.EqualTo("invalid-threshold"),
                "a negative threshold is refused");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Visual_SavedScene_Capture()
        {
            yield return DriveBoth(0.05f, 2);
            yield return DriveBoth(0.9f, 5);
            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeSynchronous),
                "the visual capture follows a completed synchronous " +
                "pair from real bone reads");
            Assert.That(_lab.FunctionalStatus(),
                Does.Contain("mode=synchronous"),
                "the status display reflects the armed mode");

            var camGo = new GameObject("capture camera");
            // closer + brighter: both hands AND the readable display
            camGo.transform.position = new Vector3(0f, 0.42f, 1.1f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.28f, 0f) - camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            camera.fieldOfView = 55f;

            // the saved joint-lab scene is lit for its own orbit camera;
            // the capture adds its own key light so hands and display
            // stay readable from this pose
            var lightGo = new GameObject("capture key light");
            lightGo.transform.rotation = Quaternion.Euler(50f, 180f, 0f);
            var key = lightGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.1f;
            key.shadows = LightShadows.None;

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
                Application.dataPath, "..", "evidence", "GLM-H17-126",
                "h17126-r2-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "HandSynergy bimanual finger coordination lab r2 " +
                "(two independent ACTUAL Elena bone reads via " +
                "ReadDrivenJoint; shared monotonic clock; MANUAL " +
                "route; software simulation only)\n" +
                "status: " + _lab.FunctionalStatus() + "\n" +
                "capture: live scene through camera.Render -> RT\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
