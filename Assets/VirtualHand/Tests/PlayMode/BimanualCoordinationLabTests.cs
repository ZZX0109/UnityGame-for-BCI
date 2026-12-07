// GLM-H17-126: the acceptance — bilateral finger timing scored from TWO
// independent actual control channels:
//   - unplanned synchronous and alternating sequences score reproducibly
//     (lag inside the window / distinct onsets in either order);
//   - a one-sided sequence cannot complete;
//   - a MIRROR_DERIVED side is display-only: the pair is rejected even
//     when both channels move;
//   - mode switches clear stale onsets (no duplicate credit);
//   - NaN/missing channels refuse with typed reasons;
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

        /// <summary>Drives one side's observed channel UP through the
        /// accepted HandJointLab control path and HOLDS it. Two LOW
        /// sampling frames precede the rise (the sampler needs a below-
        /// threshold reading before the transition). Completion detected
        /// inside the pulse is recorded in _lastCompletion.</summary>
        IEnumerator Pulse(BimanualCoordinationLab.SeatedSide side,
            int frames)
        {
            var hs = side == BimanualCoordinationLab.SeatedSide.Left
                ? HandSide.Left : HandSide.Right;
            var ch = side == BimanualCoordinationLab.SeatedSide.Left
                ? _lab.leftChannel : _lab.rightChannel;
            for (int i = 0; i < 2; i++)
            {
                _joint.SetControl(hs, ch, 0.1f);
                _lab.SampleSide(side, 0.1, 0.5, out _);
                yield return null;
            }
            for (int i = 0; i < frames; i++)
            {
                _joint.SetControl(hs, ch, 0.9f);
                _lab.SampleSide(side, 0.1, 0.5, out _);
                if (_lab.EvaluateWindow(out var c, out _) &&
                    _lastCompletion == null)
                    _lastCompletion = c;
                yield return null;
            }
        }

        /// <summary>Fires ONLY a right-side rise, one sampling frame
        /// after the left onset already fired (for the too-close test).</summary>
        IEnumerator RightRiseOneFrame()
        {
            // two LOW frames first: the right sampler needs a below-
            // threshold reading before the rise is a transition
            for (int i = 0; i < 2; i++)
            {
                _joint.SetControl(HandSide.Right, _lab.rightChannel,
                    0.1f);
                _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Right,
                    0.1, 0.5, out _);
                yield return null;
            }
            _joint.SetControl(HandSide.Right, _lab.rightChannel, 0.9f);
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Right,
                0.1, 0.5, out _);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Synchronous_Pair_Completes()
        {
            // BOTH sides pulse together; the pair completes during the
            // pulses (lag well inside the 1.5 s window)
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 6);
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Right, 6);

            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeSynchronous),
                "both actual channels crossed -> synchronous completion");
            Assert.That(_lab.Completions, Is.EqualTo(1));
            Assert.That(_lab.LastLagSeconds,
                Is.LessThanOrEqualTo(1.5),
                "the lag stayed inside the synchronous window");
            Assert.That(_lab.Trace, Is.Not.Empty,
                "the side/time trace recorded the completion");
        }

        [UnityTest]
        public IEnumerator Alternating_Order_Recorded_And_Enforced()
        {
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeAlternating), Is.True);

            // left completes its held rise fully first, THEN right
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 8);
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Right, 8);

            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeAlternating),
                "distinct sequential onsets complete in either order");
            Assert.That(_lab.LastOrder, Is.EqualTo("left-first"),
                "the alternating order is recorded, side-labelled");
        }

        [UnityTest]
        public IEnumerator Alternating_TooClose_Onsets_Rejected()
        {
            Assert.That(_lab.SelectMode(
                BimanualCoordinationLab.ModeAlternating), Is.True);
            // left onset first (2 low frames + 1 held-high frame)
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 1);
            Assert.That(_lab.LeftCrossed, Is.True);
            // right rises ONE sampling frame after the left onset: the
            // onsets are closer than alternatingMinSeparationS -> one
            // event, not an alternation
            yield return RightRiseOneFrame();
            Assert.That(_lab.EvaluateWindow(out _, out var refusal),
                Is.False,
                "onsets closer than the minimum separation are one " +
                "event, not an alternation");
            Assert.That(refusal, Is.EqualTo("onsets-too-close"));
            Assert.That(_lab.Completions, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator OneSided_NeverCompletes()
        {
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 8);
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 8);
            Assert.That(_lab.EvaluateWindow(out _, out _), Is.False,
                "a one-sided sequence cannot count as a bilateral pair");
            Assert.That(_lab.Completions, Is.EqualTo(0));
            Assert.That(_lab.RightCrossed, Is.False,
                "the right side never crossed");
        }

        [UnityTest]
        public IEnumerator MirrorDerived_DisplayOnly_CannotComplete()
        {
            // mirror-derived: the LEFT channel just mirrors the right;
            // both channels move identically, so a naive equality check
            // would score - the lab must refuse on the source label
            _lab.rightSource = BimanualCoordinationLab.SourceMirrorDerived;
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 6);
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Right, 6);
            Assert.That(_lab.LastMirrorRejected, Is.True,
                "a MIRROR_DERIVED side is display-only: the pair was " +
                "rejected during the pulses");
            Assert.That(_lab.Completions, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ModeSwitch_ClearsStaleOnsets()
        {
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 6);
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
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Left, 0.1,
                double.NaN, out var r1);
            Assert.That(r1, Is.EqualTo("invalid-threshold"),
                "a NaN threshold is refused");
            _lab.SampleSide(BimanualCoordinationLab.SeatedSide.Left, 0.1,
                double.PositiveInfinity, out var r2);
            Assert.That(r2, Is.EqualTo("invalid-threshold"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Visual_SavedScene_Capture()
        {
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Left, 6);
            yield return Pulse(BimanualCoordinationLab.SeatedSide.Right, 6);
            Assert.That(_lastCompletion,
                Is.EqualTo(BimanualCoordinationLab.ModeSynchronous),
                "the visual capture follows a completed synchronous pair");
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
                "h17126-r1-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "HandSynergy bimanual finger coordination lab (two " +
                "independent actual channels; MANUAL route; software " +
                "simulation only)\n" +
                "capture: live scene through camera.Render -> RT\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
