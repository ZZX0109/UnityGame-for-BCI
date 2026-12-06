using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.H06;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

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

        static string DescribeSnapshot(AuthorizedHandInputSnapshot snapshot)
        {
            string lanes = string.Join(";", snapshot.Lanes.Select(lane =>
                lane.Source + "[active=" + lane.Active + ",wrist=" + lane.HasWrist +
                ",routed=" + lane.Routed + ",epoch=" + lane.Epoch +
                ",revision=" + lane.Revision + ",routedEpoch=" + lane.RoutedEpoch +
                ",routedRevision=" + lane.RoutedRevision + ",rejected=" + lane.RejectedFrames + "]"));
            return "active=" + snapshot.Active + ", output=" + snapshot.Source +
                ", outputEpoch=" + snapshot.Epoch + ", outputRevision=" + snapshot.Revision +
                ", outputRouted=" + snapshot.RoutedEpoch + "/" + snapshot.RoutedRevision +
                ", wrist=" + snapshot.HasWrist + ", wristSource=" + snapshot.WristSource +
                ", wristEpoch=" + snapshot.WristEpoch + ", wristRevision=" + snapshot.WristRevision +
                ", writes=" + snapshot.ProductionWrites + ", refusal=" + snapshot.LastRefusal +
                ", lanes=" + lanes;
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

        [UnityTest]
        public IEnumerator ManualTimestampUsesRealtimeInsteadOfAccumulatedRevisionOffset()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            // A large revision must not move the capture timestamp into the
            // future. The prior revision-scaled timestamp did exactly that,
            // eventually biasing elapsed-time and latency measurements.
            var revisionField = typeof(NeuralifeDemoController).GetField(
                "_revision", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(revisionField, Is.Not.Null);
            revisionField.SetValue(controller, 1_000_000L);

            double beforeS = Time.realtimeSinceStartupAsDouble;
            var controls = Enumerable.Repeat(0.4f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, controls), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var first), Is.True);
            Assert.That(first.TimestampS, Is.GreaterThanOrEqualTo(beforeS));
            Assert.That(first.TimestampS - beforeS, Is.LessThan(0.01),
                "revision count must not add synthetic seconds to the source timestamp");

            double firstTimestampS = first.TimestampS;
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, controls), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var second), Is.True);
            Assert.That(second.TimestampS, Is.GreaterThan(firstTimestampS),
                "same-tick submissions remain strictly monotonic");
            Assert.That(second.TimestampS - Time.realtimeSinceStartupAsDouble, Is.LessThan(0.01),
                "only a minimal same-tick tie-break is permitted");
        }

        [UnityTest]
        public IEnumerator ManualAuthorizationAdvancesPastRouterEpochHistory()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var before), Is.True);
            long previousEpoch = before.Lanes
                .Single(lane => lane.Source == AuthorizedHandInputSource.Manual).Epoch;

            // Simulate a newly constructed controller whose local epoch
            // counter restarted while the shared Router retained its lane
            // history after the previous grant was revoked.
            var epochField = typeof(NeuralifeDemoController).GetField(
                "_epoch", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(epochField, Is.Not.Null);
            epochField.SetValue(controller, 0L);

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left,
                Enumerable.Repeat(0.4f, 20).ToArray()), Is.True,
                "the restarted controller must use an epoch newer than Router history");
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var after), Is.True);
            var manual = after.Lanes.Single(lane => lane.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manual.Epoch, Is.GreaterThan(previousEpoch));
        }

        [UnityTest]
        public IEnumerator DisablingManualControllerRevokesBothRouterLanes()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            var controls = Enumerable.Repeat(0.4f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, controls), Is.True);
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Right, controls), Is.True);

            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var leftBefore), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var rightBefore), Is.True);
            Assert.That(leftBefore.Lanes.Single(lane => lane.Source ==
                AuthorizedHandInputSource.Manual).Active, Is.True);
            Assert.That(rightBefore.Lanes.Single(lane => lane.Source ==
                AuthorizedHandInputSource.Manual).Active, Is.True);

            controller.enabled = false;
            Assert.That(controller.ManualGrant, Is.Null,
                "disabling the producer spends its capability");
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var leftAfter), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var rightAfter), Is.True);
            Assert.That(leftAfter.Lanes.Single(lane => lane.Source ==
                AuthorizedHandInputSource.Manual).Active, Is.False);
            Assert.That(rightAfter.Lanes.Single(lane => lane.Source ==
                AuthorizedHandInputSource.Manual).Active, Is.False);
            yield return null;
        }

        // ---- GLM-H06-110: side-specific wrist state -----------------------

        [UnityTest]
        public IEnumerator SideSpecificWrist_SubmitsIndependentlyAndStreams()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            yield return null;

            var leftWrist = new Vector3(0.05f, 0.02f, -0.01f);
            var leftRotation = Quaternion.Euler(15f, -30f, 45f);
            // Submit a LEFT-only wrist (position AND rotation). Before the fix
            // this silently armed the shared state for BOTH hands.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                leftWrist, leftRotation), Is.True);
            yield return null; // let one held-stream tick publish

            // The LEFT manual lane must carry the submitted position and
            // rotation numerically (the snapshot's top-level HasWrist reflects
            // the FinalOutput lane; the wrist lives on the Manual lane).
            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            var leftManual = left.Lanes.FirstOrDefault(
                l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftManual.Active, Is.True, "left manual lane is live");
            Assert.That(leftManual.HasWrist, Is.True, "left wrist frame is live");
            Assert.That(leftManual.WristPositionM,
                Is.EqualTo(leftWrist).Using(Vector3DeltaComparer.Comparer),
                "left wrist position must round-trip numerically");
            Assert.That(Quaternion.Angle(leftManual.WristRotationXyzw, leftRotation),
                Is.LessThan(0.5f), "left wrist rotation must round-trip numerically");

            // The RIGHT manual lane must have NO wrist: a left submit must
            // not arm the right side, and right finger controls stay untouched.
            controller.TryGetSnapshot(SeatedHandSide.Right, out var right);
            var rightManual = right.Lanes.FirstOrDefault(
                l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(rightManual.HasWrist, Is.False,
                "a left wrist submit must not arm the right wrist");
            Assert.That(controller.Controls(NeuralifeDemoController.DemoHand.Right),
                Is.EqualTo(OpenControlsApproximately()),
                "a left wrist submit must not alter right finger controls");
        }

        static float[] OpenControlsApproximately()
        {
            var values = new float[20];
            for (int i = 3; i < 20; i += 4) values[i] = 0.5f;
            return values;
        }

        /// <summary>NUnit comparer for per-component Vector3 equality.</summary>
        sealed class Vector3DeltaComparer : IComparer<Vector3>
        {
            public static readonly Vector3DeltaComparer Comparer = new();
            public int Compare(Vector3 x, Vector3 y)
            {
                if (Mathf.Abs(x.x - y.x) > 1e-4f || Mathf.Abs(x.y - y.y) > 1e-4f ||
                    Mathf.Abs(x.z - y.z) > 1e-4f)
                    return 1;
                return 0;
            }
        }

        [UnityTest]
        public IEnumerator SaveRestore_KeepsSideSpecificWrist()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            yield return null;

            // Snapshot: right wrist set, left wrist unset. Save it.
            var rightWrist = new Vector3(-0.03f, 0.06f, 0.02f);
            var rightRotation = Quaternion.Euler(0f, 90f, 10f);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Right,
                rightWrist, rightRotation), Is.True);
            yield return null;
            Assert.That(controller.SavePose(), Is.True);

            // After the save, set the LEFT wrist too — the snapshot must
            // not gain it.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.04f, 0.01f, 0.0f), Quaternion.identity), Is.True);
            yield return null;

            Assert.That(controller.RestorePose(), Is.True);
            yield return null;

            // LEFT: the snapshot had no wrist, so restore must explicitly
            // clear the post-save wrist in the authorized path (checked on
            // the Manual lane; the FinalOutput wrist follows arbitration).
            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            var leftManual = left.Lanes.FirstOrDefault(
                l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftManual.HasWrist, Is.False,
                "restore must clear a wrist the snapshot never had");

            // RIGHT: restored wrist equals the saved pose numerically.
            controller.TryGetSnapshot(SeatedHandSide.Right, out var right);
            var rightManual = right.Lanes.FirstOrDefault(
                l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(rightManual.HasWrist, Is.True);
            Assert.That(rightManual.WristPositionM,
                Is.EqualTo(rightWrist).Using(Vector3DeltaComparer.Comparer),
                "restored right wrist position must equal the saved pose");
            Assert.That(Quaternion.Angle(rightManual.WristRotationXyzw, rightRotation),
                Is.LessThan(0.5f),
                "restored right wrist rotation must equal the saved pose");
            Assert.That(right.Lanes.Any(l => l.Source == AuthorizedHandInputSource.Manual),
                Is.True, "manual lane survives restore on the right");
        }

        // ---- r3 (hour11 review): wrist reset/restore preserve fingers ----

        [UnityTest]
        public IEnumerator R3_WristReset_PreservesNonZeroFingerControls()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            // Non-zero, non-uniform finger pose on the left hand.
            var fingers = Enumerable.Repeat(0.5f, 20).ToArray();
            fingers[0] = 0.9f; fingers[4] = 0.1f;
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, fingers), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.02f, 0.0f, 0.0f), Quaternion.Euler(0f, 30f, 0f)), Is.True);
            yield return null;

            // Wrist reset must clear ONLY the wrist channels.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                Vector3.zero, Quaternion.identity), Is.True);
            yield return null;

            controller.TryGetSnapshot(SeatedHandSide.Left, out var snapshot);
            var manual = snapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manual.Controls20, Is.EqualTo(fingers),
                "the 20 finger controls survive a wrist reset exactly");
        }

        [UnityTest]
        public IEnumerator R3_RestoreWithNoWrist_PreservesRestoredFingers()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            // Snapshot: fingers non-zero, NO wrist on the left side.
            var fingers = Enumerable.Repeat(0.7f, 20).ToArray();
            fingers[1] = 0.2f;
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, fingers), Is.True);
            Assert.That(controller.SavePose(), Is.True);

            // Post-save: set BOTH a wrist and DIFFERENT fingers.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.03f, 0.0f, 0.0f), Quaternion.Euler(0f, 45f, 0f)), Is.True);
            var afterSave = Enumerable.Repeat(0.1f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, afterSave), Is.True);
            yield return null;

            Assert.That(controller.RestorePose(), Is.True);
            yield return null;

            // The restored (saved) finger values must survive the no-wrist
            // side's wrist-clearing submit; OpenControls() here would wipe
            // them to 0.
            controller.TryGetSnapshot(SeatedHandSide.Left, out var snapshot);
            var manual = snapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manual.Controls20, Is.EqualTo(fingers),
                "restore must not overwrite restored fingers with an open pose");
            Assert.That(manual.HasWrist, Is.False,
                "the no-wrist snapshot side clears the post-save wrist");
        }

        // ---- r4 (codex-review-20261204-ready-wave): commit-after-accept ----

        [UnityTest]
        public IEnumerator R4_RefusedWristSubmit_LeavesAcceptedStateUntouched()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            // Accepted baseline: one wrist pose per side, distinct fingers.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.01f, 0.0f, 0.0f), Quaternion.Euler(0f, 20f, 0f)), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Right,
                new Vector3(-0.01f, 0.0f, 0.0f), Quaternion.Euler(0f, -20f, 0f)), Is.True);
            var leftFingers = Enumerable.Repeat(0.4f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, leftFingers), Is.True);
            yield return null;

            // The accepted left/right wrist poses and the 20 finger channels
            // zero quaternion, non-finite values. Each must leave the lane
            // exactly at the previously accepted state.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(float.NaN, 0f, 0f), Quaternion.Euler(0f, 60f, 0f)), Is.False,
                "NaN position is refused");
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0f, 0f, 0f), new Quaternion(0f, 0f, 0f, 0f)), Is.False,
                "all-zero quaternion is refused");
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(float.PositiveInfinity, 0f, 0f), Quaternion.identity), Is.False,
                "infinite position is refused");
            yield return null;

            // The accepted left/right wrist poses and the 20 finger channels
            // must be exactly what they were after the last accept.
            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            controller.TryGetSnapshot(SeatedHandSide.Right, out var right);
            var leftManual = left.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            var rightManual = right.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftManual.HasWrist, Is.True, "left wrist stays set");
            Assert.That(Quaternion.Angle(leftManual.WristRotationXyzw, Quaternion.Euler(0f, 20f, 0f)),
                Is.LessThan(1e-3f), "left wrist rotation unchanged by refusals");
            Assert.That(leftManual.Controls20, Is.EqualTo(leftFingers),
                "left 20 finger channels unchanged by refusals");
            Assert.That(rightManual.HasWrist, Is.True, "right wrist stays set");
        }

        [UnityTest]
        public IEnumerator R4_RejectedThenNextFrame_ContinuesFromLastAcceptedState()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            var fingers = Enumerable.Repeat(0.6f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, fingers), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.02f, 0.0f, 0.0f), Quaternion.Euler(0f, 30f, 0f)), Is.True);

            // A refused submit in between must not advance or corrupt state.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(float.NaN, 0f, 0f), Quaternion.identity), Is.False);

            // Next accepted submit flows normally and the snapshot reflects
            // the new pose, not a mix with the refused one.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.03f, 0.0f, 0.0f), Quaternion.Euler(0f, 60f, 0f)), Is.True);
            yield return null;

            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            var manual = left.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(Quaternion.Angle(manual.WristRotationXyzw, Quaternion.Euler(0f, 60f, 0f)),
                Is.LessThan(1e-3f), "the next accepted submit defines the pose");
            Assert.That(manual.Controls20, Is.EqualTo(fingers),
                "finger channels still intact after refuse-then-accept");
        }

        // ---- r5 (codex-review-20261204-hour15-recheck): no bypass lanes ----

        [UnityTest]
        public IEnumerator R5_RefusedManualSubmit_FingerCacheKeepsLastAccepted()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            var fingers = Enumerable.Repeat(0.55f, 20).ToArray();
            fingers[2] = 0.8f;
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, fingers), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.015f, 0.0f, 0.0f), Quaternion.Euler(0f, 25f, 0f)), Is.True);

            // A manual submit the ROUTER must refuse (non-finite controls):
            // the accepted finger cache and the accepted wrist must both
            // survive exactly as they were.
            var poisoned = Enumerable.Repeat(float.NaN, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, poisoned), Is.False,
                "non-finite controls are refused");
            yield return null;   // let the held-stream run with the caches
            yield return null;

            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            var manual = left.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manual.Controls20, Is.EqualTo(fingers),
                "refused manual submit leaves the accepted 20 channels unchanged");
            Assert.That(manual.HasWrist, Is.True);
            Assert.That(Quaternion.Angle(manual.WristRotationXyzw, Quaternion.Euler(0f, 25f, 0f)),
                Is.LessThan(1e-3f), "accepted wrist survives the refused manual submit");
        }

        [UnityTest]
        public IEnumerator R5_RestoreClearsWrist_HeldStreamDoesNotResurrectIt()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            // Snapshot: fingers F1, NO wrist on the left side.
            var saved = Enumerable.Repeat(0.65f, 20).ToArray();
            saved[1] = 0.15f;
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, saved), Is.True);
            Assert.That(controller.SavePose(), Is.True);

            // Post-save: set an accepted wrist and different fingers.
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.04f, 0.0f, 0.0f), Quaternion.Euler(0f, 50f, 0f)), Is.True);
            var postSave = Enumerable.Repeat(0.2f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left, postSave), Is.True);

            // Restore commits per side; the no-wrist side clears the wrist.
            Assert.That(controller.RestorePose(), Is.True);
            yield return null;
            yield return null;
            yield return null;   // several held-stream frames after the clear

            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            var manual = left.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manual.HasWrist, Is.False,
                "the cleared wrist must stay cleared across held-stream frames");
            Assert.That(manual.Controls20, Is.EqualTo(saved),
                "restored fingers persist across held-stream frames");
        }

        [UnityTest]
        public IEnumerator R5_HeldStreamCarriesOnlyTheAcceptedWrist()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                new Vector3(0.02f, 0.005f, 0.0f), Quaternion.Euler(10f, 35f, 5f)), Is.True);
            // Several held-stream frames with NO explicit submit and NO UI
            // action: the streamed pose must stay exactly the accepted one.
            for (int i = 0; i < 5; i++)
                yield return null;

            controller.TryGetSnapshot(SeatedHandSide.Left, out var left);
            var manual = left.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manual.HasWrist, Is.True);
            Assert.That(manual.WristPositionM, Is.EqualTo(new Vector3(0.02f, 0.005f, 0.0f)).Within(1e-4f),
                "held-stream carries the accepted wrist position");
            Assert.That(Quaternion.Angle(manual.WristRotationXyzw, Quaternion.Euler(10f, 35f, 5f)),
                Is.LessThan(1e-3f), "held-stream carries the accepted wrist rotation");
        }

        [UnityTest]
        public IEnumerator R6_ManualFingerSubmitCarriesAcceptedWristImmediatelyPerSide()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            var leftPosition = new Vector3(0.012f, 0.003f, -0.004f);
            var leftRotation = Quaternion.Euler(12f, 24f, -6f);
            var rightPosition = new Vector3(-0.018f, 0.006f, 0.002f);
            var rightRotation = Quaternion.Euler(-8f, -31f, 9f);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Left,
                leftPosition, leftRotation), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Right,
                rightPosition, rightRotation), Is.True);

            var leftFingers = Enumerable.Repeat(0.37f, 20).ToArray();
            var rightFingers = Enumerable.Repeat(0.68f, 20).ToArray();
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left,
                leftFingers), Is.True);

            // Inspect synchronously, before another Update can repair the
            // frame through StreamHeldPose. The accepted left finger frame
            // must carry the prior left wrist and leave the right lane intact.
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var left), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var right), Is.True);
            var leftManual = left.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            var rightManual = right.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftManual.Controls20, Is.EqualTo(leftFingers));
            Assert.That(leftManual.HasWrist, Is.True,
                "same-frame finger submit retains the accepted left wrist");
            Assert.That(leftManual.WristPositionM, Is.EqualTo(leftPosition).Within(1e-4f));
            Assert.That(Quaternion.Angle(leftManual.WristRotationXyzw, leftRotation),
                Is.LessThan(1e-3f));
            Assert.That(rightManual.HasWrist, Is.True,
                "left finger submit does not clear the right wrist lane");
            Assert.That(rightManual.WristPositionM, Is.EqualTo(rightPosition).Within(1e-4f));
            Assert.That(Quaternion.Angle(rightManual.WristRotationXyzw, rightRotation),
                Is.LessThan(1e-3f));

            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Right,
                rightFingers), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out right), Is.True);
            rightManual = right.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(rightManual.Controls20, Is.EqualTo(rightFingers));
            Assert.That(rightManual.HasWrist, Is.True,
                "same-frame finger submit retains the accepted right wrist");
            Assert.That(rightManual.WristPositionM, Is.EqualTo(rightPosition).Within(1e-4f));
            Assert.That(Quaternion.Angle(rightManual.WristRotationXyzw, rightRotation),
                Is.LessThan(1e-3f));
        }

        [UnityTest]
        public IEnumerator R7_AnatomicalWristChannelsUseH06MapperAndAuthorizedLane()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            Assert.That(controller.WristCalibrationProvenance(
                NeuralifeDemoController.DemoHand.Left),
                Is.EqualTo(AnatomicalWristMotionMapper.ProvenanceSoftwareReference));
            Assert.That(controller.WristCalibrationProvenance(
                NeuralifeDemoController.DemoHand.Right),
                Is.EqualTo(AnatomicalWristMotionMapper.ProvenanceSoftwareReference));
            Assert.That(controller.WristCalibration(NeuralifeDemoController.DemoHand.Left).Side,
                Is.EqualTo(WristSide.Left));
            Assert.That(controller.WristCalibration(NeuralifeDemoController.DemoHand.Right).Side,
                Is.EqualTo(WristSide.Right));

            var leftChannels = new AnatomicalWristPose
            {
                PronationSupinationRad = 0.21,
                FlexionExtensionRad = -0.17,
                RadialUlnarRad = 0.11,
                ResidualRad = 0.0,
            };
            var rightChannels = new AnatomicalWristPose
            {
                PronationSupinationRad = -0.12,
                FlexionExtensionRad = 0.19,
                RadialUlnarRad = -0.08,
                ResidualRad = 0.0,
            };
            var leftPosition = new Vector3(0.014f, 0.004f, -0.003f);
            var rightPosition = new Vector3(-0.011f, 0.002f, 0.006f);

            Assert.That(controller.SubmitAnatomicalWrist(
                NeuralifeDemoController.DemoHand.Left, leftPosition, leftChannels,
                out var leftReconstructed, out var leftRefusal), Is.True, leftRefusal);
            Assert.That(controller.SubmitAnatomicalWrist(
                NeuralifeDemoController.DemoHand.Right, rightPosition, rightChannels,
                out var rightReconstructed, out var rightRefusal), Is.True, rightRefusal);
            Assert.That(leftReconstructed.ResidualRad, Is.LessThan(1e-3));
            Assert.That(rightReconstructed.ResidualRad, Is.LessThan(1e-3));

            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out var leftSnapshot), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var rightSnapshot), Is.True);
            var leftManual = leftSnapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            var rightManual = rightSnapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftManual.HasWrist, Is.True);
            Assert.That(rightManual.HasWrist, Is.True);
            Assert.That(leftManual.WristPositionM, Is.EqualTo(leftPosition).Within(1e-4f));
            Assert.That(rightManual.WristPositionM, Is.EqualTo(rightPosition).Within(1e-4f));

            Assert.That(controller.TryComposeAnatomicalWristRotation(
                NeuralifeDemoController.DemoHand.Left, leftChannels,
                out var expectedLeftRotation, out _, out leftRefusal), Is.True, leftRefusal);
            Assert.That(controller.TryComposeAnatomicalWristRotation(
                NeuralifeDemoController.DemoHand.Right, rightChannels,
                out var expectedRightRotation, out _, out rightRefusal), Is.True, rightRefusal);
            Assert.That(Quaternion.Angle(leftManual.WristRotationXyzw, expectedLeftRotation),
                Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(rightManual.WristRotationXyzw, expectedRightRotation),
                Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(expectedLeftRotation, expectedRightRotation),
                Is.GreaterThan(1f), "left/right channels remain independent");

            yield return WaitFor(() =>
            {
                return controller.TryGetSnapshot(SeatedHandSide.Left, out var currentLeft) &&
                       currentLeft.HasWrist &&
                       controller.TryGetSnapshot(SeatedHandSide.Right, out var currentRight) &&
                       currentRight.HasWrist;
            }, 2f);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out leftSnapshot), Is.True);
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out rightSnapshot), Is.True);
            Assert.That(leftSnapshot.HasWrist, Is.True,
                "router publishes the mapped left wrist; " + DescribeSnapshot(leftSnapshot));
            Assert.That(rightSnapshot.HasWrist, Is.True,
                "router publishes the mapped right wrist; " + DescribeSnapshot(rightSnapshot));
            leftManual = leftSnapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            rightManual = rightSnapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftSnapshot.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(rightSnapshot.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(leftSnapshot.WristEpoch, Is.EqualTo(leftManual.Epoch));
            Assert.That(leftSnapshot.WristRevision, Is.EqualTo(leftManual.Revision));
            Assert.That(rightSnapshot.WristEpoch, Is.EqualTo(rightManual.Epoch));
            Assert.That(rightSnapshot.WristRevision, Is.EqualTo(rightManual.Revision));
            var pair = UnityEngine.Object.FindAnyObjectByType<ControllerHandPair>();
            Assert.That(pair, Is.Not.Null, "the authored wrist presenter is present");
            pair.ApplyBeforeRenderWristSamples(default, default);
            Assert.That(controller.TryGetDisplayedWristPose(
                NeuralifeDemoController.DemoHand.Left, out var displayedLeft, out var leftSource), Is.True);
            Assert.That(controller.TryGetDisplayedWristPose(
                NeuralifeDemoController.DemoHand.Right, out var displayedRight, out var rightSource), Is.True);
            Assert.That(leftSource, Is.EqualTo(ControllerHandPair.PoseSource.Manual),
                "software MANUAL wrist remains distinguishable from measured tracking");
            Assert.That(rightSource, Is.EqualTo(ControllerHandPair.PoseSource.Manual),
                "software MANUAL wrist remains distinguishable from measured tracking");
            Assert.That(Vector3.Distance(displayedLeft.position, leftPosition), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(displayedRight.position, rightPosition), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(displayedLeft.rotation, expectedLeftRotation),
                Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(displayedRight.rotation, expectedRightRotation),
                Is.LessThan(1e-3f));

            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out leftSnapshot), Is.True);
            leftManual = leftSnapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            long acceptedLeftRevision = leftManual.Revision;
            var invalidChannels = leftChannels;
            invalidChannels.FlexionExtensionRad = double.NaN;
            Assert.That(controller.SubmitAnatomicalWrist(
                NeuralifeDemoController.DemoHand.Left, Vector3.one, invalidChannels,
                out _, out var invalidRefusal), Is.False);
            Assert.That(invalidRefusal, Is.Not.Empty,
                "non-finite anatomical input is refused before authorized ingress");
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Left, out leftSnapshot), Is.True);
            leftManual = leftSnapshot.Lanes.First(l => l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(leftManual.Revision, Is.EqualTo(acceptedLeftRevision));
            Assert.That(leftManual.WristPositionM, Is.EqualTo(leftPosition).Within(1e-4f));
            Assert.That(Quaternion.Angle(leftManual.WristRotationXyzw, expectedLeftRotation),
                Is.LessThan(1e-3f), "refusal leaves accepted left wrist unchanged");
        }
    }
}
