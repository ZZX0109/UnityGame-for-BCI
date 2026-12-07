using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// Measures R20 manual 20-channel responses on the instantiated Elena
    /// prefabs after the authorized Host -> Router -> Composer -> Driver path.
    /// The existing K12 edit-mode matrix calls HandRigDriver.SetControls
    /// directly; this test complements it with routed runtime evidence.
    /// </summary>
    public sealed class ElenaRoutedControlResponseMatrixPlayModeTests
    {
        const string HubScene = "Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity";
        const string ManualSourceId = "r20.demo.manual";
        const string BaselineCommit = "a0fb6473cadd44de2255b57c502783893540dea2";
        const float ControlTolerance = 0.002f;
        const float ResponseThresholdDeg = 0.10f;
        const float MotionInvariantTolerance = 0.00001f;

        static readonly string[] ChannelNames =
        {
            "Thumb.CMC.flexion", "Thumb.MCP.flexion", "Thumb.IP.flexion", "Thumb.opposition",
            "Index.MCP.flexion", "Index.PIP.flexion", "Index.DIP.flexion", "Index.spread",
            "Middle.MCP.flexion", "Middle.PIP.flexion", "Middle.DIP.flexion", "Middle.spread",
            "Ring.MCP.flexion", "Ring.PIP.flexion", "Ring.DIP.flexion", "Ring.spread",
            "Little.MCP.flexion", "Little.PIP.flexion", "Little.DIP.flexion", "Little.spread"
        };

        static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "pinky" };

        sealed class Pose
        {
            public Quaternion[] LocalRotation;
            public Quaternion[] WorldRotation;
            public Vector3[] LocalPosition;
            public Vector3[] WorldPosition;
            public Vector3[] LocalScale;
        }

        [UnityTest]
        public IEnumerator RoutedManualChannelsProduceBilateralElenaResponseMatrix()
        {
            var load = SceneManager.LoadSceneAsync(HubScene, LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null, "the R20 production hub is in build settings");
            while (!load.isDone) yield return null;

            NeuralifeDemoController controller = null;
            float readyDeadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < readyDeadline)
            {
                controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
                if (controller != null && controller.LabReady) break;
                yield return null;
            }
            Assert.That(controller, Is.Not.Null, "the production demo controller loaded");
            Assert.That(controller.LabReady, Is.True, "the production Host/Router chain is ready");
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "JointControl obtains its manual capability from the existing Host");
            Assert.That(controller.ManualGrant, Is.Not.Null);
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(FindObjectsSortMode.None),
                Has.Length.EqualTo(1), "one production Host");
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(FindObjectsSortMode.None),
                Has.Length.EqualTo(1), "one production Router");

            var drivers = UnityEngine.Object.FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None);
            Assert.That(drivers, Has.Length.EqualTo(2), "two actual Elena rig drivers");
            var leftDriver = drivers.Single(driver => driver.IsMirrored);
            var rightDriver = drivers.Single(driver => !driver.IsMirrored);
            Assert.That(leftDriver.nativeProfile, Is.Not.Null);
            Assert.That(leftDriver.nativeProfile, Is.SameAs(rightDriver.nativeProfile));
            var profile = leftDriver.nativeProfile;
            Assert.That(profile.IsValid, Is.True);
            Assert.That(profile.bones, Has.Length.EqualTo(69));

            var leftBones = ResolveBones(leftDriver);
            var rightBones = ResolveBones(rightDriver);
            var allBones = leftBones.Concat(rightBones).ToArray();
            var leftNeutral = controller.Controls(NeuralifeDemoController.DemoHand.Left);
            var rightNeutral = controller.Controls(NeuralifeDemoController.DemoHand.Right);
            Assert.That(leftNeutral, Has.Length.EqualTo(20));
            Assert.That(rightNeutral, Has.Length.EqualTo(20));
            Assert.That(profile.openControls, Has.Length.EqualTo(20));
            for (int channel = 0; channel < 20; channel++)
            {
                Assert.That(float.IsNaN(leftNeutral[channel]) || float.IsInfinity(leftNeutral[channel]), Is.False);
                Assert.That(leftNeutral[channel], Is.EqualTo(profile.openControls[channel]).Within(1e-6f),
                    "the manual baseline is the asset Open pose on left channel " + channel);
                Assert.That(rightNeutral[channel], Is.EqualTo(profile.openControls[channel]).Within(1e-6f),
                    "the manual baseline is the asset Open pose on right channel " + channel);
            }

            bool demoWasEnabled = controller.enabled;
            controller.enabled = false; // stop automatic held-pose submissions; Host/Router/Driver stay enabled
            try
            {
                var matrixRows = new List<string>();
                var summaryRows = new List<string>();
                var negativeRows = new List<string>();
                List<string> inventoryRows = null;
                var failures = new List<string>();
                int sampleId = 0;

                AuthorizedHandInputSnapshot leftPrevious = CurrentSnapshot(controller, SeatedHandSide.Left);
                Assert.That(controller.SubmitManual(
                    NeuralifeDemoController.DemoHand.Left, leftNeutral), Is.True,
                    "left neutral pose submitted through SubmitManual");
                AuthorizedHandInputSnapshot leftRouted = default;
                yield return WaitForRoutedPose(controller, SeatedHandSide.Left,
                    leftPrevious.Epoch, leftPrevious.Revision,
                    leftNeutral, allBones, snapshot => leftRouted = snapshot);

                AuthorizedHandInputSnapshot rightPrevious = CurrentSnapshot(controller, SeatedHandSide.Right);
                Assert.That(controller.SubmitManual(
                    NeuralifeDemoController.DemoHand.Right, rightNeutral), Is.True,
                    "right neutral pose submitted through SubmitManual");
                AuthorizedHandInputSnapshot rightRouted = default;
                yield return WaitForRoutedPose(controller, SeatedHandSide.Right,
                    rightPrevious.Epoch, rightPrevious.Revision,
                    rightNeutral, allBones, snapshot => rightRouted = snapshot);

                var beforeReject = CurrentSnapshot(controller, SeatedHandSide.Left);
                var beforeRejectPose = Capture(leftBones);
                var invalidControls = (float[])leftNeutral.Clone();
                invalidControls[0] = float.NaN;
                bool invalidAccepted = controller.SubmitManual(
                    NeuralifeDemoController.DemoHand.Left, invalidControls);
                var immediatelyRejected = CurrentSnapshot(controller, SeatedHandSide.Left);
                Assert.That(invalidAccepted, Is.False,
                    "the authorized ingress rejects a non-finite 20-channel control sample");
                Assert.That(immediatelyRejected.LastRefusal,
                    Is.EqualTo(AuthorizedHandInputRefusal.InvalidControls));
                yield return null;
                yield return null;
                var afterReject = CurrentSnapshot(controller, SeatedHandSide.Left);
                var afterRejectPose = Capture(leftBones);
                bool controlsUnchanged = ControlsMatch(
                    beforeReject.ComposedControls20, afterReject.ComposedControls20);
                bool bonesUnchanged = PoseStable(beforeRejectPose, afterRejectPose);
                Assert.That(afterReject.Epoch, Is.EqualTo(beforeReject.Epoch));
                Assert.That(afterReject.Revision, Is.EqualTo(beforeReject.Revision));
                Assert.That(afterReject.RoutedEpoch, Is.EqualTo(beforeReject.RoutedEpoch));
                Assert.That(afterReject.RoutedRevision, Is.EqualTo(beforeReject.RoutedRevision));
                Assert.That(controlsUnchanged, Is.True,
                    "rejected input does not change the composed controls");
                Assert.That(bonesUnchanged, Is.True,
                    "rejected input does not change the actual Elena transforms");
                negativeRows.Add("non-finite-control,0,NaN," +
                    (invalidAccepted ? "1" : "0") + "," + Csv(immediatelyRejected.LastRefusal.ToString()) + "," +
                    N(beforeReject.Epoch) + "," + N(beforeReject.Revision) + "," +
                    N(beforeReject.RoutedEpoch) + "," + N(beforeReject.RoutedRevision) + "," +
                    N(afterReject.Epoch) + "," + N(afterReject.Revision) + "," +
                    N(afterReject.RoutedEpoch) + "," + N(afterReject.RoutedRevision) + "," +
                    (controlsUnchanged ? "1" : "0") + "," + (bonesUnchanged ? "1" : "0"));

                inventoryRows = BuildBoneInventory("Left", leftDriver, leftBones)
                    .Concat(BuildBoneInventory("Right", rightDriver, rightBones)).ToList();

                var lastRevision = new Dictionary<SeatedHandSide, long>
                {
                    [SeatedHandSide.Left] = leftRouted.Revision,
                    [SeatedHandSide.Right] = rightRouted.Revision,
                };
                var lastEpoch = new Dictionary<SeatedHandSide, long>
                {
                    [SeatedHandSide.Left] = leftRouted.Epoch,
                    [SeatedHandSide.Right] = rightRouted.Epoch,
                };

                for (int sideIndex = 0; sideIndex < 2; sideIndex++)
                {
                    string sideName = sideIndex == 0 ? "Left" : "Right";
                    var side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
                    var hand = sideIndex == 0
                        ? NeuralifeDemoController.DemoHand.Left
                        : NeuralifeDemoController.DemoHand.Right;
                    float[] neutral = sideIndex == 0 ? leftNeutral : rightNeutral;
                    Transform[] targetBones = sideIndex == 0 ? leftBones : rightBones;
                    Transform[] otherBones = sideIndex == 0 ? rightBones : leftBones;

                    for (int channel = 0; channel < 20; channel++)
                    {
                        // Exercise every endpoint distinct from the asset Open pose.
                        float[] levels = Mathf.Abs(neutral[channel] - 0.5f) < 1e-5f
                            ? new[] { 0f, 1f }
                            : new[] { neutral[channel] < 0.5f ? 1f : 0f };
                        var channelBindings = profile.bindings
                            .Where(binding => binding != null && binding.control == channel)
                            .GroupBy(binding => binding.bonePath)
                            .ToDictionary(group => group.Key, group => group.First());

                        foreach (float requested in levels)
                        {
                            var beforeTarget = Capture(targetBones);
                            var beforeOther = Capture(otherBones);
                            var command = (float[])neutral.Clone();
                            command[channel] = requested;
                            long previousRevision = lastRevision[side];
                            Assert.That(controller.SubmitManual(hand, command), Is.True,
                                sideName + " channel " + channel + " admitted by authorized ingress");

                            AuthorizedHandInputSnapshot routed = default;
                            yield return WaitForRoutedPose(controller, side,
                                lastEpoch[side], previousRevision,
                                command, allBones, snapshot => routed = snapshot);
                            lastRevision[side] = routed.Revision;
                            lastEpoch[side] = routed.Epoch;

                            var afterTarget = Capture(targetBones);
                            var afterOther = Capture(otherBones);
                            var boundResponseAngles = new List<float>();
                            float sameDigitMax = 0f;
                            float otherDigitMax = 0f;
                            float maxLocalPositionDelta = 0f;
                            float maxLocalScaleDelta = 0f;
                            string targetFinger = FingerNames[channel / 4];

                            for (int boneIndex = 0; boneIndex < profile.bones.Length; boneIndex++)
                            {
                                var bone = profile.bones[boneIndex];
                                var before = beforeTarget;
                                var after = afterTarget;
                                float localAngle = Quaternion.Angle(
                                    before.LocalRotation[boneIndex], after.LocalRotation[boneIndex]);
                                float worldAngle = Quaternion.Angle(
                                    before.WorldRotation[boneIndex], after.WorldRotation[boneIndex]);
                                var localPositionDelta = after.LocalPosition[boneIndex] - before.LocalPosition[boneIndex];
                                var worldPositionDelta = after.WorldPosition[boneIndex] - before.WorldPosition[boneIndex];
                                var localScaleDelta = after.LocalScale[boneIndex] - before.LocalScale[boneIndex];
                                float localPositionMagnitude = localPositionDelta.magnitude;
                                float worldPositionMagnitude = worldPositionDelta.magnitude;
                                float localScaleMagnitude = localScaleDelta.magnitude;
                                maxLocalPositionDelta = Mathf.Max(maxLocalPositionDelta, localPositionMagnitude);
                                maxLocalScaleDelta = Mathf.Max(maxLocalScaleDelta, localScaleMagnitude);

                                var binding = channelBindings.TryGetValue(bone.path, out var foundBinding)
                                    ? foundBinding : null;
                                bool direct = binding != null;
                                int boneFingerIndex = FingerIndex(bone.name);
                                string boneFinger = boneFingerIndex >= 0
                                    ? FingerNames[boneFingerIndex] : "non-digit";
                                string relation = direct ? "profile-direct-binding"
                                    : boneFinger == targetFinger ? "same-digit"
                                    : boneFinger == "non-digit" ? "non-digit" : "other-digit";
                                if (direct) boundResponseAngles.Add(localAngle);
                                else if (boneFinger == targetFinger) sameDigitMax = Mathf.Max(sameDigitMax, localAngle);
                                else if (boneFinger != "non-digit") otherDigitMax = Mathf.Max(otherDigitMax, localAngle);

                                RelativeAxis(before.LocalRotation[boneIndex], after.LocalRotation[boneIndex],
                                    out float localAxisAngle, out Vector3 localAxis);
                                RelativeAxis(before.WorldRotation[boneIndex], after.WorldRotation[boneIndex],
                                    out float worldAxisAngle, out Vector3 worldAxis);

                                matrixRows.Add(sampleId.ToString(CultureInfo.InvariantCulture) + "," + Csv(sideName) + "," +
                                    Csv(ChannelNames[channel]) + "," + N(neutral[channel]) + "," +
                                    N(requested) + "," + N(routed.ComposedControls20[channel]) + "," +
                                    Csv(routed.Source.ToString()) + "," + Csv(routed.SourceId) + "," +
                                    N(routed.Epoch) + "," + N(routed.Revision) + "," +
                                    N(routed.RoutedEpoch) + "," + N(routed.RoutedRevision) + "," +
                                    N(routed.TimestampS) + "," + Time.frameCount.ToString(CultureInfo.InvariantCulture) + "," +
                                    boneIndex.ToString(CultureInfo.InvariantCulture) + "," + Csv(bone.path) + "," +
                                    Csv(bone.name) + "," + Csv(relation) + "," +
                                    (direct ? "1" : "0") + "," +
                                    (direct ? binding.centered.ToString() : "") + "," +
                                    (direct ? N(binding.influence) : "") + "," +
                                    N(localAngle) + "," + N(localAxis.x) + "," + N(localAxis.y) + "," +
                                    N(localAxis.z) + "," + N(localAxisAngle) + "," +
                                    N(worldAngle) + "," + N(worldAxis.x) + "," + N(worldAxis.y) + "," +
                                    N(worldAxis.z) + "," + N(worldAxisAngle) + "," +
                                    N(localPositionDelta.x) + "," + N(localPositionDelta.y) + "," +
                                    N(localPositionDelta.z) + "," + N(localPositionMagnitude) + "," +
                                    N(worldPositionDelta.x) + "," + N(worldPositionDelta.y) + "," +
                                    N(worldPositionDelta.z) + "," + N(worldPositionMagnitude) + "," +
                                    N(localScaleDelta.x) + "," + N(localScaleDelta.y) + "," +
                                    N(localScaleDelta.z) + "," + N(localScaleMagnitude));
                            }

                            float crossHandMaxLocalRotation = 0f;
                            float crossHandMaxWorldRotation = 0f;
                            float crossHandMaxWorldPosition = 0f;
                            for (int boneIndex = 0; boneIndex < profile.bones.Length; boneIndex++)
                            {
                                crossHandMaxLocalRotation = Mathf.Max(crossHandMaxLocalRotation,
                                    Quaternion.Angle(beforeOther.LocalRotation[boneIndex], afterOther.LocalRotation[boneIndex]));
                                crossHandMaxWorldRotation = Mathf.Max(crossHandMaxWorldRotation,
                                    Quaternion.Angle(beforeOther.WorldRotation[boneIndex], afterOther.WorldRotation[boneIndex]));
                                crossHandMaxWorldPosition = Mathf.Max(crossHandMaxWorldPosition,
                                    Vector3.Distance(beforeOther.WorldPosition[boneIndex], afterOther.WorldPosition[boneIndex]));
                            }

                            int respondingBindings = boundResponseAngles.Count(angle => angle > ResponseThresholdDeg);
                            float maxDirectResponse = boundResponseAngles.DefaultIfEmpty(0f).Max();
                            if (channelBindings.Count == 0 || respondingBindings == 0)
                                failures.Add(sideName + ":" + ChannelNames[channel] +
                                    " no bound local response (bindings=" + channelBindings.Count +
                                    ", responding=" + respondingBindings + ")");
                            if (crossHandMaxLocalRotation > ResponseThresholdDeg)
                                failures.Add(sideName + ":" + ChannelNames[channel] +
                                    " opposite-hand local rotation=" + N(crossHandMaxLocalRotation) + "deg");
                            if (maxLocalPositionDelta > MotionInvariantTolerance ||
                                maxLocalScaleDelta > MotionInvariantTolerance)
                                failures.Add(sideName + ":" + ChannelNames[channel] +
                                    " local translation/scale changed (" + N(maxLocalPositionDelta) +
                                    "," + N(maxLocalScaleDelta) + ")");

                            summaryRows.Add(sampleId.ToString(CultureInfo.InvariantCulture) + "," + Csv(sideName) + "," +
                                Csv(ChannelNames[channel]) + "," + N(neutral[channel]) + "," + N(requested) + "," +
                                N(routed.ComposedControls20[channel]) + "," + Csv(routed.Source.ToString()) + "," +
                                Csv(routed.SourceId) + "," + N(routed.Epoch) + "," + N(routed.Revision) + "," +
                                N(routed.RoutedEpoch) + "," + N(routed.RoutedRevision) + "," + N(routed.TimestampS) + "," +
                                channelBindings.Count.ToString(CultureInfo.InvariantCulture) + "," +
                                respondingBindings.ToString(CultureInfo.InvariantCulture) + "," + N(maxDirectResponse) + "," +
                                N(sameDigitMax) + "," + N(otherDigitMax) + "," +
                                N(maxLocalPositionDelta) + "," + N(maxLocalScaleDelta) + "," +
                                N(crossHandMaxLocalRotation) + "," + N(crossHandMaxWorldRotation) + "," +
                                N(crossHandMaxWorldPosition));

                            sampleId++;
                            long restorePrevious = routed.Revision;
                            Assert.That(controller.SubmitManual(hand, neutral), Is.True,
                                sideName + " neutral restored after channel " + channel);
                            AuthorizedHandInputSnapshot restored = default;
                            yield return WaitForRoutedPose(controller, side,
                                lastEpoch[side], restorePrevious,
                                neutral, allBones, snapshot => restored = snapshot);
                            lastRevision[side] = restored.Revision;
                            lastEpoch[side] = restored.Epoch;
                        }
                    }
                }

                string matrixHeader = "sample_id,side,channel_name,neutral_control_value,requested_control_value," +
                    "routed_control_value,source,source_id,source_epoch,source_revision,routed_epoch," +
                    "routed_revision,source_timestamp_s,unity_frame,bone_index,bone_path,bone_name," +
                    "relationship_to_channel,profile_direct_binding,profile_binding_centered," +
                    "profile_binding_influence,local_rotation_delta_deg,local_delta_axis_parent_x," +
                    "local_delta_axis_parent_y,local_delta_axis_parent_z,local_delta_axis_angle_deg," +
                    "world_rotation_delta_deg,world_delta_axis_x,world_delta_axis_y,world_delta_axis_z," +
                    "world_delta_axis_angle_deg,local_position_delta_x_unity,local_position_delta_y_unity," +
                    "local_position_delta_z_unity,local_position_delta_magnitude_unity," +
                    "world_position_delta_x_unity,world_position_delta_y_unity,world_position_delta_z_unity," +
                    "world_position_delta_magnitude_unity,local_scale_delta_x,local_scale_delta_y," +
                    "local_scale_delta_z,local_scale_delta_magnitude";
                string summaryHeader = "sample_id,side,channel_name,neutral_control_value,requested_control_value," +
                    "routed_control_value,source,source_id,source_epoch,source_revision,routed_epoch," +
                    "routed_revision,source_timestamp_s,profile_binding_count,direct_bindings_responding," +
                    "direct_response_max_local_deg,same_digit_max_local_deg,other_digit_max_local_deg," +
                    "max_local_position_delta_unity,max_local_scale_delta,cross_hand_max_local_rotation_deg," +
                    "cross_hand_max_world_rotation_deg,cross_hand_max_world_position_delta_unity";

                string matrixPath = EvidencePath("A2-routed-control-response-matrix-20261207.csv");
                string summaryPath = EvidencePath("A2-routed-control-response-summary-20261207.csv");
                string negativePath = EvidencePath("A2-routed-control-negative-20261207.csv");
                string inventoryPath = EvidencePath("A2-elena-runtime-bone-inventory-20261207.csv");
                WriteCsv(matrixPath, matrixHeader, matrixRows,
                    "channels=20; bones_per_hand=69; rows are actual scene Transform readbacks");
                WriteCsv(summaryPath, summaryHeader, summaryRows,
                    "samples=" + sampleId.ToString(CultureInfo.InvariantCulture));
                WriteCsv(negativePath,
                    "negative_case,control_index,requested_value,admitted,last_refusal,source_epoch_before," +
                    "source_revision_before,routed_epoch_before,routed_revision_before,source_epoch_after," +
                    "source_revision_after,routed_epoch_after,routed_revision_after,composed_controls_unchanged," +
                    "actual_elena_transforms_unchanged",
                    negativeRows,
                    "one NaN control is outside the normalized finite contract; software input only");
                WriteCsv(inventoryPath,
                    "side,prefab_path,model_name,license,bone_index,bone_path,bone_name,parent_profile_bone_path," +
                    "direct_profile_child_paths,direct_profile_child_lengths_unity,neutral_local_position_x," +
                    "neutral_local_position_y,neutral_local_position_z,neutral_local_scale_x,neutral_local_scale_y," +
                    "neutral_local_scale_z,neutral_local_rotation_x,neutral_local_rotation_y,neutral_local_rotation_z," +
                    "neutral_local_rotation_w,profile_open_rotation_x,profile_open_rotation_y,profile_open_rotation_z," +
                    "profile_open_rotation_w,profile_closed_rotation_x,profile_closed_rotation_y," +
                    "profile_closed_rotation_z,profile_closed_rotation_w,profile_open_closed_delta_axis_x," +
                    "profile_open_closed_delta_axis_y,profile_open_closed_delta_axis_z," +
                    "profile_open_closed_delta_angle_deg,world_axis_x_x,world_axis_x_y,world_axis_x_z," +
                    "world_axis_y_x,world_axis_y_y,world_axis_y_z,world_axis_z_x,world_axis_z_y,world_axis_z_z",
                    inventoryRows,
                    "asset instances=ElenaHand_L and ElenaHand_R; lengths and positions use Unity units; profile axis is an open-to-closed sampled pose delta");

                Assert.That(sampleId, Is.EqualTo(50), "20 channels x both hands, with both spread endpoints");
                Assert.That(matrixRows, Has.Count.EqualTo(50 * profile.bones.Length),
                    "each command records every profile bone on its controlled hand");
                Assert.That(failures, Is.Empty, string.Join("\n", failures));
            }
            finally
            {
                controller.enabled = demoWasEnabled;
            }
        }

        static Transform[] ResolveBones(HandRigDriver driver)
        {
            return driver.nativeProfile.bones.Select(bone =>
            {
                Transform found = string.IsNullOrEmpty(bone.path) ? null : driver.transform.Find(bone.path);
                if (found == null)
                    found = driver.GetComponentsInChildren<Transform>(true)
                        .SingleOrDefault(transform => transform.name == bone.name);
                Assert.That(found, Is.Not.Null, "actual Elena bone resolves: " + bone.path);
                return found;
            }).ToArray();
        }

        static AuthorizedHandInputSnapshot CurrentSnapshot(
            NeuralifeDemoController controller, SeatedHandSide side)
        {
            return controller.TryGetSnapshot(side, out var snapshot) ? snapshot : default;
        }

        static IEnumerator WaitForRoutedPose(
            NeuralifeDemoController controller,
            SeatedHandSide side,
            long previousEpoch,
            long previousRevision,
            float[] expectedControls,
            Transform[] allBones,
            Action<AuthorizedHandInputSnapshot> capture)
        {
            float deadline = Time.realtimeSinceStartup + 15f;
            int stableFrames = 0;
            Pose previousPose = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (controller.TryGetSnapshot(side, out var snapshot) &&
                    snapshot.Active && snapshot.Source == AuthorizedHandInputSource.Manual &&
                    snapshot.SourceId == ManualSourceId &&
                    snapshot.Epoch == controller.LaneEpoch &&
                    snapshot.Revision > (previousEpoch == controller.LaneEpoch
                        ? previousRevision : 0L) &&
                    snapshot.Epoch == snapshot.RoutedEpoch &&
                    snapshot.Revision == snapshot.RoutedRevision &&
                    snapshot.ComposedControls20 != null &&
                    ControlsMatch(snapshot.ComposedControls20, expectedControls))
                {
                    var currentPose = Capture(allBones);
                    if (previousPose != null && PoseStable(previousPose, currentPose))
                        stableFrames++;
                    else
                        stableFrames = 0;
                    previousPose = currentPose;
                    if (stableFrames >= 2)
                    {
                        capture(snapshot);
                        yield break;
                    }
                }
                else
                {
                    stableFrames = 0;
                    previousPose = null;
                }
                yield return null;
            }
            string finalState = "no routed snapshot";
            if (controller.TryGetSnapshot(side, out var finalSnapshot))
            {
                string controls = finalSnapshot.ComposedControls20 == null ? "null" :
                    string.Join("|", finalSnapshot.ComposedControls20.Select(value => N(value)));
                finalState = "active=" + finalSnapshot.Active +
                    " source=" + finalSnapshot.Source + "/" + finalSnapshot.SourceId +
                    " epoch/revision=" + finalSnapshot.Epoch + "/" + finalSnapshot.Revision +
                    " routed=" + finalSnapshot.RoutedEpoch + "/" + finalSnapshot.RoutedRevision +
                    " controls=" + controls;
            }
            Assert.Fail("Timed out waiting for routed manual pose: side=" + side +
                " previousEpoch/Revision=" + previousEpoch + "/" + previousRevision + " expected=" +
                string.Join("|", expectedControls.Select(value => N(value))) +
                " final=" + finalState);
        }

        static bool ControlsMatch(float[] actual, float[] expected)
        {
            if (actual.Length != 20 || expected.Length != 20) return false;
            for (int i = 0; i < 20; i++)
                if (Mathf.Abs(actual[i] - expected[i]) > ControlTolerance) return false;
            return true;
        }

        static Pose Capture(Transform[] bones)
        {
            var pose = new Pose
            {
                LocalRotation = new Quaternion[bones.Length],
                WorldRotation = new Quaternion[bones.Length],
                LocalPosition = new Vector3[bones.Length],
                WorldPosition = new Vector3[bones.Length],
                LocalScale = new Vector3[bones.Length],
            };
            for (int i = 0; i < bones.Length; i++)
            {
                pose.LocalRotation[i] = bones[i].localRotation;
                pose.WorldRotation[i] = bones[i].rotation;
                pose.LocalPosition[i] = bones[i].localPosition;
                pose.WorldPosition[i] = bones[i].position;
                pose.LocalScale[i] = bones[i].localScale;
            }
            return pose;
        }

        static bool PoseStable(Pose a, Pose b)
        {
            for (int i = 0; i < a.LocalRotation.Length; i++)
            {
                if (Quaternion.Angle(a.LocalRotation[i], b.LocalRotation[i]) > 0.005f ||
                    Quaternion.Angle(a.WorldRotation[i], b.WorldRotation[i]) > 0.005f ||
                    Vector3.Distance(a.LocalPosition[i], b.LocalPosition[i]) > 1e-6f ||
                    Vector3.Distance(a.WorldPosition[i], b.WorldPosition[i]) > 1e-5f ||
                    Vector3.Distance(a.LocalScale[i], b.LocalScale[i]) > 1e-6f)
                    return false;
            }
            return true;
        }

        static IEnumerable<string> BuildBoneInventory(
            string side, HandRigDriver driver, Transform[] transforms)
        {
            var profile = driver.nativeProfile;
            var indexByTransform = transforms.Select((transform, index) => new { transform, index })
                .ToDictionary(item => item.transform, item => item.index);
            var pose = Capture(transforms);
            for (int i = 0; i < transforms.Length; i++)
            {
                var spec = profile.bones[i];
                string parentPath = "";
                for (Transform parent = transforms[i].parent; parent != null; parent = parent.parent)
                {
                    if (indexByTransform.TryGetValue(parent, out int parentIndex))
                    {
                        parentPath = profile.bones[parentIndex].path;
                        break;
                    }
                }
                var children = Enumerable.Range(0, transforms.Length)
                    .Where(child => transforms[child].parent == transforms[i]).ToArray();
                string childPaths = string.Join("|", children.Select(child => profile.bones[child].path));
                string childLengths = string.Join("|", children.Select(child =>
                    N(Vector3.Distance(transforms[i].position, transforms[child].position))));
                RelativeAxis(spec.openLocal, spec.closedLocal, out float profileAngle, out Vector3 profileAxis);
                var axisX = transforms[i].TransformVector(Vector3.right).normalized;
                var axisY = transforms[i].TransformVector(Vector3.up).normalized;
                var axisZ = transforms[i].TransformVector(Vector3.forward).normalized;
                yield return Csv(side) + "," + Csv("Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_" +
                    (side == "Left" ? "L" : "R") + ".prefab") + "," + Csv(profile.modelName) + "," +
                    Csv(profile.license) + "," + i.ToString(CultureInfo.InvariantCulture) + "," +
                    Csv(spec.path) + "," + Csv(spec.name) + "," + Csv(parentPath) + "," +
                    Csv(childPaths) + "," + Csv(childLengths) + "," +
                    N(pose.LocalPosition[i].x) + "," + N(pose.LocalPosition[i].y) + "," + N(pose.LocalPosition[i].z) + "," +
                    N(pose.LocalScale[i].x) + "," + N(pose.LocalScale[i].y) + "," + N(pose.LocalScale[i].z) + "," +
                    N(pose.LocalRotation[i].x) + "," + N(pose.LocalRotation[i].y) + "," +
                    N(pose.LocalRotation[i].z) + "," + N(pose.LocalRotation[i].w) + "," +
                    N(spec.openLocal.x) + "," + N(spec.openLocal.y) + "," + N(spec.openLocal.z) + "," + N(spec.openLocal.w) + "," +
                    N(spec.closedLocal.x) + "," + N(spec.closedLocal.y) + "," + N(spec.closedLocal.z) + "," + N(spec.closedLocal.w) + "," +
                    N(profileAxis.x) + "," + N(profileAxis.y) + "," + N(profileAxis.z) + "," + N(profileAngle) + "," +
                    N(axisX.x) + "," + N(axisX.y) + "," + N(axisX.z) + "," +
                    N(axisY.x) + "," + N(axisY.y) + "," + N(axisY.z) + "," +
                    N(axisZ.x) + "," + N(axisZ.y) + "," + N(axisZ.z);
            }
        }

        static int FingerIndex(string boneName)
        {
            for (int i = 0; i < FingerNames.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(boneName, FingerNames[i])) return i;
            return -1;
        }

        static void RelativeAxis(Quaternion before, Quaternion after, out float angle, out Vector3 axis)
        {
            Quaternion relative = after * Quaternion.Inverse(before);
            relative.ToAngleAxis(out angle, out axis);
            if (angle > 180f)
            {
                angle = 360f - angle;
                axis = -axis;
            }
            if (angle < 1e-5f || float.IsNaN(axis.x) || float.IsInfinity(axis.x))
            {
                angle = 0f;
                axis = Vector3.zero;
            }
            else
                axis.Normalize();
        }

        static string EvidencePath(string filename)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "evidence", "Neuralife", filename));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return path;
        }

        static void WriteCsv(string path, string header, IEnumerable<string> rows, string metadata)
        {
            var lines = new List<string>
            {
                "# baseline=" + BaselineCommit + "; source=Manual software input; source_id=" +
                    ManualSourceId + "; real_human=false; optical=false; tracking_replay=false; " + metadata,
                "# route=NeuralifeDemoController.SubmitManual -> VirtualHandHost -> HandInputRouter -> " +
                    "JointCommandComposer -> HandRigDriver; no Transform writes by this test",
                "# revision is the authorized software input revision; device sequence is not supplied",
                header,
            };
            lines.AddRange(rows);
            File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        }

        static string N(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
        static string Csv(string value) =>
            "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
