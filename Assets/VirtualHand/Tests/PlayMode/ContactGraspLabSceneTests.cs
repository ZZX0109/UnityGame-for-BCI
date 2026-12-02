#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using Neuralife.VirtualHand.Interaction.Manipulation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class ContactGraspLabSceneTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspLab.unity";

        [UnityTest]
        public IEnumerator SceneReplayProducesPinchHandoverLostAndSwitchTrace()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive));
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            ContactGraspLabDriver driver = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ContactGraspLabDriver>(true))
                .Single();
            try
            {
                Assert.IsNotNull(driver.host);
                Assert.IsNotNull(driver.inputRouter);
                Assert.IsNotNull(driver.trackedProvider);
                Assert.AreEqual(2, driver.handSamplers.Length);
                Assert.AreEqual(3, driver.targets.Length);
                Assert.IsFalse(scene.GetRootGameObjects().Any(root =>
                    root.GetComponentInChildren<Joint>(true) != null));

                float deadline = Time.realtimeSinceStartup + 12f;
                while (!driver.AutoComplete && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.IsTrue(driver.AutoComplete, "R18 deterministic replay timed out");
                Assert.IsNotEmpty(driver.Records);
                Assert.IsTrue(driver.Records.All(value =>
                    value.SourceType == ContactGraspLabDriver.SourceType));
                Assert.IsFalse(driver.Records.Any(value =>
                    value.SourceType == "DEVICE" ||
                    value.ContactTruthSource == FingerContactTruthSource.ExternalTruth));

                string[] scenarioA = Commands(driver, "A_LEFT_PINCH");
                CollectionAssert.IsSubsetOf(new[] { "Attach", "Update", "Release" }, scenarioA);
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "A_LEFT_PINCH" &&
                    value.GraspTransition == "GraspMaintained" &&
                    value.GraspMode == "Tripod" && value.PreviewCommand == "Update"));
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "A_LEFT_PINCH" &&
                    value.GraspTransition == "GraspMaintained" &&
                    value.GraspMode == "Power" && value.PreviewCommand == "Update"));
                CollectionAssert.IsSubsetOf(
                    new[] { GripShape.PadPinch, GripShape.Tripod, GripShape.PowerWrap },
                    driver.AcceptedDiagnostics.GripVerdicts.Select(value => value.Shape).ToArray());
                Assert.IsNotEmpty(driver.AcceptedDiagnostics.PalmTransferLog);
                Assert.IsNotEmpty(driver.AcceptedDiagnostics.FingerGaitLog);
                Assert.IsTrue(driver.AcceptedDiagnostics.BimanualAccountingLog.Any(value =>
                    value.Hand == FingerContactHand.Right &&
                    value.Reason == "handover_completed"));
                string[] scenarioB = Commands(driver, "B_HANDOVER");
                CollectionAssert.IsSubsetOf(new[] { "Attach", "Transfer", "Release" }, scenarioB);
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "B_HANDOVER" &&
                    value.GraspTransition == "HandoverPending" &&
                    string.IsNullOrEmpty(value.PreviewCommand)));
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "B_HANDOVER" &&
                    value.Phase == "transfer_left_to_right" &&
                    value.GraspTransition == "HandoverCompleted" &&
                    value.PreviewCommand == "Transfer"));
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "C_LOST_SWITCH" &&
                    value.ContactEvent == "Cancel"));
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "C_LOST_SWITCH" &&
                    value.CancelReason == "ObjectSwitch"));
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "C_LOST_SWITCH" &&
                    value.ObjectId == 202 && value.GraspTransition == "GraspAcquired" &&
                    value.PreviewCommand == "Attach"),
                    "object 202 must pass debounce and become the new confirmed grasp");
                Assert.IsTrue(driver.Records.Any(value => value.ScenarioId == "C_LOST_SWITCH" &&
                    value.ObjectId == 202 && value.ContactEvent == "Up"),
                    "the confirmed replacement object must end with a real separation");
                Assert.IsTrue(driver.PreviewCommands.Any(value =>
                    value.Type == GraspPreviewCommandType.Transfer &&
                    value.PreviousOwnerHand == FingerContactHand.Left &&
                    value.OwnerHand == FingerContactHand.Right));
                Assert.IsTrue(driver.PreviewCommands.All(value => value.ObjectId > 0));
                GraspPreviewCommand transfer = driver.PreviewCommands.Single(value =>
                    value.Type == GraspPreviewCommandType.Transfer);
                Assert.IsTrue(transfer.HasPoses);
                Assert.AreEqual(FingerContactHand.Right, transfer.Observation.Hand);
                Assert.That(Vector3.Distance(transfer.ObjectPose.position,
                    transfer.AnchorPose.position), Is.LessThan(0.5f),
                    "transfer must use the receiver-held pose, not the later release pose");

                ContactGraspLabDriver.TraceRecord[] contactRows = driver.Records
                    .Where(value => value.RecordKind == "contact_event").ToArray();
                Assert.IsTrue(contactRows.Where(value => value.Phase != "tracking_lost")
                    .All(value => value.HasSourceObservation && value.SourceEpoch > 0 &&
                                  value.Revision > 0));
                Assert.IsTrue(contactRows.Where(value => value.Phase == "tracking_lost")
                    .All(value => !value.HasSourceObservation));
                Assert.IsTrue(driver.Records.Where(value =>
                    value.RecordKind != "grasp_transition").All(value =>
                        !value.HasMapperObservation));
                string ndjson = driver.BuildNdjson();
                Assert.That(ndjson, Does.Contain("\"has_source_observation\":false," +
                    "\"source_epoch\":null"));
                Assert.That(ndjson, Does.Contain("\"has_mapper_observation\":false," +
                    "\"mapper_observation_hand\":null"));

                Assert.IsNotNull(driver.palmRuntimeRecorder);
                Assert.IsNull(driver.GetComponent<PalmManipulationRecorder>(),
                    "the Contact lab must not host the transform-driving diagnostic recorder");
                Assert.IsNull(typeof(PalmAcceptedObservationRecorder).GetMethod("Update",
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic),
                    "the accepted observation recorder must remain callback-free and read-only");
                AcceptedRuntimeObservation[] observations = driver.palmRuntimeRecorder
                    .AcceptedRuntimeObservations.ToArray();
                Assert.IsNotEmpty(observations);
                Assert.IsTrue(observations.All(value => value.RelativePose.Valid &&
                    value.RelativePose.SourceType == PalmRelativePoseSample.SourceReplay &&
                    value.InputSource == "replay" &&
                    value.HandKey.SourceEpoch > 0 && value.HandKey.SourceRevision > 0 &&
                    System.BitConverter.DoubleToInt64Bits(value.HandKey.SourceTimestampS) ==
                    System.BitConverter.DoubleToInt64Bits(value.Object.WorldPose.TimestampS)));
                Assert.AreEqual(observations.Length, observations.Select(value =>
                    $"{value.HandKey.Hand}:{value.HandKey.SourceEpoch}:" +
                    $"{value.HandKey.SourceRevision}:{value.Object.ObjectId}").Distinct().Count(),
                    "accepted runtime observations must be keyed, never index-paired");
                Assert.That(driver.palmRuntimeRecorder.BuildAcceptedRuntimeNdjson(),
                    Does.Contain("\"schema_version\":\"" +
                                 PalmAcceptedObservationRecorder.SchemaVersion + "\""));

                AcceptedRuntimeObservation[] pair = observations.GroupBy(value =>
                    (value.HandKey.Hand, value.HandKey.SourceEpoch, value.Object.ObjectId,
                     value.Object.TargetId)).First(group => group.Count() > 1).Take(2).ToArray();
                var transferDiagnostic = new GLMH10101Runtime(float.MaxValue);
                transferDiagnostic.Consume(new[] { new FingerContactEvent
                {
                    Hand = pair[0].HandKey.Hand,
                    Finger = FingerContactFinger.Index,
                    ObjectId = pair[0].Object.ObjectId,
                    Type = FingerContactEventType.Down,
                    Time = pair[0].HandKey.SourceTimestampS,
                } }, pair[0].HandKey.SourceTimestampS);
                transferDiagnostic.FeedAcceptedObservation(pair[0]);
                transferDiagnostic.FeedAcceptedObservation(pair[1]);
                transferDiagnostic.FeedAcceptedObservation(pair[1]);
                var trajectory = transferDiagnostic.TrajectoryOf(pair[0].HandKey.Hand);
                Assert.AreEqual(2, trajectory.Count, "reject a repeated accepted revision");
                Assert.AreEqual(pair[1].HandKey.SourceEpoch, trajectory[1].SourceEpoch);
                Assert.AreEqual(pair[1].RelativePose.PalmWorldPositionM,
                    trajectory[1].PalmWorldPositionM, "retain the recorder's real palm pose");

                // The last automatic sample may expire before autoComplete is
                // signalled. Submit and recheck a fresh pair in the same tick.
                int beforeFreshPair = driver.palmRuntimeRecorder.AcceptedRuntimeObservations.Count;
                Assert.IsTrue(driver.StepReplay("VERIFY", "duplicate_gate",
                    ContactGraspReplayLayout.Separated,
                    observations.Max(value => value.HandKey.SourceTimestampS) + 1d / 60d,
                    leftEpoch: 2, rightEpoch: 2));
                var currentObservations = driver.palmRuntimeRecorder.AcceptedRuntimeObservations;
                Assert.Greater(currentObservations.Count, beforeFreshPair);
                AcceptedRuntimeObservation duplicate = currentObservations[currentObservations.Count - 1];
                GraspGeometryTarget duplicateTarget = driver.targets.Single(value =>
                    value.objectId == duplicate.Object.ObjectId &&
                    value.targetId == duplicate.Object.TargetId);
                Assert.IsFalse(driver.palmRuntimeRecorder.TryRecordAcceptedRuntimeObservation(
                    driver.host, duplicate.HandKey, duplicateTarget, duplicate.Object,
                    duplicate.RelativePose.TrajectoryId, duplicate.RelativePose.SampleId,
                    out _, out string duplicateReason));
                Assert.AreEqual("duplicate_runtime_observation", duplicateReason);

                driver.enabled = false;
                Assert.IsFalse(driver.host.TryGetContactFrame(SeatedHandSide.Left,
                    out _, out _, out _),
                    "disabling the experiment must revoke replay contact capability");
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
        }

        static string[] Commands(ContactGraspLabDriver driver, string scenario) =>
            driver.Records.Where(value => value.ScenarioId == scenario &&
                                 !string.IsNullOrEmpty(value.PreviewCommand))
                .Select(value => value.PreviewCommand).ToArray();
    }
}
#endif
