// GLM-H06-123 r2 (review hour1715): the acceptance — the saved functional
// scene PRESENTS named wrist trajectories (cup tilt / dial rotation), the
// USER follows them through the ACCEPTED anatomical route, and the lab
// scores the follow ONLY against the actual readback with a connected
// rig driver. r1's auto-submit replay is gone: presentation never moves
// the hand, and a disconnected driver can never score.
//
// Negative controls: unknown name / no armed trajectory / invalid dt /
// presentation-without-submission / disconnected-driver scoring refusal /
// out-of-band hold refusal. Provenance stays MANUAL software command.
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
            // r2 (review hour1715): the build-settings file is NOT in this
            // task's ownership, so the test loads the saved scene ASSET
            // through the editor play-mode API, which does not consult
            // build registration.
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
        /// per call, then one frame for the readback gate.</summary>
        IEnumerator UserFollows(double fe, double ru, double ps)
        {
            _anatomical.SetNextSide(_lab.NextSide);
            Assert.That(_anatomical.SetAnatomicalAngles(fe, ru, ps),
                Is.True, "the user's anatomical submit is accepted");
            Assert.That(_anatomical.SubmitNext(), Is.True,
                "the user follows through the accepted route");
            yield return WaitReadback(_lab.NextSide);
        }

        [UnityTest]
        public IEnumerator PresentationNeverSubmits_UserFollowsAndScores()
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
            // NOT touch the hand — the anatomical lab has no submission,
            // its commanded state stayed at rest
            Assert.That(_anatomical.Targets(SeatedHandSide.Right),
                Is.EqualTo((0d, 0d, 0d)),
                "the automatic presentation never moved the user's " +
                "anatomical state (no auto-submit)");
            Assert.That(_lab.Evaluations(SeatedHandSide.Right),
                Is.EqualTo(0), "nothing was scored yet");

            // THE USER FOLLOWS through the accepted anatomical route
            yield return UserFollows(tFe, tRu, tPs);

            // scoring now succeeds against the ACTUAL readback
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.True, "an in-band follow with a connected driver and " +
                "a fresh readback scores (hold refusal: " +
                _lab.LastHoldRefusal(SeatedHandSide.Right) + ")");
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                Is.EqualTo(0.25).Within(1e-9),
                "exactly one dt of hold was credited");
            Assert.That(_lab.AngleErrorDeg(SeatedHandSide.Right),
                Is.GreaterThanOrEqualTo(0.0),
                "the target-vs-actual error is MEASURED");
            Assert.That(_lab.InBandSamples(SeatedHandSide.Right),
                Is.EqualTo(1));

            // the trajectory target is finite
            Assert.That(double.IsNaN(tFe) || double.IsInfinity(tFe),
                Is.False, "the FE target is finite");
            Assert.That(double.IsNaN(tPs) || double.IsInfinity(tPs),
                Is.False, "the PS target is finite");
        }

        [UnityTest]
        public IEnumerator DisconnectedDriver_NeverScores()
        {
            // arm + present + let the user follow once (fresh readback)
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryDialRotation),
                Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);
            _lab.TargetAngles(SeatedHandSide.Right,
                out var tFe, out var tRu, out var tPs);
            yield return UserFollows(tFe, tRu, tPs);

            // sanity: connected, the follow scores
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.True, "the connected baseline scores");
            var scored = _lab.HoldSeconds(SeatedHandSide.Right);

            // NOW disconnect the rig driver (the review's counterexample):
            // the authorized-input ingress keeps accepting, but the final
            // lane freezes and the skeleton cannot move — the readback
            // gate stops filling, so scoring must refuse
            var driver = _anatomical.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null);
            driver.enabled = false;
            try
            {
                // the user still "submits" through the anatomical route:
                // the ingress admits it (that is exactly the trap r1 fell
                // into — a successful submit is NOT a follow)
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
            Assert.That(scored, Is.GreaterThan(0d),
                "the connected baseline did score before the disconnect");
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
            yield return UserFollows(tFe + 10.0, 0, 0);

            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.False, "an out-of-band follow does not score");
            Assert.That(_lab.LastHoldRefusal(SeatedHandSide.Right),
                Is.EqualTo("out-of-band"));
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                Is.EqualTo(0d), "no hold credit for a missed target");
            Assert.That(_lab.AngleErrorDeg(SeatedHandSide.Right),
                Is.EqualTo(10.0).Within(2.0),
                "the measured error reflects the missed target");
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
            // drive RIGHT: present + user-follow once
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SelectTrajectory(
                WristFunctionalTrajectoryLab.TrajectoryCupTilt), Is.True);
            Assert.That(_lab.AdvanceTarget(0.25), Is.True);
            _lab.TargetAngles(SeatedHandSide.Right,
                out var rFe, out var rRu, out var rPs);
            yield return UserFollows(rFe, rRu, rPs);
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.True);
            var rightHold = _lab.HoldSeconds(SeatedHandSide.Right);
            Assert.That(rightHold, Is.GreaterThan(0.0));

            // switch LEFT: its state is untouched by right-side driving
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Left),
                Is.EqualTo(0d), "the left side scored nothing");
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
            // and the right side's score SURVIVES the left reset
            Assert.That(_lab.HoldSeconds(SeatedHandSide.Right),
                Is.EqualTo(rightHold),
                "the right side's hold is unchanged by the left reset");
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
            yield return UserFollows(tFe, tRu, tPs);
            Assert.That(_lab.EvaluateHold(SeatedHandSide.Right, 0.25, 8.0),
                Is.True);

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
                "h06123-r2-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                "HandSynergy functional trajectory lab r2 (targets only;" +
                " follow via anatomical controls; software simulation " +
                "only)" + "\n" +
                "capture: live scene through camera.Render -> RT\n");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(camGo);
        }
    }
}
