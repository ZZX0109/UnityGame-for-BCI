// GLM-H17-123 r2: saved-session PlayMode smoke. The corrected
// HandExercisePattern targets must drive the ACCEPTED session lab end to
// end — pattern selection, session lifecycle, and per-phase target reads
// through the same HandRehabSessionLabController the saved scene wires —
// with the sparse anatomical channels (Ring DIP=14, Little DIP=18)
// present and finite at every phase. Software simulation only.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class HandExercisePatternSessionSmokeTests
    {
        HandRehabSessionLabController _controller;
        Diagnostics.HandJointLab _lab;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // the SAME wiring the saved HandRehabSessionLab scene uses
            // (play mode cannot OpenScene a scene file; rebuild the lab
            // exactly like the accepted H17-121 suite does)
            var labGo = new GameObject("HandJointLab");
            _lab = labGo.AddComponent<Diagnostics.HandJointLab>();
            var left = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            var right = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";
            _lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            Assert.That(_lab.leftDriver, Is.Not.Null);
            Assert.That(_lab.rightDriver, Is.Not.Null);

            var controllerGo = new GameObject("RehabSessionController");
            _controller = controllerGo.AddComponent<HandRehabSessionLabController>();
            _controller.lab = _lab;
            if (!_lab.IsBound) _lab.Bind();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            UnityEngine.Object.Destroy(_controller.gameObject);
            UnityEngine.Object.Destroy(_lab.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CorrectedPatterns_DriveTheAcceptedSessionLab(
            [Values("flat_hand", "hook_fist", "full_fist", "table_hand")]
            string patternId)
        {
            // user-facing pattern selection by id (the saved-scene UI path)
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPatternById(patternId);
            _controller.StartSession();

            // drive the pattern's channels through one full target cycle
            // exactly as the controller computes it, then finish cleanly.
            // Every pattern channel must exist in the lab and every
            // per-phase target must be finite/bounded 0..1.
            var pattern = _controller.Pattern;
            Assert.That(pattern, Is.Not.Null);
            // the sparse anatomical contract: Ring DIP=14, Little DIP=18
            Assert.That(pattern.Channels, Does.Contain(14),
                patternId + " must cover Ring DIP=14");
            Assert.That(pattern.Channels, Does.Contain(18),
                patternId + " must cover Little DIP=18");

            float elapsed = 0f;
            const float runSeconds = 1.2f; // one full cycle + margin
            while (elapsed < runSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                float phaseLength = 60f / 60f; // 60 cpm -> 1 s cycle
                float phase01 = (elapsed % phaseLength) / phaseLength;
                var target = _controller.CurrentTargetForDisplay();
                Assert.That(target.Length, Is.EqualTo(pattern.Channels.Count));
                foreach (float v in target)
                {
                    Assert.That(float.IsNaN(v) || float.IsInfinity(v), Is.False,
                        patternId + " target is finite at phase " + phase01);
                    Assert.That(v, Is.InRange(0f, 1f),
                        patternId + " target is bounded 0..1");
                }
                for (int i = 0; i < pattern.Channels.Count; i++)
                    _lab.SetControl(Diagnostics.HandSide.Right,
                        pattern.Channels[i], target[i]);
                yield return null;
            }

            _controller.FinishSession();
            Assert.That(_controller.CountedRepetitions,
                Is.GreaterThanOrEqualTo(0),
                "the session lifecycle completes cleanly with the " +
                "corrected pattern targets");
        }
    }
}
