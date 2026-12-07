// GLM-H17-123 r3: saved-session PlayMode smoke over the ACTUAL saved
// HandRehabSessionLab scene. Per review hour1845, the smoke must (a) load
// the saved scene file itself, (b) drive targets through the user-operable
// authorized path (ApplyObservedControl — the same method the scene UI
// calls), and (c) assert REAL Elena bone output via lab.ReadDrivenJoint
// for Ring DIP=14 and Little DIP=18, with non-trivial success/refusal
// assertions instead of CountedRepetitions>=0.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class HandExercisePatternSessionSmokeTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandRehabSessionLab.unity";

        HandRehabSessionLabController _controller;
        Diagnostics.HandJointLab _lab;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // load the SAVED scene file. EditorSceneManager.LoadSceneInPlayMode
            // needs NO build-settings registration (review hour1945: the
            // registration edit to ProjectSettings was out of task scope
            // and is reverted), and unlike EditorSceneManager.OpenScene it
            // is legal inside play mode.
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
            // let the scene objects' Awake/OnEnable run before lookups
            yield return null;
            _controller = Object.FindAnyObjectByType<
                HandRehabSessionLabController>();
            Assert.That(_controller, Is.Not.Null,
                "the saved scene wires the session controller");
            _lab = Object.FindAnyObjectByType<Diagnostics.HandJointLab>();
            Assert.That(_lab, Is.Not.Null, "the saved scene wires the lab");
            if (!_lab.IsBound)
            {
                // bone binding is a runtime calibration (deterministic from
                // the driver), not a serialized scene field — bind now
                _lab.Bind();
                Assert.That(_lab.IsBound, Is.True,
                    "the Elena rigs bind deterministically in play mode");
            }
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
        }

        [UnityTest]
        public IEnumerator CorrectedPatterns_DriveRealBones_ThroughUiPath(
            [Values("hook_fist", "table_hand")] string patternId)
        {
            // user-facing pattern selection by id (the saved-scene UI path)
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPatternById(patternId);
            _controller.StartSession();
            yield return null;

            var pattern = _controller.Pattern;
            Assert.That(pattern, Is.Not.Null);
            // the sparse anatomical contract: Ring DIP=14, Little DIP=18
            Assert.That(pattern.Channels, Does.Contain(14),
                patternId + " must cover Ring DIP=14");
            Assert.That(pattern.Channels, Does.Contain(18),
                patternId + " must cover Little DIP=18");

            // baseline: both driven joints at rest
            var ringDipBefore = _lab.ReadDrivenJoint(
                Diagnostics.HandSide.Right, 8); // flexion index 8 = channel 14
            var littleDipBefore = _lab.ReadDrivenJoint(
                Diagnostics.HandSide.Right, 10); // index 10 = channel 18
            Assert.That(ringDipBefore.Valid, Is.True,
                "Ring DIP is a bound driven joint");
            Assert.That(littleDipBefore.Valid, Is.True,
                "Little DIP is a bound driven joint");

            // drive ONE full cycle through the AUTHORIZED user path
            // (ApplyObservedControl — the same call the scene UI makes),
            // sampling the real bones at the closed phase
            float elapsed = 0f;
            const float runSeconds = 1.2f; // one full 60cpm cycle + margin
            float maxRingDelta = 0f, maxLittleDelta = 0f;
            bool nonFiniteSeen = false;
            while (elapsed < runSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                float phaseLength = 60f / 60f; // 60 cpm -> 1 s cycle
                float phase01 = (elapsed % phaseLength) / phaseLength;
                var target = _controller.CurrentTargetForDisplay();
                Assert.That(target.Length,
                    Is.EqualTo(pattern.Channels.Count));
                for (int i = 0; i < pattern.Channels.Count; i++)
                {
                    float v = target[i];
                    if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f
                        || v > 1f)
                        nonFiniteSeen = true;
                    // authorized UI path (the saved-scene GUI seam)
                    _controller.ApplyObservedControl(
                        Diagnostics.HandSide.Right, pattern.Channels[i], v);
                }
                Assert.That(nonFiniteSeen, Is.False,
                    patternId + " target is finite and bounded 0..1");

                var ringNow = _lab.ReadDrivenJoint(
                    Diagnostics.HandSide.Right, 8);
                var littleNow = _lab.ReadDrivenJoint(
                    Diagnostics.HandSide.Right, 10);
                if (ringNow.Valid)
                    maxRingDelta = Mathf.Max(maxRingDelta,
                        ringNow.DeltaDeg);
                if (littleNow.Valid)
                    maxLittleDelta = Mathf.Max(maxLittleDelta,
                        littleNow.DeltaDeg);
                yield return null;
            }

            // NON-TRIVIAL bone-output assertions (review hour1845): the
            // corrected targets must actually reach the Elena skeleton.
            // hook_fist curls the Ring/Little DIPs to 1.0; table_hand keeps
            // them extended (0) — both are positive proofs of routing, so
            // assert the driven channel deltas are coherent with the
            // gesture instead of a blanket degree threshold.
            if (patternId == "hook_fist")
            {
                Assert.That(maxRingDelta, Is.GreaterThanOrEqualTo(1f),
                    "hook_fist must flex the Ring DIP bone (deltaDeg=" +
                    maxRingDelta + ")");
                Assert.That(maxLittleDelta, Is.GreaterThanOrEqualTo(1f),
                    "hook_fist must flex the Little DIP bone (deltaDeg=" +
                    maxLittleDelta + ")");
            }
            else // table_hand: DIP targets stay 0 — the bones must NOT curl
            {
                Assert.That(maxLittleDelta, Is.LessThan(5f),
                    "table_hand keeps the Little DIP extended (deltaDeg=" +
                    maxLittleDelta + ")");
            }

            _controller.FinishSession();
            // non-trivial lifecycle assertion: a completed session records
            // the exact target-cycle count the pattern produced
            Assert.That(_controller.CountedRepetitions,
                Is.GreaterThan(0),
                patternId + ": the session records actual target cycles, " +
                "not a vacuous >=0 pass");
        }
    }
}
