using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// R20 minimum integration checks: the unified hub can enter all four
    /// modes on the SINGLE production chain, authorized MANUAL input reaches
    /// real Elena bones, replay still completes a physical grasp, and mode
    /// switches leave no stale input / pending target / grant behind.
    /// </summary>
    public sealed class R20DemoIntegrationPlayModeTests
    {
        const string HubScene = "Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity";

        IEnumerator LoadHub()
        {
            var load = SceneManager.LoadSceneAsync(HubScene, LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null, "DemoHub must be in EditorBuildSettings");
            while (!load.isDone)
                yield return null;
            NeuralifeDemoController controller = null;
            // Wait in real time, not in frames: batchmode frames are far
            // shorter than a real frame, so a frame budget can expire before an
            // additive scene load finishes.
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
                if (controller != null && controller.LabReady)
                    break;
                yield return null;
            }
            Assert.That(controller, Is.Not.Null, "DemoHub controller exists");
            Assert.That(controller.LabReady, Is.True,
                "single production chain loaded additively; status=" + controller.Status +
                " scenes=" + SceneManager.sceneCount);
        }

        static IEnumerator WaitFor(Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;
        }

        [UnityTest]
        public IEnumerator HubEntersAllFourModesWithoutSecondProductionChain()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            foreach (NeuralifeDemoController.DemoMode mode in Enum.GetValues(
                         typeof(NeuralifeDemoController.DemoMode)))
            {
                Assert.That(controller.EnterMode(mode), Is.True, mode + " entry");
                yield return null;
                Assert.That(controller.CurrentMode, Is.EqualTo(mode));
                Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                    FindObjectsSortMode.None).Length, Is.EqualTo(1), "single Host");
                Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(
                    FindObjectsSortMode.None).Length, Is.EqualTo(1), "single Router");
                Assert.That(UnityEngine.Object.FindObjectsByType<PhysicalGraspExecutor>(
                    FindObjectsSortMode.None).Length, Is.EqualTo(1), "single Executor");
                Assert.That(UnityEngine.Object.FindObjectsByType<NeuralifeDemoController>(
                    FindObjectsSortMode.None).Length, Is.EqualTo(1), "single demo controller");
            }
        }

        [UnityTest]
        public IEnumerator HubCanEnterAndReturnFromUpperLimbLabWithOneInputChain()
        {
            yield return LoadHub();
            var hub = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(hub.OpenUpperLimbLab(), Is.True,
                "UpperLimbLab must be included in Build Settings");
            yield return WaitFor(() =>
                UnityEngine.Object.FindAnyObjectByType<BilateralUpperLimbController>() != null,
                15f);

            var upperLimb = UnityEngine.Object.FindAnyObjectByType<BilateralUpperLimbController>();
            Assert.That(upperLimb, Is.Not.Null, "upper-limb runtime loaded");
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1),
                "the lab replaces the hub so the production and lab chains cannot overlap");
            Assert.That(SceneManager.GetActiveScene().path,
                Is.EqualTo(NeuralifeDemoController.UpperLimbLabScenePath));
            Assert.That(upperLimb.bodyController, Is.Not.Null);
            Assert.That(upperLimb.bodyController.leftUpperArm, Is.Not.Null);
            Assert.That(upperLimb.bodyController.rightUpperArm, Is.Not.Null);
            Assert.That(UnityEngine.Object.FindObjectsByType<FullBodyPoseController>(
                FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(
                FindObjectsSortMode.None).Length, Is.EqualTo(1));

            var panel = UnityEngine.Object.FindAnyObjectByType<UpperLimbLabPanel>();
            Assert.That(panel, Is.Not.Null, "upper-limb lab navigation is present");
            Assert.That(panel.ReturnToDemoHub(), Is.True);
            yield return WaitFor(() =>
            {
                var restoredHub = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
                return restoredHub != null && restoredHub.LabReady;
            }, 15f);

            var returnedHub = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(returnedHub, Is.Not.Null);
            Assert.That(returnedHub.LabReady, Is.True, returnedHub.Status);
            Assert.That(SceneManager.sceneCount, Is.EqualTo(2),
                "the demo hub plus its existing additive physical lab are restored");
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(
                FindObjectsSortMode.None).Length, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator JointControlAuthorizedInputMovesRealElenaBone()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            Assert.That(controller.ManualGrant, Is.Not.Null, "MANUAL capability issued by Host");

            var driver = UnityEngine.Object.FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None)
                .First(d => d.IsMirrored); // native Elena left hand
            Transform bone = driver.transform.GetComponentsInChildren<Transform>(true)
                .First(t => t.name.Contains("index_02"));
            Quaternion before = bone.localRotation;


            var controls = Enumerable.Repeat(1f, 20).ToArray();
            for (int i = 3; i < 20; i += 4)
                controls[i] = 0.5f;
            for (int i = 0; i < 8; i++)
            {
                Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, controls), Is.True);
                yield return null;
            }
            yield return WaitFor(() => Quaternion.Angle(before, bone.localRotation) > 0.1f, 5f);
            Assert.That(Quaternion.Angle(before, bone.localRotation), Is.GreaterThan(0.1f),
                "authorized MANUAL must move the real Elena bone through the single writer");
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var snapshot), Is.True);
            Assert.That(snapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
        }

        [UnityTest]
        public IEnumerator PhysicalReplayStillCompletesOneGrasp()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.PhysicalGraspReplay), Is.True);
            var lab = UnityEngine.Object.FindAnyObjectByType<PhysicalGraspLabDriver>();
            var executor0 = UnityEngine.Object.FindAnyObjectByType<PhysicalGraspExecutor>();
            // Batchmode advances scaled time far slower than wall clock (the
            // R19 scenario loop is gated on fixedTime), so bound this by real
            // time generously instead of assuming a 60 Hz pace.
            yield return WaitFor(() => executor0.LastAcceptedCommandSequence > 0UL, 60f);
            Assert.That(lab.Records.Count, Is.GreaterThan(0), "software replay produced grasp records");
            var executor = UnityEngine.Object.FindAnyObjectByType<PhysicalGraspExecutor>();
            Assert.That(executor.LastAcceptedCommandSequence, Is.GreaterThan(0UL),
                "replay must reach an accepted grasp command, not just trace records");
        }

        [UnityTest]
        public IEnumerator Stage2ReplayCommitsAtMostOncePerObjectPerHostStep()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.InHandManipulationReplay), Is.True);
            var stage2 = UnityEngine.Object.FindAnyObjectByType<InHandManipulationLabDriver>();
            Assert.That(stage2, Is.Not.Null);
            yield return WaitFor(() => stage2.Records.Count > 0, 20f);
            var executor = UnityEngine.Object.FindAnyObjectByType<PhysicalGraspExecutor>();
            var duplicate = executor.Records
                .Where(r => r.event_type == "relative_target_commit" && r.accepted)
                .GroupBy(r => (r.object_id, r.host_physics_step))
                .FirstOrDefault(g => g.Count() > 1);
            Assert.That(duplicate, Is.Null,
                "one object, one host physics step, at most one relative-target commit");
            Assert.That(executor.RegisteredObjectCount, Is.GreaterThanOrEqualTo(3));
        }

        [UnityTest]
        public IEnumerator KeyboardPrototypeOutputsShortTextThroughIngress()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.KeyboardPrototype), Is.True);
            for (int i = 0; i < "NEURALIFE".Length; i++)
            {
                Assert.That(controller.StepKeyboard(), Is.True, "probe " + i);
                yield return null;
            }
            Assert.That(controller.KeyboardText, Is.EqualTo("NEURALIFE"));
        }

        [UnityTest]
        public IEnumerator ModeSwitchLeavesNoStaleGrantOrPendingTarget()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            var controls = Enumerable.Repeat(0.4f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, controls), Is.True);

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.PhysicalGraspReplay), Is.True);
            yield return null;
            Assert.That(controller.ManualGrant, Is.Null, "old grant revoked on switch");
            // TryGetSnapshot answers "is this side addressable", not "is a lane
            // live": it succeeds and reports Active=false once the grant is
            // gone. In this scene an inference lane may legitimately stay
            // active, so assert the MANUAL lane itself, not the aggregate.
            yield return WaitFor(() =>
            {
                controller.TryGetSnapshot(SeatedHandSide.Left, out var probe);
                return !probe.Lanes.Any(l => l.Source == AuthorizedHandInputSource.Manual && l.Active);
            }, 3f);
            var executor = UnityEngine.Object.FindAnyObjectByType<PhysicalGraspExecutor>();
            Assert.That(executor.HasPendingRelativeTarget, Is.False, "no stale pending target");
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var snapshot), Is.True);
            Assert.That(snapshot.Lanes.Any(l => l.Source == AuthorizedHandInputSource.Manual && l.Active),
                Is.False, "old authorized lane cleared");
        }
    }
}
