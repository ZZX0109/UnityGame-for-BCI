// Rehab glove module r15 acceptance: the four-mode integration mount
// (GloveIntentAssist) and the NeuralifeRehabTrainingLab scene.
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR15Tests
    {
        GameObject _go;
        GloveRehabRuntime _runtime;
        GloveIntentAssist _intent;
        GloveAssessmentController _assessment;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("intent-mount");
            _runtime = _go.AddComponent<GloveRehabRuntime>();
            _assessment = _go.AddComponent<GloveAssessmentController>();
            _assessment.runtime = _runtime;
            _assessment.ResetSession(GloveProvenance.Estimated);
            _intent = _go.AddComponent<GloveIntentAssist>();
            _intent.runtime = _runtime;
            _intent.assessment = _assessment;
        }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        }

        [Test]
        public void IntentAssist_DrivesAssistFlagAfterDebounce()
        {
            _intent.requireEmg = false; // intent-only arming
            _intent.intentConfidence = 0.9f;
            _intent.auxSource = new SimulatedEmgSource();
            _runtime.SetMode(SimulatedGloveSource.Mode.TriggerFist);
            _runtime.Tick(0.0);
            _intent.TickIntent(0.01);
            // sustained intent: permit arrives after armSeconds (1s)
            for (var i = 1; i <= 8; i++)
            {
                _runtime.Tick(i * 0.25);
                _intent.TickIntent(i * 0.25 + 0.01);
                if (_intent.Permit) break;
            }
            Assert.IsTrue(_intent.Permit,
                "sustained intent arms the gate");
            Assert.IsTrue(_assessment.deviceAssisted,
                "the permit IS the assist flag in mode 4");
            // the flagged ticks were recorded as ASSISTED
            Assert.AreEqual(GloveProvenance.Estimated,
                _runtime.GetLastProvenance(SeatedHandSide.Right),
                "pipeline lane stays ESTIMATED; the assist flag is " +
                "assessment bookkeeping, not a lane rewrite");
        }

        [Test]
        public void IntentAssist_LostIntent_RevokesAssist()
        {
            _intent.requireEmg = false;
            _intent.intentConfidence = 0.9f;
            _intent.auxSource = new SimulatedEmgSource();
            _runtime.SetMode(SimulatedGloveSource.Mode.TriggerFist);
            _runtime.Tick(0.0);
            _intent.TickIntent(0.01);
            for (var i = 1; i <= 8; i++)
            {
                _runtime.Tick(i * 0.25);
                _intent.TickIntent(i * 0.25 + 0.01);
                if (_intent.Permit) break;
            }
            Assert.IsTrue(_intent.Permit);
            // confidence drops and stays low past the release debounce
            _intent.intentConfidence = 0.1f;
            for (var i = 9; i <= 14; i++)
            {
                _runtime.Tick(i * 0.25);
                _intent.TickIntent(i * 0.25 + 0.01);
            }
            Assert.IsFalse(_intent.Permit);
            Assert.IsFalse(_assessment.deviceAssisted,
                "revoked intent releases the assist flag");
        }

        [Test]
        public void IntentAssist_SimulatedEmgCorroborates()
        {
            _intent.requireEmg = true;
            _intent.intentConfidence = 0.9f;
            _intent.auxSource = new SimulatedEmgSource();
            _runtime.SetMode(SimulatedGloveSource.Mode.TriggerFist);
            _runtime.Tick(0.0);
            _intent.TickIntent(0.01);
            for (var i = 1; i <= 12; i++)
            {
                _runtime.Tick(i * 0.25);
                _intent.TickIntent(i * 0.25 + 0.01);
                if (_intent.Permit) break;
            }
            Assert.IsTrue(_intent.Permit,
                "the simulated EMG wave clears the corroboration bar");
            Assert.AreEqual(GloveProvenance.Preset,
                _intent.auxSource.Provenance,
                "the simulated EMG stays PRESET");
        }

        [Test]
        public void TrainingLab_Scene_WiresAllMounts()
        {
            const string scenePath =
                "Assets/VirtualHand/Experiments/RehabGlove/" +
                "NeuralifeRehabTrainingLab.unity";
            if (!System.IO.File.Exists(scenePath))
                Assert.Ignore("scene not built yet");
            var scene = EditorSceneManager.OpenScene(scenePath,
                OpenSceneMode.Single);
            try
            {
                Assert.AreEqual("NeuralifeRehabTrainingLab", scene.name);
                var lab = UnityEngine.GameObject.Find(
                    "NeuralifeRehabTrainingLab");
                Assert.IsNotNull(lab);
                var training = lab.GetComponentInChildren
                    <GloveTrainingController>(true);
                var assessment = lab.GetComponentInChildren
                    <GloveAssessmentController>(true);
                var intent = lab.GetComponentInChildren
                    <GloveIntentAssist>(true);
                Assert.IsNotNull(training, "training mount present");
                Assert.IsNotNull(assessment, "assessment mount present");
                Assert.IsNotNull(intent, "intent mount present");
                Assert.AreEqual(runtimeOf(intent), _runtimeOf(assessment),
                    "intent and assessment share one runtime");
                Assert.IsNotNull(lab.GetComponentInChildren<GloveHud>(true));
                Assert.IsNotNull(lab.GetComponentInChildren<Camera>(true));
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            }
        }

        static GloveRehabRuntime runtimeOf(GloveIntentAssist intent) =>
            intent.runtime;

        static GloveRehabRuntime _runtimeOf(
            GloveAssessmentController assessment) => assessment.runtime;
    }
}
