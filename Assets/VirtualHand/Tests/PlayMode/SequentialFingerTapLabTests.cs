// GLM-H17-129 PlayMode acceptance: the saved SequentialFingerTapLab scene
// with an UNSEEN operator order driven over the ACTUAL HandJointLab bone
// read path. Rise/fall hysteresis emits at most one tap per flexion cycle;
// wrong/repeated/late/missing are explicit outcomes; tracking loss refuses
// honestly; no software tap is ever labelled a measured patient movement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class SequentialFingerTapLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/SequentialFingerTapLab.unity";

        HandJointLab _jointLab;
        SequentialFingerTapLab _lab;
        HandRigDriver _rightDriver;

        IEnumerator LoadScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            var root = GameObject.Find("SequentialFingerTapLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<SequentialFingerTapLab>();
            Assert.IsNotNull(_lab, "the tap lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            Assert.That(_lab.JointLab, Is.EqualTo(_jointLab),
                "the tap lab is wired to the joint read path");
            _rightDriver = _jointLab.rightDriver;
            Assert.IsNotNull(_rightDriver, "the right rig driver is wired");
            // the accepted joint lab binds its bone paths explicitly
            _jointLab.Bind();
            yield return null;
        }

        /// <summary>Drives ONE flexion cycle on a finger CONTROL channel of
        /// a given hand through the accepted SetControls contract: curls to
        /// full flexion then back to open, so the actual bone angle crosses
        /// the tap threshold up and the release threshold down.</summary>
        IEnumerator CurlCycle(int controlChannel, HandRigDriver driver = null)
        {
            var d = driver != null ? driver : _rightDriver;
            var curl = new float[20];
            curl[controlChannel] = 1f;
            var open = new float[20];
            for (int phase = 0; phase < 4; phase++)
            {
                d.SetControls(phase < 2 ? curl : open);
                yield return null;
            }
        }

        /// <summary>The five UNSEEN order entries used for acceptance: a
        /// full five-finger sequence no preset pattern contains, not a
        /// palindrome, both hands get their own order.</summary>
        static readonly SequentialFingerTapLab.Finger[] FiveOrder =
        {
            SequentialFingerTapLab.Finger.Ring,
            SequentialFingerTapLab.Finger.Thumb,
            SequentialFingerTapLab.Finger.Little,
            SequentialFingerTapLab.Finger.Index,
            SequentialFingerTapLab.Finger.Middle,
        };

        /// <summary>The frozen per-finger MCP/PIP control channels matching
        /// FlexionChannel (thumb is scored on PIP control 1 — this rig's
        /// thumb MCP control 0 has no bone travel, H17-127 measured).</summary>
        static readonly int[] ControlOf =
            { 1, 4, 8, 12, 16 };

        [UnityTest]
        public IEnumerator SavedScene_UnseenOrder_Completes()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0.02f;

            // UNSEEN FIVE-FINGER order (not a preset pattern)
            Assert.IsTrue(_lab.SetOrder(FiveOrder), "an unseen order arms");
            Assert.IsTrue(_lab.OrderArmed);
            Assert.AreEqual(5, _lab.OrderLength, "the order has five steps");

            // perform the whole order with the actual bones; the lab's own
            // Update evaluates every frame, so taps score as the bones move
            for (int i = 0; i < FiveOrder.Length; i++)
                yield return CurlCycle(ControlOf[(int)FiveOrder[i]]);

            Assert.IsTrue(_lab.OrderCompleted,
                "the unseen FIVE-finger order completes by operating the " +
                "actual Elena controls; refusal=" + _lab.LastRefusal +
                " trace=" + _lab.ExportTrace());
            Assert.AreEqual(5, _lab.OrderPosition,
                "all five order steps matched");
            Assert.AreEqual(0, _lab.WrongCount, "no wrong fingers");
            Assert.AreEqual(0, _lab.RepeatCount, "no repeated fingers");
            for (int f = 0; f < 5; f++)
                Assert.AreEqual(1, _lab.TapCount((SequentialFingerTapLab.Finger)f),
                    ((SequentialFingerTapLab.Finger)f).ToString() + " tapped once");

            // the trace records the exact five-tap sequence
            for (int i = 0; i < FiveOrder.Length; i++)
                Assert.That(_lab.Trace, Does.Contain("tap:" + FiveOrder[i]));

            // four inter-tap intervals between five correct taps, all real
            Assert.AreEqual(4, _lab.InterTapIntervals.Count,
                "one interval per correct tap after the first");
            for (int i = 0; i < 4; i++)
                Assert.That(_lab.InterTapIntervals[i], Is.GreaterThan(0f));

            // the machine trace carries the manual provenance banner
            string trace = _lab.ExportTrace();
            StringAssert.Contains("MANUAL software geometry", trace);
            StringAssert.DoesNotContain("patient movement measured", trace);
        }

        [UnityTest]
        public IEnumerator LeftHand_UnseenOrder_Completes_Bilaterally()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0.02f;

            // the LEFT hand is a first-class operator: a distinct unseen
            // five-finger order completes on the left side's own bones
            var leftOrder = new[]
            {
                SequentialFingerTapLab.Finger.Middle,
                SequentialFingerTapLab.Finger.Index,
                SequentialFingerTapLab.Finger.Ring,
                SequentialFingerTapLab.Finger.Little,
                SequentialFingerTapLab.Finger.Thumb,
            };
            Assert.IsTrue(_lab.SetActiveSide(HandSide.Left),
                "the left side activates");
            Assert.IsTrue(_lab.SetOrder(leftOrder), "the left order arms");

            var leftDriver = _jointLab.leftDriver;
            Assert.IsNotNull(leftDriver, "the left rig driver is wired");
            for (int i = 0; i < leftOrder.Length; i++)
                yield return CurlCycle(ControlOf[(int)leftOrder[i]], leftDriver);

            Assert.IsTrue(_lab.OrderCompleted,
                "the LEFT hand completes its own unseen five-finger order; " +
                "refusal=" + _lab.LastRefusal + " trace=" + _lab.ExportTrace());
            Assert.AreEqual(5, _lab.OrderPosition);
            Assert.AreEqual(0, _lab.WrongCount);
            Assert.That(_lab.Trace, Does.Contain("tap:Middle"));
            Assert.That(_lab.Trace, Does.Contain("tap:Thumb"),
                "the first and last left taps both scored");

            // bilateral independence: switching back to the right side
            // resets the trial — the left completion never leaks right
            Assert.IsTrue(_lab.SetActiveSide(HandSide.Right));
            Assert.AreEqual(0, _lab.OrderPosition,
                "the side switch reset the completed left trial");
        }

        [UnityTest]
        public IEnumerator WrongFinger_IsReported_NotSilent()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0f;
            Assert.IsTrue(_lab.SetOrder(new[]
                { SequentialFingerTapLab.Finger.Index }));

            // the WRONG finger taps: reported as wrong, order unchanged
            yield return CurlCycle(8); // middle instead of index
            Assert.AreEqual(1, _lab.WrongCount,
                "a wrong finger is counted, never silently passed; trace=" +
                _lab.ExportTrace());
            Assert.AreEqual(0, _lab.OrderPosition,
                "the wrong tap does not advance the order");
            Assert.That(_lab.Trace, Does.Contain("wrong:Middle"));

            // the RIGHT finger then completes the order
            yield return CurlCycle(4);
            Assert.AreEqual(1, _lab.OrderPosition,
                "the order still completes after a wrong tap");
            Assert.IsTrue(_lab.OrderCompleted);
        }

        [UnityTest]
        public IEnumerator HeldFinger_YieldsOneTap_UntilRelease()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0f;
            Assert.IsTrue(_lab.SetOrder(new[]
                { SequentialFingerTapLab.Finger.Index }));

            // HOLD the finger curled across several evaluation steps
            var curl = new float[20];
            curl[4] = 1f;
            _rightDriver.SetControls(curl);
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual(1, _lab.TapCount(SequentialFingerTapLab.Finger.Index),
                "holding yields AT MOST ONE tap until release");

            // release then re-tap: a fresh tap is earned
            _rightDriver.SetControls(new float[20]);
            yield return null;
            yield return CurlCycle(4);
            Assert.AreEqual(2, _lab.TapCount(SequentialFingerTapLab.Finger.Index),
                "after release the finger can earn a fresh tap");
        }

        [UnityTest]
        public IEnumerator LateAndRepeated_Outcomes_Explicit()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0f;
            _lab.stepTimeoutSeconds = 0.0001f; // any frame marks the step late
            Assert.IsTrue(_lab.SetOrder(new[]
                { SequentialFingerTapLab.Finger.Index,
                  SequentialFingerTapLab.Finger.Middle }));

            yield return null;
            yield return null;
            Assert.AreEqual(1, _lab.LateCount, "a timed-out pending step is late");
            Assert.That(_lab.Trace, Does.Contain("late:Index"));
            Assert.AreEqual(2, _lab.MissingCount,
                "both pending steps are still missing");

            yield return CurlCycle(4); // index: correct first step
            Assert.AreEqual(1, _lab.OrderPosition);
            yield return null;
            yield return null;
            Assert.AreEqual(2, _lab.LateCount, "the next pending step also ages");
            Assert.That(_lab.Trace, Does.Contain("late:Middle"));
            Assert.AreEqual(1, _lab.MissingCount, "one step still missing");

            yield return CurlCycle(4); // index AGAIN: explicit repeat
            Assert.AreEqual(1, _lab.RepeatCount,
                "re-tapping the just-tapped finger is a repeat, not a pass");
            Assert.AreEqual(1, _lab.OrderPosition, "the repeat never advances");

            yield return CurlCycle(8); // middle completes the order
            Assert.IsTrue(_lab.OrderCompleted);
            Assert.AreEqual(0, _lab.MissingCount, "nothing missing at the end");
        }

        [UnityTest]
        public IEnumerator TrackingLoss_RefusesHonestly_NoPhantomTaps()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0f;
            Assert.IsTrue(_lab.SetOrder(new[]
                { SequentialFingerTapLab.Finger.Index }));

            // destroy the ACTIVE side's whole rig hierarchy: the bone read
            // becomes unavailable, so evaluation must skip honestly and
                // never emit a phantom tap from a command echo
            Object.Destroy(_rightDriver.gameObject);
            yield return null;
            yield return null;

            Assert.AreEqual(-1f, _lab.SampleActualFinger(
                SequentialFingerTapLab.Finger.Index),
                "an unavailable bone read samples -1");
            StringAssert.StartsWith("bone-read-unavailable",
                _lab.LastRefusal, "the refusal is typed");

            _jointLab.SetControl(HandSide.Right, 4, 1f); // command echo attempt
            yield return null;
            Assert.AreEqual(0, _lab.TapCount(SequentialFingerTapLab.Finger.Index),
                "no tap can fire without an actual bone read");
            Assert.AreEqual(0, _lab.OrderPosition,
                "no ghost order advance under tracking loss");
        }

        [UnityTest]
        public IEnumerator SideSwitch_ResetsTrial_InvalidSideRefused()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0f;
            Assert.IsTrue(_lab.SetOrder(new[]
                { SequentialFingerTapLab.Finger.Index }));
            yield return CurlCycle(4);
            Assert.AreEqual(1, _lab.OrderPosition, "the tap scored on the right");

            // an explicit side switch resets the trial state without a
            // ghost completion (spec failure_handling)
            Assert.IsTrue(_lab.SetActiveSide(HandSide.Left),
                "an explicit side switch is accepted");
            Assert.AreEqual(HandSide.Left, _lab.ActiveSide);
            Assert.AreEqual(0, _lab.TapCount(SequentialFingerTapLab.Finger.Index),
                "the trial state reset on the side switch");
            Assert.AreEqual(0, _lab.OrderPosition,
                "the order position reset on the side switch");

            // the other hand is display-only: with LEFT active, driving the
            // RIGHT rig never scores
            yield return CurlCycle(4);
            Assert.AreEqual(0, _lab.OrderPosition,
                "an opposite-side tap never silently passes");

            Assert.IsTrue(_lab.SetActiveSide(HandSide.Right));
            Assert.IsFalse(_lab.SetActiveSide((HandSide)99),
                "an invalid side is refused");
            Assert.AreEqual("invalid-side", _lab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator InvalidInputs_AreRefused()
        {
            yield return LoadScene();
            Assert.IsFalse(_lab.SetOrder(null), "null order refused");
            Assert.AreEqual("null-or-empty-order", _lab.LastRefusal);
            Assert.IsFalse(_lab.SetOrder(new SequentialFingerTapLab.Finger[0]),
                "empty order refused");
            Assert.IsFalse(_lab.EvaluateTap(),
                "evaluating with no armed order refuses");
            Assert.AreEqual("no-armed-order", _lab.LastRefusal);
            _lab.Reset();
            Assert.IsFalse(_lab.OrderArmed, "Reset disarms");
        }

        [UnityTest]
        public IEnumerator CaptureScene()
        {
            yield return LoadScene();
            _lab.refractorySeconds = 0f;
            // the capture shows a COMPLETED five-finger trial: every finger
            // tapped once so the board counters and the trace are legible
            Assert.IsTrue(_lab.SetOrder(FiveOrder), "the five order arms");
            for (int i = 0; i < FiveOrder.Length; i++)
                yield return CurlCycle(ControlOf[(int)FiveOrder[i]]);
            Assert.IsTrue(_lab.OrderCompleted, "the capture trial completed");
            yield return null; // one frame so the live board shows the result

            var camGo = new GameObject("evidence-camera");
            camGo.transform.position = new Vector3(0f, 0.2f, 1.1f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.08f, 0f) - camGo.transform.position);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 42f;
            yield return null;

            const int w = 1280, h = 720;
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
                "evidence", "GLM-H17-129");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r2-scene.png"), tex.EncodeToPNG());
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir,
                "r2-trace.json"), _lab.ExportTrace());

            // content gate: the capture shows the scene (not the clear color)
            int hits = 0;
            for (int y = 0; y < h; y += 8)
                for (int x = 0; x < w; x += 8)
                {
                    var px = tex.GetPixel(x, y);
                    if (Mathf.Abs(px.r - 0.035f) > 0.02f ||
                        Mathf.Abs(px.g - 0.045f) > 0.02f ||
                        Mathf.Abs(px.b - 0.07f) > 0.02f)
                        hits++;
                }
            Assert.That(hits, Is.GreaterThan(50),
                "the capture shows real scene content");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
