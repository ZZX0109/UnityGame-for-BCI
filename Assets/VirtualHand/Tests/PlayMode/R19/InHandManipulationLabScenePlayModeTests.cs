#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests.R19
{
    public sealed class InHandManipulationLabScenePlayModeTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity";

        [UnityTest]
        public IEnumerator ProductionScene_ReusesOneHostRouterAndExecutor()
        {
            yield return LoadScene();

            Assert.That(All<VirtualHandHost>(), Has.Length.EqualTo(1),
                "Stage 2 must reuse the accepted production Host.");
            Assert.That(All<HandInputRouter>(), Has.Length.EqualTo(1),
                "Stage 2 must reuse the accepted production input router.");
            Assert.That(All<PhysicalGraspExecutor>(), Has.Length.EqualTo(1),
                "Stage 2 must reuse the accepted physical executor.");
            Assert.That(All<InHandManipulationLabDriver>(), Has.Length.EqualTo(1));
            PhysicalGraspLabDriver physical = All<PhysicalGraspLabDriver>().Single();
            Assert.That(physical.externalExperimentControl, Is.True);
            Assert.That(physical.autoRun, Is.False);
            Assert.That(All<Joint>(), Is.Empty,
                "The saved lab must not contain a serialized physics constraint; " +
                "the sole executor creates it only after authorized acquisition.");

            GraspGeometryTarget[] targets = All<GraspGeometryTarget>();
            Assert.That(targets, Is.Not.Empty);
            Assert.That(targets.Any(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere), Is.True,
                "The reusable sphere target is missing.");
            Assert.That(targets.Any(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Box), Is.True,
                "The reusable box target is missing.");
            Assert.That(targets.Any(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Cylinder), Is.True,
                "The reusable cylinder target is missing.");

            ContactGraspLabDriver contact = All<ContactGraspLabDriver>().Single();
            Assert.That(contact.repositionTargetsForReplay, Is.False,
                "Stage 2 must never teleport an object into a replay layout.");
            Assert.That(contact.configureReplayHandPlacement, Is.False,
                "Stage 2 must not synthesize a hand placement around an object.");
            Assert.That(contact.handSamplers, Has.Length.EqualTo(2));
            Assert.That(contact.handSamplers.Select(value => value.hand),
                Is.EquivalentTo(new[]
                {
                    FingerContactHand.Left,
                    FingerContactHand.Right,
                }));
            foreach (ElenaSkinContactSampler sampler in contact.handSamplers)
            {
                Assert.That(sampler, Is.Not.Null);
                Assert.That(sampler.handDriver, Is.Not.Null);
                Assert.That(sampler.handDriver.nativeProfile, Is.Not.Null,
                    sampler.hand + " must use the Elena native rig profile.");
                Assert.That(sampler.skinRenderer, Is.Not.Null);
                Assert.That(sampler.skinRenderer.sharedMesh, Is.Not.Null,
                    sampler.hand + " must sample the imported Elena skin mesh.");
                string expected = sampler.hand == FingerContactHand.Left
                    ? "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"
                    : "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
                GameObject expectedPrefab = UnityEditor.AssetDatabase
                    .LoadAssetAtPath<GameObject>(expected);
                Assert.That(expectedPrefab, Is.Not.Null);
                HandRigDriver expectedDriver = expectedPrefab
                    .GetComponentInChildren<HandRigDriver>(true);
                Assert.That(expectedDriver, Is.Not.Null);
                Assert.That(sampler.handDriver.nativeProfile,
                    Is.SameAs(expectedDriver.nativeProfile),
                    sampler.hand + " must use the profile from the real Elena asset.");
                var importedSkin = expectedDriver.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var sharedSkin = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(
                    "Assets/VirtualHand/Models/ElenaFF/Generated/BareForearms/ElenaPalms.asset");
                Assert.That(sampler.skinRenderer.sharedMesh, Is.SameAs(sharedSkin));
                Assert.That(sharedSkin.bindposes, Is.EqualTo(importedSkin.sharedMesh.bindposes));
            }

            GraspGeometryTarget[] markerTargets = targets.Where(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere ||
                value.shape == GraspGeometryTarget.SurfaceShape.Cylinder).ToArray();
            Assert.That(markerTargets, Is.Not.Empty);
            Assert.That(markerTargets.Any(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere), Is.True);
            Assert.That(markerTargets.Any(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Cylinder), Is.True);
            foreach (GraspGeometryTarget target in markerTargets)
            {
                Transform[] markers = target.transform.Cast<Transform>()
                    .Where(value => value.name == "OrientationMarker").ToArray();
                Assert.That(markers, Has.Length.EqualTo(1), target.name);
                Assert.That(markers[0].GetComponent<Renderer>(), Is.Not.Null);
                Assert.That(markers[0].GetComponent<Collider>(), Is.Null);
                Assert.That(markers[0].GetComponent<Rigidbody>(), Is.Null);
                Assert.That(markers[0].GetComponent<Joint>(), Is.Null);
            }
        }

        [UnityTest]
        public IEnumerator CalibratedSphereTranslation_KeepsTheWholeHandClear()
        {
            yield return LoadScene();
            var driver = All<InHandManipulationLabDriver>().Single();
            Assert.That(driver.useCalibratedSphereTranslation, Is.True);
            Assert.That(driver.taskCamera, Is.Not.Null);
            Assert.That(driver.autoRun, Is.False);

            var target = All<GraspGeometryTarget>().Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere);
            var collider = target.sceneCollider as SphereCollider;
            Assert.That(collider, Is.Not.Null);
            Assert.That(driver.pinchBallMaterial, Is.Not.Null);
            Assert.That(collider.GetComponent<Renderer>().sharedMaterial, Is.SameAs(driver.pinchBallMaterial));
            var hand = driver.contactDriver.handSamplers.Single(value =>
                value.hand == FingerContactHand.Left).skinRenderer;
            var forearm = hand.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(value => value != hand);
            var mesh = new Mesh();
            var vertices = new List<Vector3>(hand.sharedMesh.vertexCount);
            float deepestSkinM = 0f;
            float deepestForearmM = 0f;
            int heldFrames = 0;
            string output = Environment.GetEnvironmentVariable("NEURALIFE_INHAND_TEST_OUTPUT");
            if (string.IsNullOrEmpty(output))
                output = Path.Combine(Application.temporaryCachePath, "Neuralife", "InHandLab");
            driver.exportRelativePath = Path.Combine(output, "calibrated-sphere.ndjson");
            yield return new WaitForSeconds(0.25f);
            Assert.That(driver.Records, Is.Empty);
            Assert.That(driver.SelectedScenario, Is.EqualTo(InHandManipulationScenario.SphereTranslation));
            driver.ResumeAutoDemo();
            try
            {
                yield return WaitForScenario(driver, row =>
                {
                    if (!row.has_owner || !row.constraint_active) return;
                    heldFrames++;
                    Vector3 center = collider.transform.TransformPoint(collider.center);
                    float radius = collider.bounds.extents.x;
                    deepestSkinM = Mathf.Max(deepestSkinM, ReadDepth(hand, center, radius, mesh, vertices));
                    deepestForearmM = Mathf.Max(deepestForearmM, ReadDepth(forearm, center, radius, mesh, vertices));
                });
            }
            finally
            {
                UnityEngine.Object.Destroy(mesh);
            }

            var moves = driver.Records.Where(row => row.manipulation_counted).ToArray();
            var hold = driver.Records.LastOrDefault(row => row.phase == "sphere_settle" && row.has_owner);
            Assert.That(hold, Is.Not.Null, "The first Play action must reach a stable hold.");
            Vector3 initialBallPosition = hold.palm_world_position_m +
                hold.palm_world_rotation_xyzw * hold.initial_palm_relative_position_m;
            Camera camera = driver.taskCamera;
            Vector3 start = camera.WorldToViewportPoint(initialBallPosition);
            Vector3 end = camera.WorldToViewportPoint(hold.object_world_position_m);
            float screenTravel = new Vector2((end.x - start.x) * camera.aspect, end.y - start.y).magnitude;
            float travelM = hold.relative_displacement_norm_m;
            Debug.Log($"Calibrated sphere held frames={heldFrames}, admitted steps={moves.Length}, " +
                $"travel={travelM * 1000f:F2} mm, skin={deepestSkinM * 1000f:F2} mm, " +
                $"forearm={deepestForearmM * 1000f:F2} mm, screen travel={screenTravel:P2} of view height.");

            Assert.That(target.sphereRadiusM, Is.LessThan(0.06f));
            Assert.That(collider.bounds.extents.x, Is.EqualTo(target.sphereRadiusM).Within(0.0001f));
            MeshFilter visual = collider.GetComponent<MeshFilter>();
            Vector3 ballCenter = collider.transform.TransformPoint(collider.center);
            float visualRadiusError = visual.sharedMesh.vertices.Max(vertex =>
                Mathf.Abs(Vector3.Distance(visual.transform.TransformPoint(vertex), ballCenter) -
                          target.sphereRadiusM));
            Assert.That(visualRadiusError, Is.LessThan(0.001f));
            Assert.That(heldFrames, Is.GreaterThan(10));
            Assert.That(moves.Length, Is.GreaterThan(2), "Two-finger movement must reach the executor repeatedly.");
            Assert.That(travelM, Is.GreaterThan(0.003f));
            Assert.That(screenTravel, Is.GreaterThan(0.012f), "The task camera must show the ball moving across the view.");
            Assert.That(deepestSkinM, Is.LessThanOrEqualTo(driver.maxContactPenetrationM),
                "Thumb/index samples alone cannot certify the whole hand surface.");
            Assert.That(deepestForearmM, Is.LessThanOrEqualTo(0.0005f));
        }

        [UnityTest]
        public IEnumerator CalibratedSphereTranslation_MissingContactStopsBeforeMovement()
        {
            yield return LoadScene();
            var driver = All<InHandManipulationLabDriver>().Single();
            var target = All<GraspGeometryTarget>().Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere);
            string output = Environment.GetEnvironmentVariable("NEURALIFE_INHAND_TEST_OUTPUT");
            if (string.IsNullOrEmpty(output)) output = Application.temporaryCachePath;
            driver.exportRelativePath = Path.Combine(output, "calibrated-sphere-no-contact.ndjson");
            driver.ResumeAutoDemo();
            target.sceneCollider.enabled = false;
            yield return WaitForScenario(driver);

            Assert.That(driver.Records.All(row => row.phase == "sphere_acquire" && !row.has_owner),
                Is.True, "The demo must stop at acquisition if the sphere was never held.");
        }

        static float ReadDepth(SkinnedMeshRenderer skin, Vector3 center, float radius, Mesh mesh,
            List<Vector3> vertices)
        {
            skin.BakeMesh(mesh, true);
            mesh.GetVertices(vertices);
            float depth = 0f;
            foreach (Vector3 vertex in vertices)
                depth = Mathf.Max(depth, radius - Vector3.Distance(center, skin.transform.TransformPoint(vertex)));
            return depth;
        }

        [UnityTest]
        public IEnumerator SphereTranslation_FixedWristFingerReplayIsCounted()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();

            yield return RunScenario(driver,
                InHandManipulationScenario.SphereTranslation);

            InHandManipulationLabDriver.TraceRecord[] manipulation = driver.Records
                .Where(value => value.actuation_kind == "FINGER_REPLAY" &&
                                value.phase.Contains("finger_translation"))
                .ToArray();
            Assert.That(manipulation, Is.Not.Empty);
            Assert.That(manipulation.Any(value => value.target_update_accepted &&
                                                  value.manipulation_counted), Is.True,
                "No fixed-wrist Elena finger update reached the existing constraint.");
            Assert.That(manipulation.Where(value => value.manipulation_counted)
                .All(value => value.wrist_within_bound &&
                              value.wrist_translation_from_reference_m <=
                              driver.wristPositionBoundM + 1e-6f &&
                              value.wrist_rotation_from_reference_rad <=
                              driver.wristRotationBoundDeg * Mathf.Deg2Rad + 1e-6f &&
                              value.finger_control_delta_l2 >= 0.05f &&
                              value.has_owner && value.constraint_active), Is.True);
            AssertIndependentColliderContact(driver, manipulation.Where(value =>
                value.manipulation_counted).ToArray());
            Assert.That(manipulation.Max(value => value.relative_displacement_norm_m),
                Is.GreaterThan(0.0005f),
                "The Rigidbody never moved relative to the locked palm.");
            Assert.That(driver.Records.All(value =>
                value.source_type == InHandManipulationLabDriver.SourceType &&
                value.physics_source == InHandManipulationLabDriver.PhysicsSource &&
                !value.direct_object_transform_write && value.validity), Is.True);

            InHandManipulationLabDriver.TraceRecord[] zeroMotion = driver.Records
                .Where(value => value.actuation_kind ==
                    "FIXED_WRIST_ZERO_FINGER_NEGATIVE_CONTROL").ToArray();
            Assert.That(zeroMotion, Is.Not.Empty);
            Assert.That(zeroMotion.All(value => !value.target_update_accepted &&
                !value.manipulation_counted && value.wrist_within_bound &&
                value.finger_control_delta_l2 < 0.02f), Is.True,
                "Fixed-wrist zero-finger motion must remain an explicit negative control.");
        }

        [UnityTest]
        public IEnumerator CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            var scenarios = new[]
            {
                InHandManipulationScenario.CylinderRotationX,
                InHandManipulationScenario.CylinderRotationY,
            };
            foreach (InHandManipulationScenario scenario in scenarios)
            {
                yield return RunScenario(driver, scenario);
                InHandManipulationLabDriver.TraceRecord[] rotation = driver.Records
                    .Where(value => value.phase.Contains("finger_rotation"))
                    .ToArray();
                Assert.That(rotation, Is.Not.Empty, scenario.ToString());
                Assert.That(rotation.Any(value => value.target_update_accepted &&
                    value.manipulation_counted), Is.True,
                    scenario + " did not reach the existing physical constraint.");
                Assert.That(rotation.Where(value => value.manipulation_counted)
                    .All(value => value.wrist_within_bound && value.has_owner &&
                        value.constraint_active && value.active_binding_count == 1 &&
                        value.binding_joint_instance_id != 0), Is.True);
                Assert.That(rotation.Max(value => value.relative_rotation_rad),
                    Is.GreaterThan(0.02f),
                    scenario + " produced no non-trivial palm-relative rotation.");
                Vector3 expectedAxis = scenario ==
                    InHandManipulationScenario.CylinderRotationX
                        ? Vector3.right : Vector3.up;
                InHandManipulationLabDriver.TraceRecord[] countedRotation =
                    rotation.Where(value => value.manipulation_counted).ToArray();
                AssertIndependentColliderContact(driver, countedRotation);
                Assert.That(countedRotation.Length, Is.GreaterThan(2));
                Quaternion actualDelta = countedRotation[countedRotation.Length - 1]
                    .actual_palm_relative_rotation_xyzw * Quaternion.Inverse(
                        countedRotation[0].actual_palm_relative_rotation_xyzw);
                if (actualDelta.w < 0f)
                    actualDelta = new Quaternion(-actualDelta.x, -actualDelta.y,
                        -actualDelta.z, -actualDelta.w);
                Vector3 actualAxis = new Vector3(actualDelta.x, actualDelta.y,
                    actualDelta.z).normalized;
                Assert.That(Mathf.Abs(Vector3.Dot(actualAxis, expectedAxis)),
                    Is.GreaterThan(0.85f),
                    scenario + " did not produce the declared palm-local axis.");
                InHandManipulationLabDriver.TraceRecord commanded =
                    countedRotation.OrderByDescending(value =>
                        Quaternion.Angle(value.initial_palm_relative_rotation_xyzw,
                            value.requested_palm_relative_rotation_xyzw)).First();
                Quaternion requestedDelta =
                    commanded.requested_palm_relative_rotation_xyzw *
                    Quaternion.Inverse(
                        commanded.initial_palm_relative_rotation_xyzw);
                if (requestedDelta.w < 0f)
                    requestedDelta = new Quaternion(-requestedDelta.x,
                        -requestedDelta.y, -requestedDelta.z, -requestedDelta.w);
                Vector3 requestedAxis = new Vector3(requestedDelta.x,
                    requestedDelta.y, requestedDelta.z).normalized;
                Assert.That(Quaternion.Angle(Quaternion.identity,
                    requestedDelta), Is.GreaterThan(0.25f));
                Assert.That(Mathf.Abs(Vector3.Dot(requestedAxis, expectedAxis)),
                    Is.GreaterThan(0.99f),
                    scenario + " solver target lost its declared palm-local axis.");
                Assert.That(rotation.All(value =>
                    value.rotation_axis_constraint_enabled &&
                    Vector3.Distance(value.rotation_axis_constraint_palm_local,
                        expectedAxis) <= 1e-6f), Is.True,
                    scenario + " must export its finger-driven axis constraint.");
                Assert.That(rotation.All(value =>
                    value.base_geometry_orientation_observability ==
                        "AXIS_DIRECTION_ONLY_AXIAL_SPIN_UNOBSERVABLE" &&
                    value.orientation_observability ==
                        "AXIS_AND_AXIAL_SPIN_VIA_MARKER" &&
                    value.orientation_unobservable_reason ==
                        "symmetric_cylinder_surface_has_no_axial_spin_cue" &&
                    value.symmetry_axis == "object_local_y" &&
                    Vector3.Distance(value.symmetry_axis_object_local,
                        Vector3.up) <= 1e-6f &&
                    value.axial_spin_observable && value.marker_enabled &&
                    value.has_marker_pose), Is.True,
                    scenario + " lost the cylinder symmetry/marker contract.");
            }
        }

        [UnityTest]
        public IEnumerator FingerTransfer_RebasesOnceAndKeepsOneBinding()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            yield return RunScenario(driver,
                InHandManipulationScenario.FingerTransferRegrasp);

            string[] continuousTransferPhases =
            {
                "little_overlap",
                "ring_to_little_transfer",
                "ring_regrasp",
                "thumb_release_to_other_fingers",
                "other_fingers_active_translation",
                "thumb_return_overlap",
                "other_fingers_release_to_thumb",
            };
            InHandManipulationLabDriver.TraceRecord[] transfer = driver.Records
                .Where(value => continuousTransferPhases.Contains(value.phase))
                .ToArray();
            Assert.That(transfer, Is.Not.Empty);
            Assert.That(transfer.All(value => value.constraint_active &&
                                                value.active_binding_count == 1),
                Is.True, "Every transfer/regrasp sample must keep one live binding.");
            Assert.That(transfer.Where(value => value.constraint_active)
                .Select(value => value.binding_joint_instance_id).Where(value => value != 0)
                .Distinct().Count(), Is.EqualTo(1),
                "Finger transfer must keep the original physical binding.");
            Assert.That(transfer.All(value => string.IsNullOrEmpty(value.terminal)),
                Is.True, "Transfer/regrasp must not emit a physical terminal.");
            foreach (string phase in new[]
                     {
                         "little_overlap", "ring_to_little_transfer",
                         "ring_regrasp", "thumb_release_to_other_fingers",
                         "thumb_return_overlap", "other_fingers_release_to_thumb",
                     })
                Assert.That(transfer.Count(value => value.phase == phase &&
                    value.target_refusal == "reference_captured"), Is.EqualTo(1),
                    phase + " must rebase exactly once.");

            AssertMask(transfer, "little_overlap", 31);
            AssertMask(transfer, "ring_to_little_transfer", 23);
            AssertMask(transfer, "ring_regrasp", 31);
            AssertMask(transfer, "thumb_release_to_other_fingers", 30);
            AssertMask(transfer, "other_fingers_active_translation", 30);
            AssertMask(transfer, "thumb_return_overlap", 31);
            AssertMask(transfer, "other_fingers_release_to_thumb", 3);

            int originalJoint = transfer.Where(value =>
                    value.binding_joint_instance_id != 0)
                .Select(value => value.binding_joint_instance_id).Distinct().Single();
            InHandManipulationLabDriver.TraceRecord[] thumbRelease = driver.Records
                .Where(value => value.phase ==
                    "thumb_release_to_other_fingers").ToArray();
            Assert.That(thumbRelease, Is.Not.Empty);
            Assert.That(thumbRelease.All(value =>
                    value.requested_finger_mask == 30 &&
                    value.contact_eligibility_mask == 30), Is.True,
                "Thumb release must leave all four non-thumb fingers eligible.");
            Assert.That(thumbRelease.Any(value =>
                    value.active_finger_mask == 30), Is.True,
                "The no-thumb contact set never became observable.");
            Assert.That(thumbRelease.All(value => value.has_owner &&
                    value.constraint_active && value.active_binding_count == 1 &&
                    string.IsNullOrEmpty(value.terminal)), Is.True,
                "Thumb-to-finger transfer must preserve the live owner/binding.");
            Assert.That(thumbRelease.Any(value => value.grasp_mode ==
                    GraspMode.FingerCage.ToString()), Is.True,
                "The no-thumb interval was not admitted as the explicit FingerCage mode.");

            ContactGraspLabDriver.TraceRecord[] thumbTransitions =
                driver.contactDriver.Records.Where(value =>
                    value.Phase == "thumb_release_to_other_fingers" &&
                    value.GraspTransition ==
                        GraspTransitionType.GraspMaintained.ToString() &&
                    value.GraspMode == GraspMode.FingerCage.ToString()).ToArray();
            Assert.That(thumbTransitions, Has.Length.EqualTo(1),
                "The single coordinator must explicitly maintain FingerCage ownership.");
            Assert.That(driver.contactDriver.Records.Any(value =>
                    value.Phase == "thumb_release_to_other_fingers" &&
                    value.GraspTransition ==
                        GraspTransitionType.GraspReleased.ToString()), Is.False,
                "A continuous thumb-to-finger transfer must not become a release.");

            InHandManipulationLabDriver.TraceRecord[] otherFingerMotion =
                driver.Records.Where(value => value.phase ==
                    "other_fingers_active_translation").ToArray();
            Assert.That(otherFingerMotion, Is.Not.Empty);
            Assert.That(otherFingerMotion.Any(value =>
                    value.manipulation_counted && value.has_owner &&
                    value.constraint_active && value.active_finger_mask == 30 &&
                    value.finger_control_delta_l2 >= 0.05f &&
                    value.target_request_accepted &&
                    value.target_update_accepted &&
                    value.target_commit_count == 1 &&
                    value.target_commit_host_physics_step > 0 &&
                    value.binding_generation > 0), Is.True,
                "Other fingers never produced admitted physical motion while Thumb was open.");
            Vector3 otherFingerStart =
                otherFingerMotion[0].actual_palm_relative_position_m;
            float otherFingerTravel = otherFingerMotion.Max(value =>
                Vector3.Distance(otherFingerStart,
                    value.actual_palm_relative_position_m));
            Assert.That(otherFingerTravel, Is.GreaterThan(0.0001f),
                "Thumb-open requests produced no realized Rigidbody motion.");
            Assert.That(otherFingerMotion.Where(value =>
                    value.binding_joint_instance_id != 0)
                .Select(value => value.binding_joint_instance_id).Distinct().Single(),
                Is.EqualTo(originalJoint),
                "Other-finger active motion must keep the original physical binding.");

            long initialEpoch = transfer.Max(value => value.source_epoch);
            InHandManipulationLabDriver.TraceRecord[] separation = driver.Records
                .Where(value => value.phase ==
                    "thumb_transfer_fresh_epoch_separation").ToArray();
            Assert.That(separation, Is.Not.Empty);
            Assert.That(separation.All(value =>
                    value.source_epoch > initialEpoch &&
                    !value.has_owner && !value.constraint_active &&
                    value.active_binding_count == 0), Is.True,
                "A fresh epoch and full separation are required before reacquire.");

            InHandManipulationLabDriver.TraceRecord[] reacquired = driver.Records
                .Where(value => value.phase == "fresh_epoch_thumb_reference" &&
                                value.constraint_active).ToArray();
            Assert.That(reacquired, Is.Not.Empty,
                "Thumb+Index failed to reacquire after the controlled transfer.");
            Assert.That(reacquired.All(value =>
                    value.source_epoch > initialEpoch &&
                    value.has_owner && value.active_binding_count == 1 &&
                    value.active_finger_mask == 3 &&
                    value.binding_joint_instance_id != 0), Is.True);
            Assert.That(reacquired.Select(value => value.binding_joint_instance_id)
                .Distinct().Single(), Is.Not.EqualTo(originalJoint),
                "Fresh-epoch reacquisition must create a new physical binding.");
        }

        [UnityTest]
        public IEnumerator TrackingLossRecovery_UsesOneTerminalAndFreshEpoch()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            yield return RunScenario(driver,
                InHandManipulationScenario.TrackingLossRecovery);

            InHandManipulationLabDriver.TraceRecord[] loss = driver.Records
                .Where(value => value.phase == "tracking_loss").ToArray();
            Assert.That(loss, Is.Not.Empty);
            Assert.That(loss.All(value => !value.validity &&
                value.invalid_reason == "missing_authorized_palm" &&
                !value.has_owner && !value.constraint_active &&
                value.active_binding_count == 0), Is.True,
                "Tracking loss must leave no owner or physical binding.");
            int recoveredIndex = driver.Records.ToList().FindIndex(value =>
                value.phase == "fresh_epoch_reacquire");
            Assert.That(recoveredIndex, Is.GreaterThan(0));
            InHandManipulationLabDriver.TraceRecord[] preRecoveryTerminals =
                driver.Records.Take(recoveredIndex).Where(value =>
                    !string.IsNullOrEmpty(value.terminal)).ToArray();
            Assert.That(preRecoveryTerminals, Has.Length.EqualTo(1),
                "The pre-recovery loss episode must emit exactly one terminal.");
            Assert.That(preRecoveryTerminals[0].terminal,
                Is.EqualTo(PhysicalGraspTerminal.Cancelled.ToString()));
            long initialEpoch = driver.Records.Where(value => value.validity &&
                value.phase == "initial_reference").Max(value => value.source_epoch);
            InHandManipulationLabDriver.TraceRecord[] recovered = driver.Records
                .Where(value => value.phase == "recovered_finger_translation")
                .ToArray();
            Assert.That(recovered.Any(value => value.manipulation_counted &&
                value.source_epoch > initialEpoch), Is.True,
                "Recovery must reacquire and manipulate only on a fresh epoch.");
        }

        [UnityTest]
        public IEnumerator WristDrivenNegativeControl_IsNeverCountedAsManipulation()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();

            yield return RunScenario(driver,
                InHandManipulationScenario.WristDrivenNegativeControl);

            InHandManipulationLabDriver.TraceRecord[] wristRows = driver.Records
                .Where(value => value.actuation_kind ==
                    "WRIST_REPLAY_NEGATIVE_CONTROL")
                .ToArray();
            Assert.That(wristRows, Is.Not.Empty);
            Assert.That(driver.Records.Any(value => value.manipulation_counted),
                Is.False, "Wrist-only movement must not count as in-hand manipulation.");
            Assert.That(wristRows.All(value =>
                value.exclusion_reason == "wrist_driven_negative_control"), Is.True);
            Assert.That(wristRows.Max(value => value.wrist_translation_from_reference_m),
                Is.GreaterThan(driver.wristPositionBoundM),
                "The negative control never crossed the configured wrist bound.");
        }

        [UnityTest]
        public IEnumerator Translation_MultipleShapesAndDirectionsFollowElenaTipCentroid()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            foreach (InHandManipulationScenario scenario in new[]
                     {
                         InHandManipulationScenario.SphereTranslation,
                         InHandManipulationScenario.SphereTranslationOutward,
                         InHandManipulationScenario.CylinderTranslation,
                     })
            {
                yield return RunScenario(driver, scenario);
                InHandManipulationLabDriver.TraceRecord[] rows = driver.Records
                    .Where(value => value.phase.Contains("finger_translation") &&
                                    value.target_update_accepted)
                    .ToArray();
                Assert.That(rows.Length, Is.GreaterThan(2), scenario.ToString());
                AssertIndependentColliderContact(driver, rows.Where(value =>
                    value.manipulation_counted).ToArray());
                Vector3 firstTipCentroid = Centroid(
                    rows[0].active_tip_bone_palm_local_positions_m);
                Vector3 lastTipCentroid = Centroid(rows[rows.Length - 1]
                    .active_tip_bone_palm_local_positions_m);
                Vector3 tipTravel = lastTipCentroid - firstTipCentroid;
                InHandManipulationLabDriver.TraceRecord[] settleRows =
                    driver.Records.Where(value =>
                        value.phase.Contains("_settle")).ToArray();
                Assert.That(settleRows, Is.Not.Empty, scenario.ToString());
                Vector3 initialObject = rows[0].initial_palm_relative_position_m;
                Vector3 settledObject = settleRows[settleRows.Length - 1]
                    .actual_palm_relative_position_m;
                Vector3 objectTravel = settledObject - initialObject;
                Vector3 requestedTravel = rows[rows.Length - 1]
                    .requested_palm_relative_position_m - initialObject;
                Assert.That(tipTravel.magnitude, Is.GreaterThan(0.0005f));
                Assert.That(requestedTravel.magnitude, Is.GreaterThan(0.0005f));
                Assert.That(objectTravel.magnitude, Is.GreaterThan(0.0005f));
                // The compliant joint may add non-collinear transient motion. Compare
                // its settled result with the accepted target synthesized from the
                // Elena contact constellation, not with an arbitrary active-frame
                // Rigidbody snapshot.
                Assert.That(Vector3.Dot(requestedTravel, objectTravel),
                    Is.GreaterThan(0f),
                    scenario + " Rigidbody opposed its accepted finger target.");
                if (scenario == InHandManipulationScenario.SphereTranslation)
                {
                    Assert.That(lastTipCentroid.magnitude,
                        Is.LessThan(firstTipCentroid.magnitude - 0.001f));
                    Assert.That(settledObject.magnitude,
                        Is.LessThan(initialObject.magnitude - 0.0005f),
                        "Fingertip-to-palm control must move the Rigidbody inward.");
                }
                else if (scenario ==
                         InHandManipulationScenario.SphereTranslationOutward)
                {
                    Assert.That(lastTipCentroid.magnitude,
                        Is.GreaterThan(firstTipCentroid.magnitude + 0.001f));
                    Assert.That(settledObject.magnitude,
                        Is.GreaterThan(initialObject.magnitude + 0.0005f),
                        "Palm-to-fingertip control must move the Rigidbody outward.");
                }
            }
        }

        [UnityTest]
        public IEnumerator SphereAndBoxRotation_DeclareCorrectObservability()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            foreach (InHandManipulationScenario scenario in new[]
                     {
                         InHandManipulationScenario.SphereRotation,
                         InHandManipulationScenario.BoxRotation,
                     })
            {
                yield return RunScenario(driver, scenario);
                InHandManipulationLabDriver.TraceRecord[] rows = driver.Records
                    .Where(value => value.phase.Contains("finger_rotation"))
                    .ToArray();
                Assert.That(rows.Any(value => value.manipulation_counted), Is.True,
                    scenario.ToString());
                Assert.That(rows.Max(value => value.relative_rotation_rad),
                    Is.GreaterThan(0.01f), scenario.ToString());
                AssertIndependentColliderContact(driver, rows.Where(value =>
                    value.manipulation_counted).ToArray());
                if (scenario == InHandManipulationScenario.SphereRotation)
                {
                    Assert.That(rows.All(value =>
                        value.base_geometry_orientation_observability ==
                            "UNOBSERVABLE_SPHERICAL_SYMMETRY" &&
                        value.orientation_observability ==
                            "FULL_TRANSFORM_VIA_ASYMMETRIC_MARKER" &&
                        value.marker_enabled && value.has_marker_pose &&
                        !value.axial_spin_observable), Is.True);
                    foreach (InHandManipulationLabDriver.TraceRecord row in rows)
                    {
                        Vector3 recomputedPosition = row.object_world_position_m +
                            row.object_world_rotation_xyzw *
                            row.marker_object_local_position_m;
                        Quaternion recomputedRotation =
                            row.object_world_rotation_xyzw *
                            row.marker_object_local_rotation_xyzw;
                        Assert.That(Vector3.Distance(recomputedPosition,
                            row.marker_world_position_m), Is.LessThan(1e-5f));
                        AssertSameRotationUpToSign(recomputedRotation,
                            row.marker_world_rotation_xyzw, 1e-5f);
                    }
                }
                else
                {
                    Assert.That(rows.All(value =>
                        value.base_geometry_orientation_observability ==
                            "FULL_SHAPE_ORIENTATION" &&
                        value.orientation_observability ==
                            "FULL_ORIENTATION_FROM_ASYMMETRIC_GEOMETRY" &&
                        !value.marker_enabled), Is.True);
                }
            }
        }

        [UnityTest]
        public IEnumerator FingerGaiting_TwoCyclesKeepOneBindingAndExactMasks()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            yield return RunScenario(driver, InHandManipulationScenario.FingerGaiting);

            InHandManipulationLabDriver.TraceRecord[] gait = driver.Records
                .Where(value => value.phase.StartsWith("gait_cycle") ||
                                value.phase == "gait_final_regrasp").ToArray();
            Assert.That(gait, Is.Not.Empty);
            Assert.That(gait.All(value => value.constraint_active &&
                                          value.active_binding_count == 1 &&
                                          string.IsNullOrEmpty(value.terminal)), Is.True);
            Assert.That(gait.Select(value => value.binding_joint_instance_id)
                .Where(value => value != 0).Distinct().Count(), Is.EqualTo(1));
            AssertMask(gait, "gait_cycle1_overlap_little", 31);
            AssertMask(gait, "gait_cycle1_release_ring", 23);
            AssertMask(gait, "gait_cycle1_recontact_ring", 31);
            AssertMask(gait, "gait_cycle1_release_little", 15);
            AssertMask(gait, "gait_cycle2_overlap_little", 31);
            AssertMask(gait, "gait_cycle2_release_ring", 23);
            AssertMask(gait, "gait_cycle2_recontact_ring", 31);
            Assert.That(gait.Where(value => value.phase.StartsWith("gait_cycle"))
                .GroupBy(value => value.phase)
                .All(group => group.Count(value =>
                    value.target_refusal == "reference_captured") == 1), Is.True);
            AssertMask(gait, "gait_final_regrasp", 31);
            Assert.That(gait.Count(value =>
                value.phase == "gait_final_regrasp" &&
                value.target_refusal == "reference_captured"), Is.EqualTo(1),
                "The final five-finger regrasp must rebase exactly once.");
        }

        [UnityTest]
        public IEnumerator SlipDropRecovery_EmitsOneDropAndReacquiresFreshEpoch()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            yield return RunScenario(driver,
                InHandManipulationScenario.SlipDropRecovery);

            InHandManipulationLabDriver.TraceRecord[] fault = driver.Records
                .Where(value => value.phase == "slip_limit_failure").ToArray();
            Assert.That(fault, Is.Not.Empty);
            Assert.That(fault.Count(value =>
                value.terminal == PhysicalGraspTerminal.SlipDropped.ToString()),
                Is.EqualTo(1));
            Assert.That(fault.Any(value =>
                value.fault_injection ==
                    "RIGIDBODY_VELOCITY_CHANGE_AND_TEMP_SLIP_LIMIT" &&
                value.impulse_velocity_delta_mps > 0f &&
                value.pre_drop_position_error_m >
                    value.injected_slip_limit_m &&
                !value.direct_object_transform_write), Is.True);
            PhysicalGraspRecord[] drops = driver.executor.Records.Where(value =>
                value.event_type == "physical_drop").ToArray();
            Assert.That(drops, Has.Length.EqualTo(1));
            Assert.That(drops[0].refusal,
                Is.EqualTo(PhysicalGraspRefusal.SlipExceeded.ToString()));
            Assert.That(drops[0].terminal,
                Is.EqualTo(PhysicalGraspTerminal.SlipDropped.ToString()));
            long initialEpoch = driver.Records.Where(value =>
                    value.phase == "slip_reference" && value.validity)
                .Max(value => value.source_epoch);
            Assert.That(driver.Records.Where(value =>
                    value.phase == "slip_recovered_translation")
                .Any(value => value.manipulation_counted &&
                              value.source_epoch > initialEpoch), Is.True);
            float injectedLimit = fault.Max(value =>
                value.injected_slip_limit_m);
            Assert.That(driver.Records.Where(value =>
                    value.phase == "slip_recovered_translation" &&
                    value.constraint_active)
                .All(value => value.slip_limit_m > injectedLimit), Is.True,
                "Recovery must restore the nominal positive slip limit.");
        }

        [UnityTest]
        public IEnumerator PresetTrajectory_MovesConstraintButIsNeverActiveManipulation()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            yield return RunScenario(driver,
                InHandManipulationScenario.PresetTrajectoryNegativeControl);

            InHandManipulationLabDriver.TraceRecord[] preset = driver.Records
                .Where(value => value.actuation_kind ==
                    "PRESET_OBJECT_TRAJECTORY_NEGATIVE_CONTROL").ToArray();
            Assert.That(preset, Is.Not.Empty);
            Assert.That(preset.Any(value => value.target_update_accepted), Is.True);
            Assert.That(preset.All(value => !value.manipulation_counted &&
                value.exclusion_reason ==
                    "preset_object_trajectory_negative_control" &&
                value.finger_control_delta_l2 < 0.02f &&
                value.wrist_within_bound), Is.True);
            InHandManipulationLabDriver.TraceRecord[] applied = preset
                .Where(value => value.target_update_accepted).ToArray();
            Assert.That(applied.Length, Is.GreaterThan(2));
            Assert.That(Vector3.Distance(
                    applied[0].actual_palm_relative_position_m,
                    applied[applied.Length - 1].actual_palm_relative_position_m),
                Is.GreaterThan(0.0005f),
                "Preset motion must be measured between preset-stage endpoints, " +
                "not satisfied by acquisition settling.");
        }

        [UnityTest]
        public IEnumerator GraspModeSwitch_UsesCanonicalCoordinatorAndOneBinding()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            yield return RunScenario(driver,
                InHandManipulationScenario.GraspModeSwitch);

            InHandManipulationLabDriver.TraceRecord[] acquire = driver.Records
                .Where(value => value.phase == "mode_switch_acquire" &&
                                value.constraint_active).ToArray();
            Assert.That(acquire, Is.Not.Empty);
            Assert.That(acquire.Any(value =>
                value.grasp_mode == GraspMode.Pinch.ToString()), Is.True);
            Assert.That(acquire.All(value =>
                value.active_finger_mask == 3), Is.True,
                "The acquisition phase must remain an honest two-finger pinch.");

            InHandManipulationLabDriver.TraceRecord[] held = driver.Records
                .Where(value => value.phase.StartsWith("mode_") &&
                                value.phase != "mode_release" &&
                                value.constraint_active).ToArray();
            Assert.That(held.All(value => value.active_binding_count == 1 &&
                                          string.IsNullOrEmpty(value.terminal)),
                Is.True);
            Assert.That(held.Select(value => value.binding_joint_instance_id)
                .Where(value => value != 0).Distinct().Count(), Is.EqualTo(1));
            AssertMask(held, "mode_partial_release_tripod_contacts", 7);
            AssertMask(held, "mode_partial_release_pinch_contacts", 3);
            AssertMask(held, "mode_regrasp_power_contacts", 15);

            ContactGraspLabDriver.TraceRecord[] transitions = driver.contactDriver
                .Records.Where(value =>
                    (value.Phase == "mode_switch_acquire" ||
                     value.Phase == "mode_power_reference") &&
                    !string.IsNullOrEmpty(value.GraspTransition)).ToArray();
            int pinchTransition = Array.FindIndex(transitions, value =>
                value.GraspMode == GraspMode.Pinch.ToString());
            int powerTransition = Array.FindIndex(transitions, value =>
                value.GraspMode == GraspMode.Power.ToString() &&
                value.GraspTransition == "GraspMaintained");
            Assert.That(pinchTransition, Is.GreaterThanOrEqualTo(0));
            Assert.That(powerTransition, Is.GreaterThan(pinchTransition),
                "The contact stream must contain the canonical pinch-to-power " +
                "coordinator transition, not only a Stage2 self-report.");
        }

        static IEnumerator LoadScene()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();
            driver.StopAutoDemo();
        }

        static Vector3 Centroid(Vector3[] values)
        {
            Assert.That(values, Is.Not.Null.And.Not.Empty);
            Vector3 sum = Vector3.zero;
            foreach (Vector3 value in values)
                sum += value;
            return sum / values.Length;
        }

        static void AssertIndependentColliderContact(
            InHandManipulationLabDriver driver,
            InHandManipulationLabDriver.TraceRecord[] rows)
        {
            Assert.That(rows, Is.Not.Null.And.Not.Empty,
                "No counted rows were available for independent contact validation.");
            const float reviewMaxPenetrationM = 0.008f;
            const float reviewMaxOutsideM = 0.006f;
            const float reviewSurfaceAgreementM = 0.003f;
            var validationColliders = new Dictionary<int, Collider>();
            try
            {
                foreach (InHandManipulationLabDriver.TraceRecord row in rows)
                {
                    GraspGeometryTarget target = driver.physicalLab.targets
                        .Single(value => value.objectId == row.object_id);
                    Collider bodyCollider = target.sceneCollider;
                    Assert.That(bodyCollider, Is.Not.Null, row.sample_id);
                    Assert.That(bodyCollider is CapsuleCollider, Is.False,
                        "A capsule cannot independently validate analytic cylinder caps.");
                    Assert.That(row.collider_validation_evaluated, Is.True,
                        row.sample_id);
                    Assert.That(row.collider_validation_validity, Is.True,
                        row.sample_id + ":" + row.collider_validation_reason);
                    Assert.That(row.active_hand_surface_world_positions_m.Length,
                        Is.EqualTo(row.active_tip_palm_local_positions_m.Length));
                    Assert.That(row.active_collider_signed_distances_m.Length,
                        Is.EqualTo(row.active_hand_surface_world_positions_m.Length));
                    Assert.That(row.active_surface_signed_distances_m.All(value =>
                            value >= -reviewMaxPenetrationM &&
                            value <= reviewMaxOutsideM), Is.True,
                        row.sample_id + " analytic review band");
                    Assert.That(row.active_collider_signed_distances_m.All(value =>
                            value >= -reviewMaxPenetrationM &&
                            value <= reviewMaxOutsideM), Is.True,
                        row.sample_id + " collider review band");
                    Assert.That(row.active_analytic_collider_surface_errors_m
                            .All(value => value <= reviewSurfaceAgreementM), Is.True,
                        row.sample_id + " analytic/collider surface agreement");

                    if (!validationColliders.TryGetValue(row.object_id,
                            out Collider validationCollider))
                    {
                        validationCollider = CreateValidationCollider(bodyCollider);
                        validationColliders.Add(row.object_id, validationCollider);
                    }

                    Vector3 colliderPosition = row.object_world_position_m +
                        row.object_world_rotation_xyzw *
                        bodyCollider.transform.localPosition;
                    Quaternion colliderRotation = row.object_world_rotation_xyzw *
                        bodyCollider.transform.localRotation;
                    validationCollider.transform.SetPositionAndRotation(
                        colliderPosition, colliderRotation);
                    Physics.SyncTransforms();
                    for (int i = 0;
                         i < row.active_hand_surface_world_positions_m.Length; i++)
                    {
                        Vector3 reconstructed = row.palm_world_position_m +
                            row.palm_world_rotation_xyzw *
                            row.active_tip_palm_local_positions_m[i];
                        Vector3 handWorld =
                            row.active_hand_surface_world_positions_m[i];
                        Assert.That(Vector3.Distance(reconstructed, handWorld),
                            Is.LessThan(0.00001f),
                            row.sample_id + " palm/world reconstruction");

                        Vector3 normal =
                            row.active_surface_normals_world[i].normalized;
                        Vector3 outsideProbe =
                            row.active_analytic_surface_world_positions_m[i] +
                            normal *
                            (validationCollider.bounds.extents.magnitude + 0.05f);
                        Vector3 colliderSurface =
                            validationCollider.ClosestPoint(outsideProbe);
                        Assert.That(Vector3.Distance(colliderSurface, outsideProbe),
                            Is.GreaterThan(0.001f),
                            row.sample_id + " collider closest-point unavailable");
                        float signedDistanceM = Vector3.Dot(
                            handWorld - colliderSurface, normal);
                        Assert.That(signedDistanceM,
                            Is.InRange(-reviewMaxPenetrationM - 0.0002f,
                                reviewMaxOutsideM + 0.0002f),
                            row.sample_id + " PhysX penetration/outside distance");
                        Assert.That(Mathf.Abs(signedDistanceM -
                                row.active_collider_signed_distances_m[i]),
                            Is.LessThanOrEqualTo(
                                reviewSurfaceAgreementM + 0.0002f),
                            row.sample_id + " closest-point/penetration disagreement");
                    }
                }
            }
            finally
            {
                foreach (Collider value in validationColliders.Values)
                    if (value != null)
                        UnityEngine.Object.DestroyImmediate(value.gameObject);
            }
        }

        static Collider CreateValidationCollider(Collider source)
        {
            var value = new GameObject("IndependentCollider_" + source.name);
            value.transform.localScale = source.transform.lossyScale;
            if (source is SphereCollider sphere)
            {
                SphereCollider clone = value.AddComponent<SphereCollider>();
                clone.center = sphere.center;
                clone.radius = sphere.radius;
                return clone;
            }
            if (source is BoxCollider box)
            {
                BoxCollider clone = value.AddComponent<BoxCollider>();
                clone.center = box.center;
                clone.size = box.size;
                return clone;
            }
            if (source is MeshCollider mesh)
            {
                MeshCollider clone = value.AddComponent<MeshCollider>();
                clone.sharedMesh = mesh.sharedMesh;
                clone.convex = true;
                return clone;
            }
            UnityEngine.Object.DestroyImmediate(value);
            Assert.Fail("Unsupported independent collider type: " +
                        source.GetType().Name);
            return null;
        }

        static void AssertMask(
            InHandManipulationLabDriver.TraceRecord[] records,
            string phase, int expected)
        {
            InHandManipulationLabDriver.TraceRecord[] phaseRows = records
                .Where(value => value.phase == phase).ToArray();
            Assert.That(phaseRows, Is.Not.Empty, phase);
            int capture = Array.FindIndex(phaseRows, value =>
                value.target_refusal == "reference_captured");
            Assert.That(capture, Is.GreaterThanOrEqualTo(0),
                phase + " never reached its exact contact set");
            Assert.That(phaseRows.Take(capture).All(value =>
                    !value.target_update_accepted &&
                    value.target_refusal == "contact_set_mismatch"), Is.True,
                phase + " transient contact-set changes must be explicitly refused");
            Assert.That(phaseRows.Skip(capture).All(value =>
                    value.requested_finger_mask == expected &&
                    value.contact_eligibility_mask == expected &&
                    value.active_finger_mask == expected), Is.True,
                phase + " settled active contact mask");
        }

        static void AssertSameRotationUpToSign(Quaternion expected,
            Quaternion actual, float tolerance)
        {
            float dot = Mathf.Abs(Quaternion.Dot(expected.normalized,
                actual.normalized));
            Assert.That(1f - dot, Is.LessThan(tolerance),
                "Quaternion comparison must preserve whole q/-q equivalence.");
        }

        static IEnumerator RunScenario(InHandManipulationLabDriver driver,
            InHandManipulationScenario scenario,
            Action<InHandManipulationLabDriver.TraceRecord> observe = null,
            string exportPath = null)
        {
            string testOutput = Environment.GetEnvironmentVariable("NEURALIFE_INHAND_TEST_OUTPUT");
            string outputFolder = string.IsNullOrEmpty(testOutput)
                ? "evidence/R19-stage2/test-traces" : testOutput;
            driver.exportRelativePath = exportPath ??
                Path.Combine(outputFolder, scenario + ".acceptance.ndjson");
            driver.SelectScenario((int)scenario);
            driver.StartAutoDemo();
            yield return WaitForScenario(driver, observe);
        }

        static IEnumerator WaitForScenario(InHandManipulationLabDriver driver,
            Action<InHandManipulationLabDriver.TraceRecord> observe = null)
        {
            int fixedSteps = 0;
            int observedRecords = 0;
            while (!driver.AutoComplete && fixedSteps++ < 2400)
            {
                yield return new WaitForFixedUpdate();
                if (observe == null || driver.Records.Count == observedRecords) continue;
                observedRecords = driver.Records.Count;
                observe(driver.Records[observedRecords - 1]);
            }
            Assert.That(driver.AutoComplete, Is.True,
                driver.SelectedScenario + " did not terminate within the deterministic step budget.");
            Assert.That(driver.Records, Is.Not.Empty);
        }

        static T[] All<T>() where T : Component =>
            Resources.FindObjectsOfTypeAll<T>()
                .Where(value => value != null && value.gameObject.scene.IsValid())
                .ToArray();
    }
}
#endif
