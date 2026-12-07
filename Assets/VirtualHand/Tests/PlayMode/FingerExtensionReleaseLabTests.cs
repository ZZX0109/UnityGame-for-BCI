// GLM-H17-131 PlayMode acceptance: the saved FingerExtensionReleaseLab
// scene scores a COMPLETE flexion→extension cycle on the ACTUAL Elena
// MCP/PIP/DIP readback. An initially-extended finger and a one-joint-only
// motion can never score; tracking loss refuses honestly; the software
// output is reported separately from any measured human movement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class FingerExtensionReleaseLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerExtensionReleaseLab.unity";

        HandJointLab _jointLab;
        FingerExtensionReleaseLab _lab;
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
            var root = GameObject.Find("FingerExtensionReleaseLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<FingerExtensionReleaseLab>();
            Assert.IsNotNull(_lab, "the extension lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            Assert.That(_lab.JointLab, Is.EqualTo(_jointLab),
                "the extension lab is wired to the joint read path");
            _rightDriver = _jointLab.rightDriver;
            Assert.IsNotNull(_rightDriver, "the right rig driver is wired");
            _leftDriver = _jointLab.leftDriver;
            Assert.IsNotNull(_leftDriver, "the left rig driver is wired");
            // the accepted joint lab binds its bone paths explicitly
            _jointLab.Bind();
            yield return null;
        }

        /// <summary>Sets THREE control channels (MCP/PIP/DIP) of one
        /// finger to the given value through the accepted SetControls
        /// contract, so the actual bones move together. r2: the driven
        /// hand is a parameter — both sides are exercised.</summary>
        IEnumerator SetFinger(int fingerBase, float value, int frames = 3,
            HandRigDriver driver = null)
        {
            var controls = new float[20];
            controls[fingerBase] = value;
            controls[fingerBase + 1] = value;
            controls[fingerBase + 2] = value;
            (driver ?? _rightDriver).SetControls(controls);
            for (int i = 0; i < frames; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator UnseenFinger_FlexThenRelease_Scores()
        {
            yield return LoadScene();
            // UNSEEN finger choice: Middle (base control 8)
            Assert.IsTrue(_lab.SelectSideAndTarget(
                HandSide.Right, FingerExtensionReleaseLab.Finger.Middle),
                "the trial arms");
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Flexing,
                _lab.Phase);

            // initially extended: Evaluate must NOT score anything yet
            Assert.IsFalse(_lab.Evaluate(), "nothing scores while extended");
            Assert.IsFalse(_lab.Scored);

            // flex all three joints deep enough (threshold 30 deg)
            yield return SetFinger(8, 1f);
            _lab.Evaluate();
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Flexed,
                _lab.Phase, "all three joints flexed past the threshold");

            // release back under the release threshold (10 deg)
            yield return SetFinger(8, 0f);
            _lab.Evaluate();
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Released,
                _lab.Phase, "all three joints released");
            Assert.IsTrue(_lab.Scored,
                "the complete flexion-extension cycle scores");

            // the machine trace is the honest record: separate software
            // output from any human measurement claim
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
            StringAssert.Contains("virtual-hand simulation", trace);
            StringAssert.Contains("no human movement is measured", trace);
        }

        [UnityTest]
        public IEnumerator InitiallyExtended_NeverScores()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndTarget(
                HandSide.Right, FingerExtensionReleaseLab.Finger.Index));

            // the finger never flexes: repeated evaluation stays Flexing
            for (int i = 0; i < 5; i++)
            {
                _lab.Evaluate();
                Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Flexing,
                    _lab.Phase, "an initially-extended finger never advances");
            }
            Assert.IsFalse(_lab.Scored,
                "no release can score without the flexed start");
        }

        [UnityTest]
        public IEnumerator OneJointOnly_NeverScores()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndTarget(
                HandSide.Right, FingerExtensionReleaseLab.Finger.Ring));

            // flex ONLY the MCP control (12) — PIP/DIP stay at baseline.
            // (Probed: single MCP drive moves Ring MCP ~63 deg but leaves
            // the PIP/DIP readback at 0, so the three-joint gate must
            // refuse. Known native coupling puts the thumb MCP at ~40 deg
            // on any finger drive — irrelevant here: only the target
            // finger's own three channels are read.)
            var controls = new float[20];
            controls[12] = 1f;
            _rightDriver.SetControls(controls);
            yield return null;
            for (int i = 0; i < 3; i++) _lab.Evaluate();
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Flexing,
                _lab.Phase, "MCP-only flexion cannot reach Flexed");

            // release the MCP back: still never a scored release
            controls[12] = 0f;
            _rightDriver.SetControls(controls);
            yield return null;
            for (int i = 0; i < 3; i++) _lab.Evaluate();

            Assert.IsFalse(_lab.Scored,
                "a one-joint-only motion can never score as a release");
            Assert.That(_lab.Phase, Is.Not.EqualTo(
                FingerExtensionReleaseLab.TrialPhase.Released));
        }

        [UnityTest]
        public IEnumerator TrackingLoss_RefusesHonestly()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndTarget(
                HandSide.Right, FingerExtensionReleaseLab.Finger.Little));

            // destroy the active side's rig: the bone read goes away
            Object.Destroy(_rightDriver.gameObject);
            yield return null;
            yield return null;

            float[] angles;
            Assert.IsFalse(_lab.SampleActualBones(out angles),
                "the bone read refuses honestly under tracking loss");
            StringAssert.StartsWith("bone-read-unavailable",
                _lab.LastRefusal, "the refusal is typed");
        }

        [UnityTest]
        public IEnumerator InvalidInputs_AndSideSwitch()
        {
            yield return LoadScene();
            Assert.IsFalse(_lab.SelectSideAndTarget((HandSide)99,
                FingerExtensionReleaseLab.Finger.Index), "bad side refused");
            Assert.AreEqual("invalid-side", _lab.LastRefusal);
            Assert.IsFalse(_lab.SelectSideAndTarget(HandSide.Right,
                (FingerExtensionReleaseLab.Finger)9), "bad finger refused");
            Assert.AreEqual("invalid-finger-9", _lab.LastRefusal);
            var probe = new GameObject("probe-lab")
                .AddComponent<FingerExtensionReleaseLab>();
            try
            {
                Assert.IsFalse(probe.SelectSideAndTarget(HandSide.Right,
                    FingerExtensionReleaseLab.Finger.Index),
                    "no joint lab wired is refused");
                Assert.AreEqual("joint-lab-missing", probe.LastRefusal);
            }
            finally { UnityEngine.Object.Destroy(probe.gameObject); }

            // an explicit side switch re-arms cleanly
            Assert.IsTrue(_lab.SelectSideAndTarget(HandSide.Right,
                FingerExtensionReleaseLab.Finger.Index));
            Assert.IsTrue(_lab.SelectSideAndTarget(HandSide.Left,
                FingerExtensionReleaseLab.Finger.Middle),
                "a side+target switch re-arms");
            Assert.AreEqual(HandSide.Left, _lab.ActiveSide);
            Assert.AreEqual(FingerExtensionReleaseLab.Finger.Middle,
                _lab.Target);
        }

        // ---- r3 (review NO-USER-SELECTION): the INPUT HANDLER itself ----

        [UnityTest]
        public IEnumerator OperatorInputHandler_SelectsTogglesResets()
        {
            yield return LoadScene();

            // idle live readings are on the screen BEFORE anything is armed
            _lab.OperatorTick();
            StringAssert.Contains("live actual deg:",
                _lab.StatusScreen.text,
                "the idle screen shows the honest live bone readings");

            // '3' selects the Middle finger through the input handler
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.Finger3);
            _lab.OperatorTick();  // the live screen refreshes on the tick
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Flexing,
                _lab.Phase, "the handler arms the trial");
            Assert.AreEqual(FingerExtensionReleaseLab.Finger.Middle,
                _lab.Target);
            StringAssert.Contains("finger: Middle",
                _lab.StatusScreen.text,
                "the handler status line is live on the screen");

            // 'L' selects the left side through the handler
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.SelectLeft);
            _lab.OperatorTick();
            Assert.AreEqual(HandSide.Left, _lab.ActiveSide,
                "the handler switched sides");
            StringAssert.Contains("side: Left",
                _lab.StatusScreen.text);

            // Tab toggles back to the right side
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.ToggleSide);
            Assert.AreEqual(HandSide.Right, _lab.ActiveSide,
                "Tab toggled back to the right side");

            // '2' re-targets the Index finger on the same side
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.Finger2);
            Assert.AreEqual(FingerExtensionReleaseLab.Finger.Index,
                _lab.Target, "the handler re-targeted the finger");
            Assert.AreEqual(HandSide.Right, _lab.ActiveSide);

            // 'X' resets to idle through the handler
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.Reset);
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Idle,
                _lab.Phase, "X resets the trial");
            _lab.OperatorTick();  // the screen refreshes on the tick
            StringAssert.Contains("reset (idle)",
                _lab.StatusScreen.text);

            // after reset the idle screen shows live readings again
            _lab.OperatorTick();
            StringAssert.Contains("live actual deg:",
                _lab.StatusScreen.text);
        }

        [UnityTest]
        public IEnumerator OperatorInputHandler_DrivesFullLeftCycle()
        {
            yield return LoadScene();

            // the FULL operator flow through the input handler only:
            // 'L' then '3' (left Middle), then the r4 hold-to-flex DRIVE:
            // OperatorDrive pushes the three manual controls through the
            // accepted HandJointLab.SetControl route — the same path a
            // player's SPACE hold takes — and OperatorTick advances the
            // trial live from the ACTUAL bone readback. No direct
            // driver.SetControls call anywhere (the r3 rejection).
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.SelectLeft);
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.Finger3);
            Assert.AreEqual(HandSide.Left, _lab.ActiveSide);
            Assert.AreEqual(FingerExtensionReleaseLab.Finger.Middle,
                _lab.Target);

            // HOLD: the drive ramps the three controls, frames pass so
            // the bones actually move, OperatorTick scores the flexion
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.FlexHold);
            for (int i = 0; i < 12; i++) { yield return null; _lab.OperatorTick(); }
            Assert.AreEqual(FingerExtensionReleaseLab.TrialPhase.Flexed,
                _lab.Phase, "the SPACE hold curled the finger past the " +
                "threshold through the authorized route");

            // RELEASE: controls return to baseline, the bones extend,
            // the trial scores the complete cycle
            _lab.HandleOperatorKey(FingerExtensionReleaseLab.OperatorKey.ReleaseHold);
            for (int i = 0; i < 12; i++) { yield return null; _lab.OperatorTick(); }
            Assert.IsTrue(_lab.Scored,
                "the release completed the cycle — a user-operable " +
                "scene needs no test code");
            StringAssert.Contains("Middle-Left",
                _lab.StatusScreen.text, "the scored target is on screen");
        }

        [UnityTest]
        public IEnumerator OperatorRuntime_RefusalAndIdleStatus_Honest()
        {
            yield return LoadScene();
            // idle status before anything is armed
            _lab.OperatorTick();
            Assert.IsNotNull(_lab.StatusScreen, "the status screen is wired");
            StringAssert.Contains("no armed trial", _lab.StatusScreen.text,
                "the idle status is shown before arming");

            // a destroyed rig refuses through the runtime path, live
            Assert.IsTrue(_lab.OperatorSelect(
                HandSide.Right, FingerExtensionReleaseLab.Finger.Index));
            Object.Destroy(_rightDriver.gameObject);
            yield return null;
            yield return null;
            _lab.OperatorTick();
            StringAssert.Contains("bone-read-unavailable",
                _lab.StatusScreen.text,
                "the typed tracking-loss refusal surfaces on the live screen");
        }

        [UnityTest]
        public IEnumerator OperatorRuntime_SceneEvidenceCaptured()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.OperatorSelect(
                HandSide.Right, FingerExtensionReleaseLab.Finger.Ring));
            yield return SetFinger(12, 1f);
            _lab.OperatorTick();

            // r5 (review hour0516): the evidence must show the COMPLETE
            // cycle, not only the Flexed midpoint — release the finger
            // back and let OperatorTick score it before capturing, so the
            // screen reads Released + scored (the operator's full result).
            yield return SetFinger(12, 0f);
            _lab.OperatorTick();
            Assert.IsTrue(_lab.Scored, "the full cycle scored before capture");

            // synchronous capture (ScreenCapture is unreliable in
            // batchmode): render Camera.main into a RenderTexture and
            // write the PNG with the live status screen in view
            const string captureRel = "evidence/GLM-H17-131/r5-scene.png";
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
                "the live scene capture (status screen in view) was written");

            // machine trace accompanies the visual proof: the COMPLETE
            // flex-release cycle, scored
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
            StringAssert.Contains("virtual-hand simulation", trace);
        }
    }
}
