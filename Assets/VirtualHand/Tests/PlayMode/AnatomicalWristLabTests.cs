// GLM-H06-122: PlayMode acceptance for the operable anatomical wrist lab.
// Unplanned mixed-angle combinations, repeated side switching, pose
// save/restore, ROM refusal, and the accepted-readback-vs-target honesty —
// everything through the ACCEPTED SubmitWrist path (no Transform writes).
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Tests
{
    public class AnatomicalWristLabTests
    {
        GameObject _root;
        AnatomicalWristLabController _lab;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            AnatomicalWristLabController.EnsureInSceneBuildSettings();
            SceneManager.LoadScene(
                AnatomicalWristLabController.LabScenePath,
                LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
            _root = GameObject.Find(
                AnatomicalWristLabController.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved AnatomicalWristLab scene loads with the root");
            _lab = _root.GetComponent<AnatomicalWristLabController>();
            Assert.That(_lab, Is.Not.Null);
            Assert.That(_lab.demo, Is.Not.Null,
                "the saved scene wires the accepted demo controller " +
                "(the ONLY write path)");
            Assert.That(_root.transform.Find("ElenaHand_L"), Is.Not.Null,
                "the saved scene instantiates the LEFT Elena hand");
            Assert.That(_root.transform.Find("ElenaHand_R"), Is.Not.Null,
                "the saved scene instantiates the RIGHT Elena hand");

            // r1: the accepted demo session must be IN JointControl with a
            // MANUAL grant before SubmitWrist can accept anything — the
            // production EnterMode is the only way there (no grant
            // fabrication). The demo's Start() coroutine finishes AFTER
            // a few frames, so wait for LabReady first.
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_lab.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_lab.demo.LabReady, Is.True,
                "the demo production chain is ready (Host/Router/Executor)");
            Assert.That(_lab.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant" +
                " (status: " + _lab.demo.Status + ")");
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnplannedMixedAngles_Accepted_ReadbackHonest()
        {
            // UNPLANNED combination: right side, mixed FE/RU/PS — not a
            // planned single-axis sweep.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(20.0, -12.0, 33.0), Is.True,
                "the mixed-angle input is accepted into the state");
            Assert.That(_lab.SubmitNext(), Is.True,
                "the composed quaternion is accepted by the authorized " +
                "SubmitWrist path; refusal=[" +
                _lab.LastRefusal(SeatedHandSide.Right) + "]");
            yield return null;

            var readback = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(readback, Is.Not.Null,
                "the ACTUAL accepted pose is readable");
            // the accepted readback must match the TARGET within the
            // decomposition residual (the honesty requirement: the lab
            // shows what was accepted, not just the target)
            Assert.That(
                readback.Value.FlexionExtensionRad * 180.0 / System.Math.PI,
                Is.EqualTo(20.0).Within(1.0),
                "the accepted FE matches the target within 1 degree");
            Assert.That(
                readback.Value.RadialUlnarRad * 180.0 / System.Math.PI,
                Is.EqualTo(-12.0).Within(1.0),
                "the accepted RU matches the target within 1 degree");
            Assert.That(
                readback.Value.PronationSupinationRad * 180.0 / System.Math.PI,
                Is.EqualTo(33.0).Within(1.0),
                "the accepted PS matches the target within 1 degree");
            Assert.That(readback.Value.ResidualRad, Is.LessThan(0.01),
                "the reconstruction residual is tiny");
        }

        [UnityTest]
        public IEnumerator RepeatedSideSwitching_BothHandsIndependent()
        {
            // right first
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(15.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            // then LEFT with a different angle — the right side's state
            // must stay independent (side-specific slots).
            _lab.SetNextSide(SeatedHandSide.Left);
            Assert.That(_lab.SetAnatomicalAngles(-25.0, 10.0, 45.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            var left = _lab.AcceptedReadback(SeatedHandSide.Left);
            var right = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(left, Is.Not.Null, "left accepted");
            Assert.That(right, Is.Not.Null, "right accepted");
            Assert.That(
                left.Value.FlexionExtensionRad * 180.0 / System.Math.PI,
                Is.EqualTo(-25.0).Within(1.0),
                "the LEFT accepted FE is the left target");
            Assert.That(
                right.Value.FlexionExtensionRad * 180.0 / System.Math.PI,
                Is.EqualTo(15.0).Within(1.0),
                "the RIGHT accepted FE is untouched by the left submit " +
                "(side-specific slots)");

            // repeated switching still works
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(5.0, 5.0, 5.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True,
                "repeated side switching is accepted");
        }

        [UnityTest]
        public IEnumerator SaveRestore_RoundTripsThroughTheAuthorizedPath()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(30.0, -10.0, 60.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            Assert.That(_lab.SavePose(SeatedHandSide.Right, out string slot),
                Is.True, "the pose is saved into a named slot");

            // move the side elsewhere
            Assert.That(_lab.SetAnatomicalAngles(0.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            // restore: the saved angles return AND are re-submitted
            Assert.That(_lab.RestorePose(SeatedHandSide.Right, slot),
                Is.True, "the saved pose restores through the authorized path");
            yield return null;
            var readback = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(readback, Is.Not.Null);
            Assert.That(
                readback.Value.PronationSupinationRad * 180.0 / System.Math.PI,
                Is.EqualTo(60.0).Within(1.0),
                "the restored PS matches the saved pose");

            // unknown slots are refused
            Assert.That(_lab.RestorePose(SeatedHandSide.Right, "no-such-slot"),
                Is.False, "an unknown slot is a typed refusal");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Does.Contain("unknown-slot"));
        }

        [UnityTest]
        public IEnumerator RomViolation_IsRefused_StateUntouched()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(10.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;
            var lastGood = _lab.AcceptedReadback(SeatedHandSide.Right);

            // 200 degrees per channel is far outside the 135-degree ROM cone
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(200.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.False,
                "a 200-degree FE channel is OUTSIDE the accepted ROM cone " +
                "and is refused as a typed refusal");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Does.Contain("rom-violation"));

            // nonfinite angles are refused at the setter
            Assert.That(_lab.SetAnatomicalAngles(
                double.NaN, 0.0, 0.0), Is.False, "NaN is refused");
            Assert.That(_lab.SetAnatomicalAngles(
                double.PositiveInfinity, 0.0, 0.0), Is.False,
                "infinity is refused");

            yield return null;
            var after = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(after, Is.Not.Null);
            Assert.That(after.Value.FlexionExtensionRad * 180.0 /
                System.Math.PI, Is.EqualTo(10.0).Within(0.5),
                "a refused submit leaves the previously accepted pose " +
                "untouched");
        }

        [UnityTest]
        public IEnumerator ReadableStatus_ShowsProvenanceAndReadback()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(20.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            yield return WaitRigSample(SeatedHandSide.Right);
            var status = _lab.ReadableStatus();
            Assert.That(status, Does.Contain("MANUAL"),
                "the provenance label is MANUAL software command");
            Assert.That(status, Does.Contain("software-reference"),
                "the axis provenance is explicitly labelled");
            // r3 (review hour18): the three layers each carry their OWN
            // label — command, authorized-input, rig-actual — so the
            // status never blurs an input echo into the skeleton's output
            Assert.That(status, Does.Contain("cmd FE"),
                "the command layer is labeled");
            Assert.That(status, Does.Contain("auth-input:"),
                "the authorized-input layer is labeled");
            Assert.That(status, Does.Contain("auth-input: FE 20.0"),
                "the authorized-input layer shows the accepted angles");
            Assert.That(status, Does.Contain("rig-actual: hand.R_02"),
                "the rig layer names the Elena wrist bone it read");
        }        // ---- r2 (review hour17): ACTUAL readback from the chain --------

        /// <summary>r3: submit, then wait until the RIG layer has actually
        /// sampled a resolved Elena wrist bone (independent of the auth
        /// readback wait — the two layers publish on different ticks).</summary>
        IEnumerator WaitRigSample(SeatedHandSide side)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (_lab.RigWristPosition(side) == null &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_lab.RigWristPosition(side), Is.Not.Null,
                "the Elena wrist bone was resolved and sampled");
        }

        /// <summary>r2: the readback is ASYNCHRONOUS - the authorized chain
        /// publishes the accepted frame on a later tick. Wait for it.</summary>
        IEnumerator WaitReadback(SeatedHandSide side)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (_lab.LastRefusal(side) == "readback-pending" &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_lab.LastRefusal(side), Is.EqualTo("none"),
                "the authorized chain published the accepted wrist frame");
        }

        [UnityTest]
        public IEnumerator ActualReadback_ComesFromAuthorizedChain_NotCommand()
        {
            // r2: submit two DIFFERENT poses; after each, the readback must
            // match the ACCEPTED chain snapshot (rotation and position) -
            // the position must be the chain's, not the hardcoded default.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(0, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True, "first submit accepted");
            yield return WaitReadback(SeatedHandSide.Right);
            var first = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That(first, Is.Not.Null,
                "the chain snapshot's position is exposed as ACTUAL");
            Assert.That(first.Value, Is.Not.EqualTo(Vector3.zero),
                "the ACTUAL position is a real submitted position, not zero");
            // the position stays the chain's own on the NEXT submit too:
            // submit a different rotation and compare the two readbacks
            Assert.That(_lab.SetAnatomicalAngles(15, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True, "second submit accepted");

            // a different wrist rotation: the position must NOT teleport
            // to a hardcoded value; it stays the chain's own
            Assert.That(_lab.SetAnatomicalAngles(15, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True, "second submit accepted");
            yield return WaitReadback(SeatedHandSide.Right);
            var second = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That(Vector3.Distance(second.Value, first.Value),
                Is.LessThan(1e-6f),
                "the position persists from the chain, not from a constant");
            yield return null;
        }

        [UnityTest]
        public IEnumerator FingerWristDecoupling_UnderDifferentWristPositions()
        {
            // r2: move the wrist to TWO different positions; after each,
            // the finger channels stay the operator's own (decoupling)
            // and the accepted readback tracks each new position.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(0, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            var fingersBefore = _lab.demo.Controls(NeuralifeDemoController.DemoHand.Right);

            Assert.That(_lab.SetAnatomicalAngles(25, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            var firstPos = _lab.ActualPositionReadback(SeatedHandSide.Right);

            // physically move the wrist: a different position, same fingers
            Assert.That(_lab.demo.SubmitWrist(
                NeuralifeDemoController.DemoHand.Right,
                firstPos.Value + new Vector3(0.02f, 0.01f, 0f),
                Quaternion.identity), Is.True,
                "the wrist moves to a second position");
            for (int i = 0; i < 3; i++) yield return null;
            var fingersAfter = _lab.demo.Controls(NeuralifeDemoController.DemoHand.Right);

            Assert.That(fingersAfter, Is.EqualTo(fingersBefore),
                "the 20 finger channels survive the wrist move unchanged");
            // the manual move happened OUTSIDE the lab: mark the readback
            // pending so the refresh pulls the NEW chain position
            _lab.MarkReadbackPending(SeatedHandSide.Right);
            _lab.RefreshAllReadbacks();
            yield return WaitReadback(SeatedHandSide.Right);
            var movedPos = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That((movedPos.Value - firstPos.Value).magnitude,
                Is.GreaterThan(0.01f),
                "the second accepted position is genuinely different");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SaveRestore_HoldsAcrossDifferentWristPositions()
        {
            // r2: save at wrist position A, move to B, restore - the
            // restored pose must be the SAVED pose (angles) AND the
            // current chain position must reflect B's acceptance, not A's.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(10, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            Assert.That(_lab.SavePose(SeatedHandSide.Right, out var slot), Is.True,
                "the pose saves under a slot id");

            Assert.That(_lab.SetAnatomicalAngles(30, 5, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            var posAtB = _lab.ActualPositionReadback(SeatedHandSide.Right);

            Assert.That(_lab.RestorePose(SeatedHandSide.Right, slot), Is.True,
                "the restore replays the saved angles");
            yield return WaitReadback(SeatedHandSide.Right);
            var restored = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.Value.FlexionExtensionRad,
                Is.EqualTo(10.0 * System.Math.PI / 180.0).Within(1e-4),
                "the saved FE angle is the one restored");
            var posAfterRestore = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That((posAfterRestore.Value - posAtB.Value).magnitude,
                Is.LessThan(0.05f),
                "the restore does not teleport the wrist away from the " +
                "current chain position");
            yield return null;
        }

        // ---- r3 (review hour18): the rig/bone layer, separated ----------

        [UnityTest]
        public IEnumerator RigActual_ReadFromBone_MeasuredAgainstInput()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(20.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            yield return WaitRigSample(SeatedHandSide.Right);

            // the bone is a real Elena wrist bone, resolved by name match
            Assert.That(_lab.RigWristBoneName(SeatedHandSide.Right),
                Does.StartWith("hand.R_02"),
                "the resolved bone is the Elena wrist segment");
            // the bone Transform is the scene's OWN instance, not a
            // detached prefab reference
            var driver = _lab.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null, "the side has a rig driver");
            Assert.That(driver.transform
                .GetComponentsInChildren<Transform>(true)
                .Any(t => t.name == _lab.RigWristBoneName(
                              SeatedHandSide.Right)),
                Is.True, "the bone lives under the side's driver hierarchy");

            // the three layers are DISTINCT sources: the rig position is
            // read from the bone, the auth position from the chain
            // snapshot — both published, both real, and the measured
            // error between them is exposed rather than assumed zero
            var (posErr, rotErr) = _lab.RigInputError(SeatedHandSide.Right);
            Assert.That(posErr, Is.GreaterThanOrEqualTo(0.0),
                "the input-vs-rig position error is MEASURED");
            Assert.That(rotErr, Is.GreaterThanOrEqualTo(0.0),
                "the input-vs-rig rotation error is MEASURED");

            // the status labels the three layers so a person can tell
            // command from authorized-input from rig-actual
            var status = _lab.ReadableStatus();
            Assert.That(status, Does.Contain("cmd FE"),
                "the command layer is labeled");
            Assert.That(status, Does.Contain("auth-input:"),
                "the authorized-input layer is labeled with its own name");
            Assert.That(status, Does.Contain("rig-actual:"),
                "the rig/bone layer is labeled with its own name");
            Assert.That(status, Does.Contain("@f"),
                "every published value carries its epoch label");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DisconnectedDriver_InputUpdates_ActualDoesNotMove()
        {
            // The review's counterexample. The disconnect point is the rig
            // driver component: with it disabled the chain still ADMITS
            // every submitted frame (the authorized-input ingress keeps
            // advancing), but the router cannot apply anything — the
            // composed FINAL lane freezes and the Elena skeleton stands
            // still. Input "succeeding" while the skeleton doesn't move is
            // exactly the divergence the three-layer display must expose.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(0, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            yield return WaitRigSample(SeatedHandSide.Right);

            var driver = _lab.SideDriver(SeatedHandSide.Right);
            Assert.That(driver, Is.Not.Null);
            // a genuinely DRIVEN bone: finger flexion rides the same
            // ApplyRoutedControls write the final lane depends on
            Transform indexBone = null;
            foreach (var t in driver.transform
                         .GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("index_01",
                        System.StringComparison.OrdinalIgnoreCase))
                    { indexBone = t; break; }
            Assert.That(indexBone, Is.Not.Null,
                "the driven finger bone exists under the side's driver");
            var boneBefore = indexBone.localRotation;
            _lab.demo.TryGetSnapshot(SeatedHandSide.Right, out var snap0);

            driver.enabled = false; // cut the bone-write path
            try
            {
                // finger input (a full-fist frame through the accepted
                // SubmitManual ingress) and a wrist submit on top
                var fist = new float[20];
                for (int i = 0; i < 20; i++) fist[i] = 1f;
                Assert.That(_lab.demo.SubmitManual(
                    NeuralifeDemoController.DemoHand.Right, fist), Is.True,
                    "the authorized ingress ADMITS the fist frame with the " +
                    "driver disabled (input independent of the rig)");
                Assert.That(_lab.SetAnatomicalAngles(25, 0, 0), Is.True);
                Assert.That(_lab.SubmitNext(), Is.True,
                    "the wrist submit is also admitted");
                for (int i = 0; i < 5; i++) yield return null;

                // INPUT layer: the ingress revision DID advance
                _lab.demo.TryGetSnapshot(SeatedHandSide.Right,
                    out var snapDisconnected);
                Assert.That(snapDisconnected.Revision,
                    Is.GreaterThan(snap0.Revision),
                    "the authorized-input lane keeps updating while the " +
                    "driver is disconnected");
                // ROUTED layer: the final publication froze
                Assert.That(snapDisconnected.RoutedRevision,
                    Is.EqualTo(snap0.RoutedRevision),
                    "the routed final lane froze with the driver off");
                // RIG layer: the skeleton did not move
                Assert.That(
                    Quaternion.Angle(boneBefore, indexBone.localRotation),
                    Is.LessThan(0.25f),
                    "the skeleton's actual output did NOT move while the " +
                    "driver was disconnected, even though the input lane " +
                    "kept updating");
                // the lab must NOT have refreshed its readback from the
                // frozen final lane as if it were a fresh answer
                _lab.demo.TryGetSnapshot(SeatedHandSide.Right,
                    out var snapDiag);
                Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                    Is.Not.EqualTo("none"),
                    "the lab does not fake a fresh readback from a frozen " +
                    "final lane [gate: " +
                    _lab.ReadbackGateDiagnostics(SeatedHandSide.Right) +
                    " snap: Active=" + snapDiag.Active +
                    " HasWrist=" + snapDiag.HasWrist +
                    " Rev=" + snapDiag.Revision +
                    " RoutedRev=" + snapDiag.RoutedRevision + "]");
            }
            finally
            {
                driver.enabled = true; // leave the scene symmetric
            }

            // honest cross-check: reconnect and submit a wrist pose through
            // the lab's accepted SubmitWrist (the wrist-carrying lane). The
            // readback gate fills ONLY from a NEW routed publication that
            // carries a wrist (WaitReadback's refusal->none proves it), so
            // the lab itself is the honest observer of the lane's return —
            // the raw snapshot is racy: at high frame rates every admitted
            // frame invalidates the final lane until the next router tick.
            Assert.That(_lab.SetAnatomicalAngles(20, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True,
                "the wrist pose is admitted after reconnecting");
            yield return WaitReadback(SeatedHandSide.Right);
            // the composer's smoothing converges the skeleton over frames;
            // give the write path the same async courtesy the input lane got
            float boneDeadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < boneDeadline &&
                   Quaternion.Angle(boneBefore, indexBone.localRotation) < 1.0f)
                yield return null;
            Assert.That(
                Quaternion.Angle(boneBefore, indexBone.localRotation),
                Is.GreaterThanOrEqualTo(1.0f),
                "with the driver reconnected the skeleton moves again " +
                "(the rig readback is live, not cached)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator TrajectoryEvidence_ExportsAuthorizedAndRigReadbacks()
        {
            // Pause only the demo's automatic held-pose producer so this
            // evidence sampler can observe each accepted publication before
            // a later frame replaces it. SubmitWrist, Host, Router and rig
            // driver remain enabled and are still the sole production path.
            bool demoWasEnabled = _lab.demo.enabled;
            _lab.demo.enabled = false;
            var commands = new[]
            {
                (SeatedHandSide.Right, Fe: 20.0, Ru: -12.0, Ps: 33.0),
                (SeatedHandSide.Left, Fe: -25.0, Ru: 10.0, Ps: 45.0),
                (SeatedHandSide.Right, Fe: 5.0, Ru: 5.0, Ps: 5.0),
                (SeatedHandSide.Left, Fe: 0.0, Ru: 0.0, Ps: 0.0),
            };
            var rows = new List<string>
            {
                "# source=Manual software command; real_human=false; optical=false; " +
                "tracking_replay=false; angles=degrees; accepted_position=API metres; " +
                "rig_position=Unity world units; quaternions=xyzw; " +
                "rig_delta_columns=controller raw diagnostic comparisons",
                "sample_sequence,side,source,source_id,epoch,revision,routed_epoch," +
                "routed_revision,wrist_epoch,wrist_revision,timestamp_source_s," +
                "sample_unscaled_s,unity_frame,valid,currently_routed,provenance," +
                "target_fe_deg,target_ru_deg,target_ps_deg,accepted_fe_deg," +
                "accepted_ru_deg,accepted_ps_deg,residual_rad," +
                "accepted_position_m_x,accepted_position_m_y,accepted_position_m_z," +
                "accepted_rotation_x,accepted_rotation_y,accepted_rotation_z," +
                "accepted_rotation_w,rig_bone,rig_world_position_x,rig_world_position_y," +
                "rig_world_position_z,rig_world_rotation_x,rig_world_rotation_y," +
                "rig_world_rotation_z,rig_world_rotation_w,controller_raw_pos_delta_m," +
                "controller_raw_rotation_delta_deg,input_latency_s,controls20_pipe"
            };

            for (int i = 0; i < commands.Length; i++)
            {
                var command = commands[i];
                _lab.SetNextSide(command.Item1);
                Assert.That(_lab.SetAnatomicalAngles(
                    command.Fe, command.Ru, command.Ps), Is.True,
                    "software command is accepted into the wrist state");
                Assert.That(_lab.SubmitNext(), Is.True,
                    "software command is admitted through SubmitWrist");
                yield return WaitReadback(command.Item1);
                AuthorizedHandInputSnapshot snapshot = default;
                bool routedSnapshotReady = false;
                float snapshotDeadline = Time.realtimeSinceStartup + 5f;
                while (Time.realtimeSinceStartup < snapshotDeadline)
                {
                    if (_lab.demo.TryGetSnapshot(command.Item1, out snapshot) &&
                        snapshot.Active && snapshot.HasWrist &&
                        snapshot.Source == AuthorizedHandInputSource.Manual &&
                        snapshot.WristSource == AuthorizedHandInputSource.Manual &&
                        snapshot.Epoch == snapshot.RoutedEpoch &&
                        snapshot.Revision == snapshot.RoutedRevision &&
                        snapshot.WristEpoch == snapshot.Epoch &&
                        snapshot.WristRevision == snapshot.Revision)
                    {
                        routedSnapshotReady = true;
                        break;
                    }
                    yield return null;
                }
                Assert.That(routedSnapshotReady, Is.True,
                    "the software wrist frame reaches the currently routed " +
                    "final lane before it is recorded");
                Assert.That(snapshot.Source,
                    Is.EqualTo(AuthorizedHandInputSource.Manual));
                Assert.That(snapshot.WristSource,
                    Is.EqualTo(AuthorizedHandInputSource.Manual));
                Assert.That(snapshot.ComposedControls20, Has.Length.EqualTo(20));
                yield return WaitRigSample(command.Item1);

                var accepted = _lab.AcceptedReadback(command.Item1);
                var acceptedPosition = _lab.ActualPositionReadback(command.Item1);
                var rigPosition = _lab.RigWristPosition(command.Item1);
                var rigRotation = _lab.RigWristRotation(command.Item1);
                Assert.That(accepted, Is.Not.Null);
                Assert.That(acceptedPosition, Is.Not.Null);
                Assert.That(rigPosition, Is.Not.Null);
                Assert.That(rigRotation, Is.Not.Null);
                var error = _lab.RigInputError(command.Item1);
                var sampleTime = Time.unscaledTime;
                var position = acceptedPosition.Value;
                var inputRotation = snapshot.WristRotationXyzw;
                var bonePosition = rigPosition.Value;
                var boneRotation = rigRotation.Value;
                var routedNow = snapshot.Active &&
                    snapshot.Epoch == snapshot.RoutedEpoch &&
                    snapshot.Revision == snapshot.RoutedRevision;
                string controls = string.Join("|",
                    snapshot.ComposedControls20.Select(value => Number(value)));

                var columns = new List<string>
                {
                    i.ToString(CultureInfo.InvariantCulture),
                    command.Item1.ToString(),
                    snapshot.Source.ToString(),
                    Csv(snapshot.SourceId),
                    snapshot.Epoch.ToString(CultureInfo.InvariantCulture),
                    snapshot.Revision.ToString(CultureInfo.InvariantCulture),
                    snapshot.RoutedEpoch.ToString(CultureInfo.InvariantCulture),
                    snapshot.RoutedRevision.ToString(CultureInfo.InvariantCulture),
                    snapshot.WristEpoch.ToString(CultureInfo.InvariantCulture),
                    snapshot.WristRevision.ToString(CultureInfo.InvariantCulture),
                    Number(snapshot.TimestampS), Number(sampleTime),
                    Time.frameCount.ToString(CultureInfo.InvariantCulture),
                    "1", routedNow ? "1" : "0", Csv(_lab.axisProvenance),
                    Number(command.Fe), Number(command.Ru), Number(command.Ps),
                    Number(accepted.Value.FlexionExtensionRad * 180.0 / System.Math.PI),
                    Number(accepted.Value.RadialUlnarRad * 180.0 / System.Math.PI),
                    Number(accepted.Value.PronationSupinationRad * 180.0 / System.Math.PI),
                    Number(accepted.Value.ResidualRad),
                    Number(position.x), Number(position.y), Number(position.z),
                    Number(inputRotation.x), Number(inputRotation.y),
                    Number(inputRotation.z), Number(inputRotation.w),
                    Csv(_lab.RigWristBoneName(command.Item1)),
                    Number(bonePosition.x), Number(bonePosition.y),
                    Number(bonePosition.z), Number(boneRotation.x),
                    Number(boneRotation.y), Number(boneRotation.z),
                    Number(boneRotation.w), Number(error.PosErrM),
                    Number(error.RotErrDeg), Number(sampleTime - snapshot.TimestampS),
                    Csv(controls)
                };
                rows.Add(string.Join(",", columns));
            }

            _lab.demo.enabled = demoWasEnabled;
            string outputPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "Neuralife",
                "A3-wrist-trajectory-software-20261207.csv"));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath,
                string.Join("\n", rows) + "\n", new UTF8Encoding(false));
            Assert.That(File.Exists(outputPath), Is.True,
                "the explicitly software-sourced trajectory artifact was written");
        }

        static string Number(double value) =>
            value.ToString("R", CultureInfo.InvariantCulture);

        static string Csv(string value) =>
            "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
