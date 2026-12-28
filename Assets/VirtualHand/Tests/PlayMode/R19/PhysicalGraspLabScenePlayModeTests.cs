#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests.R19
{
    public sealed class PhysicalGraspLabScenePlayModeTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const string TraceRelativePath =
            "evidence/R19/traces/LeftCubePlacement.ndjson";

        [Serializable]
        sealed class FinePinchGeometryRow
        {
            public string record_kind;
            public string phase;
            public string hand;
            public string finger;
            public int object_id;
            public long revision;
            public float signed_distance_m;
            public float minimum_skin_distance_m;
        }

        [UnityTest]
        public IEnumerator ProductionScene_FinePinchLiftsTranslatesAndReleases()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver, Is.Not.Null);
            driver.StopAutoDemo();
            driver.Initialize();
            const int objectId = 101;
            Rigidbody sphere = driver.physicalBodies.Single(
                value => value.objectId == objectId).body;
            var surface = (SphereCollider)driver.targets.Single(
                value => value.objectId == objectId).sceneCollider;
            var table = GameObject.Find("StaticTable").GetComponent<Collider>();
            var otherTargets = driver.targets.Where(value => value.objectId != objectId).ToArray();
            var contact = driver.contactDriver;
            var otherRenderers = otherTargets
                .SelectMany(value => value.GetComponentsInChildren<Renderer>(true))
                .Concat(driver.goalZones.Select(value => value.goalZone.GetComponent<Renderer>()))
                .Concat(contact.contactPointMarkers.Select(value => value.GetComponent<Renderer>()))
                .Concat(contact.contactNormalLines)
                .Concat(new[]
                {
                    driver.statusText.GetComponent<Renderer>(),
                    contact.statusText.GetComponent<Renderer>(),
                    GameObject.Find("DropCatcher").GetComponent<Renderer>(),
                }).ToArray();
            var visibleRenderers = new[] { surface.GetComponent<Renderer>(), table.GetComponent<Renderer>(),
                contact.handSamplers[(int)FingerContactHand.Left].skinRenderer };
            Camera camera = GameObject.Find("ExperimentCamera").GetComponent<Camera>();
            Assert.That(driver.experimentCamera, Is.SameAs(camera));
            string captureDir = Environment.GetEnvironmentVariable(
                "NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            driver.exportRelativePath = Path.Combine(
                captureDir ?? Application.temporaryCachePath, "FinePinch.ndjson");
            driver.SelectScenario((int)PhysicalGraspScenario.FinePinch);
            yield return null;
            Assert.That(otherRenderers.All(value => value.forceRenderingOff), Is.True);
            Assert.That(contact.handSamplers[(int)FingerContactHand.Right].skinRenderer.forceRenderingOff,
                Is.True);
            Assert.That(visibleRenderers.All(value => value.enabled && !value.forceRenderingOff), Is.True);
            Assert.That(otherTargets.All(value => value.sceneCollider.enabled &&
                value.sceneCollider.gameObject.activeInHierarchy), Is.True);
            driver.StartAutoDemo();
            Vector3 start = sphere.position;
            AssertBallInFinePinchFrame(camera, start);

            var contacts = new List<FingerContactEvent>();
            var transitions = new List<GraspTransition>();
            bool capturedGrip = false, capturedMove = false, capturedDrop = false;
            int rows = 0, dropCaptureStep = -1;
            for (int step = 0; step < 480 && !driver.AutoComplete; step++)
            {
                yield return new WaitForFixedUpdate();
                if (step == dropCaptureStep && sphere.position.y - start.y > 0.010f)
                {
                    CaptureScene(camera, captureDir, "03-drop.png");
                    capturedDrop = true;
                }
                if (rows == driver.Records.Count)
                    continue;

                rows = driver.Records.Count;
                contacts.AddRange(driver.contactDriver.LastContactEvents);
                transitions.AddRange(driver.contactDriver.LastGraspTransitions);

                var row = driver.Records.Skip(rows - driver.physicalBodies.Length)
                    .Single(value => value.object_id == objectId);
                Assert.That(sphere.useGravity, Is.True);
                Assert.That(surface.enabled && table.enabled &&
                    !Physics.GetIgnoreCollision(surface, table), Is.True);
                AssertBallInFinePinchFrame(camera, sphere.position);
                if (captureDir == null)
                    continue;

                if (!capturedGrip && row.phase == "precision_acquire" &&
                    row.constraint_active)
                {
                    CaptureScene(camera, captureDir, "01-pinch.png");
                    capturedGrip = true;
                }
                if (!capturedMove && row.phase == "fine_translation" &&
                    row.constraint_active && sphere.position.x - start.x > 0.080f)
                {
                    CaptureScene(camera, captureDir, "02-move.png");
                    capturedMove = true;
                }
                if (dropCaptureStep < 0 && row.phase == "precision_release" &&
                    !row.constraint_active && sphere.position.y - start.y > 0.010f)
                    dropCaptureStep = step + 3;
            }
            Assert.That(driver.AutoComplete, Is.True);

            var sphereContacts = contacts.Where(value => value.ObjectId == objectId).ToArray();
            var pinchFingers = new[] { FingerContactFinger.Thumb, FingerContactFinger.Index };
            Assert.That(sphereContacts.Where(value => value.Type == FingerContactEventType.Down)
                .Select(value => value.Finger), Is.EquivalentTo(pinchFingers));
            Assert.That(sphereContacts.Where(value => value.Type == FingerContactEventType.Up)
                .Select(value => value.Finger), Is.EquivalentTo(pinchFingers));
            Assert.That(sphereContacts.All(value => value.Hand == FingerContactHand.Left &&
                pinchFingers.Contains(value.Finger) && value.Type != FingerContactEventType.Cancel),
                Is.True, "Only the left thumb and index may contact the sphere.");
            var down = sphereContacts.Where(value => value.Type == FingerContactEventType.Down)
                .ToArray();
            Assert.That(Vector3.Dot(down[0].Normal, down[1].Normal), Is.LessThan(-0.45f),
                "The two contacts must oppose each other.");

            var ownership = transitions.Where(value => value.ObjectId == objectId).ToArray();
            Assert.That(ownership.Select(value => value.Type), Is.EqualTo(new[]
                { GraspTransitionType.GraspAcquired, GraspTransitionType.GraspReleased }));
            Assert.That(ownership[0].HasOwner && ownership[0].OwnerHand == FingerContactHand.Left &&
                ownership[0].Mode == GraspMode.Pinch && !ownership[1].HasOwner, Is.True);
            Assert.That(ownership[0].ParticipatingFingers, Is.EquivalentTo(pinchFingers));

            var held = driver.executor.Records.Where(value => value.object_id == objectId &&
                value.event_type == "physics_step").ToArray();
            Assert.That(held.Length, Is.GreaterThan(20));
            Assert.That(held.All(value => value.accepted && value.hand == "Left" &&
                value.grasp_mode == nameof(GraspMode.Pinch)), Is.True);
            Assert.That(driver.executor.Records.Count(value => value.object_id == objectId &&
                value.command_type == "Release" && value.accepted &&
                value.terminal == nameof(PhysicalGraspTerminal.Released)), Is.EqualTo(1));

            var samples = driver.Records.Where(value => value.object_id == objectId).ToArray();
            var travel = samples.Where(value => value.phase == "fine_translation").ToArray();
            var geometry = driver.BuildContactNdjson()
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(JsonUtility.FromJson<FinePinchGeometryRow>)
                .Where(value => value.record_kind == "geometry" && value.hand == "left" &&
                    value.object_id == objectId).ToArray();
            Assert.That(geometry.Min(value => value.minimum_skin_distance_m), Is.GreaterThanOrEqualTo(-0.0009f));
            var carryingGeometry = geometry
                .Where(value =>
                    (value.phase == "precision_lift" || value.phase == "fine_translation") &&
                    (value.finger == "thumb" || value.finger == "index"))
                .GroupBy(value => value.revision).ToArray();
            Assert.That(carryingGeometry.Length, Is.EqualTo(samples.Count(value =>
                value.phase == "precision_lift" || value.phase == "fine_translation")));
            Assert.That(carryingGeometry.All(group => group.Count() == 2 &&
                group.All(value => value.object_id == objectId &&
                    value.signed_distance_m <= 0.0018f)), Is.True,
                "Both pads must remain in contact throughout lift and travel.");
            Assert.That(travel, Is.Not.Empty);
            Assert.That(travel.All(value => value.has_owner && value.constraint_active &&
                value.owner_hand == "Left" && value.grasp_mode == nameof(GraspMode.Pinch) &&
                value.body_position_world_m.y - start.y > 0.035f), Is.True);
            Assert.That(travel.Last().body_position_world_m.x - start.x, Is.GreaterThan(0.080f));
            Assert.That(samples.Any(value => value.phase == "precision_release" &&
                !value.has_owner && !value.constraint_active &&
                value.body_position_world_m.y - start.y > 0.010f), Is.True,
                "The released sphere should start falling above the table.");
            Assert.That(driver.contactDriver.host.TryGetGraspOwner(objectId, out _), Is.False);
            Assert.That(driver.executor.TryGetBinding(objectId, out _), Is.False);
            Assert.That(sphere.position.y - surface.bounds.extents.y,
                Is.EqualTo(table.bounds.max.y).Within(0.002f));
            Assert.That(sphere.velocity.magnitude, Is.LessThan(0.03f));
            Assert.That(otherRenderers.All(value => value.forceRenderingOff), Is.True);
            if (captureDir != null)
            {
                CaptureScene(camera, captureDir, "04-settled.png");
                Assert.That(capturedGrip && capturedMove && capturedDrop, Is.True,
                    "The evidence should include contact, transport, and release above the table.");
            }

        }

        [UnityTest]
        public IEnumerator ProductionScene_FramesPresetParticipantsAndTogglesDiagnostics()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver.SelectedScenario, Is.EqualTo(PhysicalGraspScenario.FinePinch));
            string captureDir = Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            Camera camera = driver.experimentCamera;
            var left = driver.contactDriver.handSamplers[(int)FingerContactHand.Left];
            var right = driver.contactDriver.handSamplers[(int)FingerContactHand.Right];
            var presets = new[]
            {
                (PhysicalGraspScenario.LeftCubePlacement, new[] {202}, true, false, "carry_to_goal"),
                (PhysicalGraspScenario.RightSphereRotation, new[] {101}, false, true, "rotate_about_y"),
                (PhysicalGraspScenario.CylinderTransport, new[] {303}, true, false, "transport_z"),
                (PhysicalGraspScenario.LeftToRightHandover, new[] {101}, true, true, "receiver_contact"),
                (PhysicalGraspScenario.RightToLeftHandover, new[] {303}, true, true, "receiver_contact"),
                (PhysicalGraspScenario.IndependentObjects, new[] {101, 202}, true, true, "independent_motion"),
                (PhysicalGraspScenario.TrackingLossRecovery, new[] {202}, true, false, "recovered_transport"),
                (PhysicalGraspScenario.StaleDuplicateProtection, new[] {101}, true, false, "fresh_epoch_hold"),
                (PhysicalGraspScenario.ReleasedObjectIndependence, new[] {303}, true, false, "move_before_release"),
                (PhysicalGraspScenario.InsufficientContactRefusal, new[] {101}, true, false, "single_index_attempts_power"),
                (PhysicalGraspScenario.MassFrictionComparison, new[] {202}, true, false, "high_profile_motion"),
            };
            var failures = new List<string>();
            foreach (var (scenario, objects, showLeft, showRight, phase) in presets)
            {
                driver.SelectScenario((int)scenario);
                driver.StartAutoDemo();
                for (int step = 0; step < 420 && !driver.Records.Any(row => row.phase == phase); step++)
                    yield return new WaitForFixedUpdate();
                driver.StopAutoDemo();
                yield return null;
                if (!driver.Records.Any(row => row.phase == phase))
                    failures.Add(scenario + " could not reach " + phase);
                if (left.skinRenderer.forceRenderingOff == showLeft ||
                    right.skinRenderer.forceRenderingOff == showRight)
                    failures.Add(scenario + " showed the wrong hands");
                foreach (var target in driver.targets)
                {
                    bool visible = objects.Contains(target.objectId);
                    if (!target.sceneCollider.enabled ||
                        target.GetComponentsInChildren<Renderer>(true).Any(renderer =>
                            renderer.enabled && renderer.forceRenderingOff == visible))
                        failures.Add(scenario + " did not preserve the presentation-only state for " + target.objectId);
                    if (visible && !PointInFrame(camera, target.sceneCollider.bounds.center))
                        failures.Add(scenario + " cropped object " + target.objectId);
                }

                bool handover = phase == "receiver_contact";
                if (handover && (!PointInFrame(camera, left.PalmReference.position) ||
                                 !PointInFrame(camera, right.PalmReference.position)))
                    failures.Add(scenario + " cropped one of the hands during the exchange");

                if (driver.goalZones.Any(goal => !goal.goalZone.GetComponent<Renderer>().forceRenderingOff) ||
                    driver.contactDriver.contactNormalLines.Any(line => !line.forceRenderingOff))
                    failures.Add(scenario + " showed diagnostics by default");
                CaptureScene(camera, captureDir, scenario + ".png");

                if (scenario == PhysicalGraspScenario.LeftCubePlacement)
                {
                    driver.ShowDiagnostics = true;
                    yield return null;
                    var goal = driver.goalZones.Single(binding => binding.objectId == 202).goalZone;
                    Assert.That(goal.GetComponent<Renderer>().forceRenderingOff, Is.False);
                    Assert.That(driver.contactDriver.contactNormalLines.Take(5)
                        .All(line => !line.forceRenderingOff), Is.True);
                    Assert.That(driver.statusText.GetComponent<Renderer>().forceRenderingOff, Is.True);
                    Assert.That(driver.contactDriver.statusText.GetComponent<Renderer>().forceRenderingOff, Is.True);
                    CaptureScene(camera, captureDir, "LeftCubePlacement-Diagnostics.png");
                    driver.ShowDiagnostics = false;
                    yield return null;
                    Assert.That(goal.GetComponent<Renderer>().forceRenderingOff, Is.True);
                }
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        static bool PointInFrame(Camera camera, Vector3 world)
        {
            Vector3 point = camera.WorldToViewportPoint(world);
            return point.z > camera.nearClipPlane && point.x > 0.02f && point.x < 0.98f &&
                   point.y > 0.02f && point.y < 0.98f;
        }

        static void AssertBallInFinePinchFrame(Camera camera, Vector3 center)
        {
            Vector3 viewport = camera.WorldToViewportPoint(center);
            Assert.That(viewport.z, Is.GreaterThan(camera.nearClipPlane + 0.02f));
            Assert.That(viewport.x, Is.InRange(0.29f, 0.71f));
            Assert.That(viewport.y, Is.InRange(0.26f, 0.74f));
        }

        [UnityTest]
        public IEnumerator ProductionScene_DesktopHandoverShowsSingleTransfer()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            driver.SelectScenario((int)PhysicalGraspScenario.LeftToRightHandover);
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            driver.exportRelativePath = Path.Combine(directory ?? Application.temporaryCachePath,
                "handover.ndjson");
            const int id = 101;
            var target = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>()
                .Single(value => value.objectId == id);
            var sphere = target.GetComponent<Rigidbody>();
            yield return null;
            CaptureScene(driver.experimentCamera, directory, "handover-00-open.png");
            var stages = new[] { "left_acquire", "receiver_failure_single_tip", "receiver_contact",
                "left_releases", "right_transports", "right_releases" };
            float minimumCheckpointClearance = float.PositiveInfinity;
            for (int i = 0; i < stages.Length; i++)
            {
                driver.StepPresetPhase();
                for (int step = 0; step < 170 && driver.PresetPhaseRunning; step++)
                    yield return new WaitForFixedUpdate();
                Assert.That(driver.PresetPhaseRunning, Is.False, stages[i]);
                yield return new WaitForFixedUpdate();
                CaptureScene(driver.experimentCamera, directory, "handover-" + (i + 1) + "-" + stages[i] + ".png");
                foreach (var skin in driver.contactDriver.handSamplers)
                {
                    if (!skin.TryReadBakedSkin(out var vertices, out var fingers))
                        continue;
                    if (!string.IsNullOrEmpty(directory) && (i == 1 || i == 2))
                    {
                        using var raw = new BinaryWriter(File.Open(Path.Combine(directory, "phase-" + i +
                            "-" + skin.hand + ".bin"), FileMode.Create));
                        raw.Write(vertices.Count);
                        foreach (var vertex in vertices)
                        {
                            Vector3 point = vertex - sphere.position;
                            raw.Write(point.x);
                            raw.Write(point.y);
                            raw.Write(point.z);
                        }
                        int[] triangles = skin.skinRenderer.sharedMesh.triangles;
                        raw.Write(triangles.Length);
                        foreach (int index in triangles) raw.Write(index);
                    }
                    float minimum = float.PositiveInfinity, pads = float.PositiveInfinity;
                    int inside = 0;
                    for (int j = 0; j < vertices.Count; j++)
                    {
                        float s = Vector3.Distance(vertices[j], sphere.position) - target.sphereRadiusM;
                        if (fingers[j] < 0 || fingers[j] > 1) minimum = Mathf.Min(minimum, s);
                        else pads = Mathf.Min(pads, s);
                        if (s < -0.002f) inside++;
                    }
                    Debug.Log("HANDOVER " + stages[i] + " " + skin.hand + " minimum nonpad " +
                        minimum.ToString("F4") + " pad " + pads.ToString("F4") + " inside " + inside);
                    minimumCheckpointClearance = Mathf.Min(minimumCheckpointClearance, minimum, pads);
                }
            }
            var rows = driver.Records.Where(value => value.object_id == id).ToArray();
            Assert.That(rows.First(value => value.phase == stages[0]).body_position_world_m.y,
                Is.EqualTo(target.sphereRadiusM).Within(0.002f));
            var owners = new[] { "Left", "Left", "Left", "Right", "Right", "" };
            for (int i = 0; i < stages.Length; i++)
                Assert.That(rows.Last(value => value.phase == stages[i]).owner_hand,
                    Is.EqualTo(owners[i]), stages[i]);
            Assert.That(driver.contactDriver.Records.Count(value =>
                value.ObjectId == id && value.GraspTransition == "HandoverCompleted"), Is.EqualTo(1));
            Assert.That(driver.contactDriver.Records.Where(value =>
                value.RecordKind == "geometry" && value.ObjectId == id &&
                value.HasSourceObservation).Min(value => value.MinimumSkinDistanceM),
                Is.GreaterThanOrEqualTo(-0.0009f));
            Assert.That(minimumCheckpointClearance, Is.GreaterThanOrEqualTo(-0.0009f));
        }

        [UnityTest]
        public IEnumerator ProductionScene_ManualFingerCurlStopsAtTheBallSurface()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver.StartManualMode(), Is.True);
            yield return new WaitForSeconds(1.10f);
            var side = SeatedHandSide.Left;
            var host = driver.contactDriver.ActiveGraspHost;
            var hand = host.GetHand(side);
            var sampler = hand.GetComponent<ElenaSkinContactSampler>();
            var ball = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>()
                .Single(value => value.objectId == 404);
            yield return AlignDeskHand(driver, side, ball.objectId);
            // Push the requested thumb patch past the facing sphere surface.
            Assert.That(driver.TryNudgeManualWrist(side, Vector3.forward * 0.005f), Is.True);
            yield return new WaitForSeconds(0.35f);
            float[] target = ManualPinchPose.Build(hand);
            for (int channel = 4; channel <= 6; channel++)
                target[channel] *= 0.55f;

            Assert.That(driver.ManualArms.TrySetHandControls(side, target), Is.True);
            yield return new WaitForSeconds(0.75f);
            Assert.That(target.Zip(hand.LastControls, (requested, actual) => Mathf.Abs(requested - actual)).Max(),
                Is.GreaterThan(0.02f), "The requested close at this wrist pose would enter the sphere.");
            Assert.That(sampler.MeasurePropClearance(new[] { ball }, Matrix4x4.identity),
                Is.GreaterThanOrEqualTo(-0.0006f));
            Assert.That(host.TryGetGraspOwner(ball.objectId, out _), Is.False);
            Assert.That(driver.TryGetManualGraspFeedback(ball.objectId, out var feedback), Is.True);
            Assert.That(feedback.State, Is.EqualTo(ManualGraspState.Unheld));
            yield return RecordBlockedDeskFrames(driver, "blue-finger");
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            CaptureScene(driver.experimentCamera, directory, "manual-curl-limited.png");

            var arms = driver.ManualArms;
            Assert.That(sampler.TryReadBakedSkin(out var vertices, out var digits), Is.True);
            Vector3 thumbSkin = Enumerable.Range(0, vertices.Count)
                .Where(i => digits[i] == (int)FingerContactFinger.Thumb)
                .Select(i => vertices[i])
                .OrderBy(point => (point - ball.transform.position).sqrMagnitude).First();
            Transform wrist = arms.bodyController.leftWrist;
            Vector3 throughBall = wrist.position + ball.transform.position - thumbSkin;
            Assert.That(SetDeskWrist(arms, side, throughBall, wrist.rotation), Is.True);
            yield return new WaitForSeconds(1.35f);
            Assert.That(Vector3.Distance(wrist.position, throughBall), Is.GreaterThan(0.004f));
            Assert.That(sampler.MeasurePropClearance(new[] { ball }, Matrix4x4.identity),
                Is.InRange(-0.0006f, 0.003f));
            Assert.That(host.TryGetGraspOwner(ball.objectId, out _), Is.False);
            CaptureScene(driver.experimentCamera, directory, "manual-wrist-limited.png");
        }

        [UnityTest]
        public IEnumerator ProductionScene_ManualBlueSphere() =>
            CheckManualDeskProp(404, "blue", Vector3.one * 0.030f, SeatedHandSide.Left,
                ManualGripPose.Pinch, GraspMode.Pinch);

        [UnityTest]
        public IEnumerator ProductionScene_ManualLargeYellowSphereBlocksWrist()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver.StartManualMode(), Is.True);
            driver.ManualSideView = true;
            yield return new WaitForSeconds(1.10f);
            Assert.That(driver.ManualContactReady, Is.True);
            const SeatedHandSide side = SeatedHandSide.Right;
            var host = driver.contactDriver.ActiveGraspHost;
            GraspGeometryTarget sphere = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>()
                .Single(value => value.objectId == 405);
            Bounds table = GameObject.Find("StaticTable").GetComponent<BoxCollider>().bounds;
            AssertDeskPropSize(sphere, Vector3.one * 0.144f, table);
            var sampler = host.GetHand(side).GetComponent<ElenaSkinContactSampler>();
            var wrist = driver.ManualArms.bodyController.rightWrist;
            Vector3 initialWrist = wrist.position;
            Vector3 initialBall = sphere.transform.position;
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            CaptureScene(driver.experimentCamera, directory, "large-desk-open.png");
            var sphereOnly = new[] { sphere };
            float clearance = float.PositiveInfinity;
            for (int step = 0; step < 14; step++)
            {
                Assert.That(driver.TryNudgeManualWrist(side, Vector3.forward * 0.02f), Is.True,
                    driver.ManualArms.LastAdmissionError);
                yield return new WaitForSeconds(0.34f);
                clearance = sampler.MeasurePropClearance(sphereOnly, Matrix4x4.identity);
                if (clearance <= 0.0012f)
                    break;
            }
            Assert.That(wrist.position.z - initialWrist.z, Is.GreaterThan(0.015f));
            Assert.That(clearance, Is.InRange(-0.0005f, 0.0012f));
            Vector3 touchWrist = wrist.position;
            Assert.That(driver.TryNudgeManualWrist(side, Vector3.forward * 0.02f), Is.True);
            yield return new WaitForSeconds(0.50f);
            yield return RecordBlockedDeskFrames(driver, "yellow-wrist");
            CaptureScene(driver.experimentCamera, directory, "yellow-surface-stop.png");
            ExportDeskEvidence(driver, directory, "yellow-surface-stop");
            Assert.That(wrist.position.z - touchWrist.z, Is.LessThan(0.003f));
            Assert.That(sampler.MeasurePropClearance(sphereOnly, Matrix4x4.identity),
                Is.GreaterThanOrEqualTo(-0.0005f));
            Assert.That(Vector3.Distance(initialBall, sphere.transform.position), Is.LessThan(0.001f));
            Assert.That(host.TryGetGraspOwner(sphere.objectId, out _), Is.False);

            // The same requested wrist motion must become possible when the
            // obstruction moves. Keep the input and collision guard active.
            Rigidbody obstruction = sphere.GetComponent<Rigidbody>();
            obstruction.position += Vector3.forward * 0.15f;
            obstruction.WakeUp();
            yield return new WaitForSeconds(0.50f);
            Assert.That(wrist.position.z - touchWrist.z, Is.GreaterThan(0.005f));
            Assert.That(host.TryGetGraspOwner(sphere.objectId, out _), Is.False);
            CaptureScene(driver.experimentCamera, directory, "yellow-moved-wrist-resumes.png");
        }

        static IEnumerator RecordBlockedDeskFrames(PhysicalGraspLabDriver driver, string name)
        {
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_GRASP_FRAME_EVIDENCE_DIR");
            if (string.IsNullOrEmpty(directory))
                yield break;

            var host = driver.contactDriver.ActiveGraspHost;
            var left = host.GetHand(SeatedHandSide.Left).GetComponent<ElenaSkinContactSampler>();
            var right = host.GetHand(SeatedHandSide.Right).GetComponent<ElenaSkinContactSampler>();
            const int frameCount = 24;
            var frames = new string[frameCount + 1];
            frames[0] = "frame,wall_ms,fixed_steps,mesh_bakes";
            float previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            try
            {
                // Batch mode can otherwise advance multiple physics steps
                // per slow frame and none per fast frame.
                yield return null;
                yield return null;
                for (int frame = 0; frame < frameCount; frame++)
                {
                    double fixedTime = Time.fixedTimeAsDouble;
                    int bakes = left.BakedSnapshotCount + right.BakedSnapshotCount;
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    yield return null;
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000d /
                        System.Diagnostics.Stopwatch.Frequency;
                    int fixedSteps = (int)Math.Round((Time.fixedTimeAsDouble - fixedTime) / Time.fixedDeltaTime);
                    Assert.That(fixedSteps, Is.EqualTo(1), name + " frame " + (frame + 1));
                    frames[frame + 1] = FormattableString.Invariant(
                        $"{frame + 1},{ms:F4},{fixedSteps},{left.BakedSnapshotCount + right.BakedSnapshotCount - bakes}");
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
            }

            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, name + "-frames.csv"), frames);
        }

        [UnityTest]
        public IEnumerator ProductionScene_ManualCuboid() =>
            CheckManualDeskProp(406, "cuboid-pinch", new Vector3(0.225f, 0.042f, 0.039f), SeatedHandSide.Left,
                ManualGripPose.Pinch, GraspMode.Pinch);

        [UnityTest]
        public IEnumerator ProductionScene_ManualCuboidTripod() =>
            CheckManualDeskProp(406, "cuboid-tripod", new Vector3(0.225f, 0.042f, 0.039f), SeatedHandSide.Left,
                ManualGripPose.Tripod, GraspMode.Tripod);

        [UnityTest]
        public IEnumerator ProductionScene_ManualLargerCylinder() =>
            CheckManualDeskProp(407, "cylinder", new Vector3(0.080f, 0.1375f, 0.080f), SeatedHandSide.Right,
                ManualGripPose.Wrap, GraspMode.Power);

        [UnityTest] public IEnumerator MirrorSphereRight() =>
            CheckManualDeskProp(404,"right-blue",Vector3.one*.030f,SeatedHandSide.Right,ManualGripPose.Pinch,GraspMode.Pinch,true);
        [UnityTest] public IEnumerator MirrorCuboidRight() =>
            CheckManualDeskProp(406,"right-block",new Vector3(.225f,.042f,.039f),SeatedHandSide.Right,ManualGripPose.Pinch,GraspMode.Pinch,true);
        [UnityTest] public IEnumerator MirrorCylinderLeft() =>
            CheckManualDeskProp(407,"left-cylinder",new Vector3(.08f,.1375f,.08f),SeatedHandSide.Left,ManualGripPose.Wrap,GraspMode.Power,true);

        [Test]
        public void TransferEvidenceRequiresContinuousSupportAndOwnership()
        {
            var proof=new DeskTransferEvidence();
            const ManualGraspState lift=ManualGraspState.Lifted;
            const ManualGraspState split=ManualGraspState.Separating;
            bool Giver(int step) => proof.Observe(step,404,lift,true,false,.02f,true,true);
            bool Receiver(int step,int id=404,bool supported=true) =>
                proof.Observe(step,id,lift,false,true,.02f,false,supported);
            bool Open(int step,float gap=.02f) => proof.Observe(step,404,split,true,false,gap,false,true);
            Assert.False(Giver(1));
            Assert.False(Open(2));
            Assert.False(Receiver(3));
            Assert.False(Receiver(4));
            Assert.True(Receiver(5));
            Assert.False(Receiver(6));
            foreach (string cause in new[]{"no_overlap","changed","gap","missing","twice","low","invalid","lost"})
            {
                proof=default;
                if (cause!="no_overlap") Assert.False(Giver(1));
                Assert.False(Open(2,cause=="low"?.004f:cause=="invalid"?float.NaN:.02f));
                if (cause=="twice") Assert.False(Open(3));
                else if (cause=="lost") Assert.False(proof.Observe(3,404,lift,false,false,.02f,false,true));
                else if (cause!="gap") Assert.False(Receiver(3,cause=="changed"?406:404,cause!="missing"));
                for(int i=4;i<9;i++) Assert.False(Receiver(i),cause);
            }
        }

        [Test]
        public void DeskPlacementRejectsSpinAndMovingEdges()
        {
            Vector3 v = new Vector3(.025f, 0f, 0f);
            Bounds bounds = new Bounds(Vector3.zero, new Vector3(.08f, .14f, .08f));
            bool Slow(Vector3 linear, Vector3 spin) =>
                ManualGraspFeedback.WithinPlacementSpeed(bounds, Vector3.zero, linear, spin);
            Assert.True(Slow(v, Vector3.zero));
            Assert.True(Slow(.04f * Vector3.forward, Vector3.zero));
            Assert.False(Slow(.041f * Vector3.forward, Vector3.zero));
            Assert.False(Slow(Vector3.zero, 2f * Vector3.up), "spinning in place");
            Assert.True(Slow(Vector3.zero, .3f * Vector3.forward));
            Assert.False(Slow(v, .3f * Vector3.forward), "translation plus rotation");
            Assert.False(Slow(v, Vector3.up * float.NaN));
            Vector3 axis = new Vector3(-.312f, 0, .134f).normalized;
            Assert.True(ManualGraspFeedback.WithinCylinderSpeed(
                new Vector3(-.0054f, .0004f, -.0126f), axis * .34f, axis, .04f, .06875f));
            Assert.False(ManualGraspFeedback.WithinCylinderSpeed(
                Vector3.zero, Vector3.up, axis, .04f, .06875f));
            Assert.False(ManualGraspFeedback.WithinPlacementSpeed(
                bounds, .04f * Vector3.up, Vector3.zero, .4f * Vector3.forward));
        }

        [UnityTest] public IEnumerator DeskExchangeBallFromLeft() => Exchange(404,SeatedHandSide.Left);
        [UnityTest] public IEnumerator DeskExchangeBallFromRight() => Exchange(404,SeatedHandSide.Right);
        [UnityTest] public IEnumerator DeskExchangeBoxFromLeft() => Exchange(406,SeatedHandSide.Left);
        [UnityTest] public IEnumerator DeskExchangeBoxFromRight() => Exchange(406,SeatedHandSide.Right);
        [UnityTest] public IEnumerator DeskExchangeCylinderFromLeft() => Exchange(407,SeatedHandSide.Left);
        [UnityTest] public IEnumerator DeskExchangeCylinderFromRight() => Exchange(407,SeatedHandSide.Right);

        [UnityTest] public IEnumerator EndGripWorkspace()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.True(lab.StartTransferDesk(3,SeatedHandSide.Left));
            yield return new WaitForSeconds(1);
            var side=SeatedHandSide.Right;
            var wrist=lab.ManualWrist(side);
            var initial=wrist.rotation;
            var start=wrist.position;
            var offset=new Vector3(.076106f,.104639f,.093561f);
            bool Try(Vector3 p,Quaternion q)=>lab.ManualArms.TrySetWristTargetWorld(side,p,q,
                UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out _);
            int count=0;
            for(int tilt=-30;tilt<=30;tilt+=10)
            for(int angle=-180;angle<180;angle+=10)
            {
                var q=Quaternion.AngleAxis(angle,Vector3.up)*Quaternion.AngleAxis(180+tilt,Vector3.forward)*initial;
                var p=new Vector3(.008f,.189f,-.188f)-q*offset;
                if(p.x<.03f || p.z>-.135f || p.y<.058f || !Try(p,q)) continue;
                count++;
                Debug.Log($"End grip {tilt} yaw {angle} p {p.ToString("F4")}");
                Try(start,initial);
            }
            Assert.Greater(count,0,"No admissible wrist pose below cylinder");
        }

        static IEnumerator ApproachReceiver(PhysicalGraspLabDriver lab,SeatedHandSide take,Vector3 point,int id,ManualGripPose grip)
        {
            var w=lab.ManualWrist(take);
            var start=w.position;
            var initial=w.rotation;
            float sign=take==SeatedHandSide.Right?1:-1;
            var centre=id==404?new Vector3(.043878f*sign,.162566f,.057100f):
                new Vector3(.076106f*sign,.104639f,.093561f);
            bool Send(Vector3 p,Quaternion q) => lab.ManualArms.TrySetWristTargetWorld(take,p,q,
                UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out _);
            var final=(id==404?Quaternion.Euler(54,-19*sign,-77*sign):
                Quaternion.Euler(0,-90*sign,180))*initial;
            if(id==407)
            {
                var prop=lab.ManualTargets.Single(x=>x.objectId==id);
                final=Quaternion.FromToRotation(Vector3.up,prop.transform.up)*final;
            }
            var target=point-final*centre;
            Assert.True(id==404?lab.TryNarrowPinch(take):lab.TrySetManualGripPose(take,id,grip,true));
            yield return new WaitForSeconds(.7f);
            Debug.Log($"Stage {id} wrist {w.position}");
            yield return new WaitForSeconds(.4f);
            // Let the same speed-limited joint solver perform admission and
            // swept collision checks along the path, as for a UI target.
            Debug.Log($"Request {id} {target.ToString("F4")} {point.ToString("F4")}");
            Assert.True(Send(target,final),lab.ManualArms.LastAdmissionError);
            var arms=lab.ManualArms;
            var goal=take==SeatedHandSide.Right?arms.rightTarget:arms.leftTarget;
            var ready=goal.With(1,6).With(2,0).With(4,85).With(5,15).With(6,0);
            if(id==407) ready=ready.With(1,34).With(3,goal.Get(3)+30);
            Assert.True(arms.TrySetJointAngles(take,ready,out _,out _));
            yield return new WaitForSeconds(1);
            var turn=ready.With(4,goal.Get(4)).With(5,goal.Get(5)).With(6,goal.Get(6));
            Assert.True(arms.TrySetJointAngles(take,turn,out _,out _));
            yield return new WaitForSeconds(id==407?4.6f:2.6f);
            Debug.Log($"Turn {id} pronation {(take==SeatedHandSide.Right?arms.RightCurrent:arms.LeftCurrent).Get(4)} {w.position.ToString("F4")} {arms.IsGraspTableLimited(take)} {arms.CollisionMotionLimited}");
            if(id==407)
            {
                // Pass below the end face before rising into a wrap. Moving
                // horizontally at final height would sweep through the solid cap.
                var under=goal.With(3,goal.Get(3)-5f);
                Assert.True(arms.TrySetJointAngles(take,under.With(1,23),out _,out _));
                yield return new WaitForSeconds(1.8f);
                Assert.True(arms.TrySetJointAngles(take,under,out _,out _));
                yield return new WaitForSeconds(4f);
                Debug.Log($"Under {id} {w.position.ToString("F4")} table {arms.IsGraspTableLimited(take)}");
            }
            Assert.True(arms.TrySetJointAngles(take,goal,out _,out _));
            for(int frame=0;frame<25 && Vector3.Distance(w.position,target)>.0004f;frame++)
            {
                yield return new WaitForSeconds(.18f);
            }
            Debug.Log("wanted "+JsonUtility.ToJson(goal));
            Debug.Log($"Table {lab.ManualArms.IsGraspTableLimited(take)} Receiver {id} {take} start {start} target {target} actual {w.position} angle {Quaternion.Angle(final,w.rotation)}");
            if(Vector3.Distance(w.position,target)>=.001f)
            {
                Debug.Log($"Receiver blocked opposite={lab.ManualSampler(take).OppositeClearance(Matrix4x4.identity)*1000:F4} mm");
                lab.GetComponent<HoiRecorder>().Capture("blocked");
            }
            Assert.Less(Vector3.Distance(w.position,target),.001f,"opposing wrist did not arrive");
        }

        [UnityTest] public IEnumerator DeskExchangeNearIndexLimit() =>
            Exchange(404,SeatedHandSide.Left,new Vector3(-.0152f,.0961f,-.1811f));

        [UnityTest] public IEnumerator DeskExchangeLowIndexApproach() =>
            Exchange(404,SeatedHandSide.Left,new Vector3(-.0151f,.0959f,-.1812f));

        [UnityTest] public IEnumerator DeskExchangeEarlierBoxOpening() =>
            Exchange(406,SeatedHandSide.Left,openAfter:.40f);

        [UnityTest] public IEnumerator CylinderPalmEarlyWithdrawal() =>
            Exchange(407,SeatedHandSide.Left,withdrawTick:6);

        // A zero Joint.currentForce is also reported on loaded drives.
        // Check configured authority after the solve, including sleeping bodies.
        static bool CheckSeparatedDrive(PhysicalGraspLabDriver desk,Rigidbody body,int id)
        {
            if(!desk.executor.TryGetBinding(id,out var binding) || !binding.Valid ||
               !desk.contactDriver.TryGetManualGraspProximity(binding.OwnerHand,id,out var contact) ||
               contact.SupportMask!=0 || contact.MinimumSkinDistanceM<=.001f) return false;
            var drive=binding.Joint;
            Assert.True(desk.TryGetManualGraspFeedback(id,out var state) && state.State==ManualGraspState.Separating);
            Debug.Log($"Separated drive id={id} step={desk.ManualStep} owner={binding.OwnerHand} gap={1000*contact.MinimumSkinDistanceM:F4} mm sleeping={body.IsSleeping()} vy={body.velocity.y:F5} spring={drive.yDrive.positionSpring}");
            foreach(var axis in new[]{drive.xDrive,drive.yDrive,drive.zDrive,drive.slerpDrive})
            {
                Assert.Zero(axis.positionSpring,"Separated hand still has a spring");
                Assert.Zero(axis.positionDamper,"Separated hand still has damping");
            }
            return true;
        }

        [UnityTest] public IEnumerator WristLiftNearHandover()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var desk=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.True(desk.StartTransferDesk(0,SeatedHandSide.Left));
            yield return new WaitForSeconds(1.1f);
            var arms=desk.ManualArms;
            foreach(var side in new[]{SeatedHandSide.Left,SeatedHandSide.Right})
            {
                Assert.True(arms.bodyController.TryGetUpperLimbGeometry(side,out var geo));
                var joints=side==SeatedHandSide.Left?
                    new UpperLimbJointAngles{shoulderFlexionDeg=28.026287f,shoulderAbductionDeg=-1.483215f,shoulderRotationDeg=12.379271f,elbowFlexionDeg=89.084129f,forearmPronationDeg=71.44257f,wristFlexionDeg=3.807894f,wristDeviationDeg=14.5776f}:
                    new UpperLimbJointAngles{shoulderFlexionDeg=27.997524f,shoulderAbductionDeg=-1.39338f,shoulderRotationDeg=12.262518f,elbowFlexionDeg=89.140884f,forearmPronationDeg=71.55289f,wristFlexionDeg=3.92365f,wristDeviationDeg=14.378846f};
                Assert.True(UpperLimbKinematics.TryForward(geo,joints,arms.romProfile,out var pose,out _));
                var result=UpperLimbKinematics.SolveInverse(geo,arms.romProfile,joints,
                    pose.wristPositionBodyM+Vector3.up*.02f,pose.wristRotationBody,arms.ikOptions);
                Debug.Log($"Wrist edge {side} mm={result.positionResidualM*1000:F5} deg={result.orientationResidualDeg:F4} n={result.iterations}");
                Assert.True(result.IsValid);
                Assert.That(result.positionResidualM,Is.LessThanOrEqualTo(.0003f));
                Assert.That(result.orientationResidualDeg,Is.LessThanOrEqualTo(5f));
            }
        }

        [UnityTest] public IEnumerator ReleaseDuringWristLift() => LiftAndOpen(true);
        [UnityTest] public IEnumerator ReleaseAfterWristLift() => LiftAndOpen(false);

        static IEnumerator LiftAndOpen(bool moving)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var desk=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            const int id=404;
            const SeatedHandSide side=SeatedHandSide.Left;
            Assert.True(desk.StartTransferDesk(0,side));
            yield return new WaitForSeconds(1.1f);
            Assert.True(desk.TrySetManualGripPose(side,id,null));
            yield return AlignDeskHand(desk,side,id,ManualGripPose.Pinch);
            Assert.True(desk.TrySetManualGripPose(side,id,ManualGripPose.Pinch));
            yield return new WaitForSeconds(.65f);
            var body=desk.ManualTargets.Single(x=>x.objectId==id).GetComponent<Rigidbody>();
            var host=desk.contactDriver.ActiveGraspHost;
            Assert.True(host.TryGetGraspOwner(id,out var owner) && owner==FingerContactHand.Left);
            yield return MoveDeskHand(desk,side,Vector3.up);
            if(moving)
            {
                Assert.True(desk.TryNudgeManualWrist(side,Vector3.up*.020f),desk.ManualArms.LastAdmissionError);
                for(int k=0;k<4;k++) yield return new WaitForFixedUpdate();
                Assert.Greater(body.velocity.y,.005f);
            }
            Assert.True(host.TryGetGraspOwner(id,out owner) && owner==FingerContactHand.Left);
            Assert.Greater(body.GetComponent<ConfigurableJoint>().yDrive.positionSpring,0);
            bool separated=false;
            Assert.True(desk.TrySetManualGripPose(side,id,null));
            for(int k=0;k<12;k++)
            {
                yield return new WaitForFixedUpdate();
                if(CheckSeparatedDrive(desk,body,id))
                {
                    separated=true;
                    if(!moving) Assert.Less(body.velocity.y,-.1f,"Gravity should act in the first clear step");
                }
            }
            Debug.Log($"Air gap observed moving={moving} separated={separated}");
            if(!moving) Assert.True(separated,"Expected the stationary debounce edge");
            Assert.False(host.TryGetGraspOwner(id,out _));
            Assert.AreEqual(0,desk.executor.ActiveBindingCount);
        }

        static IEnumerator Exchange(int id,SeatedHandSide giver,Vector3? observedPoint=null,int withdrawTick=18,float openAfter=.6f)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var desk=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.True(desk.StartTransferDesk(id-404,giver));
            yield return new WaitForSeconds(1.1f);
            var take=giver==SeatedHandSide.Left?SeatedHandSide.Right:SeatedHandSide.Left;
            var grip=id==407?ManualGripPose.Wrap:ManualGripPose.Pinch;
            var host=desk.contactDriver.ActiveGraspHost;
            var original=giver==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right;
            string dir=Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            string name="exchange-"+id+"-"+giver+(observedPoint.HasValue?"-boundary":"");
            if(withdrawTick!=18 || openAfter<.6f) name+="-early";
            if(observedPoint.HasValue && observedPoint.Value.y<.096f) name+="-low";
            var item=desk.ManualTargets.Single(x=>x.objectId==id);
            var rec=desk.GetComponent<HoiRecorder>();
            if(!string.IsNullOrEmpty(dir)) rec.Begin(System.IO.Path.Combine(dir,name),"SyntheticDesktop");
            // Test-only witness, outside recorder timings. Sample the applied
            // hand once per solved step and compare against all three poses.
            int pendingStep=-1;
            Matrix4x4 before=default,anchorInverse=default;
            var witness=new System.Text.StringBuilder();
            void Before(PhysicalGraspLabDriver lab)
            {
                pendingStep=-1;
                if(!lab.executor.TryGetBinding(id,out var b) || !b.Valid ||
                   b.Separated || b.OwnerHand!=original) return;
                before=item.transform.worldToLocalMatrix;
                anchorInverse=Matrix4x4.TRS(b.DesiredWorldPositionM,b.DesiredWorldRotationXyzw,Vector3.one).inverse;
                pendingStep=lab.ManualStep;
            }
            IEnumerator After()
            {
                var wait=new WaitForFixedUpdate();
                var sampler=desk.ManualSampler(giver);
                while(true)
                {
                    yield return wait;
                    if(pendingStep<0 || pendingStep!=desk.ManualStep) continue;
                    var pointsOk=sampler.TryReadBakedSkin(out var points,out _);
                    if(!pointsOk) throw new InvalidOperationException("Missing held skin sample");
                    float Gap(Matrix4x4 delta)=>1000f*ElenaSkinContactSampler.MeasurePropClearance(item,points,delta);
                    var toWorld=item.transform.localToWorldMatrix;
                    witness.AppendLine(FormattableString.Invariant($"{pendingStep},{Gap(toWorld*before):F6},{Gap(Matrix4x4.identity):F6},{Gap(toWorld*anchorInverse):F6}"));
                    pendingStep=-1;
                }
            }
            Coroutine audit=null;
            if(!string.IsNullOrEmpty(dir) && Environment.GetEnvironmentVariable("NEURALIFE_SOLVE_GAPS")=="1")
            {
                desk.ManualStepCompleted+=Before;
                audit=desk.StartCoroutine(After());
            }
            float minimumAtContact=0;
            float HeldDepth(string stage)
            {
                var sampler=desk.ManualSampler(giver);
                Assert.True(desk.executor.TryGetBinding(id,out var b) && b.Valid && b.OwnerHand==original);
                Assert.True(sampler.TryReadBakedSkin(out var points,out _));
                var palm=sampler.PalmReference;
                var anchor=Matrix4x4.TRS(palm.position+palm.rotation*b.PalmRelativePositionM,
                    palm.rotation*b.PalmRelativeRotationXyzw,Vector3.one);
                float real=ElenaSkinContactSampler.MeasurePropClearance(item,points,Matrix4x4.identity);
                float projected=ElenaSkinContactSampler.MeasurePropClearance(item,points,
                    item.transform.localToWorldMatrix*anchor.inverse);
                var controls=sampler.handDriver.LastControls;
                Debug.Log($"HeldDepth {stage} {id} {giver} step={desk.ManualStep} real={1000*real:F4} anchor={1000*projected:F4} index={controls[4]:F5}/{controls[5]:F5}/{controls[6]:F5}/{controls[7]:F5}");
                return -projected;
            }
            void CaptureBeforeSolve(PhysicalGraspLabDriver lab)
            {
                if(lab.executor.ActiveBindingCount!=0) return;
                float gap=0;
                for(int h=0;h<2;h++)
                    if(lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)h,id,out var sample))
                        gap=Mathf.Min(gap,sample.MinimumSkinDistanceM);
                if(gap>=minimumAtContact) return;
                minimumAtContact=gap;
                Debug.Log($"Free minimum step={lab.ManualStep} mm={gap*1000:F5}");
                rec.Capture("before-solve");
            }
            try
            {
                Assert.True(desk.TrySetManualGripPose(giver,id,null));
                yield return AlignDeskHand(desk,giver,id,grip);
                Assert.True(desk.TrySetManualGripPose(giver,id,grip));
                yield return new WaitForSeconds(.65f);
                Assert.True(host.TryGetGraspOwner(id,out var hand) && hand==original,"giver acquire");
                float startDepth=HeldDepth("pickup");
                yield return MoveDeskHand(desk,giver,Vector3.up);
                HeldDepth("lift");
                Assert.True(desk.TryGetManualGraspFeedback(id,out var current) && current.State==ManualGraspState.Lifted,"lift");
                Vector3 across=giver==SeatedHandSide.Left?Vector3.right:Vector3.left;
                // First clear the row of resting props and bring the wrists forward.
                if(id!=406)
                    for(int n=0;n<(id==407?1:2);n++)
                    {
                        yield return MoveDeskHand(desk,giver,Vector3.forward);
                        Assert.True(host.TryGetGraspOwner(id,out hand) && hand==original,"lost advancing");
                    }
                // Turn the loaded wrist before crossing the midline to stay inside the elbow workspace.
                if(id==407)
                    for(int n=0;n<6;n++)
                    {
                        Assert.True(desk.TryYawManualWrist(giver,across.x*5),"giver yaw "+n+" "+desk.ManualArms.LastAdmissionError);
                        yield return new WaitForSeconds(.22f);
                        Assert.True(host.TryGetGraspOwner(id,out hand) && hand==original,"lost turning");
                    }
                if(id==407) for(int k=0;k<2;k++) yield return MoveDeskHand(desk,giver,Vector3.up);
                int steps=Mathf.RoundToInt(Mathf.Abs(item.transform.position.x)/.02f);
                for(int i=0;i<steps;i++)
                {
                    Assert.True(desk.TryNudgeManualWrist(giver,across*.02f),"handover approach "+i+" "+desk.ManualArms.LastAdmissionError);
                    yield return new WaitForSeconds(.33f);
                    Assert.True(host.TryGetGraspOwner(id,out hand) && hand==original,"lost in transport");
                }
                if(id==404) yield return MoveDeskHand(desk,giver,Vector3.up);
                if(observedPoint.HasValue)
                {
                    // Reproduce the blocked approach at the recorded handover location.
                    // Only nudge the giving wrist, never reposition the held body.
                    for(int n=0;n<4;n++)
                    {
                        var error=observedPoint.Value-item.transform.position;
                        if(error.magnitude<.00025f) break;
                        Assert.True(desk.TryNudgeManualWrist(giver,Vector3.ClampMagnitude(error,.005f)),
                            desk.ManualArms.LastAdmissionError);
                        yield return new WaitForSeconds(.45f);
                        Assert.True(host.TryGetGraspOwner(id,out hand) && hand==original);
                    }
                    Assert.Less(Vector3.Distance(item.transform.position,observedPoint.Value),.0005f);
                }
                if(id==407)
                {
                    // Lift around the shoulder within ROM instead of a vertical
                    // Cartesian move at the limit of wrist deviation.
                    var arms=desk.ManualArms;
                    var held=giver==SeatedHandSide.Left?arms.LeftCurrent:arms.RightCurrent;
                    Assert.True(arms.TrySetJointAngles(giver,held.With(0,held.Get(0)+7f),out _,out _));
                    yield return new WaitForSeconds(.55f);
                    Assert.True(host.TryGetGraspOwner(id,out hand) && hand==original,"lost on shoulder lift");
                }
                Assert.True(desk.TrySetManualGripPose(take,id,null));
                if(id!=406) yield return ApproachReceiver(desk,take,item.transform.position,id,grip);
                else yield return AlignDeskHand(desk,take,id,grip,2);
                float restingDepth=HeldDepth("settled");
                if(id==406)
                    Assert.LessOrEqual(restingDepth,Mathf.Max(startDepth,.00035f)+.00001f,
                        "Finger closure accumulated through the held box while its dynamic body lagged");
                Assert.True(desk.TrySetManualGripPose(take,id,grip));
                yield return new WaitForSeconds(openAfter);
                Assert.True(host.TryGetGraspOwner(id,out hand) && hand==original,"premature transfer");
                var receiver=original==FingerContactHand.Left?FingerContactHand.Right:FingerContactHand.Left;
                Assert.True(desk.contactDriver.TryGetManualGraspProximity(receiver,id,out var observed) &&
                    (observed.SupportMask&(observed.SupportMask-1))!=0 && string.IsNullOrEmpty(observed.RejectionReason),"receiver lacks contact");
                rec.Capture("both");
                Assert.GreaterOrEqual(desk.ManualSampler(take).OppositeClearance(Matrix4x4.identity),-.00001f,
                    "receiver intersects giver");
                var previous=item.transform.position;
                Assert.True(desk.TrySetManualGripPose(giver,id,null));
                for(int i=0;i<32;i++)
                {
                    yield return new WaitForFixedUpdate();
                    Assert.Less(Vector3.Distance(previous,item.transform.position),.01f,"jump");
                    Assert.AreEqual(1,desk.executor.ActiveBindingCount);
                    Assert.True(host.TryGetGraspOwner(id,out hand));
                    CheckSeparatedDrive(desk,item.GetComponent<Rigidbody>(),id);
                    previous=item.transform.position;
                }
                Assert.AreEqual(receiver,hand);
                Assert.AreEqual(1,desk.TransferCount);
                Assert.True(desk.executor.TryGetBinding(id,out var received) && received.Valid &&
                            !received.Separated && received.Joint.yDrive.positionSpring>0);
                yield return MoveDeskHand(desk,giver,-across);
                Assert.Less(Vector3.Distance(previous,item.transform.position),.01f,"tether");
                if(id==404)
                {
                    Vector3 releasedAt=desk.ManualWrist(giver).position;
                    yield return MoveDeskHand(desk,giver,-across);
                    Assert.Greater(Vector3.Distance(releasedAt,desk.ManualWrist(giver).position),.03f);
                    Assert.Less(Vector3.Distance(previous,item.transform.position),.01f,"withdrawal dragged object");
                }
                Assert.True(desk.TrySetManualGripPose(take,id,null));
                float worst=0, solvedWorst=0;
                int worstTick=-1, solvedTick=-1, solvedSamples=0;
                var releasedBody=item.GetComponent<Rigidbody>();
                if(id==407) desk.ManualStepCompleted+=CaptureBeforeSolve;
                Assert.True(releasedBody.useGravity && !releasedBody.isKinematic);
                for(int k=0;k<120;k++)
                {
                    yield return new WaitForFixedUpdate();
                    CheckSeparatedDrive(desk,releasedBody,id);
                    foreach(var side in new[]{original,receiver})
                    {
                        Assert.True(desk.contactDriver.TryGetManualGraspProximity(side,id,out var reading));
                        if(reading.MinimumSkinDistanceM<worst)
                        {
                            worst=reading.MinimumSkinDistanceM;
                            worstTick=k;
                        }
                    }
                    // The contact reading precedes the rigidbody solve. Pair
                    // the baked hand with the actual post-solve prop as well.
                    if (id == 407 && !desk.executor.TryGetBinding(id, out _))
                        foreach (var who in new[] { giver, take })
                        {
                            var skin = desk.ManualSampler(who);
                            Assert.True(skin.TryReadBakedSkin(out var vertices, out _));
                            float gap = ElenaSkinContactSampler.MeasurePropClearance(
                                item, vertices, Matrix4x4.identity);
                            Assert.False(float.IsNaN(gap));
                            solvedSamples++;
                            if (gap < solvedWorst) { solvedWorst = gap; solvedTick = k; }
                        }
                    if(id==407 && k<=18)
                    {
                        Debug.Log($"Free cylinder {giver} tick={k} y={releasedBody.position.y*1000:F3} vy={releasedBody.velocity.y:F4} spin={releasedBody.angularVelocity.magnitude:F3} worst={worst*1000:F3} ccd={releasedBody.collisionDetectionMode} contactOffsetMm={item.sceneCollider.contactOffset*1000:F3}");
                        if(k==8 || (worstTick==k && worst<-.0005f)) rec.Capture("fall-"+k);
                    }
                    if(k==withdrawTick && id==407)
                    {
                        rec.Capture("open");
                        var arms=desk.ManualArms;
                        var a=take==SeatedHandSide.Left?arms.LeftCurrent:arms.RightCurrent;
                        Assert.True(arms.TrySetJointAngles(take,a.With(1,22).With(4,10),out _,out _));
                    }
                }
                rec.Capture("settled");
                Debug.Log($"Release {id} {giver} minimum {worst*1000:F2} mm");
                if (id == 407)
                {
                    Debug.Log($"PostSolve {giver} minimum {solvedWorst*1000:F5} mm at {solvedTick} samples={solvedSamples}");
                    Assert.Greater(solvedSamples, 0);
                }
                Assert.GreaterOrEqual(worst,-.002f,"Penetration after release");
                if(id==407)
                {
                    Assert.GreaterOrEqual(worst,-.0005f,"Cylinder crossed the palm at tick "+worstTick);
                    Assert.GreaterOrEqual(solvedWorst,-.0005f,"Solved cylinder crossed the palm at tick "+solvedTick);
                }
                Assert.False(host.TryGetGraspOwner(id,out _));
                Assert.AreEqual(0,desk.executor.ActiveBindingCount);
                Assert.True(desk.TryGetManualGraspFeedback(id,out current) && current.State==ManualGraspState.Placed,
                    $"settling {id} at {item.transform.position:F4} velocity {releasedBody.velocity:F4} spin {releasedBody.angularVelocity:F3}");
            }
            finally
            {
                desk.ManualStepCompleted-=CaptureBeforeSolve;
                if(audit!=null)
                {
                    desk.ManualStepCompleted-=Before;
                    desk.StopCoroutine(audit);
                    File.WriteAllText(Path.Combine(dir,name,"solve.csv"),"step,beforeMm,afterMm,anchorMm\n"+witness);
                }
                CaptureScene(desk.experimentCamera,dir,name+"-last.png");
                rec.End();
            }
        }

        static IEnumerator CheckManualDeskProp(int objectId, string name, Vector3 size, SeatedHandSide side,
            ManualGripPose pose, GraspMode expectedMode,bool transferDesk=false)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(transferDesk?driver.StartTransferDesk(objectId-404,side):driver.StartManualMode(), Is.True);
            driver.ManualSideView = true;
            yield return new WaitForSeconds(1.10f);
            Assert.That(driver.ManualContactReady, Is.True);
            Bounds table = GameObject.Find("StaticTable").GetComponent<BoxCollider>().bounds;
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            if (objectId == 404)
                CaptureScene(driver.experimentCamera, directory, "manual-01-initial.png");
            var expectedOwner = side == SeatedHandSide.Left ? FingerContactHand.Left : FingerContactHand.Right;
            var arms = driver.ManualArms;
            var host = driver.contactDriver.ActiveGraspHost;
            var hand = host.GetHand(side);
            var sampler = hand.GetComponent<ElenaSkinContactSampler>();
            var wrist = side == SeatedHandSide.Left ? arms.bodyController.leftWrist : arms.bodyController.rightWrist;
            var otherWrist = side == SeatedHandSide.Left ? arms.bodyController.rightWrist : arms.bodyController.leftWrist;
            Vector3 otherPosition = otherWrist.position;
            var target = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>()
                .Single(value => value.objectId == objectId);
            Rigidbody prop = target.GetComponent<Rigidbody>();
            Vector3 start = prop.position;
            AssertDeskPropSize(target, size, table);
            Assert.That(driver.TrySetManualGripPose(side, target.objectId, null), Is.True);
            yield return AlignDeskHand(driver, side, target.objectId, pose);
            Assert.That(driver.TryGetManualGraspFeedback(target.objectId, out var before), Is.True);
            Assert.That(before.State, Is.EqualTo(ManualGraspState.Unheld));
            Assert.That(driver.TrySetManualGripPose(side, target.objectId, pose), Is.True);
            yield return new WaitForSeconds(0.62f);
            if (!host.TryGetGraspOwner(target.objectId, out FingerContactHand owner))
            {
                driver.contactDriver.TryGetManualGraspProximity(expectedOwner, target.objectId, out var contact);
                CaptureScene(driver.experimentCamera, directory, name + "-acquire-failure.png");
                ExportDeskEvidence(driver, directory, name + "-acquire-failure");
                string gaps = string.Join(", ", Enumerable.Range(0, 5).Select(finger =>
                    contact.DistanceM((FingerContactFinger)finger).ToString("F5")));
                Assert.Fail(name + " wrist=" + wrist.position.ToString("F5") + " rotation=" +
                    wrist.rotation.eulerAngles.ToString("F3") + " contacts=" + gaps +
                    " " + contact.RejectionReason + " table=" + MeasureSkinAtTable(sampler, table));
            }
            Assert.That(owner, Is.EqualTo(expectedOwner));
            Assert.That(driver.TryGetManualGraspFeedback(target.objectId, out var acquired), Is.True);
            Assert.That(acquired.State, Is.EqualTo(ManualGraspState.Holding));
            Assert.That(acquired.Owner, Is.EqualTo(expectedOwner));
            if (acquired.Mode != expectedMode)
            {
                CaptureScene(driver.experimentCamera, directory, name + "-grip-mode.png");
                ExportDeskEvidence(driver, directory, name + "-grip-mode");
            }
            Assert.That(acquired.Mode, Is.EqualTo(expectedMode));
            Assert.That(sampler.MeasurePropClearance(new[] { target }, Matrix4x4.identity),
                Is.GreaterThanOrEqualTo(-0.0009f));
            Assert.That(MeasureSkinAtTable(sampler, table), Is.GreaterThanOrEqualTo(-0.00045f));
            if (expectedMode == GraspMode.Pinch)
                AssertDeskContactSurfaces(driver, target, expectedOwner);
            CaptureScene(driver.experimentCamera, directory, name + "-grip.png");
            if (objectId == 404)
            {
                // Simulate a main-thread frame hitch at the start of the lift.
                System.Threading.Thread.Sleep(280);
                yield return new WaitForFixedUpdate();
                Assert.That(host.TryGetGraspOwner(target.objectId, out var afterHitch), Is.True);
                Assert.That(afterHitch, Is.EqualTo(expectedOwner));
            }
            Vector3 wristAtAcquisition = wrist.position;
            yield return MoveDeskHand(driver, side, Vector3.up);
            if (prop.position.y - start.y <= 0.020f)
            {
                CaptureScene(driver.experimentCamera, directory, name + "-lift-failure.png");
                ExportDeskEvidence(driver, directory, name + "-lift-failure");
            }
            Assert.That(prop.position.y - start.y, Is.GreaterThan(0.020f),
                name + " wrist delta " + (wrist.position - wristAtAcquisition).ToString("F5") +
                " table limited " + arms.IsGraspTableLimited(side) +
                " binding " + driver.executor.TryGetBinding(target.objectId, out _));
            Assert.That(host.TryGetGraspOwner(target.objectId, out owner) && owner == expectedOwner, Is.True);
            Assert.That(driver.TryGetManualGraspFeedback(target.objectId, out var lifted), Is.True);
            Assert.That(lifted.State, Is.EqualTo(ManualGraspState.Lifted));
            Assert.That(lifted.TableClearanceM, Is.GreaterThan(0.020f));
            yield return MoveDeskHand(driver, side, Vector3.forward);
            float carryDeadline = Time.fixedTime + 2.5f;
            while (prop.position.z - start.z <= 0.027f && Time.fixedTime < carryDeadline)
            {
                Assert.That(host.TryGetGraspOwner(target.objectId, out owner) &&
                    owner == expectedOwner, Is.True);
                yield return new WaitForFixedUpdate();
            }
            if (prop.position.z - start.z <= 0.025f)
            {
                CaptureScene(driver.experimentCamera, directory, name + "-carry-failure.png");
                ExportDeskEvidence(driver, directory, name + "-carry-failure");
            }
            Assert.That(prop.position.z - start.z, Is.GreaterThan(0.025f),
                name + " wrist " + wrist.position.ToString("F4"));
            Assert.That(host.TryGetGraspOwner(target.objectId, out owner) && owner == expectedOwner, Is.True);
            Assert.That(driver.executor.TryGetBinding(target.objectId, out var holding) &&
                holding.Mode == expectedMode, Is.True);
            CaptureScene(driver.experimentCamera, directory, name + "-carrying.png");
            Assert.That(driver.TrySetManualGripPose(side, target.objectId, null), Is.True);
            yield return new WaitForSeconds(1.2f);
            CaptureScene(driver.experimentCamera, directory, name + "-released.png");
            ExportDeskEvidence(driver, directory, name);
            Assert.That(host.TryGetGraspOwner(target.objectId, out _), Is.False);
            Assert.That(driver.executor.TryGetBinding(target.objectId, out _), Is.False);
            Assert.That(driver.TryGetManualGraspFeedback(target.objectId, out var released), Is.True);
            Assert.That(released.State, Is.EqualTo(ManualGraspState.Placed));
            Assert.That(released.Owner, Is.Null);
            Assert.That(target.sceneCollider.bounds.min.y, Is.EqualTo(table.max.y).Within(0.002f));
            Assert.That(Vector3.Distance(otherWrist.position, otherPosition), Is.LessThan(0.002f));
            float closestSkin = driver.contactDriver.Records.Where(row => row.RecordKind == "geometry" &&
                row.ObjectId == objectId && row.Hand == expectedOwner && row.SkinClearanceMeasured)
                .Min(row => row.MinimumSkinDistanceM);
            Assert.That(closestSkin, Is.GreaterThanOrEqualTo(-0.001f), name + " visible skin clearance");
            if (objectId != 404)
                yield break;
            driver.UsePresetMode();
            driver.StepDemo();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(driver.ManualMode, Is.False);
            Assert.That(driver.Records.Any(value => value.source_type == "REPLAY"), Is.True);
        }

        static void AssertDeskPropSize(GraspGeometryTarget target, Vector3 size, Bounds table)
        {
            Assert.That(Vector3.Distance(target.DimensionsM, size), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(target.sceneCollider.bounds.size, size), Is.LessThan(0.0006f));
            Assert.That(Vector3.Distance(target.GetComponentInChildren<MeshRenderer>().bounds.size, size),
                Is.LessThan(0.0006f));
            Assert.That(target.GetComponent<Rigidbody>().useGravity && target.sceneCollider.enabled, Is.True);
            Assert.That(target.sceneCollider.bounds.min.y, Is.EqualTo(table.max.y).Within(0.0015f));
        }

        static void AssertDeskContactSurfaces(PhysicalGraspLabDriver driver, GraspGeometryTarget target,
            FingerContactHand hand)
        {
            var current = driver.contactDriver.Records.Where(row => row.RecordKind == "geometry" &&
                row.Hand == hand && row.ObjectId == target.objectId && row.Validity);
            Vector3 thumb = current.Last(row => row.Finger == FingerContactFinger.Thumb).ContactNormal;
            Vector3 index = current.Last(row => row.Finger == FingerContactFinger.Index).ContactNormal;
            Assert.That(Vector3.Dot(thumb, index), Is.LessThanOrEqualTo(-0.40f));
            if (target.shape == GraspGeometryTarget.SurfaceShape.Box)
                Assert.That(thumb.z * index.z, Is.LessThan(-0.9f), "Opposite long faces of the cuboid");
            else if (target.shape == GraspGeometryTarget.SurfaceShape.Cylinder)
                Assert.That(Mathf.Max(Mathf.Abs(thumb.y), Mathf.Abs(index.y)), Is.LessThan(0.10f),
                    "Curved side of the cylinder");
        }

        [UnityTest]
        public IEnumerator ProductionScene_ManualWristAdjustmentRespectsTheTable()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver.StartManualMode(), Is.True);
            driver.ManualSideView = true;
            yield return new WaitForSeconds(1.10f);

            const SeatedHandSide side = SeatedHandSide.Left;
            var arms = driver.ManualArms;
            var wrist = arms.bodyController.leftWrist;
            var otherWrist = arms.bodyController.rightWrist;
            var sampler = driver.contactDriver.ActiveGraspHost.GetHand(side).GetComponent<ElenaSkinContactSampler>();
            Bounds table = GameObject.Find("StaticTable").GetComponent<BoxCollider>().bounds;
            Quaternion otherRest = otherWrist.rotation;
            Quaternion wristRest = wrist.rotation;
            var angles = arms.leftTarget;
            Assert.That(MeasureSkinAtTable(sampler, table), Is.GreaterThanOrEqualTo(0f));
            Assert.That(arms.TrySetJointAngles(side, angles.With(5, angles.Get(5) + 13f), out _, out _), Is.True);
            yield return new WaitForSeconds(0.45f);
            Assert.That(Quaternion.Angle(wrist.rotation, wristRest), Is.GreaterThan(6f));
            Assert.That(Quaternion.Angle(otherWrist.rotation, otherRest), Is.LessThan(0.4f));
            Assert.That(arms.TrySetJointAngles(side, angles, out _, out _), Is.True);
            yield return new WaitForSeconds(0.35f);

            for (int i = 0; i < 3; i++)
            {
                Assert.That(driver.TryNudgeManualWrist(side, Vector3.left * 0.020f), Is.True);
                yield return new WaitForSeconds(0.23f);
            }
            for (int i = 0; i < 7; i++)
            {
                Assert.That(driver.TryNudgeManualWrist(side, Vector3.forward * 0.020f), Is.True);
                yield return new WaitForSeconds(0.23f);
            }
            Vector3 before = wrist.position;
            bool blocked = false;
            float minimumClearance = float.PositiveInfinity;
            for (int i = 0; i < 6 && !blocked; i++)
            {
                Assert.That(driver.TryNudgeManualWrist(side, Vector3.down * 0.020f), Is.True,
                    arms.LastAdmissionError);
                for (int step = 0; step < 12; step++)
                {
                    yield return new WaitForFixedUpdate();
                    minimumClearance = Mathf.Min(minimumClearance, MeasureSkinAtTable(sampler, table));
                    Assert.That(minimumClearance, Is.GreaterThanOrEqualTo(-0.00045f));
                    blocked |= arms.IsGraspTableLimited(side);
                }
            }
            Assert.That(wrist.position.y, Is.LessThan(before.y - 0.020f));
            Assert.That(blocked, Is.True, "The requested downward motion reached the table guard. Wrist " +
                wrist.position.ToString("F5") + " skin clearance " + MeasureSkinAtTable(sampler, table));
            Assert.That(driver.executor.ActiveBindingCount, Is.Zero);
            Debug.Log("DESK_TABLE minimum skin clearance (m): " + minimumClearance.ToString("F6"));
            CaptureScene(driver.experimentCamera, Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR"),
                "manual-table-limited.png");
        }

        internal static IEnumerator AlignDeskHand(PhysicalGraspLabDriver driver, SeatedHandSide side, int objectId,
            ManualGripPose pose = ManualGripPose.Pinch,int passes=1)
        {
            // Follow the on-screen axes with the same discrete steps as the buttons.
            Assert.That(driver.TryGetManualPropAim(side, objectId, pose, out var initial), Is.True);
            var axes = passes>1 && objectId==407
                ? new[] { Vector3.forward, Vector3.right, Vector3.up }
                : initial.y > 0.001f
                ? new[] { Vector3.right, Vector3.up, Vector3.forward }
                : new[] { Vector3.right, Vector3.forward, Vector3.up };
            for(int pass=0;pass<passes;pass++)
            foreach (Vector3 axis in axes)
            {
                for (int attempt = 0; attempt < 15; attempt++)
                {
                    Assert.That(driver.TryGetManualPropAim(side, objectId, pose, out Vector3 offset), Is.True);
                    float remaining = Vector3.Dot(offset, axis);
                    float distance = Mathf.Abs(remaining);
                    if (distance < 0.0004f)
                        break;
                    float step = distance >= 0.018f ? 0.020f : distance >= 0.0045f ? 0.005f :
                        distance >= 0.0008f ? 0.001f : 0.0005f;
                    Assert.That(driver.TryNudgeManualWrist(side, axis * (Mathf.Sign(remaining) * step)), Is.True,
                        side + " object " + objectId + " axis " + axis + " target gap " + remaining +
                        " " + driver.ManualArms.LastAdmissionError);
                    yield return new WaitForSeconds(step >= 0.005f ? 0.26f : 0.10f);
                }
            }
            Assert.That(driver.TryGetManualPropAim(side, objectId, pose, out var final), Is.True);
            Transform wrist = side == SeatedHandSide.Left ? driver.ManualArms.bodyController.leftWrist :
                driver.ManualArms.bodyController.rightWrist;
            Assert.That(final.magnitude, Is.LessThan(0.001f), side + " aim " + final.ToString("F5") +
                " wrist " + wrist.position.ToString("F5") + " " + wrist.rotation.eulerAngles.ToString("F3"));
        }

        static IEnumerator MoveDeskHand(PhysicalGraspLabDriver driver, SeatedHandSide side, Vector3 direction)
        {
            for (int i = 0; i < 2; i++)
            {
                Assert.That(driver.TryNudgeManualWrist(side, direction * 0.020f), Is.True,
                    side + " " + driver.ManualArms.LastAdmissionError);
                yield return new WaitForSeconds(0.65f);
            }
        }

        static float MeasureSkinAtTable(ElenaSkinContactSampler sampler, Bounds table)
        {
            Assert.That(sampler.TryReadBakedSkin(out var vertices, out _), Is.True);
            return ElenaSkinContactSampler.MeasureTableClearance(table, vertices, Matrix4x4.identity);
        }

        static bool SetDeskWrist(BilateralUpperLimbController arms, SeatedHandSide hand,
            Vector3 position, Quaternion orientation)
        {
            bool accepted = arms.TrySetWristTargetWorld(hand, position, orientation,
                UpperLimbInputProvenance.KinematicInference, "physical_grasp_lab_desktop", out var result);
            if (!accepted)
                Debug.Log(hand + " wrist target " + position.ToString("F4") +
                    " returned " + result.status + ": " + arms.LastAdmissionError);
            return accepted;
        }

        static void ExportDeskEvidence(PhysicalGraspLabDriver driver, string directory, string name)
        {
            if (!string.IsNullOrEmpty(directory))
                driver.Export(Path.Combine(directory, name + ".ndjson"));
        }

        internal static void CaptureScene(Camera camera, string directory, string name)
        {
            if (string.IsNullOrEmpty(directory))
                return;
            Directory.CreateDirectory(directory);
            const int width = 1440, height = 810;
            var target = RenderTexture.GetTemporary(width, height, 24);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previousActive = RenderTexture.active;
            var previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                File.WriteAllBytes(Path.Combine(directory, name), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(image);
            }
        }
        [UnityTest]
        public IEnumerator ProductionScene_ReplayCreatesAndReleasesPhysicalConstraint()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            PhysicalGraspLabDriver driver =
                UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver, Is.Not.Null);
            driver.autoRun = false;
            driver.exportRelativePath = TraceRelativePath;
            driver.SelectScenario((int)PhysicalGraspScenario.LeftCubePlacement);
            driver.StartAutoDemo();

            int fixedSteps = 0;
            while (!driver.AutoComplete && fixedSteps++ < 600)
                yield return new WaitForFixedUpdate();

            Assert.That(driver.AutoComplete, Is.True,
                "the deterministic production-scene scenario did not terminate");
            Assert.That(driver.Records.Count, Is.GreaterThan(0));
            Assert.That(driver.Records.All(value =>
                value.source_type == PhysicalGraspLabDriver.SourceType &&
                value.physics_source == PhysicalGraspLabDriver.PhysicsSource), Is.True);

            PhysicalGraspLabDriver.PhysicalTraceRecord[] cube = driver.Records
                .Where(value => value.object_id == 202).ToArray();
            Assert.That(cube, Is.Not.Empty);

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            driver.Export(Path.GetFullPath(Path.Combine(projectRoot, TraceRelativePath)));
            Assert.That(cube.Any(value => value.has_owner && value.constraint_active), Is.True,
                "the real Elena/Host/Coordinator/Mapper chain never authorized a cube constraint");
            Assert.That(cube.Any(value => value.phase == "release_in_goal" &&
                !value.constraint_active && value.goal_overlap && value.expectation_met), Is.True,
                "the authorized release did not leave the cube inside its physical goal");

            string tracePath = Path.GetFullPath(Path.Combine(projectRoot, TraceRelativePath));
            Assert.That(File.Exists(tracePath), Is.True);
            Assert.That(File.Exists(PhysicalGraspLabDriver.ContactTracePathFor(tracePath)),
                Is.True);
            string[] lines = File.ReadAllLines(tracePath)
                .Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
            Assert.That(lines.Length, Is.EqualTo(driver.Records.Count));
            Assert.That(lines.All(value => value.Contains("\"source_type\":\"REPLAY\"") &&
                value.Contains("\"physics_source\":\"UNITY_SIMULATION\"")), Is.True);
        }

        [UnityTest]
        public IEnumerator ProductionScene_AllRequiredScenariosTerminateAndExport()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            PhysicalGraspLabDriver driver =
                UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(driver, Is.Not.Null);
            driver.autoRun = false;
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var scenarioFailures = new System.Collections.Generic.List<string>();

            foreach (PhysicalGraspScenario scenario in
                     Enum.GetValues(typeof(PhysicalGraspScenario)))
            {
                string stem = scenario.ToString();
                driver.exportRelativePath = "evidence/R19/traces/" + stem + ".ndjson";
                driver.SelectScenario((int)scenario);
                driver.StartAutoDemo();

                int fixedSteps = 0;
                while (!driver.AutoComplete && fixedSteps++ < 1200)
                    yield return new WaitForFixedUpdate();

                Assert.That(driver.AutoComplete, Is.True,
                    stem + " did not terminate within the deterministic step budget");
                Assert.That(driver.Records, Is.Not.Empty, stem + " produced no Rigidbody evidence");
                Assert.That(driver.Records.All(value => value.validity &&
                    value.source_type == PhysicalGraspLabDriver.SourceType &&
                    value.physics_source == PhysicalGraspLabDriver.PhysicsSource), Is.True,
                    stem + " emitted invalid or incorrectly labelled evidence");
                try
                {
                    AssertScenarioBehavior(scenario, driver.Records.ToArray());
                }
                catch (AssertionException exception)
                {
                    scenarioFailures.Add(stem + ": " + exception.Message);
                }

                string physicsPath = Path.Combine(projectRoot, driver.exportRelativePath);
                Assert.That(File.Exists(physicsPath), Is.True, stem + " physics trace missing");
                string executorPath = PhysicalGraspLabDriver.ExecutorTracePathFor(physicsPath);
                Assert.That(File.Exists(executorPath), Is.True,
                    stem + " executor trace missing");
                if (scenario != PhysicalGraspScenario.InsufficientContactRefusal &&
                    !File.ReadAllText(executorPath).Contains(
                        "\"event_type\":\"physics_step\""))
                    scenarioFailures.Add(stem +
                        ": exported no live soft-constraint evidence");
                string contactPath = PhysicalGraspLabDriver.ContactTracePathFor(physicsPath);
                Assert.That(File.Exists(contactPath), Is.True,
                    stem + " contact trace missing");
                if (scenario == PhysicalGraspScenario.MassFrictionComparison)
                    AssertMassProfilesHaveContinuousThreeStreamEvidence(
                        contactPath, executorPath, scenarioFailures);
                yield return null;
            }
            Assert.That(scenarioFailures, Is.Empty,
                string.Join("\n", scenarioFailures));
        }

        static void AssertScenarioBehavior(PhysicalGraspScenario scenario,
            PhysicalGraspLabDriver.PhysicalTraceRecord[] rows)
        {
            bool Bound(int objectId, string hand = null, string phase = null) =>
                rows.Any(value => value.object_id == objectId && value.constraint_active &&
                    (hand == null || value.owner_hand == hand) &&
                    (phase == null || value.phase == phase));

            switch (scenario)
            {
                case PhysicalGraspScenario.LeftCubePlacement:
                    Assert.That(Bound(202, "Left", "carry_to_goal"), Is.True);
                    Assert.That(rows.Any(value => value.object_id == 202 &&
                        value.phase == "release_in_goal" && !value.constraint_active &&
                        value.goal_overlap && value.goal_center_contained &&
                        value.expectation_met), Is.True);
                    break;
                case PhysicalGraspScenario.RightSphereRotation:
                    Assert.That(Bound(101, "Right", "rotate_about_y"), Is.True);
                    Assert.That(rows.Where(value => value.object_id == 101 &&
                        value.phase == "rotate_about_y").Select(value =>
                            value.body_rotation_world_xyzw).Distinct().Count(),
                        Is.GreaterThan(1));
                    break;
                case PhysicalGraspScenario.CylinderTransport:
                    Assert.That(Bound(303, "Left", "transport_z"), Is.True);
                    AssertMoved(rows, 303, "transport_z", Vector3.forward, 0.01f);
                    break;
                case PhysicalGraspScenario.FinePinch:
                    Assert.That(Bound(101, "Left", "fine_translation"), Is.True);
                    Assert.That(rows.Where(value => value.object_id == 101 &&
                        value.constraint_active).All(value => value.grasp_mode ==
                        nameof(GraspMode.Pinch)), Is.True);
                    break;
                case PhysicalGraspScenario.LeftToRightHandover:
                    Assert.That(Bound(101, "Left"), Is.True);
                    Assert.That(rows.Where(value => value.object_id == 101 &&
                        value.phase == "receiver_failure_single_tip")
                        .All(value => !value.has_owner || value.owner_hand == "Left"), Is.True,
                        "an insufficient receiver contact changed ownership");
                    Assert.That(Bound(101, "Left", "receiver_failure_single_tip"), Is.True,
                        "failed receiver attempt disturbed the original physical owner");
                    Assert.That(Bound(101, "Right", "right_transports"), Is.True,
                        "authorized Left-to-Right transfer did not preserve the physical binding");
                    break;
                case PhysicalGraspScenario.RightToLeftHandover:
                    Assert.That(Bound(303, "Right"), Is.True);
                    Assert.That(Bound(303, "Left", "left_transports"), Is.True,
                        "authorized Right-to-Left transfer did not preserve the physical binding");
                    break;
                case PhysicalGraspScenario.IndependentObjects:
                    Assert.That(rows.GroupBy(value => value.fixed_step_index).Any(group =>
                        group.Any(value => value.object_id == 202 && value.constraint_active &&
                            value.owner_hand == "Left") &&
                        group.Any(value => value.object_id == 101 && value.constraint_active &&
                            value.owner_hand == "Right")), Is.True,
                        "two independently owned objects were never constrained simultaneously");
                    break;
                case PhysicalGraspScenario.TrackingLossRecovery:
                    Assert.That(Bound(202, "Left", "tracked_acquire"), Is.True);
                    Assert.That(rows.Any(value => value.object_id == 202 &&
                        value.phase == "tracking_loss" && !value.constraint_active), Is.True);
                    Assert.That(Bound(202, "Left", "recovered_transport"), Is.True,
                        "new epoch did not recover through explicit separation and debounce");
                    break;
                case PhysicalGraspScenario.StaleDuplicateProtection:
                    Assert.That(Bound(101, "Left", "ordered_epoch_20"), Is.True);
                    Assert.That(rows.Any(value => value.object_id == 101 &&
                        value.phase == "fresh_epoch_separation" &&
                        !value.constraint_active), Is.True);
                    Assert.That(Bound(101, "Left", "fresh_epoch_hold"), Is.True);
                    break;
                case PhysicalGraspScenario.ReleasedObjectIndependence:
                    Assert.That(Bound(303, "Left", "move_before_release"), Is.True);
                    Assert.That(rows.Where(value => value.object_id == 303 &&
                        value.phase == "post_release_hand_motion")
                        .All(value => !value.constraint_active && !value.has_owner), Is.True);
                    break;
                case PhysicalGraspScenario.InsufficientContactRefusal:
                    Assert.That(rows.All(value => !value.constraint_active && !value.has_owner),
                        Is.True, "one fingertip incorrectly created power-grasp ownership");
                    break;
                case PhysicalGraspScenario.MassFrictionComparison:
                    Assert.That(Bound(202, "Left", "low_profile_motion"), Is.True);
                    Assert.That(Bound(202, "Left", "high_profile_motion"), Is.True);
                    PhysicalGraspLabDriver.PhysicalTraceRecord low = rows.First(value =>
                        value.object_id == 202 && value.phase == "low_profile_motion");
                    PhysicalGraspLabDriver.PhysicalTraceRecord high = rows.First(value =>
                        value.object_id == 202 && value.phase == "high_profile_motion");
                    Assert.That(low.mass_kg, Is.LessThan(high.mass_kg));
                    Assert.That(low.static_friction, Is.LessThan(high.static_friction));
                    float lowTravel = PhaseTravel(rows, 202, "low_profile_motion");
                    float highTravel = PhaseTravel(rows, 202, "high_profile_motion");
                    Assert.That(Mathf.Abs(lowTravel - highTravel), Is.GreaterThan(0.005f),
                        "mass/friction profiles produced no measurable response difference");
                    break;
                default:
                    Assert.Fail("unhandled physical grasp scenario " + scenario);
                    break;
            }
        }

        static void AssertMassProfilesHaveContinuousThreeStreamEvidence(
            string contactPath, string executorPath,
            System.Collections.Generic.List<string> failures)
        {
            string[] contacts = File.ReadAllLines(contactPath);
            bool lowAttach = contacts.Any(value =>
                value.Contains("\"phase\":\"low_mass_low_friction_acquire\"") &&
                value.Contains("\"grasp_transition\":\"GraspAcquired\""));
            bool lowTerminal = contacts.Any(value =>
                value.Contains("\"phase\":\"low_profile_release\"") &&
                value.Contains("\"grasp_transition\":\"GraspCancelled\""));
            bool highAttach = contacts.Any(value =>
                value.Contains("\"phase\":\"high_mass_high_friction_acquire\"") &&
                value.Contains("\"grasp_transition\":\"GraspAcquired\""));
            bool highTerminal = contacts.Any(value =>
                value.Contains("\"phase\":\"high_profile_release\"") &&
                value.Contains("\"grasp_transition\":\"GraspCancelled\""));

            string[] commands = File.ReadAllLines(executorPath).Where(value =>
                value.Contains("\"event_type\":\"command\"")).ToArray();
            int attaches = commands.Count(value =>
                value.Contains("\"command_type\":\"Attach\""));
            int releases = commands.Count(value =>
                value.Contains("\"command_type\":\"Release\""));

            if (!lowAttach || !lowTerminal || !highAttach || !highTerminal ||
                attaches != 2 || releases != 2)
                failures.Add("MassFrictionComparison: low/high profiles are not " +
                    "independently closed across contact and executor streams");
        }

        static void AssertMoved(PhysicalGraspLabDriver.PhysicalTraceRecord[] rows,
            int objectId, string phase, Vector3 axis, float minimumM)
        {
            PhysicalGraspLabDriver.PhysicalTraceRecord[] phaseRows = rows.Where(value =>
                value.object_id == objectId && value.phase == phase).ToArray();
            Assert.That(phaseRows, Is.Not.Empty);
            float displacement = Mathf.Abs(Vector3.Dot(
                phaseRows[phaseRows.Length - 1].body_position_world_m -
                phaseRows[0].body_position_world_m, axis.normalized));
            Assert.That(displacement, Is.GreaterThan(minimumM));
        }

        static float PhaseTravel(PhysicalGraspLabDriver.PhysicalTraceRecord[] rows,
            int objectId, string phase)
        {
            PhysicalGraspLabDriver.PhysicalTraceRecord[] phaseRows = rows.Where(value =>
                value.object_id == objectId && value.phase == phase).ToArray();
            Assert.That(phaseRows, Is.Not.Empty);
            return Vector3.Distance(phaseRows[0].body_position_world_m,
                phaseRows[phaseRows.Length - 1].body_position_world_m);
        }
    }
}
#endif
