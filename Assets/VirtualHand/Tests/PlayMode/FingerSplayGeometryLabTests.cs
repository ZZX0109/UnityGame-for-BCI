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

            // re-arm on the RIGHT side: index-middle (spread control 7).
            // r2 (review hour0545): the ring-little pair needed a 30-degree
            // drift limit because this rig couples ring spread into MCP
            // flexion — relaxing the threshold to admit a pose defeats the
            // separation the spec asks for, so the right-side proof now
            // uses the pair with genuine spread isolation and keeps the
            // DEFAULT 5-degree drift limit (the gate itself is still
            // proven by FlexionOnly_NeverPasses).
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 7),
                "the right trial re-arms");
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsTrue(_jointLab.SetControl(HandSide.Right, 7, 1f));
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            Assert.IsTrue(_lab.EvaluateAbduction(),
                "the RIGHT side scores independently at the DEFAULT drift " +
                "limit (refusal: " + _lab.LastRefusal + ")");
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

        [UnityTest]
        public IEnumerator InvalidBoneRead_FailsClosed_NeverZeroDrift()
        {
            // r2 (review hour0545): an invalid/missing actual read must
            // FAIL CLOSED — the r1 code treated NaN readback as 0-degree
            // drift, so a disconnected rig could pass with a fabricated
            // zero. Destroy the WHOLE right rig: the bone read dies, and
            // the sample must be refused instead of recording 0 drift.
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 11));
            yield return null;
            Object.Destroy(_rightDriver.gameObject);
            yield return null;
            yield return null;
            Assert.IsFalse(_lab.SampleActualFingerGeometry(),
                "an unavailable flexion readback refuses the sample " +
                "instead of fabricating 0-degree drift");
            // either typed refusal is honest fail-closed: the bone
            // transforms are gone (bone-missing-runtime) or the MCP
            // flexion readback is invalid (flexion-read-unavailable)
            Assert.That(
                _lab.LastRefusal == "flexion-read-unavailable" ||
                _lab.LastRefusal == "bone-missing-runtime", Is.True,
                "the refusal is typed fail-closed, got: " + _lab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator DistalFlexionOnly_NeverMasksAsSplay()
        {
            // r5 (review v13 counterexample): a PIP/DIP-only flexed pose
            // moves the tips while the MCP read stays at zero — the r4
            // code sampled whole-finger tip vectors for the splay angle
            // and read only the MCP channel for drift, so such a pose
            // could change the "splay" angle and tip separation yet
            // report drift=0 and pass. Now: (a) the splay metric uses
            // the MCP->PIP proximal axes, invariant under distal
            // flexion; (b) the drift gate sees all three flexion joints
            // of each finger.
            yield return LoadScene();
            Assert.IsTrue(_lab.SelectSideAndSpreadPair(HandSide.Right, 11));
            yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry());
            float splayBefore = _lab.SplayAngleDeg;

            // flex ONLY the PIP+DIP joints of middle (controls 9,10) and
            // ring (controls 13,14) — MCPs 8/12 stay at zero
            var ctr = new float[20];
            ctr[9] = 1f;   // middle PIP
            ctr[10] = 1f;  // middle DIP
            ctr[13] = 1f;  // ring PIP
            ctr[14] = 1f;  // ring DIP
            _rightDriver.SetControls(ctr);
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(_lab.SampleActualFingerGeometry(),
                "the distal-flexion sample reads fine");

            // the proximal-axis splay angle is essentially unmoved —
            // distal flexion must not rotate the inter-finger metric
            float splayDelta = Mathf.Abs(_lab.SplayAngleDeg - splayBefore);
            Assert.That(splayDelta, Is.LessThan(2f),
                "PIP/DIP-only flexion leaves the proximal-axis splay " +
                "angle unchanged (delta " +
                splayDelta.ToString("0.##") + " deg)");

            // the drift gate now SEES the distal joints: whatever the
            // separation did, the pose must never score as abduction
            bool result = _lab.EvaluateAbduction();
            Assert.IsFalse(result,
                "distal-flexion-only motion can never score as splay " +
                "(drift " + _lab.FlexionDriftDeg.ToString("0.#") + " deg)");
            Assert.That(_lab.LastRefusal, Does.StartWith("flexion-drift")
                .Or.StartsWith("no-splay-response"),
                "the refusal is the drift gate or the no-response gate, " +
                "got: " + _lab.LastRefusal);
            Assert.That(_lab.FlexionDriftDeg, Is.GreaterThan(5f),
                "the six-joint drift gate caught the distal flexion " +
                "(the MCP-only read reported 0 here before the fix)");
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator OperatorPath_FullCycle_SceneCaptureAndTrace()
        {
            // r2 (review hour0545): the saved scene is operable through
            // the task-owned operator handler only (side, pair, spread
            // sample, evaluate), and a legible committed-scene PNG plus
            // the machine trace ship as evidence.
            yield return LoadScene();
            _lab.HandleOperatorKey(
                FingerSplayGeometryLab.OperatorKey.SelectRight);
            _lab.HandleOperatorKey(FingerSplayGeometryLab.OperatorKey.Pair1);
            Assert.IsTrue(_lab.IsArmed, "the handler armed the pair");
            _lab.HandleOperatorKey(FingerSplayGeometryLab.OperatorKey.SpreadSample);
            Assert.That(_lab.SeparationM, Is.GreaterThan(0f),
                "the spread sample recorded actual geometry");

            // r3 (review hour0615): the MOTION comes from the handler's
            // own SpreadOn/SpreadOff commands (the W hold) — no direct
            // _jointLab.SetControl anywhere, so the documented controls
            // can actually move the scene.
            // r4: the splay angle itself is now the inter-finger
            // abduction angle between the two proximal long axes
            // (review follow-up), so the trace labels an anatomically
            // meaningful degree; scoring is unchanged.
            _lab.HandleOperatorKey(FingerSplayGeometryLab.OperatorKey.SpreadOn);
            for (int i = 0; i < 6; i++) yield return null;
            _lab.HandleOperatorKey(FingerSplayGeometryLab.OperatorKey.SpreadSample);
            _lab.HandleOperatorKey(FingerSplayGeometryLab.OperatorKey.SpreadOff);
            _lab.HandleOperatorKey(FingerSplayGeometryLab.OperatorKey.Evaluate);
            Assert.IsTrue(_lab.Scored,
                "the operator path scores through the handler alone");

            var camGo = new GameObject("evidence-camera");
            var root = GameObject.Find("FingerSplayGeometryLabRoot");
            Assert.IsNotNull(root, "the lab root exists");
            camGo.transform.SetParent(root.transform, false);
            // r3: the whole board-scale layout in ONE frame — title line,
            // both hands ON the keys, status text and trace all legible
            camGo.transform.localPosition = new Vector3(0f, 0.45f, 0.55f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.02f, 0.0f) - camGo.transform.position);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 50f;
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
                "evidence", "GLM-H17-132");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r5-scene.png"), tex.EncodeToPNG());
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir,
                "r5-trace.json"), _lab.ExportTrace());

            // r4: a BLANK capture must never pass — a uniform frame
            // (e.g. a graphics-less run) satisfies any single-channel
            // threshold, so also require actual colour variety on the
            // sampled grid before calling this real scene content.
            int hits = 0;
            var distinct = new System.Collections.Generic.HashSet<Color32>();
            for (int y = 0; y < h; y += 8)
                for (int x = 0; x < w; x += 8)
                {
                    var c = tex.GetPixel(x, y);
                    distinct.Add(c);
                    if (c.b > 0.1f) hits++;
                }
            Assert.That(hits, Is.GreaterThan(50),
                "the capture shows real scene content");
            Assert.That(distinct.Count, Is.GreaterThan(16),
                "the capture is not a uniform blank frame");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
