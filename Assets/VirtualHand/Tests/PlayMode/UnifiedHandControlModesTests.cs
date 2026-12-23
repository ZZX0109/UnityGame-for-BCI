using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// Focused H02 acceptance cases for the existing single Host/Router/Driver
    /// path. All motion evidence from this fixture is software simulation.
    /// </summary>
    public sealed class UnifiedHandControlModesTests
    {
        const string HubScene = "Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity";

        IEnumerator LoadHub()
        {
            var load = SceneManager.LoadSceneAsync(HubScene, LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null, "DemoHub must be in EditorBuildSettings");
            while (!load.isDone)
                yield return null;
            NeuralifeDemoController controller = null;
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
                if (controller != null && controller.LabReady)
                    break;
                yield return null;
            }
            Assert.That(controller, Is.Not.Null, "DemoHub controller exists");
            Assert.That(controller.LabReady, Is.True, controller.Status);
        }

        static void AssertPose(NeuralifeDemoController controller,
            SeatedHandSide side, float[] controls, Vector3 wristPosition,
            Quaternion wristRotation)
        {
            Assert.That(controller.TryGetSnapshot(side, out var snapshot), Is.True);
            Assert.That(snapshot.Active, Is.True, side + " has a routed final pose");
            Assert.That(snapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(snapshot.HasWrist, Is.True);
            Assert.That(snapshot.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(Vector3.Distance(snapshot.WristPositionM, wristPosition),
                Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(snapshot.WristRotationXyzw, wristRotation),
                Is.LessThan(0.5f));
            Assert.That(snapshot.ComposedControls20, Is.Not.Null);
            Assert.That(snapshot.ComposedControls20.Length, Is.EqualTo(20));
            for (int i = 0; i < 20; i++)
                Assert.That(snapshot.ComposedControls20[i],
                    Is.EqualTo(controls[i]).Within(1e-4f), side + " channel " + i);
        }

        [UnityTest]
        public IEnumerator JointAndSynergySwitch_PreserveAsymmetricHandsAndAnatomicalWrist()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);

            var leftControls = Enumerable.Range(0, 20)
                .Select(i => 0.17f + i * 0.021f).ToArray();
            var rightControls = Enumerable.Range(0, 20)
                .Select(i => 0.81f - i * 0.019f).ToArray();
            var leftPosition = new Vector3(0.03f, -0.02f, 0.04f);
            var rightPosition = new Vector3(-0.05f, 0.06f, -0.01f);
            var rightRotation = Quaternion.Euler(-14f, 26f, 8f);
            var anatomical = new AnatomicalWristPose
            {
                PronationSupinationRad = 0.24,
                FlexionExtensionRad = -0.18,
                RadialUlnarRad = 0.11,
                ResidualRad = 0d,
            };
            var leftRotation = new AnatomicalWristMotionMapper(
                AnatomicalWristCalibration.Neutral(WristSide.Left),
                AnatomicalWristMotionMapper.ProvenanceSoftwareReference)
                .ComposeCommand(anatomical);

            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left,
                leftControls), Is.True);
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Right,
                rightControls), Is.True);
            Assert.That(controller.SubmitSoftwareReferenceWrist(
                NeuralifeDemoController.DemoHand.Left, leftPosition, anatomical), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Right,
                rightPosition, rightRotation), Is.True);
            Assert.That(controller.WristMappingProvenance,
                Is.EqualTo(AnatomicalWristMotionMapper.ProvenanceSoftwareReference));
            yield return null;

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.SynergyControl), Is.True);
            yield return null;
            AssertPose(controller, SeatedHandSide.Left, leftControls,
                leftPosition, leftRotation);
            AssertPose(controller, SeatedHandSide.Right, rightControls,
                rightPosition, rightRotation);

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            yield return null;
            AssertPose(controller, SeatedHandSide.Left, leftControls,
                leftPosition, leftRotation);
            AssertPose(controller, SeatedHandSide.Right, rightControls,
                rightPosition, rightRotation);
        }

        [UnityTest]
        public IEnumerator InferenceAndIk_KeepManualWristsAndRejectStaleProposal()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.JointControl), Is.True);
            var rightControls = Enumerable.Range(0, 20)
                .Select(i => 0.12f + i * 0.023f).ToArray();
            var wristPosition = new Vector3(0.04f, 0.03f, -0.02f);
            var wristRotation = Quaternion.Euler(10f, -22f, 31f);
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Right,
                rightControls), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Right,
                wristPosition, wristRotation), Is.True);
            yield return null;

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.SynergyControl), Is.True);
            Assert.That(controller.SetSynergySourceMode(
                NeuralifeDemoController.SynergySourceMode.ModelPrediction), Is.True);
            Assert.That(controller.SetSynergyModelSourceIdentity("study-model-v1"), Is.True);
            Assert.That(controller.SynergyRank, Is.GreaterThan(0));
            yield return null;
            yield return null;
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right,
                out var heldOnly), Is.True);
            Assert.That(heldOnly.HasWrist, Is.True);
            long heldRevision = heldOnly.ProductionWrites;
            yield return null;
            yield return null;
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right,
                out var stillHeld), Is.True);
            Assert.That(stillHeld.ProductionWrites, Is.EqualTo(heldRevision),
                "a stable held finger pose must not publish a new final revision each frame");
            var coefficients = new float[controller.SynergyRank];
            double synergyTimestamp = Time.realtimeSinceStartupAsDouble;
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, 1, "study-model-v1",
                synergyTimestamp, coefficients, null, 0f,
                out HandSynergyDecodeResult synergyResult), Is.True);
            Assert.That(synergyResult, Is.Not.Null);
            float deadline = Time.realtimeSinceStartup + 2f;
            AuthorizedHandInputSnapshot synergySnapshot = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller.TryGetSnapshot(SeatedHandSide.Right, out synergySnapshot);
                if (synergySnapshot.Source == AuthorizedHandInputSource.Inference)
                    break;
                yield return null;
            }
            Assert.That(synergySnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Inference));
            Assert.That(synergySnapshot.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(synergySnapshot.HasWrist, Is.True);
            var synergyLane = synergySnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference);
            Assert.That(synergyLane.SourceId, Is.EqualTo("study-model-v1:inference"));
            Assert.That(synergyLane.Revision, Is.EqualTo(1));
            Assert.That(synergyLane.TimestampS, Is.EqualTo(synergyTimestamp).Within(1e-6));
            var manualWristLane = synergySnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manualWristLane.HasWrist, Is.True);
            Assert.That(manualWristLane.HasControls, Is.False,
                "the wrist-only manual grant cannot override inferred fingers");
            Assert.That(manualWristLane.Controls20, Is.Null);
            Assert.That(Quaternion.Angle(synergySnapshot.WristRotationXyzw,
                wristRotation), Is.LessThan(0.5f));

            var routedBeforeIk = (float[])synergySnapshot.ComposedControls20.Clone();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.IkControl), Is.True);
            yield return null;
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var held), Is.True);
            Assert.That(held.HasWrist, Is.True, "manual wrist remains independent of inferred fingers");
            Assert.That(held.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(held.ComposedControls20, Is.EqualTo(routedBeforeIk));

            var indexTip = controller.IkTargetBindPosition(
                NeuralifeDemoController.DemoHand.Right, 1);
            var targets = new List<FingertipIkTarget>
            {
                new FingertipIkTarget
                {
                    Digit = 1,
                    Position = indexTip + new Vector3(0f, -0.002f, 0f),
                }
            };
            double ikTimestamp = Time.realtimeSinceStartupAsDouble;
            Assert.That(controller.SubmitIkTargets(
                NeuralifeDemoController.DemoHand.Right, 1,
                ikTimestamp, targets,
                out FingertipIkResult ikResult), Is.True, controller.LastIkStatus(
                    NeuralifeDemoController.DemoHand.Right));
            Assert.That(ikResult.AllReached, Is.True);
            deadline = Time.realtimeSinceStartup + 2f;
            AuthorizedHandInputSnapshot ikSnapshot = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller.TryGetSnapshot(SeatedHandSide.Right, out ikSnapshot);
                if (ikSnapshot.Source == AuthorizedHandInputSource.Inference &&
                    ikSnapshot.Lanes.Any(l => l.Source == AuthorizedHandInputSource.Inference && l.Active))
                    break;
                yield return null;
            }
            Assert.That(ikSnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Inference));
            Assert.That(ikSnapshot.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            var ikLane = ikSnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference);
            Assert.That(ikLane.SourceId, Is.EqualTo("fingertip-ik:inference"));
            Assert.That(ikLane.TimestampS, Is.EqualTo(ikTimestamp).Within(1e-6));
            var accepted = (float[])ikSnapshot.ComposedControls20.Clone();
            Assert.That(controller.SubmitIkTargets(
                NeuralifeDemoController.DemoHand.Right, 2,
                Time.realtimeSinceStartupAsDouble - 1d, targets, out _), Is.False,
                "stale target timestamps are rejected before the provider accepts a frame");
            yield return null;
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var afterReject), Is.True);
            Assert.That(afterReject.Source, Is.EqualTo(AuthorizedHandInputSource.Inference));
            Assert.That(afterReject.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference).Revision, Is.EqualTo(1));
            Assert.That(afterReject.ComposedControls20, Is.EqualTo(accepted));
            Assert.That(controller.LastIkResult(
                NeuralifeDemoController.DemoHand.Right), Is.SameAs(ikResult));
        }
    }
}
