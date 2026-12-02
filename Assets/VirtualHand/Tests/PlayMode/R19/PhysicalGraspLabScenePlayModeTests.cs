#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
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
                    Assert.That(rows.Any(value => value.constraint_active &&
                        value.selected_pattern == PhysicalGraspPattern.PrecisionPinch.ToString()),
                        Is.True);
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
