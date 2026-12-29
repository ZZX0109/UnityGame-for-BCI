#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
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

        delegate bool Twist(GraspGeometryTarget target, ElenaSkinContactSampler.SkinSample[] samples,
            int mask, float distance, Vector3 pivot, out Vector3 translation, out Vector3 turn);

        [UnityTest]
        public IEnumerator AcquisitionTwistCostAndRepeatability()
        {
            yield return LoadScene();
            var target = All<GraspGeometryTarget>().First(t => t.shape == GraspGeometryTarget.SurfaceShape.Cylinder);
            var method = typeof(InHandManipulationLabDriver).GetMethod("TrySolveAcquisitionTwist",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var solve = (Twist)Delegate.CreateDelegate(typeof(Twist), method);
            var samples = new ElenaSkinContactSampler.SkinSample[5];
            var pivot = target.transform.position + Vector3.up * (.5f * target.cylinderHeightM + .08f);
            for (int i = 0; i < samples.Length; i++)
            {
                var point = pivot + new Vector3((i - 2) * .015f, -.075f + i * .0005f, (i % 2) * .025f);
                Assert.IsTrue(target.TryProject(point, out var surface));
                samples[i] = new ElenaSkinContactSampler.SkinSample {
                    Valid = true, HandSurfaceWorldM = point, Surface = surface
                };
            }
            Assert.IsFalse(solve(target, samples, 0, .00027f, pivot, out _, out _));
            Assert.IsTrue(solve(target, samples, 7, .00027f, pivot, out var reference, out var rotation));
            Assert.Less(reference.y, 0f);
            const int repeats = 10000;
            var watch = new System.Diagnostics.Stopwatch();
            long before = GC.GetAllocatedBytesForCurrentThread();
            watch.Start();
            bool ok = true;
            for (int i = 0; i < repeats; i++)
                ok &= solve(target, samples, (i & 1) == 0 ? 7 : 31, .00027f, pivot, out _, out _);
            watch.Stop();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Debug.Log($"TWIST n={repeats} bytes={bytes} ms={watch.Elapsed.TotalMilliseconds:F4} delta={reference.ToString("F9")} rotation={rotation.ToString("F9")}");
            Assert.IsTrue(ok);
            Assert.IsTrue(solve(target, samples, 7, .00027f, pivot, out var actual, out var turn));
            Assert.AreEqual(reference, actual);
            Assert.AreEqual(rotation, turn);
        }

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
                // FirstPersonHands overrides the imported cuff mesh with the released bare palm.
                var palm=UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(
                    "Assets/VirtualHand/Models/ElenaFF/Generated/BareForearms/ElenaPalms.asset");
                Assert.IsNotNull(palm);
                Assert.AreSame(palm,sampler.skinRenderer.sharedMesh);
                Assert.IsTrue(sampler.skinRenderer.transform.IsChildOf(sampler.handDriver.transform),
                    sampler.hand+" sampler must read the driven hand, never the forearm.");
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

        static void CheckRelease(InHandManipulationLabDriver driver, string phase)
        {
            var steps = driver.Records.Where(row => row.phase == phase).ToArray();
            Assert.That(steps, Is.Not.Empty);
            Assert.That(steps.Where(row => row.has_owner || row.active_binding_count > 0)
                .All(row => row.wrist_within_bound), Is.True, "Release moved a still-bound wrist");
            Assert.That(steps.All(row => !row.manipulation_counted && row.whole_skin_clear), Is.True);
            Assert.That(steps.Last().has_owner || steps.Last().active_binding_count != 0, Is.False);
        }

        [UnityTest]
        public IEnumerator SphereTranslation_FixedWristFingerReplayIsCounted()
        {
            yield return LoadScene();
            InHandManipulationLabDriver driver =
                All<InHandManipulationLabDriver>().Single();

            yield return RunScenario(driver,
                InHandManipulationScenario.SphereTranslation);

            CheckRelease(driver, "sphere_release");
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
                if (scenario == InHandManipulationScenario.CylinderRotationY)
                {
                    var hold = driver.Records.Where(row => row.phase.EndsWith("_settle")).ToArray();
                    Assert.IsNotEmpty(hold);
                    Assert.True(rotation.Concat(hold).All(row => row.has_owner && row.constraint_active &&
                        row.active_finger_mask == row.requested_finger_mask),
                        "Y-axis tripod lost contact during rotation or settling.");
                }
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

            CheckRelease(driver, "recovered_release");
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
                Assert.That(settleRows.All(r => r.has_owner && r.constraint_active &&
                    r.active_finger_mask == r.requested_finger_mask), Is.True,
                    scenario + " lost contact while settling.");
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
                Assert.That(rows.All(r => r.has_owner && r.constraint_active), Is.True,
                    scenario + " lost the binding before rotation ended.");
                AssertIndependentColliderContact(driver, rows.Where(value =>
                    value.manipulation_counted).ToArray());
                if (scenario == InHandManipulationScenario.SphereRotation)
                {
                    var settled = driver.Records.Where(value => value.phase.EndsWith("_settle")).ToArray();
                    Assert.IsNotEmpty(settled);
                    Assert.True(settled.All(value => value.has_owner && value.constraint_active &&
                        value.active_finger_mask == value.requested_finger_mask), "Tripod support lost while settling");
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
            Assert.That(fault.All(value => value.whole_skin_clear &&
                !value.support_collision_ignored && !value.direct_object_transform_write &&
                !value.manipulation_counted), Is.True);
            Assert.That(fault.Any(value => value.passive_contact_impulse_ns > 0f), Is.True,
                "The released ball must encounter the stationary hand in this fault replay.");
            Assert.That(driver.Records.Where(value => value.passive_contact_impulse_ns != 0f)
                .All(value => value.phase == "slip_limit_failure" && !value.has_owner &&
                    !value.constraint_active && float.IsFinite(value.passive_contact_impulse_ns)), Is.True);
            Assert.That(fault.SkipWhile(value =>
                    value.terminal != PhysicalGraspTerminal.SlipDropped.ToString())
                .All(value => !value.has_owner && !value.constraint_active), Is.True,
                "The dropped object must not remain owned or reattach before separation.");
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

        // Independent of the two contact samples. Include edges and face interiors
        // on the deformed mesh, including the palm and the non-participating fingers.
        static IEnumerable SurveyScenarios => Enum.GetValues(typeof(InHandManipulationScenario));

        // Observer only. Keep the fixed-step clock separate from replay records.
        // Report vertex SDF for every shape and triangle distance for the sphere.
        [UnityTest]
        public IEnumerator MeshContinuitySurvey([ValueSource(nameof(SurveyScenarios))] InHandManipulationScenario scenario)
        {
            string output=Environment.GetEnvironmentVariable("NL_R3_SURVEY");
            if(string.IsNullOrWhiteSpace(output)) Assert.Ignore("Set NL_R3_SURVEY to a fresh directory.");
            System.IO.Directory.CreateDirectory(output);
            yield return LoadScene();
            var driver=All<InHandManipulationLabDriver>().Single();
            var mesh=new Mesh();
            var points=new List<Vector3>();
            try
            {
                using var skinLog = (scenario == InHandManipulationScenario.FingerTransferRegrasp ||
                    Environment.GetEnvironmentVariable("NL_EXPORT_SKIN") == "1")
                    ? new SkinFrameWriter(new System.IO.FileStream(System.IO.Path.Combine(
                        output, scenario + ".skin-metres.bin"), System.IO.FileMode.CreateNew)) : null;
                int lastSkinRecord = -1;
                var file=System.IO.Path.Combine(output,scenario+".steps.csv");
                using var writer=new System.IO.StreamWriter(new System.IO.FileStream(file,System.IO.FileMode.CreateNew));
                writer.WriteLine("step,time,record,phase,object,vertexGapMm,faceGapMm,deltaMm,angleDeg,tableGapMm,owned,bound,generation,requested,active,supportLost,detachAboveTable,maskChange,continuous,terminal,nearestVertex,distalFinger,tableOverlapMm,tablePairIgnored,cylinderFaceInside");
                driver.exportRelativePath=System.IO.Path.Combine(output,scenario+".ndjson");
                driver.SelectScenario((int)scenario);
                driver.StartAutoDemo();
                GraspGeometryTarget target=null;
                PhysicalGraspBody profile=null;
                Vector3 prior=default;
                Quaternion turn=default;
                int id=-1,mask=0,n=0;
                int firstSupportViolation=0;
                int firstSlipViolation=0;
                var cylinderAudit = new CylinderAudit();
                ulong generation=0;
                bool held=false,wasBound=false, captured=false;
                int[] faces=null;
                double last=-1;
                int stale=0;
                while(!driver.AutoComplete && n<2400)
                {
                    yield return new WaitForFixedUpdate();
                    if(Time.fixedTimeAsDouble==last || driver.Records.Count==0)
                    {
                        if(++stale>2400)Assert.Fail("Fixed clock or replay stalled");
                        if(stale%8==0)yield return null;
                        continue;
                    }
                    if(last>=0)Assert.That(Time.fixedTimeAsDouble-last,Is.EqualTo(Time.fixedDeltaTime).Within(.00001));
                    last=Time.fixedTimeAsDouble;
                    stale=0;
                    var row=driver.Records[driver.Records.Count-1];
                    bool same=id==row.object_id;
                    if(!same)
                    {
                        target=driver.physicalLab.targets.Single(t=>t && t.objectId==row.object_id);
                        profile=driver.physicalLab.physicalBodies.Single(b=>b && b.objectId==row.object_id);
                    }
                    if (!captured && (row.has_owner || !row.phase.EndsWith("acquire")))
                    {
                        captured=true;
                        PhysicalGraspLabScenePlayModeTests.CaptureScene(driver.physicalLab.experimentCamera,
                            output,scenario+".png");
                    }
                    var renderer=driver.contactDriver.handSamplers[0].skinRenderer;
                    renderer.BakeMesh(mesh,true);
                    mesh.GetVertices(points);
                    if(faces==null)faces=mesh.triangles;
                    var world=renderer.transform.localToWorldMatrix;
                    var centre=target.transform.position;
                    var rotation=target.transform.rotation;
                    float min=float.PositiveInfinity;
                    int nearest=-1;
                    var labels=driver.contactDriver.handSamplers[0].DistalFingerByVertex;
                    Assert.AreEqual(points.Count,labels.Count);
                    bool sphere=target.shape==GraspGeometryTarget.SurfaceShape.Sphere;
                    bool cylinder=target.shape==GraspGeometryTarget.SurfaceShape.Cylinder;
                    var inverse=Quaternion.Inverse(rotation);
                    for(int i=0;i<points.Count;i++)
                    {
                        var point=world.MultiplyPoint3x4(points[i]);
                        points[i]=cylinder ? inverse*(point-centre) : point-centre;
                        float metric;
                        if(sphere) metric=points[i].sqrMagnitude;
                        else if(target.TryProject(point,out var p)) metric=p.SignedDistanceM;
                        else continue;
                        if(metric<min) { min=metric; nearest=i; }
                    }
                    if (skinLog != null && row.fixed_step_index != lastSkinRecord)
                    {
                        lastSkinRecord = row.fixed_step_index;
                        skinLog.Write(lastSkinRecord, points);
                    }
                    Assert.True(float.IsFinite(min));
                    if ((row.fixed_step_index==120 && row.phase.EndsWith("acquire")) ||
                        (row.phase=="little_overlap" && row.stage_repeat==7))
                    {
                        using var approach=new System.IO.StreamWriter(System.IO.Path.Combine(output,scenario+(row.phase=="little_overlap"?".overlap.csv":".approach.csv")));
                        approach.WriteLine("x,y,z,digit");
                        for(int j=0;j<points.Count;j++)
                            approach.WriteLine(FormattableString.Invariant($"{points[j].x:R},{points[j].y:R},{points[j].z:R},{labels[j]}"));
                    }
                    float vertex=sphere?Mathf.Sqrt(min)-target.sphereRadiusM:min;
                    bool entered=false;
                    if (cylinder)
                    {
                        entered=vertex<0;
                        for (int i=0;!entered && i<faces.Length;i+=3)
                            entered=cylinderAudit.Enters(points[faces[i]],points[faces[i+1]],points[faces[i+2]],
                                target.cylinderRadiusM,target.cylinderHeightM*.5f);
                    }
                    string face="";
                    float faceGapM = float.NaN;
                    if(sphere)
                    {
                        for(int i=0;i<faces.Length;i+=3)
                        {
                            var a=points[faces[i]];var b=points[faces[i+1]];var c=points[faces[i+2]];
                            float lower=Mathf.Min(a.sqrMagnitude,Mathf.Min(Vector3.Dot(a,b),Vector3.Dot(a,c)));
                            if(lower>0 && lower*lower>=a.sqrMagnitude*min)continue;
                            min=Mathf.Min(min,SlideAudit.Triangle(a,b,c));
                        }
                        faceGapM = Mathf.Sqrt(min) - target.sphereRadiusM;
                        face=(faceGapM*1000).ToString("F6",System.Globalization.CultureInfo.InvariantCulture);
                    }
                    // Keep infinite-plane clearance separate from actual shape
                    // overlap. ComputePenetration queries geometry even for an
                    // ignored pair, without changing solver state.
                    float dy=float.NaN;
                    string overlap="", ignored="";
                    bool tableClear=false;
                    var table=driver.supportSurfaceCollider;
                    if(table && table.enabled && table.gameObject.activeInHierarchy)
                    {
                        float depth=0;
                        bool anyIgnored=false, observed=false;
                        foreach(var part in profile.colliders)
                        {
                            if(!part || !part.enabled || part.isTrigger || !part.gameObject.activeInHierarchy) continue;
                            observed=true;
                            anyIgnored |= Physics.GetIgnoreCollision(part,table);
                            if(Physics.ComputePenetration(table,table.transform.position,table.transform.rotation,
                                part,part.transform.position,part.transform.rotation,out _,out float separation))
                                depth=Mathf.Max(depth,separation);
                        }
                        if(observed)
                        {
                            overlap=(1000*depth).ToString("F6",System.Globalization.CultureInfo.InvariantCulture);
                            ignored=anyIgnored.ToString();
                            tableClear = !anyIgnored && depth == 0f;
                        }
                    }
                    if(driver.supportSurfaceCollider)
                    {
                        var up=Quaternion.Inverse(rotation)*Vector3.up;
                        float extent=sphere?target.sphereRadiusM:
                            target.shape==GraspGeometryTarget.SurfaceShape.Cylinder?
                            Mathf.Abs(up.y)*target.cylinderHeightM*.5f+new Vector2(up.x,up.z).magnitude*target.cylinderRadiusM:
                            .5f*Vector3.Dot(new Vector3(Mathf.Abs(up.x),Mathf.Abs(up.y),Mathf.Abs(up.z)),target.boxSizeM);
                        dy=1000*(centre.y-extent-driver.supportSurfaceCollider.bounds.max.y);
                    }
                    bool bound=driver.executor.TryGetBinding(row.object_id,out var binding)&&binding.Valid;
                    if (scenario == InHandManipulationScenario.CylinderRotationY && firstSupportViolation == 0 &&
                        (entered || vertex < 0f || !float.IsFinite(dy) || dy < 0f || !tableClear ||
                         row.support_collision_ignored))
                        firstSupportViolation = n+1;
                    if (scenario == InHandManipulationScenario.SlipDropRecovery && firstSlipViolation == 0 &&
                        (!float.IsFinite(faceGapM) || faceGapM < 0f || !float.IsFinite(vertex) || vertex < 0f ||
                         !float.IsFinite(dy) || dy < 0f || !tableClear || row.support_collision_ignored))
                        firstSlipViolation = n+1;
                    bool supported=bound && row.has_owner && row.constraint_active && row.active_finger_mask!=0;
                    bool lost=same && held && !supported;
                    bool change=same && mask!=0 && mask!=row.active_finger_mask;
                    bool continuous=same && held && supported && generation==row.binding_generation && (mask&row.active_finger_mask)!=0;
                    float delta=same?Vector3.Distance(prior,centre)*1000:0;
                    float angle=same?Quaternion.Angle(turn,rotation):0;
                    writer.WriteLine(FormattableString.Invariant($"{++n},{Time.fixedTimeAsDouble:R},{row.fixed_step_index},{row.phase},{row.object_id},{vertex*1000:F6},{face},{delta:F6},{angle:F6},{dy:F6},{row.has_owner},{bound},{row.binding_generation},{row.requested_finger_mask},{row.active_finger_mask},{lost},{same && wasBound && !bound && dy>0},{change},{continuous},{row.terminal},{nearest},{labels[nearest]},{overlap},{ignored},{(cylinder ? entered.ToString() : string.Empty)}"));
                    wasBound=bound;held=supported;mask=row.active_finger_mask;generation=row.binding_generation;
                    id=row.object_id;prior=centre;turn=rotation;
                }
                Assert.True(driver.AutoComplete && n>0,scenario.ToString());
                Assert.AreEqual(0, firstSupportViolation,
                    "Y cylinder: first step with skin or table intrusion or missing table collisions");
                Assert.AreEqual(0, firstSlipViolation,
                    "Slip recovery: first step with skin or table intrusion or missing table collisions");
            }
            finally{UnityEngine.Object.Destroy(mesh);}
        }

        // Intersect each triangle with the open cap slab, then test the
        // resulting convex polygon against the radial disk in XZ. Reuse
        // buffers across all faces and physics ticks.
        sealed class CylinderAudit
        {
            readonly Vector3[] a = new Vector3[6], b = new Vector3[6];

            static int Clip(Vector3[] src, int count, Vector3[] dst, float sign, float height)
            {
                int n=0;
                var prev=src[count-1];
                float before=sign*prev.y-height;
                for (int i=0;i<count;i++)
                {
                    var curr=src[i];
                    float after=sign*curr.y-height;
                    if ((after<0) != (before<0))
                        dst[n++]=prev+(curr-prev)*(before/(before-after));
                    if (after<0) dst[n++]=curr;
                    prev=curr;
                    before=after;
                }
                return n;
            }

            public bool Enters(Vector3 p, Vector3 q, Vector3 r, float radius, float half)
            {
                if ((p.y>=half && q.y>=half && r.y>=half) ||
                    (p.y<=-half && q.y<=-half && r.y<=-half)) return false;
                a[0]=p; a[1]=q; a[2]=r;
                int n=Clip(a,3,b,1,half);
                if (n==0) return false;
                n=Clip(b,n,a,-1,half);
                if (n==0) return false;
                bool positive=false, negative=false;
                var start=new Vector2(a[n-1].x,a[n-1].z);
                for (int i=0;i<n;i++)
                {
                    var end=new Vector2(a[i].x,a[i].z);
                    var edge=end-start;
                    float length=edge.sqrMagnitude;
                    float t=length>0 ? Mathf.Clamp01(-Vector2.Dot(start,edge)/length) : 0;
                    if ((start+t*edge).sqrMagnitude < radius*radius) return true;
                    float cross=start.x*end.y-start.y*end.x;
                    positive |= cross>0;
                    negative |= cross<0;
                    start=end;
                }
                return positive != negative;
            }
        }

        [Test]
        public void SharedRollBudgetExcludesIdleAndUnloadedDigits()
        {
            var previous = Enumerable.Repeat(.25f, 20).ToArray();
            var request = (float[])previous.Clone();
            Assert.Zero(HandRigDriver.SharedRollBudget(7, previous, request));
            request[12] = .98f;
            Assert.Zero(HandRigDriver.SharedRollBudget(7, previous, request));
            request[0] += .003f;
            request[2] -= .004f;
            Assert.That(HandRigDriver.SharedRollBudget(7, previous, request),
                Is.EqualTo(.005f).Within(1e-7f));
            request[7] -= .012f;
            float budget = HandRigDriver.SharedRollBudget(7, previous, request);
            Assert.That(2 * budget * budget, Is.EqualTo(.013f * .013f).Within(1e-9f));
            Assert.Zero(HandRigDriver.SharedRollBudget(0, previous, request));
            Assert.Zero(HandRigDriver.SharedRollBudget(7, request, request));
        }

        [Test]
        public void CylinderAuditDetectsFaceOnlyIntrusionsWithinFiniteCaps()
        {
            var audit=new CylinderAudit();
            var a=new Vector3(-3,0,-2);
            var b=new Vector3(3,0,-2);
            var c=new Vector3(0,0,4);
            Assert.True(audit.Enters(a,b,c,1,1));
            Assert.True(audit.Enters(c,b,a,1,1));
            Assert.False(audit.Enters(a+Vector3.up,b+Vector3.up,c+Vector3.up,1,1));
            Assert.False(audit.Enters(new Vector3(0,2,0),new Vector3(4,0,0),new Vector3(4,0,1),1,1));
            Assert.True(audit.Enters(new Vector3(0,2,0),new Vector3(1.5f,0,0),new Vector3(1.5f,0,1),1,1));
            Assert.False(audit.Enters(new Vector3(1,0,-2),new Vector3(1,0,2),new Vector3(1,0,3),1,1));
        }

        [Test]
        public void TriangleDistanceUsesOnlyTheFiniteEdges()
        {
            Vector3 a=new Vector3(-1,1,0), b=new Vector3(1,1,0), c=new Vector3(0,2,0);
            Assert.That(SlideAudit.Triangle(a,b,c), Is.EqualTo(1f).Within(1e-6));
            Assert.That(SlideAudit.Triangle(c,b,a), Is.EqualTo(1f).Within(1e-6));
            Assert.That(SlideAudit.Triangle(Vector3.right,2*Vector3.right,Vector3.right+Vector3.up),
                Is.EqualTo(1f).Within(1e-6));
            Assert.That(SlideAudit.Triangle(a,b,Vector3.down), Is.EqualTo(0f).Within(1e-6));
        }

        sealed class SlideAudit : IDisposable
        {
            readonly Mesh mesh = new Mesh();
            readonly List<Vector3> points = new List<Vector3>();
            readonly System.Text.StringBuilder report = new System.Text.StringBuilder("physicsStep,record,skinMm,vertexMm,thumbBoneMm,indexBoneMm\n");
            readonly string directory;
            readonly string name;
            readonly GraspGeometryTarget target;
            readonly ElenaSkinContactSampler hand;
            int[] triangles;
            int steps;
            float minGap = float.PositiveInfinity;
            bool captured;

            public SlideAudit(InHandManipulationLabDriver driver, string path)
            {
                directory = path;
                name = driver.SelectedScenario.ToString();
                target = driver.physicalLab.targets.Single(t => t.shape == GraspGeometryTarget.SurfaceShape.Sphere);
                hand = driver.contactDriver.handSamplers[0];
            }

            static float Edge(Vector3 a, Vector3 b)
            {
                Vector3 d = b - a;
                float t = Mathf.Clamp01(-Vector3.Dot(a,d) / Mathf.Max(1e-16f,d.sqrMagnitude));
                return (a + t*d).sqrMagnitude;
            }

            public static float Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                var n = Vector3.Cross(b-a, c-a);
                float area = n.sqrMagnitude;
                if (area > 1e-20f && Vector3.Dot(Vector3.Cross(a,b),n) >= 0f &&
                    Vector3.Dot(Vector3.Cross(b,c),n) >= 0f && Vector3.Dot(Vector3.Cross(c,a),n) >= 0f)
                {
                    float h = Vector3.Dot(a,n);
                    return h*h/area;
                }
                return Mathf.Min(Edge(a,b),Mathf.Min(Edge(b,c),Edge(c,a)));
            }

            public void Sample(InHandManipulationLabDriver driver)
            {
                if (driver.Records.Count == 0) return;
                var row = driver.Records[driver.Records.Count - 1];
                var renderer = hand.skinRenderer;
                renderer.BakeMesh(mesh, true);
                if (triangles == null) triangles = mesh.triangles;
                mesh.GetVertices(points);
                Vector3 centre = target.transform.position;
                var toWorld = renderer.transform.localToWorldMatrix;
                float closest = float.PositiveInfinity;
                for (int i = 0; i < points.Count; ++i)
                {
                    points[i] = toWorld.MultiplyPoint3x4(points[i]) - centre;
                    closest = Mathf.Min(closest, points[i].sqrMagnitude);
                }
                float vertex = Mathf.Sqrt(closest) - target.sphereRadiusM;
                for (int i = 0; i < triangles.Length; i+=3)
                {
                    Vector3 a=points[triangles[i]], b=points[triangles[i+1]], c=points[triangles[i+2]];
                    // Reject faces outside the current separating plane at vertex a.
                    float aa = a.sqrMagnitude;
                    float lower = Mathf.Min(aa, Mathf.Min(Vector3.Dot(a,b),Vector3.Dot(a,c)));
                    if (lower > 0f && lower*lower >= aa*closest) continue;
                    closest = Mathf.Min(closest, Triangle(a,b,c));
                }
                float gap = Mathf.Sqrt(closest) - target.sphereRadiusM;
                float Bone(FingerContactFinger finger)
                {
                    if (!hand.TryGetTipTransform(finger,out var bone,out _)) throw new InvalidOperationException("No tip");
                    return (bone.position-centre).magnitude - target.sphereRadiusM;
                }
                float thumb = Bone(FingerContactFinger.Thumb), index = Bone(FingerContactFinger.Index);
                minGap = Mathf.Min(minGap, Mathf.Min(gap, Mathf.Min(thumb,index)));
                report.AppendLine(FormattableString.Invariant($"{++steps},{row.fixed_step_index},{gap*1000:F6},{vertex*1000:F6},{thumb*1000:F6},{index*1000:F6}"));
                if (row.target_update_accepted)
                    Assert.That(Vector3.Distance(row.requested_palm_relative_position_m,
                        row.actual_palm_relative_position_m), Is.LessThanOrEqualTo(0.015f * driver.replaySourceStepS + 1e-6f));
                if (!captured && row.manipulation_counted && !string.IsNullOrEmpty(directory))
                {
                    captured = true;
                    PhysicalGraspLabScenePlayModeTests.CaptureScene(driver.physicalLab.experimentCamera, directory, name+".png");
                }
            }

            public void Verify()
            {
                Assert.That(steps, Is.Positive);
                Assert.That(triangles.Length, Is.Positive);
                Assert.That(minGap, Is.GreaterThanOrEqualTo(0f), name + " crossed the visible sphere.");
            }

            public void Dispose()
            {
                UnityEngine.Object.Destroy(mesh);
                if (!string.IsNullOrEmpty(directory))
                    System.IO.File.WriteAllText(System.IO.Path.Combine(directory, name+"-skin.csv"),report.ToString());
            }
        }

        static IEnumerator RunScenario(InHandManipulationLabDriver driver,
            InHandManipulationScenario scenario)
        {
            string output = System.Environment.GetEnvironmentVariable("NL_R3_TRACE");
            driver.exportRelativePath = System.IO.Path.Combine(
                string.IsNullOrWhiteSpace(output) ? "evidence/R19-stage2/test-traces" : output,
                scenario + ".acceptance.ndjson");
            driver.SelectScenario((int)scenario);
            driver.StartAutoDemo();
            int fixedSteps = 0;
            bool inspect = scenario == InHandManipulationScenario.SphereTranslation ||
                scenario == InHandManipulationScenario.SphereTranslationOutward;
            using (var audit = inspect ? new SlideAudit(driver,output) : null)
            {
                while (!driver.AutoComplete && fixedSteps++ < 2400)
                {
                    yield return new WaitForFixedUpdate();
                    audit?.Sample(driver);
                }
                audit?.Verify();
            }
            Assert.That(driver.AutoComplete, Is.True,
                scenario + " did not terminate within the deterministic step budget.");
            Assert.That(driver.Records, Is.Not.Empty);
            var sphere = driver.physicalLab.targets.Single(t =>
                t.shape == GraspGeometryTarget.SurfaceShape.Sphere);
            foreach (var sample in driver.Records.Where(r =>
                         r.manipulation_counted && r.object_id == sphere.objectId))
                Assert.That(Vector3.Distance(sample.palm_world_position_m, sample.object_world_position_m),
                    Is.GreaterThanOrEqualTo(sphere.sphereRadiusM),
                    sample.phase + " counted a palm reference inside the sphere.");
        }

        static T[] All<T>() where T : Component =>
            Resources.FindObjectsOfTypeAll<T>()
                .Where(value => value != null && value.gameObject.scene.IsValid())
                .ToArray();
    }
}
#endif
