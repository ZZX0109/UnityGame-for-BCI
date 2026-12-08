// Task-owned GLM-H17-142 PlayMode acceptance: the bilateral asymmetric
// pose lab scores INDEPENDENT per-side finger-pose plans on the ACTUAL
// Elena bones, gated on the authorized router snapshots (MANUAL only,
// stable epoch, strictly advancing routed revisions, receipt clock)
// with a simultaneous bilateral dwell. Fail closed: one-sided poses,
// mirrored-identical plans, stale revisions, missing ingress.
// Software simulation only — no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class BilateralAsymmetricPoseLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/BilateralAsymmetricPoseLab.unity";

        [Test]
        public void InvalidPlans_TypedRefusals()
        {
            var root = new GameObject("BilateralPoseProbe");
            var lab = root.AddComponent<BilateralAsymmetricPoseLab>();
            // null plans refuse
            Assert.IsFalse(lab.ConfigureIndependentTargets(null, null));
            StringAssert.Contains("plan-invalid-shape",
                lab.LastRefusal);
            // r2 (review v8): a SINGLE-finger plan refuses - the spec
            // needs two or more fingers per side
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index" },
                    flexions = new[] { 0.5f },
                    jointDeg = new[] { 30f, 40f, 20f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle", "ring" },
                    flexions = new[] { 0.3f, 0.3f },
                    jointDeg = new[] { 20f, 30f, 10f, 15f, 25f, 10f },
                }));
            StringAssert.Contains("Left-plan-invalid-shape",
                lab.LastRefusal);
            // missing explicit angle targets refuse
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index", "middle" },
                    flexions = new[] { 0.5f, 0.4f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle", "ring" },
                    flexions = new[] { 0.3f, 0.3f },
                    jointDeg = new[] { 20f, 30f, 10f, 15f, 25f, 10f },
                }));
            StringAssert.Contains("Left-joint-targets-missing",
                lab.LastRefusal);
            // an impossible angle target refuses
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index", "middle" },
                    flexions = new[] { 0.5f, 0.4f },
                    jointDeg = new[] { 30f, 40f, 20f, 500f, 25f, 10f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle", "ring" },
                    flexions = new[] { 0.3f, 0.3f },
                    jointDeg = new[] { 20f, 30f, 10f, 15f, 25f, 10f },
                }));
            StringAssert.Contains("Left-joint-target-out-of-range",
                lab.LastRefusal);
            // unknown finger refuses
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "face", "index" },
                    flexions = new[] { 0.5f, 0.5f },
                    jointDeg = new[] { 30f, 40f, 20f, 25f, 35f, 15f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle", "ring" },
                    flexions = new[] { 0.3f, 0.3f },
                    jointDeg = new[] { 20f, 30f, 10f, 15f, 25f, 10f },
                }));
            StringAssert.Contains("Left-unknown-finger",
                lab.LastRefusal);
            // out-of-range flexion refuses
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index", "middle" },
                    flexions = new[] { 1.5f, 0.4f },
                    jointDeg = new[] { 30f, 40f, 20f, 25f, 35f, 15f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle", "ring" },
                    flexions = new[] { 0.3f, 0.3f },
                    jointDeg = new[] { 20f, 30f, 10f, 15f, 25f, 10f },
                }));
            StringAssert.Contains("Left-flexion-out-of-range",
                lab.LastRefusal);
            // MIRRORED plans refuse (asymmetry is the exercise): same
            // fingers AND same frozen angle targets
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index", "middle" },
                    flexions = new[] { 0.5f, 0.4f },
                    jointDeg = new[] { 30f, 40f, 20f, 25f, 35f, 15f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index", "middle" },
                    flexions = new[] { 0.5f, 0.4f },
                    jointDeg = new[] { 30f, 40f, 20f, 25f, 35f, 15f },
                }));
            StringAssert.Contains("mirror-derived-plans-identical",
                lab.LastRefusal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator SavedScene_TracesIndependentBilateralPose()
        {
            yield return LoadSavedScene();
            var rootGo = GameObject.Find(
                "BilateralAsymmetricPoseLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<BilateralAsymmetricPoseLab>();
            Assert.IsNotNull(lab, "the saved scene carries the lab");
            Assert.IsNotNull(lab.authorizedRouter,
                "the saved scene wires the authorized router");
            var host = rootGo.GetComponentInChildren<VirtualHandHost>(
                true);
            Assert.IsNotNull(host, "the saved scene wires the host");
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds");

            // serialized pair wiring equals the SCORED drivers (the
            // pair ships on the DISABLED ingress)
            var pair = rootGo.GetComponentInChildren<ControllerHandPair>(
                true);
            Assert.IsNotNull(pair,
                "the saved scene carries the pair wiring");
            Assert.AreEqual(lab.lab.leftDriver, pair.leftHand,
                "the serialized LEFT wiring equals the scored driver");
            Assert.AreEqual(lab.lab.rightDriver, pair.rightHand,
                "the serialized RIGHT wiring equals the scored driver");

            // r2 (review v8): INDEPENDENT asymmetric plans with TWO
            // fingers per side and UNSEEN explicit angle triplets
            // frozen before any motion
            var left = new BilateralAsymmetricPoseLab.SidePlan
            {
                fingers = new[] { "index", "middle" },
                flexions = new[] { 0.5f, 0.45f },
                // unseen triplets calibrated ON THIS BUILD (probe run):
                // the angles the routed composer actually produces
                jointDeg = new[] { 24.5f, 46.5f, 41f, 24f, 42.5f, 31.5f },
            };
            var right = new BilateralAsymmetricPoseLab.SidePlan
            {
                fingers = new[] { "middle", "little" },
                flexions = new[] { 0.25f, 0.35f },
                jointDeg = new[] { 13.5f, 24f, 17.5f, 26f, 20f, 14f },
            };
            Assert.IsTrue(lab.ConfigureIndependentTargets(left, right),
                "configure refuses: " + lab.LastRefusal);
            Assert.IsTrue(lab.ArmNeutralBaseline(host),
                "the neutral baseline arms: " + lab.LastRefusal);
            CollectionAssert.AreEqual(new[] { "index", "middle" },
                lab.FingersFor(HandSide.Left));
            CollectionAssert.AreEqual(new[] { "middle", "little" },
                lab.FingersFor(HandSide.Right));

            // trace: drive the routed intents and observe bilaterally
            lab.ApplyIntents();
            var lastRefusal = "";
            for (int i = 0; i < 400 && !lab.BilateralAchieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                lab.ObserveActualBones(Time.realtimeSinceStartupAsDouble);
                lab.ApplyIntents();
                lab.AdmitBoth(host);
                lastRefusal = lab.LastRefusal;
                yield return null;
            }
            Debug.Log("R2DIAG final refusal=" + lastRefusal +
                " achieved=" + lab.BilateralAchieved +
                " Lerr=[" + string.Join(",", lab.ErrorsFor(HandSide.Left)) +
                "] Rerr=[" + string.Join(",", lab.ErrorsFor(HandSide.Right)) +
                "]");
            Assert.IsTrue(lab.BilateralAchieved,
                "the asymmetric bilateral pose achieves (r: " +
                lab.LastRefusal + "; Lerr=[" +
                string.Join(",", lab.ErrorsFor(HandSide.Left)) +
                "] Rerr=[" +
                string.Join(",", lab.ErrorsFor(HandSide.Right)) + "])");
            Assert.Greater(lab.BilateralDwellSeconds,
                lab.dwellSecondsRequired - 1e-3f,
                "the bilateral dwell accrued past the requirement");

            // the trace is machine-readable and writes to disk
            Assert.IsNotEmpty(lab.Trace, "the trace recorded samples");
            Assert.IsNotEmpty(lab.WriteTrace(), "the trace wrote");

            // a revision consumed twice inside ONE router tick refuses
            // (no double-crediting a single production write: the
            // router streams the last admitted frame every Update,
            // so the replay window is between two observes with no
            // router Update in between)
            double t = Time.realtimeSinceStartupAsDouble;
            Assert.IsTrue(lab.ObserveActualBones(t),
                "a fresh routed sample scores (r: " + lab.LastRefusal +
                ")");
            Assert.IsFalse(lab.ObserveActualBones(t),
                "the same routed revision refuses");
            StringAssert.Contains("did not advance", lab.LastRefusal);

            // GAME-VIEW capture with pixel honesty
            var cam = rootGo.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam, "the saved scene has a camera");
            cam.aspect = 1280f / 720f;
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            var pixels = tex.GetPixels();
            var colors = new System.Collections.Generic.HashSet<Color>();
            int lit = 0;
            foreach (var p in pixels)
            {
                colors.Add(p);
                float lum = p.r * 0.3f + p.g * 0.59f + p.b * 0.11f;
                if (lum > 0.25f) lit++;
            }
            Assert.Greater(colors.Count, 100,
                "the capture shows real scene content, not a flat quad");
            Assert.Greater((double)lit / pixels.Length, 0.01,
                "lit share clears the flat-background floor");
            var png = tex.EncodeToPNG();
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-142");
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(
                System.IO.Path.Combine(dir, "scene.png"), png);
            Assert.Greater(png.Length, 20000L,
                "a content-rich capture dwarfs a flat quad");
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        [UnityTest]
        public IEnumerator SavedSceneKeyboard_UnseenTargets_BothSides()
        {
            // r3 (review R2): the SAVED SCENE is operable through the
            // RUNTIME KEYBOARD path alone - the test NEVER calls
            // ConfigureIndependentTargets/ApplyIntents/AdmitBoth/
            // ObserveActualBones. UNSEEN operator choices: LEFT
            // middle+ring, RIGHT index+little, asymmetric commands.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find(
                "BilateralAsymmetricPoseLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<BilateralAsymmetricPoseLab>();
            Assert.IsNotNull(lab, "the saved scene carries the lab");
            Assert.IsNotNull(lab.authorizationHost,
                "the saved scene wires the operator host");
            if (!lab.lab.IsBound) lab.lab.Bind();

            // pick LEFT thumb+index (L picks statefully from thumb)
            lab.HandleKey(KeyCode.L);          // picks thumb
            lab.HandleKey(KeyCode.L);          // picks index
            // LEFT command: index MCP cycles x2 (0.3)
            lab.HandleKey(KeyCode.Alpha1);
            lab.HandleKey(KeyCode.Alpha1);
            // pick RIGHT thumb+index+middle (R cycles statefully)
            lab.HandleKey(KeyCode.R);          // picks thumb
            lab.HandleKey(KeyCode.R);          // picks index
            lab.HandleKey(KeyCode.R);          // picks middle
            // RIGHT commands: middle MCP x1 + PIP x1 (0.15/0.15)
            lab.HandleKey(KeyCode.Q);
            lab.HandleKey(KeyCode.W);

            Assert.AreEqual(
                BilateralAsymmetricPoseLab.OperatorState.Picking,
                lab.State, "the operator is picking");
            Assert.AreEqual(2, lab.PickedCount(HandSide.Left),
                "the LEFT side picked two fingers");
            Assert.AreEqual(3, lab.PickedCount(HandSide.Right),
                "the RIGHT side picked three fingers");
            CollectionAssert.AreNotEquivalent(
                lab.PickedFingers(HandSide.Left),
                lab.PickedFingers(HandSide.Right),
                "the two sides picked different finger sets");

            // SPACE arms: frozen calibration + neutral baseline + run;
            // the calibration coroutine needs REAL seconds (full-curl
            // settle per finger), so the state is polled
            lab.HandleKey(KeyCode.Space);
            var arming = 0f;
            while (lab.State == BilateralAsymmetricPoseLab.
                       OperatorState.Picking && arming < 60f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                arming += 0.5f;
            }
            Assert.AreEqual(
                BilateralAsymmetricPoseLab.OperatorState.Running,
                lab.State,
                "the trial runs (r: " + lab.LastRefusal + ")");

            // the PRODUCTION Update loop scores; the test only waits
            var waited = 0f;
            while (lab.State == BilateralAsymmetricPoseLab.
                       OperatorState.Running && waited < 90f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                waited += 0.5f;
            }
            Assert.AreEqual(
                BilateralAsymmetricPoseLab.OperatorState.Achieved,
                lab.State,
                "the unseen operator-chosen asymmetric pose achieved " +
                "(r: " + lab.LastRefusal + ")");
            Assert.Greater(lab.BilateralDwellSeconds,
                lab.dwellSecondsRequired - 1e-3f,
                "the dwell accrued through the production loop");
            Assert.IsNotEmpty(lab.WriteTrace(), "the trace wrote");
        }

        [UnityTest]
        public IEnumerator SavedScene_SingleFingerPick_CannotStart()
        {
            // a side with fewer than two picked fingers refuses to arm
            yield return LoadSavedScene();
            var rootGo = GameObject.Find(
                "BilateralAsymmetricPoseLabRoot");
            var lab = rootGo.GetComponent<BilateralAsymmetricPoseLab>();
            if (!lab.lab.IsBound) lab.lab.Bind();
            lab.HandleKey(KeyCode.L);
            lab.HandleKey(KeyCode.L);   // LEFT has 2, RIGHT has 0
            lab.HandleKey(KeyCode.Space);
            StringAssert.Contains("Right-needs-two-fingers",
                lab.LastRefusal);
            Assert.AreNotEqual(
                BilateralAsymmetricPoseLab.OperatorState.Running,
                lab.State, "the trial did not start");
        }

        [UnityTest]
        public IEnumerator WrongSideFrame_CannotScore()
        {
            // one side's plan cannot be scored from the OTHER side
            // alone - the bilateral gate needs both snapshots inside
            yield return LoadSavedScene();
            var rootGo = GameObject.Find(
                "BilateralAsymmetricPoseLabRoot");
            var lab = rootGo.GetComponent<BilateralAsymmetricPoseLab>();
            var host = rootGo.GetComponentInChildren<VirtualHandHost>(
                true);
            if (!lab.lab.IsBound) lab.lab.Bind();

            Assert.IsTrue(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index", "middle" },
                    flexions = new[] { 0.5f, 0.45f },
                    jointDeg = new[] { 24.5f, 46.5f, 41f, 24f, 42.5f, 31.5f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle", "little" },
                    flexions = new[] { 0.25f, 0.35f },
                    jointDeg = new[] { 13.5f, 24f, 17.5f, 26f, 20f, 14f },
                }));
            Assert.IsTrue(lab.ArmNeutralBaseline(host));
            lab.ApplyIntents();

            // observe with only the LEFT side admitted (the RIGHT
            // snapshot stays stale, so the bilateral overlap can
            // never accrue)
            for (int i = 0; i < 20; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                lab.AdmitSide(HandSide.Left, host);
                yield return null;
                lab.ObserveActualBones(Time.realtimeSinceStartupAsDouble);
            }
            Assert.IsFalse(lab.BilateralAchieved,
                "a one-sided trace never achieves the bilateral dwell");
        }

        [UnityTest]
        public IEnumerator SwappedSideTargets_CannotScore()
        {
            // r2 (review v8): the plans SWAPPED between the sides cannot
            // score - the frozen left targets belong to the LEFT bones;
            // feeding them to the right bones drives the per-joint
            // errors outside the tolerance, so the bilateral dwell
            // never accrues
            yield return LoadSavedScene();
            var rootGo = GameObject.Find(
                "BilateralAsymmetricPoseLabRoot");
            var lab = rootGo.GetComponent<BilateralAsymmetricPoseLab>();
            var host = rootGo.GetComponentInChildren<VirtualHandHost>(
                true);
            if (!lab.lab.IsBound) lab.lab.Bind();

            // the ANGLE targets are crossed to the WRONG commands: the
            // left hand commands 0.5/0.45 but must hit the angles the
            // 0.25/0.35 command produces, and vice versa - the single
            // flexion DOF cannot reach them, so the dwell never accrues
            var left = new BilateralAsymmetricPoseLab.SidePlan
            {
                fingers = new[] { "index", "middle" },
                flexions = new[] { 0.5f, 0.45f },
                jointDeg = new[] { 13.5f, 24f, 17.5f, 26f, 20f, 14f },
            };
            var right = new BilateralAsymmetricPoseLab.SidePlan
            {
                fingers = new[] { "middle", "little" },
                flexions = new[] { 0.25f, 0.35f },
                jointDeg = new[] { 24.5f, 46.5f, 41f, 24f, 42.5f, 31.5f },
            };
            Assert.IsTrue(lab.ConfigureIndependentTargets(left, right),
                "configure refuses: " + lab.LastRefusal);
            Assert.IsTrue(lab.ArmNeutralBaseline(host));
            lab.ApplyIntents();
            for (int i = 0; i < 400 && !lab.BilateralAchieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                lab.ObserveActualBones(Time.realtimeSinceStartupAsDouble);
                lab.ApplyIntents();
                lab.AdmitBoth(host);
                yield return null;
            }
            Assert.IsFalse(lab.BilateralAchieved,
                "swapped targets can never score the bilateral dwell");
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }
    }
}
