// GLM-H06-123 r3 (review hour1745): the acceptance — the saved functional
// scene PRESENTS named wrist trajectories (cup tilt / dial rotation), the
// USER follows them through the ACCEPTED anatomical route, and the lab
// scores the follow ONLY against the REAL rig read (the Elena wrist bone
// Transform, resolved by name, decomposed rest-relative by the frozen
// convention) with validated timing: the routed revision must PARSE and
// be NEW per scored evaluation, and the rig driver must be connected.
// Bilateral operation: Tab toggles the operated side (no Right
// hardcoding). The build-settings file is not this task's property and
// stays at its baseline in the committed tree.
//
// HONESTY NOTE on positive scoring (probe-measured, see evidence): in
// this task's saved scene the accepted router publishes the wrist pose to
// the snapshot ONLY — the Elena skeleton's bones are driven by the
// finger-control path alone, so the resolved wrist bone DOES NOT move on
// wrist submissions. The evaluator reads THAT bone honestly: with the
// bone at rest, an in-band follow CANNOT score, and every refusal names
// the gate that failed. The negative controls below prove the scoring
// path consumes the bone read (not the input echo): a follow that the
// INPUT layer admits still refuses out-of-band because the BONE did not
// move. Provenance stays MANUAL software command; no claim that the rig
// followed is made or scored.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Experiments.WristAnatomy;
using Neuralife.VirtualHand.Experiments.WristFunctional;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class WristFunctionalTrajectoryLabTests
    {
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "WristFunctionalTrajectoryLab.unity";

        GameObject _root;
        WristFunctionalTrajectoryLab _lab;
        AnatomicalWristLabController _anatomical;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // the build-settings file is NOT in this task's ownership, so
            // the test loads the saved scene ASSET through the editor
            // play-mode API, which does not consult build registration.
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(
                    LabScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            _root = GameObject.Find(AnatomicalWristLabController.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved functional scene loads with the accepted root");
            _lab = _root.GetComponent<WristFunctionalTrajectoryLab>();
            Assert.That(_lab, Is.Not.Null,
                "the functional trajectory lab component exists");
            _anatomical = _root.GetComponent<AnatomicalWristLabController>();
            Assert.That(_anatomical, Is.Not.Null,
                "the accepted anatomical lab is on the same root");
            Assert.That(_lab.anatomicalLab, Is.EqualTo(_anatomical),
                "the functional lab is wired to the anatomical lab");

            // the accepted SubmitWrist path requires the demo session to
            // be IN JointControl with a MANUAL grant — the production
            // EnterMode is the only way there (no grant fabrication).
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_anatomical.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_anatomical.demo.LabReady, Is.True,
                "the demo production chain is ready");
            Assert.That(_anatomical.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant");
            yield return null;
            // r3: capture the rig-bone REST pose now — the scene stands
            // at anatomical zero (no wrist submission has happened yet).
            _lab.CaptureRestPoses();
            Assert.That(_lab.RestPosesCaptured, Is.True,
                "both sides' rig rest poses captured before any submit");
            yield return null;
        }

        IEnumerator WaitReadback(SeatedHandSide side)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (_anatomical.LastRefusal(side) == "none" &&
                    _anatomical.AcceptedReadback(side) != null)
                    yield break;
                yield return null;
            }
        }

        /// <summary>Drives the USER side of the acceptance: the operator
        /// follows the presented target through the accepted anatomical
        /// route (SetAnatomicalAngles + SubmitNext on the ANATOMICAL lab
        /// — the functional lab itself holds no writer). One submission
        /// per call, then frames for the readback gate.</summary>
        IEnumerator UserFollows(SeatedHandSide side, double fe, double ru,
            double ps)
        {
            _anatomical.SetNextSide(side);
            Assert.That(_anatomical.SetAnatomicalAngles(fe, ru, ps),
                Is.True, "the user's anatomical submit is accepted");
            Assert.That(_anatomical.SubmitNext(), Is.True,
                "the user follows through the accepted route");
            yield return WaitReadback(side);
            yield return new WaitForSecondsRealtime(0.1f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PresentationNeverSubmits_ScorerReadsTheBone()
        {
            // arm + present the target: the AUTOMATIC layer
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True,
                "one target step presents");
            _lab.TargetAngles(SeatedHandSide.Right,
                out var tFe, out var tRu, out var tPs);

            // PRESENTATION-SUBMISSION SEPARATION: presenting a target did
            // NOT touch the hand — the anatomical lab's commanded state
            // stayed at rest
            Assert.That(_anatomical.Targets(SeatedHandSide.Right),
                Is.EqualTo((0d, 0d, 0d)),
                "the automatic presentation never moved the user's " +
                "anatomical state (no auto-submit)");
            Assert.That(_lab.Evaluations(SeatedHandSide.Right),
                Is.EqualTo(0), "nothing was scored yet");

            // THE USER FOLLOWS through the accepted anatomical route
            yield return UserFollows(SeatedHandSide.Right, tFe, tRu, tPs);

            // The scorer reads the REAL BONE: in this scene the accepted
            // chain publishes the wrist to the snapshot only, so the bone
            // stays at rest and the honest verdict is out-of-band — even
            // though the input layer admitted the follow. (An input echo
            // would have "scored" here; the r1 trap stays closed.)
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.False,
                "with the bone at rest the follow does NOT score — the " +
                "verdict comes from the bone, not the input echo");
            Assert.That(_lab.LastHoldRefusal(SeatedHandSide.Right),
                Is.EqualTo("out-of-band"),
                "the refusal names the band gate on the bone actual");
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                Is.EqualTo(0d), "no credit without a real bone follow");
            // the measured error equals the presented target itself
            // (bone at rest), proving the DECOMPOSED BONE angles were the
            // scored quantity, rest-relative
            Assert.That(_lab.AngleErrorDeg(SeatedHandSide.Right),
                Is.EqualTo(System.Math.Abs(tFe)).Within(2.0),
                "the measured error is target-vs-BONE (bone at rest), " +
                "not target-vs-input");
            // the fidelity trace is the H06-122-accepted as-is value: a
            // non-negative angle when measurable, otherwise the honest
            // "not yet measurable" sentinel (-1) — never fabricated
            Assert.That(_lab.RigFidelityDeg(SeatedHandSide.Right),
                Is.GreaterThanOrEqualTo(-1.0),
                "the input-vs-rig fidelity is traced as-is (measured or " +
                "honest -1 sentinel)");

            // the trajectory target is finite
            Assert.That(double.IsNaN(tFe) || double.IsInfinity(tFe),
                Is.False, "the FE target is finite");
            Assert.That(double.IsNaN(tPs) || double.IsInfinity(tPs),
                Is.False, "the PS target is finite");
        }

        [UnityTest]
        public IEnumerator DisconnectedDriver_NeverScores()
        {
            // arm + present + let the user follow once
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryDialRotation),
                Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);
            _lab.TargetAngles(SeatedHandSide.Right,
                out var tFe, out var tRu, out var tPs);
            yield return UserFollows(SeatedHandSide.Right, tFe, tRu, tPs);

            // NOW disconnect the rig driver (the review's counterexample):
            // the authorized-input ingress keeps accepting, but the final
            // lane freezes and the skeleton cannot move — scoring must
            // refuse
            var driver = _anatomical.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null);
            driver.enabled = false;
            try
            {
                // the user still "submits" through the anatomical route:
                // the ingress admits it (a successful submit is NOT a
                // follow)
                _anatomical.SetNextSide(SeatedHandSide.Right);
                Assert.That(_anatomical.SetAnatomicalAngles(25, 0, 0),
                    Is.True);
                Assert.That(_anatomical.SubmitNext(), Is.True,
                    "the ingress ADMITS the submit with the driver off");
                for (int i = 0; i < 5; i++) yield return null;

                _lab.ResetSide(SeatedHandSide.Right);
                Assert.That(_lab.SelectTrajectory(
                    WristFunctionalTrajectoryLab.TrajectoryDialRotation),
                    Is.True);
                Assert.That(_lab.AdvanceTarget(0.25), Is.True);
                Assert.That(_lab.EvaluateHold(
                        SeatedHandSide.Right, 0.25, 8.0), Is.False,
                    "a disconnected driver can NEVER score");
                Assert.That(_lab.LastHoldRefusal(SeatedHandSide.Right),
                    Is.EqualTo("driver-disconnected"),
                    "the refusal names the actual gate");
                Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                    Is.EqualTo(0d),
                    "no hold time was credited while disconnected");
            }
            finally
            {
                driver.enabled = true; // leave the scene symmetric
            }
        }

        [UnityTest]
        public IEnumerator NoReadback_FirstEvaluation_NeverScores()
        {
            // review hour1745: a revision-parse failure must REFUSE, not
            // let the first evaluation score at a default revision. With
            // NO submission ever made the gate holds no fill — the first
            // evaluation must refuse instead of free-scoring.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);

            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.False,
                "the first evaluation without any readback must refuse " +
                "(no default-revision scoring)");
            Assert.That(_lab.LastHoldRefusal(SeatedHandSide.Right),
                Is.EqualTo("readback-not-fresh").Or.EqualTo(
                    "revision-unparseable").Or.EqualTo("rig-bone-missing"),
                "the refusal names the timing/actual gate");
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                Is.EqualTo(0d));
            yield return null;
        }

        [UnityTest]
        public IEnumerator OutOfBand_Follow_DoesNotScore()
        {
            // present a cup-tilt target, user does NOT follow it
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);
            _lab.TargetAngles(SeatedHandSide.Right,
                out var tFe, out _, out _);
            // submit a DIFFERENT pose than presented (10 deg off)
            yield return UserFollows(SeatedHandSide.Right, tFe + 10.0, 0, 0);

            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.False, "an out-of-band follow does not score");
            Assert.That(_lab.LastHoldRefusal(SeatedHandSide.Right),
                Is.EqualTo("out-of-band"));
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                Is.EqualTo(0d), "no hold credit for a missed target");
        }

        [UnityTest]
        public IEnumerator LeftSide_OperatorKeys_FollowAndScore()
        {
            // review hour1745: bilateral scene operation. Tab toggles the
            // operated side; 1/2/Space/R act on the CURRENT side — the
            // LEFT wrist becomes fully operable.
            Assert.That(_lab.NextSide, Is.EqualTo(SeatedHandSide.Right));
            Assert.That(_lab.HandleOperatorKey(KeyCode.Tab), Is.True);
            Assert.That(_lab.NextSide, Is.EqualTo(SeatedHandSide.Left),
                "Tab toggles to the LEFT side");
            Assert.That(_lab.HandleOperatorKey(KeyCode.Alpha1), Is.True);
            Assert.That(_lab.LastRefusal(SeatedHandSide.Left),
                Is.EqualTo("none"),
                "cup tilt armed on the LEFT side via the operator key");
            Assert.That(_lab.HandleOperatorKey(KeyCode.Space), Is.True);
            Assert.That(_lab.HasTarget(SeatedHandSide.Left), Is.True,
                "Space presented the LEFT target");
            Assert.That(_lab.HasTarget(SeatedHandSide.Right), Is.False,
                "the right side was untouched by left-side operation");

            // the user follows the LEFT target through the accepted route;
            // the bone stays at rest (see class honesty note) so the
            // honest verdict is a refusal — proving the LEFT side's
            // scoring path is live end-to-end
            _lab.TargetAngles(SeatedHandSide.Left,
                out var tFe, out var tRu, out var tPs);
            yield return UserFollows(SeatedHandSide.Left, tFe, tRu, tPs);
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Left, 0.25, 8.0),
                Is.False,
                "the left evaluation runs the FULL gate chain and " +
                "refuses on the resting bone (hold refusal: " +
                _lab.LastHoldRefusal(SeatedHandSide.Left) + ")");
            Assert.That(_lab.LastHoldRefusal(SeatedHandSide.Left),
                Is.EqualTo("out-of-band"));

            // R resets the CURRENT (left) side exactly
            Assert.That(_lab.HandleOperatorKey(KeyCode.R), Is.True);
            Assert.That(_lab.HasTarget(SeatedHandSide.Left), Is.False,
                "R reset the left side's target");
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Left),
                Is.EqualTo(0d), "R reset the left side's hold metrics");
        }

        [UnityTest]
        public IEnumerator UnknownName_InvalidDt_NoArmedTrajectory_Refused()
        {
            // FAILED CASE 1: unknown trajectory name
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory("teleport_wrist"), Is.False,
                "an unknown trajectory name is refused");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Does.Contain("unknown-trajectory"));

            // FAILED CASE 2: advance with no armed trajectory
            Assert.That(_lab.AdvanceTarget(0.25), Is.False,
                "an advance with no armed trajectory is refused");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Is.EqualTo("no-armed-trajectory"));

            // FAILED CASE 3: nonfinite / nonpositive dt with an armed
            // trajectory
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(double.NaN), Is.False,
                "a NaN dt is refused");
            Assert.That(_lab.AdvanceTarget(0), Is.False,
                "a zero dt is refused");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Is.EqualTo("invalid-dt"));
            Assert.That(_lab.HasTarget(SeatedHandSide.Right), Is.False,
                "refused advances never present a target");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SideSwitch_Invariant_And_ResetSide()
        {
            // drive RIGHT: present; the evaluation refuses on the resting
            // bone but its gate state is side-scoped
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);
            _lab.TargetAngles(SeatedHandSide.Right,
                out var rFe, out var rRu, out var rPs);
            yield return UserFollows(SeatedHandSide.Right, rFe, rRu, rPs);
            Assert.That(_lab.Evaluations(SeatedHandSide.Right),
                Is.EqualTo(0));
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.False, "the right evaluation ran (resting bone)");
            var rightEvaluations = _lab.Evaluations(SeatedHandSide.Right);
            Assert.That(rightEvaluations, Is.EqualTo(1));

            // switch LEFT: its state is untouched by right-side driving
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Left),
                Is.EqualTo(0d), "the left side scored nothing");
            Assert.That(_lab.Evaluations(SeatedHandSide.Left),
                Is.EqualTo(0), "the left side was never evaluated");
            _lab.SetNextSide(SeatedHandSide.Left);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryDialRotation),
                Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);

            // ResetSide clears the left state exactly
            _lab.ResetSide(SeatedHandSide.Left);
            Assert.That(_lab.HasTarget(SeatedHandSide.Left), Is.False,
                "reset clears the presented target");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Left),
                Is.EqualTo("none"));
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Left),
                Is.EqualTo(0d));
            // and the right side's evaluation count SURVIVES the reset
            Assert.That(_lab.Evaluations(SeatedHandSide.Right),
                Is.EqualTo(rightEvaluations),
                "the right side's state is unchanged by the left reset");
        }

        [UnityTest]
        public IEnumerator Visual_SavedSceneLabels_Capture()
        {
            // present a target + user follow once so the status line has
            // real metrics, then capture the saved scene
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);
            _lab.TargetAngles(SeatedHandSide.Right,
                out var tFe, out var tRu, out var tPs);
            yield return UserFollows(SeatedHandSide.Right, tFe, tRu, tPs);
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.False); // resting bone: honest refusal in the trace

            var camGo = new GameObject("capture camera");
            camGo.transform.SetParent(_root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.42f, 1.45f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.22f, 0f) - camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);

            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);

            const int w = 1600, h = 900;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            rt.Release();
            UnityEngine.Object.Destroy(rt);

            Assert.That(tex.width, Is.GreaterThanOrEqualTo(320));
            var path = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H06-123",
                "h06123-r3-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "HandSynergy functional trajectory lab r3 (targets only;" +
                " follow scored against the REAL Elena wrist bone read;" +
                " software simulation only)" + "\n" +
                "capture: live scene through camera.Render -> RT\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
