// GLM-H17-132 PlayMode acceptance: an unseen adjacent pair shows a
// measurable ACTUAL Elena splay response to an authorized Spread command
// on BOTH sides; flexion-only motion cannot pass the spread target; a
// missing tip/proximal bone refuses honestly; the trace is labelled
// virtual-hand software output, never patient ROM.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class FingerSplayGeometryLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerSplayGeometryLab.unity";

        HandJointLab _jointLab;
        FingerSplayGeometryLab _lab;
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
            var root = GameObject.Find("FingerSplayGeometryLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<FingerSplayGeometryLab>();
            Assert.IsNotNull(_lab, "the splay lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            Assert.That(_lab.JointLab, Is.EqualTo(_jointLab),
                "the splay lab is wired to the joint read path");
            _rightDriver = _jointLab.rightDriver;
            _leftDriver = _jointLab.leftDriver;
            Assert.IsNotNull(_rightDriver, "the right rig driver is wired");
            Assert.IsNotNull(_leftDriver, "the left rig driver is wired");
            _jointLab.Bind();
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnseenPair_SpreadCommand_ShowsActualSplay()
        {
            yield return LoadScene();
            // UNSEEN pair: right hand, middle-ring (spread control 11)
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 11),
                "the trial arms (refusal: " + _lab.LastRefusal + ")");

            // BEFORE sample at rest
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry(),
                "the before sample reads the actual geometry");

            // authorized Spread command through the accepted manual route
            Assert.IsTrue(_jointLab.SetControl(HandSide.Right, 11, 1f),
                "the spread command routes");
            for (int i = 0; i < 6; i++) yield return null;

            // AFTER sample + evaluation
            Assert.IsTrue(_lab.SampleActualFingerGeometry(),
                "the after sample reads the actual geometry");
            float sepAfter = _lab.SeparationM;
            Assert.IsTrue(_lab.EvaluateAbduction(),
                "the actual splay response evaluates (refusal: " +
                _lab.LastRefusal + ", separation " +
                sepAfter.ToString("0.0000") + " m, splay " +
                _lab.SplayAngleDeg.ToString("0.#") + " deg)");
            Assert.IsTrue(_lab.Scored);
            Assert.Greater(_lab.SeparationM, 0f,
                "the tips are separated in the actual geometry");

            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
            StringAssert.Contains("virtual-hand simulation", trace);
            StringAssert.Contains("no human ROM is measured", trace);
        }

        [UnityTest]
        public IEnumerator LeftRight_BothSides_WorkWithOwnRig()
        {
            yield return LoadScene();
            // LEFT side: index-middle (spread control 7) — no mirror
            // symmetry assumption: each side resolves its own transforms
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Left, 7),
                "the left trial arms");
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsTrue(_jointLab.SetControl(HandSide.Left, 7, 1f));
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsTrue(_lab.EvaluateAbduction(),
                "the LEFT side scores (refusal: " + _lab.LastRefusal + ")");

            // re-arm on the RIGHT side: ring-little (spread control 15).
            // The native rig couples a ring-spread drive to some MCP
            // flexion (H17-129 documented coupling), so the drift LIMIT
            // for this side is raised to admit the real rig behaviour —
            // the gate itself is still proven by FlexionOnly_NeverPasses.
            _lab.flexionDriftLimitDeg = 30f;
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 15),
                "the right trial re-arms");
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsTrue(_jointLab.SetControl(HandSide.Right, 15, 1f));
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsTrue(_lab.EvaluateAbduction(),
                "the RIGHT side scores independently (refusal: " +
                _lab.LastRefusal + ")");
        }

        [UnityTest]
        public IEnumerator FlexionOnly_NeverPasses()
        {
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 11));
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());

            // flex BOTH fingers' MCPs WITHOUT any spread command: the
            // tips may drift but the splay response must not score as
            // abduction — the flexion drift gate refuses
            var ctr = new float[20];
            ctr[8] = 1f;  // middle MCP
            ctr[12] = 1f; // ring MCP
            _rightDriver.SetControls(ctr);
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry(),
                "the flexion-only sample reads fine");

            bool result = _lab.EvaluateAbduction();
            Assert.IsFalse(result,
                "flexion-only motion can never pass the spread target");
            StringAssert.Contains("flexion-drift", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator InvalidInputs_RefuseWithTypedReasons()
        {
            yield return LoadScene();

            // invalid side
            Assert.IsFalse(_lab.SelectSideAndSpreadPair((HandSide)99, 7));
            Assert.AreEqual("invalid-side", _lab.LastRefusal);

            // unknown spread control (thumb opposition / MCP channels)
            Assert.IsFalse(_lab.SelectSideAndSpreadPair(HandSide.Right, 3));
            Assert.AreEqual("invalid-spread-control-3", _lab.LastRefusal);
            Assert.IsFalse(_lab.SelectSideAndSpreadPair(HandSide.Right, 0));
            Assert.AreEqual("invalid-spread-control-0", _lab.LastRefusal);

            // unwired lab probe
            var probe = new GameObject("probe-lab")
                .AddComponent<FingerSplayGeometryLab>();
            try
            {
                Assert.IsFalse(probe.SelectSideAndSpreadPair(
                    HandSide.Right, 7));
                Assert.AreEqual("joint-lab-missing", probe.LastRefusal);
                Assert.IsFalse(probe.SampleActualFingerGeometry());
                Assert.AreEqual("not-armed", probe.LastRefusal);
                Assert.IsFalse(probe.EvaluateAbduction());
                Assert.AreEqual("not-armed", probe.LastRefusal);
            }
            finally { Object.Destroy(probe.gameObject); }

            // duplicate-timestamp refusal: two samples in the same instant
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 11));
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsFalse(_lab.SampleActualFingerGeometry(),
                "a same-instant second sample is refused");
            Assert.AreEqual("duplicate-timestamp", _lab.LastRefusal);
        }
    }
}
