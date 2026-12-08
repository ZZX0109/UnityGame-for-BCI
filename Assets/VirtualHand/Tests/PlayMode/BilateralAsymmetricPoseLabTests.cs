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
            // unknown finger refuses
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "face" },
                    flexions = new[] { 0.5f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index" },
                    flexions = new[] { 0.3f },
                }));
            StringAssert.Contains("Left-unknown-finger",
                lab.LastRefusal);
            // out-of-range flexion refuses
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index" },
                    flexions = new[] { 1.5f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index" },
                    flexions = new[] { 0.3f },
                }));
            StringAssert.Contains("Left-flexion-out-of-range",
                lab.LastRefusal);
            // MIRRORED plans refuse (asymmetry is the exercise)
            Assert.IsFalse(lab.ConfigureIndependentTargets(
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index" },
                    flexions = new[] { 0.5f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "index" },
                    flexions = new[] { 0.5f },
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

            // INDEPENDENT asymmetric plans: LEFT index at 0.5,
            // RIGHT middle at 0.25 - different fingers and angles
            var left = new BilateralAsymmetricPoseLab.SidePlan
            {
                fingers = new[] { "index" },
                flexions = new[] { 0.5f },
            };
            var right = new BilateralAsymmetricPoseLab.SidePlan
            {
                fingers = new[] { "middle" },
                flexions = new[] { 0.25f },
            };
            Assert.IsTrue(lab.ConfigureIndependentTargets(left, right),
                "configure refuses: " + lab.LastRefusal);
            Assert.IsTrue(lab.ArmNeutralBaseline(host),
                "the neutral baseline arms: " + lab.LastRefusal);
            CollectionAssert.AreEqual(new[] { "index" },
                lab.FingersFor(HandSide.Left));
            CollectionAssert.AreEqual(new[] { "middle" },
                lab.FingersFor(HandSide.Right));

            // trace: drive the routed intents and observe bilaterally
            lab.ApplyIntents();
            for (int i = 0; i < 400 && !lab.BilateralAchieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                lab.ObserveActualBones(Time.realtimeSinceStartupAsDouble);
                lab.ApplyIntents();
                lab.AdmitBoth(host);
                yield return null;
            }
            Assert.IsTrue(lab.BilateralAchieved,
                "the asymmetric bilateral pose achieves (r: " +
                lab.LastRefusal + ")");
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
                    fingers = new[] { "index" },
                    flexions = new[] { 0.5f },
                },
                new BilateralAsymmetricPoseLab.SidePlan
                {
                    fingers = new[] { "middle" },
                    flexions = new[] { 0.25f },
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
