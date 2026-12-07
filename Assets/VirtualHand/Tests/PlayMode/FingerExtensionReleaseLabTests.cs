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
            // the accepted joint lab binds its bone paths explicitly
            _jointLab.Bind();
            yield return null;
        }

        /// <summary>Sets THREE control channels (MCP/PIP/DIP) of one
        /// finger to the given value through the accepted SetControls
        /// contract, so the actual bones move together.</summary>
        IEnumerator SetFinger(int fingerBase, float value, int frames = 3)
        {
            var controls = new float[20];
            controls[fingerBase] = value;
            controls[fingerBase + 1] = value;
            controls[fingerBase + 2] = value;
            _rightDriver.SetControls(controls);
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
    }
}
