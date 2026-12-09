#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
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
                }).ToDictionary(value => value, value => value.forceRenderingOff);
            var visibleRenderers = new[] { surface.GetComponent<Renderer>(), table.GetComponent<Renderer>() }
                .Concat(contact.handSamplers.Select(value => value.skinRenderer)).ToArray();
            Camera camera = GameObject.Find("ExperimentCamera").GetComponent<Camera>();
            Assert.That(driver.experimentCamera, Is.SameAs(camera));
            Pose authoredCameraPose = new Pose(camera.transform.localPosition,
                camera.transform.localRotation);
            float authoredNearClip = camera.nearClipPlane;
            float authoredFieldOfView = camera.fieldOfView;
            string captureDir = Environment.GetEnvironmentVariable(
                "NEURALIFE_FINE_PINCH_EVIDENCE_DIR");
            driver.exportRelativePath = Path.Combine(
                captureDir ?? Application.temporaryCachePath, "FinePinch.ndjson");
            driver.SelectScenario((int)PhysicalGraspScenario.FinePinch);
            Assert.That(otherRenderers.Keys.All(value => value.forceRenderingOff), Is.True);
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
            Assert.That(Vector3.Dot(down[0].Normal, down[1].Normal), Is.LessThan(-0.8f),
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
            var carryingGeometry = driver.BuildContactNdjson()
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(JsonUtility.FromJson<FinePinchGeometryRow>)
                .Where(value => value.record_kind == "geometry" && value.hand == "left" &&
                    (value.phase == "precision_lift" || value.phase == "fine_translation") &&
                    (value.finger == "thumb" || value.finger == "index"))
                .GroupBy(value => value.revision).ToArray();
            Assert.That(carryingGeometry.Length, Is.EqualTo(samples.Count(value =>
                value.phase == "precision_lift" || value.phase == "fine_translation")));
            Assert.That(carryingGeometry.All(group => group.Count() == 2 &&
                group.All(value => value.object_id == objectId &&
                    value.signed_distance_m <= 0f)), Is.True,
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
            Assert.That(otherRenderers.Keys.All(value => value.forceRenderingOff), Is.True);
            if (captureDir != null)
            {
                CaptureScene(camera, captureDir, "04-settled.png");
                Assert.That(capturedGrip && capturedMove && capturedDrop, Is.True,
                    "The evidence should include contact, transport, and release above the table.");
            }

            driver.SelectScenario((int)PhysicalGraspScenario.LeftToRightHandover);
            Assert.That(otherRenderers.All(value =>
                value.Key.forceRenderingOff == value.Value), Is.True,
                "Selecting another preset must restore the authored visibility.");
            Assert.That(Vector3.Distance(camera.transform.localPosition,
                authoredCameraPose.position), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(camera.transform.localRotation,
                authoredCameraPose.rotation), Is.LessThan(0.01f));
            Assert.That(camera.nearClipPlane, Is.EqualTo(authoredNearClip));
            Assert.That(camera.fieldOfView, Is.EqualTo(authoredFieldOfView));
            if (captureDir != null)
            {
                yield return null;
                CaptureScene(camera, captureDir, "05-other-preset.png");
            }
        }

        static void AssertBallInFinePinchFrame(Camera camera, Vector3 center)
        {
            Vector3 viewport = camera.WorldToViewportPoint(center);
            Assert.That(viewport.z, Is.GreaterThan(camera.nearClipPlane + 0.02f));
            Assert.That(viewport.x, Is.InRange(0.29f, 0.71f));
            Assert.That(viewport.y, Is.InRange(0.26f, 0.74f));
        }

        static void CaptureScene(Camera camera, string directory, string name)
        {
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
