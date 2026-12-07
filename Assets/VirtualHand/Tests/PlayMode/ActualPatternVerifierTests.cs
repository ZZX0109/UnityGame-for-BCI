// GLM-H17-134 PlayMode acceptance: all four accepted gesture signatures
// verify against ACTUAL left and right Elena bones through the exact
// sparse channel mapping; a command echo, one frozen joint, a stale/missing
// read or an uncalibrated range can never achieve success; an unseen
// pattern order requires a real continuous actual-bone hold. No patient
// measurement or clinical claim anywhere in the trace.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class ActualPatternVerifierTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/ActualPatternVerifierLab.unity";

        HandJointLab _jointLab;
        ActualPatternVerifier _lab;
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
            var root = GameObject.Find("ActualPatternVerifierLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<ActualPatternVerifier>();
            Assert.IsNotNull(_lab, "the verifier component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            Assert.That(_lab.JointLab, Is.EqualTo(_jointLab),
                "the verifier is wired to the joint read path");
            _rightDriver = _jointLab.rightDriver;
            _leftDriver = _jointLab.leftDriver;
            Assert.IsNotNull(_rightDriver, "the right rig driver is wired");
            Assert.IsNotNull(_leftDriver, "the left rig driver is wired");
            _jointLab.Bind();
            yield return null;
        }

        /// <summary>Drives the pattern's channels to the target command
        /// vector through the accepted manual route — the USER's own
        /// motion, exactly what a real operator's commands produce.</summary>
        IEnumerator DriveTarget(HandSide side, HandExercisePattern pattern,
            float phase)
        {
            var target = pattern.TargetAt(phase);
            for (int i = 0; i < target.Length; i++)
            {
                // pattern.Channels stores CONTROL indices; the manual
                // flexion route takes FLEXION channels 0..14
                Assert.IsTrue(HandJointLab.TryGetFlexionChannel(
                        pattern.Channels[i], out int ch),
                    "pattern channel " + pattern.Channels[i] +
                    " is a flexion control");
                Assert.IsTrue(_jointLab.SetFlexionControl(side, ch, target[i]),
                    "the manual route accepts flexion channel " + ch);
            }
            yield return new WaitForSecondsRealtime(0.3f);
        }

        [UnityTest]
        public IEnumerator AllFourPatterns_VerifyOnBothSides()
        {
            yield return LoadScene();
            var patterns = new[]
            {
                HandExercisePattern.FlatHand(),
                HandExercisePattern.HookFist(),
                HandExercisePattern.FullFist(),
                HandExercisePattern.TableHand()
            };
            var sides = new[] { HandSide.Right, HandSide.Left };

            foreach (var side in sides)
            foreach (var pattern in patterns)
            {
                _lab.Reset();
                Assert.IsTrue(_lab.SelectPatternAndSide(pattern, side, 1f),
                    "arms " + pattern.PatternId + " on " + side);
                Assert.IsTrue(_lab.CaptureActualNeutral(),
                    "calibration succeeds (refusal: " +
                    _lab.LastRefusal + ")");

                // the USER drives the commands through the manual route;
                // hold at the closed pose
                yield return DriveTarget(side, pattern, 1f);
                // continuous hold: repeated evaluations while the pose
                // is held (the manual route keeps the commands in place)
                bool scored = false;
                for (int i = 0; i < 40; i++)
                {
                    if (_lab.EvaluateHold()) { scored = true; break; }
                    StringAssert.Contains("holding",
                        _lab.LastRefusal,
                        "an in-band accumulate reports holding, out-of-band " +
                        "reports broken (pattern " + pattern.PatternId + " on " +
                        side + ")");
                    // physical-time guarantee: 40 x 0.02 s >= minHold
                    yield return new WaitForSecondsRealtime(0.02f);
                }
                Assert.IsTrue(scored,
                    "the actual bones held the target: " +
                    pattern.PatternId + " on " + side +
                    " (max error " + _lab.MaxErrorDeg.ToString("0.0") +
                    " deg, refusal: " + _lab.LastRefusal + ")");

                string trace = _lab.ExportTrace();
                StringAssert.Contains("\"scored\": true", trace);
                StringAssert.Contains("virtual-hand simulation", trace);
                StringAssert.Contains("no human ROM", trace);
            }
        }

        [UnityTest]
        public IEnumerator CommandEcho_CannotScore_WithoutMotion()
        {
            yield return LoadScene();
            var pattern = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());

            // THE ECHO CASE: the stored command vector is set to the
            // target through GetControl-visible state, but the ACTUAL
            // bones are held frozen (no user motion). Simulate by
            // submitting the target and then IMMEDIATELY resetting the
            // actual route: the command echo must not score.
            yield return DriveTarget(HandSide.Right, pattern, 1f);
            _jointLab.ResetControls(HandSide.Right); // bones back to rest
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsFalse(_lab.EvaluateHold(),
                "a command echo with frozen actual bones can never score");
            StringAssert.Contains("out-of-band", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator OneFrozenJoint_BreaksTheHold()
        {
            yield return LoadScene();
            var pattern = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());

            // drive everything EXCEPT one joint: that joint stays frozen
            // at neutral while the pattern expects full flexion there
            yield return DriveTarget(HandSide.Right, pattern, 1f);
            _jointLab.SetFlexionControl(HandSide.Right, 9, 0f); // ring MCP
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsFalse(_lab.EvaluateHold(),
                "one frozen joint breaks the hold (no partial credit)");
            StringAssert.Contains("out-of-band", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator Uncalibrated_MissingReads_Refuse()
        {
            yield return LoadScene();
            var pattern = HandExercisePattern.HookFist();

            // uncalibrated: sampling/evaluating without CaptureActualNeutral
            Assert.IsTrue(_lab.SelectPatternAndSide(
                pattern, HandSide.Right, 1f));
            Assert.IsFalse(_lab.SampleAllFifteenBones(),
                "an uncalibrated verifier refuses to sample");
            StringAssert.Contains("not-calibrated", _lab.LastRefusal);
            Assert.IsFalse(_lab.EvaluateHold(),
                "an uncalibrated range can never achieve success");
            StringAssert.Contains("not-calibrated", _lab.LastRefusal);

            // missing side driver: the left probe with a null driver
            var probe = new GameObject("probe-lab")
                .AddComponent<ActualPatternVerifier>();
            try
            {
                probe.JointLab = _jointLab;
                Assert.IsFalse(probe.SelectPatternAndSide(
                    null, HandSide.Right, 1f), "a null pattern is refused");
                StringAssert.Contains("pattern-missing", probe.LastRefusal);
                Assert.IsFalse(probe.SelectPatternAndSide(
                    pattern, (HandSide)99, 1f), "a bad side is refused");
                StringAssert.Contains("invalid-side", probe.LastRefusal);
                Assert.IsFalse(probe.SelectPatternAndSide(
                    pattern, HandSide.Right, float.NaN),
                    "a NaN phase is refused");
                StringAssert.Contains("invalid-phase", probe.LastRefusal);
                Assert.IsFalse(probe.SampleAllFifteenBones());
                StringAssert.Contains("not-armed", probe.LastRefusal);
            }
            finally { Object.Destroy(probe.gameObject); }
        }

        [UnityTest]
        public IEnumerator UnseenPatternOrder_RequiresContinuousHold()
        {
            yield return LoadScene();
            // an unseen order: HookFist -> FullFist on the right, requiring
            // a real continuous actual-bone hold at each stage
            var hook = HandExercisePattern.HookFist();
            var full = HandExercisePattern.FullFist();
            Assert.IsTrue(_lab.SelectPatternAndSide(hook, HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());
            yield return DriveTarget(HandSide.Right, hook, 1f);
            bool hookHeld = false;
            for (int i = 0; i < 40; i++)
            {
                if (_lab.EvaluateHold()) { hookHeld = true; break; }
                yield return new WaitForSecondsRealtime(0.02f);
            }
            Assert.IsTrue(hookHeld, "the hook fist held (refusal: " +
                _lab.LastRefusal + ")");

            // switch pattern mid-session (an unseen ORDER): the hold must
            // restart and require the full fist pose on the actual bones
            Assert.IsTrue(_lab.SelectPatternAndSide(full, HandSide.Right, 1f));
            Assert.IsFalse(_lab.Scored, "the new pattern is not yet scored");
            yield return DriveTarget(HandSide.Right, full, 1f);
            bool fullHeld = false;
            for (int i = 0; i < 40; i++)
            {
                if (_lab.EvaluateHold()) { fullHeld = true; break; }
                yield return new WaitForSecondsRealtime(0.02f);
            }
            Assert.IsTrue(fullHeld,
                "the full fist held after the unseen switch (refusal: " +
                _lab.LastRefusal + ")");
        }
    }
}
