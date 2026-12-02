using System;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests.R19
{
    public sealed class ContactGraspReplayFingerTests
    {
        const string PhysicalScene =
            "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const string ContactScene =
            "Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspLab.unity";

        [Test]
        public void ReplayFingerCurl_RoutesToElenaWithoutMovingAuthorizedPalm()
        {
            EditorSceneManager.OpenScene(PhysicalScene, OpenSceneMode.Single);
            PhysicalGraspLabDriver physical = UnityEngine.Object
                .FindObjectOfType<PhysicalGraspLabDriver>(true);
            Assert.That(physical, Is.Not.Null);
            physical.Initialize();
            physical.StopAutoDemo();

            ContactGraspLabDriver driver = physical.contactDriver;
            HandRigDriver hand = driver.handSamplers[0].handDriver;
            Assert.That(hand, Is.Not.Null);

            driver.SetReplayFingerCurl(FingerContactHand.Left,
                FingerContactFinger.Index, 0f);
            Assert.That(driver.StepReplay("STAGE2_REPLAY_FINGER", "straight",
                ContactGraspReplayLayout.Separated, 10d), Is.True);
            Assert.That(driver.TryGetLatestAuthorizedPalm(FingerContactHand.Left,
                out _, out Pose palmBefore, out _), Is.True);
            Vector3 samplerPalmBefore = driver.handSamplers[0].PalmReference.position;
            Quaternion samplerPalmRotationBefore =
                driver.handSamplers[0].PalmReference.rotation;
            float controlBefore = hand.LastControls[4];
            long writesBefore = driver.inputRouter.ControlWrites(SeatedHandSide.Left);

            driver.SetReplayFingerCurl(FingerContactHand.Left,
                FingerContactFinger.Index, 1f);
            for (int step = 0; step < 6; step++)
                Assert.That(driver.StepReplay("STAGE2_REPLAY_FINGER",
                    "curled-" + step, ContactGraspReplayLayout.Separated,
                    10d + (step + 1d) / 60d), Is.True);
            Assert.That(driver.TryGetLatestAuthorizedPalm(FingerContactHand.Left,
                out _, out Pose palmAfter, out _), Is.True);

            Assert.That(hand.LastControls[4], Is.GreaterThan(controlBefore + 0.1f),
                "the official replay joints must reach Elena through the sole Router writer");
            Assert.That(driver.inputRouter.ControlWrites(SeatedHandSide.Left),
                Is.GreaterThan(writesBefore));
            Assert.That(Vector3.Distance(palmBefore.position, palmAfter.position),
                Is.LessThan(1e-6f));
            Assert.That(Quaternion.Angle(palmBefore.rotation, palmAfter.rotation),
                Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(samplerPalmBefore,
                driver.handSamplers[0].PalmReference.position), Is.LessThan(1e-6f));
            Assert.That(Quaternion.Angle(samplerPalmRotationBefore,
                driver.handSamplers[0].PalmReference.rotation), Is.LessThan(1e-4f));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                driver.SetReplayFingerCurl(FingerContactHand.Left,
                    FingerContactFinger.Index, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                driver.SetReplayFingerCurl(FingerContactHand.Left,
                    (FingerContactFinger)99, 0.5f));
        }

        [Test]
        public void LatestHostOutputSnapshots_AreBoundedToOneReplayStep()
        {
            EditorSceneManager.OpenScene(ContactScene, OpenSceneMode.Single);
            ContactGraspLabDriver driver = UnityEngine.Object
                .FindObjectOfType<ContactGraspLabDriver>(true);
            Assert.That(driver, Is.Not.Null);
            driver.autoRun = false;
            driver.Initialize();

            ulong priorEvent = 0;
            ulong priorTransition = 0;
            double timestamp = 20d;
            for (int step = 0; step < 8; step++)
            {
                string phase = "snapshot-contact-" + step;
                Assert.That(driver.StepReplay("STAGE2_SNAPSHOT", phase,
                    ContactGraspReplayLayout.LeftPowerSphere, timestamp), Is.True);
                timestamp += 1d / 60d;

                FingerContactEvent[] events = driver.LastContactEvents.ToArray();
                GraspTransition[] transitions = driver.LastGraspTransitions.ToArray();
                CollectionAssert.AreEquivalent(events.Select(value => value.Sequence),
                    driver.Records.Where(value => value.ScenarioId == "STAGE2_SNAPSHOT" &&
                        value.Phase == phase && value.RecordKind == "contact_event")
                        .Select(value => value.EventSequence));
                CollectionAssert.AreEquivalent(transitions.Select(value =>
                        value.TransitionSequence),
                    driver.Records.Where(value => value.ScenarioId == "STAGE2_SNAPSHOT" &&
                        value.Phase == phase && value.RecordKind == "grasp_transition")
                        .Select(value => value.TransitionSequence));
                if (events.Length > 0)
                    priorEvent = events[0].Sequence;
                if (transitions.Length > 0)
                    priorTransition = transitions[0].TransitionSequence;
            }

            Assert.That(priorEvent, Is.GreaterThan(0),
                "the replay did not produce a Host contact event");
            Assert.That(priorTransition, Is.GreaterThan(0),
                "the replay did not produce a coordinator transition");

            const string nextPhase = "snapshot-next-step";
            Assert.That(driver.StepReplay("STAGE2_SNAPSHOT", nextPhase,
                ContactGraspReplayLayout.LeftPowerSphere, timestamp), Is.True);
            Assert.That(driver.LastContactEvents.All(value => value.Sequence != priorEvent),
                Is.True, "a prior-step contact event leaked into the snapshot");
            Assert.That(driver.LastGraspTransitions.All(value =>
                value.TransitionSequence != priorTransition), Is.True,
                "a prior-step coordinator transition leaked into the snapshot");
            CollectionAssert.AreEquivalent(
                driver.LastContactEvents.Select(value => value.Sequence),
                driver.Records.Where(value => value.ScenarioId == "STAGE2_SNAPSHOT" &&
                    value.Phase == nextPhase && value.RecordKind == "contact_event")
                    .Select(value => value.EventSequence));
            CollectionAssert.AreEquivalent(
                driver.LastGraspTransitions.Select(value => value.TransitionSequence),
                driver.Records.Where(value => value.ScenarioId == "STAGE2_SNAPSHOT" &&
                    value.Phase == nextPhase && value.RecordKind == "grasp_transition")
                    .Select(value => value.TransitionSequence));
        }
    }
}
