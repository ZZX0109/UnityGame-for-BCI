// Rehab glove module r9 acceptance: the assessment-chain mount
// (GloveAssessmentController) and the NeuralifeHandAssessmentLab
// scene. Controller tests drive a real runtime with synthetic clocks;
// scene tests open the committed scene read-only like r4.
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;
using Neuralife.VirtualHand.RehabGlove.Editor;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR9Tests
    {
        GameObject _runtimeGo;
        GameObject _controllerGo;

        [TearDown]
        public void TearDown()
        {
            if (_controllerGo != null)
                UnityEngine.Object.DestroyImmediate(_controllerGo);
            if (_runtimeGo != null)
                UnityEngine.Object.DestroyImmediate(_runtimeGo);
        }

        (GloveRehabRuntime, GloveAssessmentController) SetUpSession()
        {
            _runtimeGo = new GameObject("runtime");
            var runtime = _runtimeGo.AddComponent<GloveRehabRuntime>();
            _controllerGo = new GameObject("assessment");
            var controller = _controllerGo
                .AddComponent<GloveAssessmentController>();
            controller.runtime = runtime;
            return (runtime, controller);
        }

        [Test]
        public void Controller_AccumulatesFrames_AllThreeAnalyzers()
        {
            var (runtime, controller) = SetUpSession();
            controller.ResetSession(GloveProvenance.Estimated);

            for (var i = 0; i <= 10; i++)
            {
                runtime.Tick(i * 0.1);
                controller.TickAssessment(i * 0.1 + 0.01);
            }
            Assert.AreEqual(11, controller.FramesObserved,
                "every tick with a fresh frame is observed");
            Assert.AreEqual(11,
                controller.BuildPerformance().FrameCount);
            Assert.AreEqual(11,
                controller.BuildParticipation().TickCount);
            Assert.AreEqual(11, controller.Classifier.TickCount);
        }

        [Test]
        public void Controller_AssistToggle_SplitsParticipation()
        {
            var (runtime, controller) = SetUpSession();
            controller.ResetSession(GloveProvenance.Estimated);

            runtime.SetMode(SimulatedGloveSource.Mode.TriggerFist);
            runtime.Tick(0.0);
            controller.TickAssessment(0.01);
            controller.deviceAssisted = false; // autonomous stretch
            for (var i = 1; i <= 5; i++)
            {
                runtime.Tick(i * 0.1);
                controller.TickAssessment(i * 0.1 + 0.01);
            }
            controller.deviceAssisted = true; // device-driven stretch
            for (var i = 6; i <= 10; i++)
            {
                runtime.Tick(i * 0.1);
                controller.TickAssessment(i * 0.1 + 0.01);
            }
            var participation = controller.BuildParticipation();
            Assert.Greater(participation.ActiveWork, 0.0);
            Assert.Greater(participation.AssistedWork, 0.0);
            Assert.AreEqual(0.5f, participation.AssistTimeRatio, 0.05f,
                "half of the session ran under the assist flag");
            Assert.AreEqual(2, controller.Classifier.Segments.Count,
                "the toggle split the session into two segments");
        }

        [Test]
        public void Controller_ComparisonCsv_FromBaseline()
        {
            var (runtime, controller) = SetUpSession();
            controller.ResetSession(GloveProvenance.Estimated);
            runtime.SetMode(SimulatedGloveSource.Mode.TriggerFist);
            runtime.Tick(0.0);
            for (var i = 1; i <= 10; i++)
            {
                runtime.Tick(i * 0.1);
                controller.TickAssessment(i * 0.1 + 0.01);
            }
            var baseline = controller.BuildPerformance();
            var csv = controller.BuildComparisonCsv(baseline);
            Assert.IsTrue(csv.StartsWith("finger,rom_before",
                System.StringComparison.Ordinal));
            // a baseline compared with itself is all zeros
            Assert.IsTrue(csv.Contains("0.0000"));
        }

        [Test]
        public void Controller_NullRuntime_NoOp()
        {
            _controllerGo = new GameObject("assessment");
            var controller = _controllerGo
                .AddComponent<GloveAssessmentController>();
            controller.runtime = null;
            controller.TickAssessment(1.0); // must not throw
            Assert.AreEqual(0, controller.FramesObserved);
        }

        [Test]
        public void AssessmentLab_Scene_WiresRuntimeAndController()
        {
            const string scenePath =
                "Assets/VirtualHand/Experiments/RehabGlove/" +
                "NeuralifeHandAssessmentLab.unity";
            if (!System.IO.File.Exists(scenePath))
                Assert.Ignore("scene not built yet");
            var scene = EditorSceneManager.OpenScene(scenePath,
                OpenSceneMode.Single);
            try
            {
                Assert.AreEqual("NeuralifeHandAssessmentLab", scene.name);
                var controller =
                    NeuralifeHandAssessmentLabBuilder.FindAssessment(
                        scene);
                Assert.IsNotNull(controller,
                    "the assessment controller drives the lab");
                Assert.IsNotNull(controller.runtime,
                    "the controller reads the glove runtime");
                Assert.IsNotNull(controller.runtime.rightDriver,
                    "the runtime drives the Elena hands");
                var lab = UnityEngine.GameObject.Find(
                    "NeuralifeHandAssessmentLab");
                Assert.IsNotNull(lab);
                Assert.IsNotNull(lab.GetComponentInChildren<GloveHud>(true),
                    "the HUD monitors the session");
                Assert.IsNotNull(
                    lab.GetComponentInChildren<Camera>(true),
                    "a first-person camera is present");
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            }
        }
    }
}
