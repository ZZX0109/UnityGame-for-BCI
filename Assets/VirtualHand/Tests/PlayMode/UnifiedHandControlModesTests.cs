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
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;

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
        public IEnumerator HostRefusesVersionedModelFrameWithoutBoundProducerIdentity()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.SynergyControl), Is.True);
            Assert.That(controller.SetSynergySourceMode(
                NeuralifeDemoController.SynergySourceMode.ModelPrediction), Is.True);
            Assert.That(controller.SetSynergyModelSourceIdentity("registered-model"), Is.True);

            var host = UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var basisAsset = Resources.Load<TextAsset>("Control/H15SyntheticBasis");
            Assert.That(basisAsset, Is.Not.Null, "the scene's frozen test basis is available");
            host.ConfigureIntent(basisAsset);

            var frame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "unbound-model", "study-build-7", controller.SynergyBasisId,
                1, 1, Time.realtimeSinceStartupAsDouble,
                new float[controller.SynergyRank], null, 0f);
            Assert.That(host.TrySubmitModelIntent(frame,
                out HandSynergyDecodeResult result, out var refusal), Is.False);
            Assert.That(result, Is.Null);
            Assert.That(refusal, Is.EqualTo(IntentFrameRefusal.SourceIdentityNotBound));
        }

        [UnityTest]
        public IEnumerator InvalidBasisReconfiguration_PreservesAcceptedProvider()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.SynergyControl), Is.True);
            Assert.That(controller.SetSynergySourceMode(
                NeuralifeDemoController.SynergySourceMode.ModelPrediction), Is.True);
            Assert.That(controller.SetSynergyModelSourceIdentity(
                "registered-model"), Is.True);

            var host = UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var coefficients = new float[controller.SynergyRank];
            var initialFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "registered-model", "study-build-7", controller.SynergyBasisId,
                1, 1, Time.realtimeSinceStartupAsDouble,
                coefficients, null, 0f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, initialFrame, out _), Is.True);

            var malformedBasis = new TextAsset("{}");
            try
            {
                Assert.Throws<ArgumentException>(() =>
                    host.ConfigureIntent(malformedBasis, "registered-model"));
            }
            finally
            {
                UnityEngine.Object.Destroy(malformedBasis);
            }

            var recoveryFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "registered-model", "study-build-7", controller.SynergyBasisId,
                1, 2, Time.realtimeSinceStartupAsDouble,
                coefficients, null, 0f);
            Assert.That(host.TrySubmitModelIntent(recoveryFrame,
                out HandSynergyDecodeResult recoveryResult, out var refusal), Is.True,
                "the original provider still accepts its next valid frame");
            Assert.That(refusal, Is.EqualTo(IntentFrameRefusal.None));
            Assert.That(recoveryResult, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator JointAndSynergySwitch_PreserveAsymmetricHandsAndWrist()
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
            var leftRotation = Quaternion.Euler(12f, -16f, 7f);

            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Left,
                leftControls), Is.True);
            Assert.That(controller.SubmitManual(NeuralifeDemoController.DemoHand.Right,
                rightControls), Is.True);
            Assert.That(controller.SubmitWrist(
                NeuralifeDemoController.DemoHand.Left, leftPosition, leftRotation), Is.True);
            Assert.That(controller.SubmitWrist(NeuralifeDemoController.DemoHand.Right,
                rightPosition, rightRotation), Is.True);
            Assert.That(controller.SubmitManual((NeuralifeDemoController.DemoHand)99,
                new float[20]), Is.False, "unknown hand enum values are refused");
            Assert.That(controller.SubmitWrist((NeuralifeDemoController.DemoHand)99,
                Vector3.zero, Quaternion.identity), Is.False,
                "unknown hand wrist frames are refused");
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
        public IEnumerator FailedModeAuthorizationLeavesNoModeAndRecovers()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True);

            var host = UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            Assert.That(host.inputRouter, Is.Not.Null);
            host.inputRouter.enabled = false;

            bool enteredSynergy;
            try
            {
                enteredSynergy = controller.EnterMode(
                    NeuralifeDemoController.DemoMode.SynergyControl);
            }
            finally
            {
                host.inputRouter.enabled = true;
            }

            Assert.That(enteredSynergy, Is.False,
                "a mode cannot report success when the production Router refuses its grant");
            Assert.That(controller.CurrentMode,
                Is.EqualTo(NeuralifeDemoController.DemoMode.None));
            Assert.That(controller.ManualGrant, Is.Null,
                "failed mode entry must leave no stale manual capability");
            StringAssert.Contains("authorization refused", controller.Status);

            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the mode recovers after the Router is available again");
            Assert.That(controller.ManualGrant, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator KeyboardPrototypeIsDisabledWhenLeavingItsMode()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();

            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.KeyboardPrototype), Is.True);
            var keyboardRoot = UnityEngine.GameObject.Find("R20_KeyboardPrototype");
            Assert.That(keyboardRoot, Is.Not.Null);
            Assert.That(keyboardRoot.activeSelf, Is.True);

            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True);
            Assert.That(keyboardRoot.activeSelf, Is.False,
                "the previous mode's keyboard source must be deactivated");
            Assert.That(controller.StepKeyboard(), Is.False,
                "the keyboard source cannot submit after Joint mode takes ownership");
        }

        [UnityTest]
        public IEnumerator OpenPoseIkTargetDoesNotIntroduceFingerFlexion()
        {
            yield return LoadHub();
            var controller = UnityEngine.Object.FindAnyObjectByType<NeuralifeDemoController>();
            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True);

            var openControls = new float[20];
            for (int channel = 3; channel < openControls.Length; channel += 4)
                openControls[channel] = 0.5f;
            Assert.That(controller.SubmitManual(
                NeuralifeDemoController.DemoHand.Left, openControls), Is.True);
            yield return null;
            Assert.That(controller.EnterMode(
                NeuralifeDemoController.DemoMode.IkControl), Is.True, controller.Status);

            var leftDriver = UnityEngine.Object.FindObjectsByType<
                Neuralife.VirtualHand.HandRigDriver>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Single(driver => driver.IsMirrored);
            var sampler = leftDriver.GetComponent<ElenaSkinContactSampler>();
            Assert.That(sampler, Is.Not.Null);
            Assert.That(sampler.TryGetTipTransform((FingerContactFinger)1,
                out var indexTip, out string tipRefusal), Is.True, tipRefusal);

            float metersPerLocalUnit = leftDriver.transform
                .TransformVector(Vector3.right).magnitude;
            Vector3 targetM = leftDriver.transform.InverseTransformPoint(indexTip.position) *
                metersPerLocalUnit;
            var targets = new[]
            {
                new FingertipIkTarget { Digit = 1, Position = targetM }
            };
            Assert.That(controller.SubmitIkTargets(
                NeuralifeDemoController.DemoHand.Left, 1,
                Time.realtimeSinceStartupAsDouble, targets, out var result), Is.True,
                controller.LastIkStatus(NeuralifeDemoController.DemoHand.Left));
            Assert.That(result, Is.Not.Null);
            Assert.That(result.AllReached, Is.True);
            var solvedControls = result.Controls;
            Assert.That(solvedControls[4], Is.EqualTo(openControls[4]).Within(1e-4f),
                "an index target at its open-pose position must not create MCP flexion");
            Assert.That(solvedControls[5], Is.EqualTo(openControls[5]).Within(1e-4f),
                "an index target at its open-pose position must not create PIP flexion");

            var readback = controller.LastIkActualReadback(
                NeuralifeDemoController.DemoHand.Left);
            float deadline = Time.realtimeSinceStartup + 2f;
            while (readback != null && !readback.ActualCaptured &&
                   string.IsNullOrEmpty(readback.Refusal) &&
                   Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                readback = controller.LastIkActualReadback(
                    NeuralifeDemoController.DemoHand.Left);
            }
            Assert.That(readback, Is.Not.Null);
            Assert.That(readback.ActualCaptured, Is.True,
                readback.Refusal ?? controller.LastIkStatus(
                    NeuralifeDemoController.DemoHand.Left));
            Assert.That(readback.Tips.Single().ActualResidualM, Is.LessThan(1e-3f));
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
            var assistance = new float[controller.SynergyRank];
            assistance[0] = 0.04f;
            double synergyTimestamp = Time.realtimeSinceStartupAsDouble;
            var modelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                42, 1, synergyTimestamp, coefficients, assistance, 0.5f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, modelFrame,
                out HandSynergyDecodeResult synergyResult), Is.True);
            Assert.That(synergyResult, Is.Not.Null);
            Assert.That(controller.Controls(NeuralifeDemoController.DemoHand.Right),
                Is.EqualTo(synergyResult.FinalOutput),
                "the accepted controller cache changes only after Host acceptance");
            float deadline = Time.realtimeSinceStartup + 2f;
            AuthorizedHandInputSnapshot synergySnapshot = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller.TryGetSnapshot(SeatedHandSide.Right, out synergySnapshot);
                if (synergySnapshot.Source == AuthorizedHandInputSource.Assistance)
                    break;
                yield return null;
            }
            Assert.That(synergySnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Assistance));
            Assert.That(synergySnapshot.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(synergySnapshot.HasWrist, Is.True);
            var synergyLane = synergySnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference);
            Assert.That(synergyLane.SourceId,
                Is.EqualTo("model-prediction:study-model-v1@study-build-7:inference"));
            Assert.That(synergyLane.ProducerSourceId, Is.EqualTo("study-model-v1"));
            Assert.That(synergyLane.ProducerCategory, Is.EqualTo("model-prediction"));
            Assert.That(synergyLane.ProducerVersion, Is.EqualTo("study-build-7"));
            Assert.That(synergyLane.Epoch, Is.EqualTo(42));
            Assert.That(synergyLane.Revision, Is.EqualTo(1));
            Assert.That(synergyLane.TimestampS, Is.EqualTo(synergyTimestamp).Within(1e-6));
            var assistanceLane = synergySnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Assistance);
            Assert.That(assistanceLane.SourceId,
                Is.EqualTo("model-prediction:study-model-v1@study-build-7:assistance"));
            Assert.That(assistanceLane.ProducerSourceId, Is.EqualTo("study-model-v1"));
            Assert.That(assistanceLane.ProducerCategory, Is.EqualTo("model-prediction"));
            Assert.That(assistanceLane.ProducerVersion, Is.EqualTo("study-build-7"));
            Assert.That(assistanceLane.Epoch, Is.EqualTo(42));
            Assert.That(assistanceLane.Revision, Is.EqualTo(1));
            Assert.That(assistanceLane.TimestampS, Is.EqualTo(synergyTimestamp).Within(1e-6));
            var manualWristLane = synergySnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Manual);
            Assert.That(manualWristLane.HasWrist, Is.True);
            Assert.That(manualWristLane.HasControls, Is.False,
                "the wrist-only manual grant cannot override inferred fingers");
            Assert.That(manualWristLane.Controls20, Is.Null);
            Assert.That(Quaternion.Angle(synergySnapshot.WristRotationXyzw,
                wristRotation), Is.LessThan(0.5f));
            var leftUserLatent = new float[controller.SynergyRank];
            leftUserLatent[0] = 0.02f;
            double leftModelTimestamp = Time.realtimeSinceStartupAsDouble;
            var leftModelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                7, 1, leftModelTimestamp, leftUserLatent, null, 0f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Left, leftModelFrame, out var leftModelResult),
                Is.True);
            Assert.That(controller.Controls(NeuralifeDemoController.DemoHand.Left),
                Is.EqualTo(leftModelResult.FinalOutput));
            deadline = Time.realtimeSinceStartup + 2f;
            AuthorizedHandInputSnapshot leftModelSnapshot = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller.TryGetSnapshot(SeatedHandSide.Left, out leftModelSnapshot);
                if (leftModelSnapshot.Source == AuthorizedHandInputSource.Inference)
                    break;
                yield return null;
            }
            Assert.That(leftModelSnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Inference));
            var leftModelLane = leftModelSnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference);
            Assert.That(leftModelLane.Epoch, Is.EqualTo(7));
            Assert.That(leftModelLane.Revision, Is.EqualTo(1));
            Assert.That(leftModelLane.TimestampS, Is.EqualTo(leftModelTimestamp).Within(1e-6));
            Assert.That(leftModelSnapshot.ComposedControls20,
                Is.EqualTo(leftModelResult.FinalOutput));
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var rightAfterLeft),
                Is.True);
            Assert.That(rightAfterLeft.ProductionWrites, Is.EqualTo(synergySnapshot.ProductionWrites),
                "a left model frame must not publish a right-hand write");
            Assert.That(rightAfterLeft.ComposedControls20,
                Is.EqualTo(synergySnapshot.ComposedControls20));

            var routedBeforeIk = (float[])synergySnapshot.ComposedControls20.Clone();
            var hosts = UnityEngine.Object.FindObjectsByType<VirtualHandHost>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.That(hosts.Length, Is.EqualTo(1), "the integration keeps one Host");
            var host = hosts[0];
            var wrongSourceFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "unregistered-model", "study-build-7", controller.SynergyBasisId,
                43, 1, Time.realtimeSinceStartupAsDouble, coefficients, assistance, 0.5f);
            Assert.That(host.TrySubmitModelIntent(wrongSourceFrame,
                out HandSynergyDecodeResult wrongSourceResult, out var sourceRefusal), Is.False);
            Assert.That(sourceRefusal, Is.EqualTo(IntentFrameRefusal.SourceIdentityMismatch));
            Assert.That(wrongSourceResult, Is.Null);
            var wrongBasisFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", "wrong-basis",
                43, 1, Time.realtimeSinceStartupAsDouble, coefficients, assistance, 0.5f);
            Assert.That(host.TrySubmitModelIntent(wrongBasisFrame,
                out HandSynergyDecodeResult wrongBasisResult, out var basisRefusal), Is.False);
            Assert.That(basisRefusal, Is.EqualTo(IntentFrameRefusal.BasisMismatch));
            Assert.That(wrongBasisResult, Is.Null);
            var duplicateModelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                42, 1, synergyTimestamp, coefficients, assistance, 0.5f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, duplicateModelFrame, out _), Is.False,
                "same-epoch duplicate model frames are refused");
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right,
                out var afterDuplicate), Is.True);
            Assert.That(afterDuplicate.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference).Revision, Is.EqualTo(1));
            Assert.That(afterDuplicate.ComposedControls20, Is.EqualTo(routedBeforeIk));

            var liveModelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                43, 1, Time.realtimeSinceStartupAsDouble,
                coefficients, assistance, 0.5f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, liveModelFrame,
                out var liveModelResult), Is.True);
            Assert.That(liveModelResult, Is.Not.Null);
            var acceptedBeforeTimestampReject = controller.Controls(
                NeuralifeDemoController.DemoHand.Right);

            var staleModelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                44, 1, Time.realtimeSinceStartupAsDouble - 1d,
                coefficients, assistance, 0.5f);
            Assert.That(host.TrySubmitModelIntent(staleModelFrame,
                out HandSynergyDecodeResult staleModelResult,
                out var staleModelRefusal), Is.False);
            Assert.That(staleModelRefusal,
                Is.EqualTo(IntentFrameRefusal.TimestampStale));
            Assert.That(staleModelResult, Is.Null);

            var futureModelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                44, 1, Time.realtimeSinceStartupAsDouble + 1d,
                coefficients, assistance, 0.5f);
            Assert.That(host.TrySubmitModelIntent(futureModelFrame,
                out HandSynergyDecodeResult futureModelResult,
                out var futureModelRefusal), Is.False);
            Assert.That(futureModelRefusal,
                Is.EqualTo(IntentFrameRefusal.TimestampFuture));
            Assert.That(futureModelResult, Is.Null);
            Assert.That(controller.Controls(NeuralifeDemoController.DemoHand.Right),
                Is.EqualTo(acceptedBeforeTimestampReject),
                "stale and future frames do not mutate the accepted pose");

            var recoveredModelFrame = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                44, 1, Time.realtimeSinceStartupAsDouble,
                coefficients, assistance, 0.5f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, recoveredModelFrame,
                out var recoveredModelResult), Is.True,
                "a live frame recovers after stale/future refusals");
            Assert.That(controller.Controls(NeuralifeDemoController.DemoHand.Right),
                Is.EqualTo(recoveredModelResult.FinalOutput));

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.IkControl), Is.True);
            yield return null;
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var held), Is.True);
            Assert.That(held.HasWrist, Is.True, "manual wrist remains independent of inferred fingers");
            Assert.That(held.WristSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(held.ComposedControls20, Is.EqualTo(routedBeforeIk));

            var rightDriver = UnityEngine.Object.FindObjectsByType<HandRigDriver>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single(
                    driver => !driver.IsMirrored);
            var rightSampler = rightDriver.GetComponent<ElenaSkinContactSampler>();
            Assert.That(rightSampler, Is.Not.Null);
            Assert.That(rightSampler.TryGetTipTransform(FingerContactFinger.Index,
                out Transform rightIndexMarker, out _), Is.True);
            float rightMetricScale =
                rightDriver.transform.TransformVector(Vector3.right).magnitude;
            var indexTip = controller.IkTargetBindPosition(
                NeuralifeDemoController.DemoHand.Right, 1);
            Vector3 boundRightMarkerM =
                rightDriver.transform.InverseTransformPoint(rightIndexMarker.position) *
                rightMetricScale;
            Assert.That(Vector3.Distance(indexTip, boundRightMarkerM),
                Is.LessThan(1e-4f),
                "H05 bind target is the authored fingertip end marker, not the distal joint origin");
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
            Assert.That(ikLane.ProducerSourceId, Is.EqualTo("fingertip-ik"));
            Assert.That(ikLane.ProducerCategory, Is.EqualTo("software-solver"));
            Assert.That(ikLane.ProducerVersion, Is.EqualTo("H05-102-38bc5f3+h02-endmarker-adapter-r1"));
            Assert.That(ikLane.SourceId,
                Is.EqualTo("software-solver:fingertip-ik@H05-102-38bc5f3+h02-endmarker-adapter-r1:inference"));
            Assert.That(ikLane.TimestampS, Is.EqualTo(ikTimestamp).Within(1e-6));
            deadline = Time.realtimeSinceStartup + 2f;
            NeuralifeDemoController.FingertipIkActualReadback rightActual = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                rightActual = controller.LastIkActualReadback(
                    NeuralifeDemoController.DemoHand.Right);
                if (rightActual != null && rightActual.ActualCaptured)
                    break;
                yield return null;
            }
            Assert.That(rightActual, Is.Not.Null);
            Assert.That(rightActual.ActualCaptured, Is.True,
                rightActual.Refusal ?? controller.LastIkStatus(
                    NeuralifeDemoController.DemoHand.Right));
            var actualRightIndex = rightActual.Tips.Single(tip => tip.Digit == 1);
            Vector3 routedRightMarkerM =
                rightDriver.transform.InverseTransformPoint(rightIndexMarker.position) *
                rightMetricScale;
            Assert.That(Vector3.Distance(actualRightIndex.ActualM, routedRightMarkerM),
                Is.LessThan(1e-5f),
                "Actual must sample the existing Elena fingertip end marker");
            Assert.That(actualRightIndex.PredictedM,
                Is.EqualTo(ikResult.Tips.Single(tip => tip.Digit == 1).AchievedPosition));
            var accepted = (float[])ikSnapshot.ComposedControls20.Clone();
            var staleDirectProposal = new DirectControlProposalFrame(
                SeatedHandSide.Right, "fingertip-ik", "H05-102-38bc5f3+h02-endmarker-adapter-r1",
                2, 1, Time.realtimeSinceStartupAsDouble - 1d, accepted);
            Assert.That(host.TrySubmitControlProposal(staleDirectProposal,
                out var staleDirectRefusal), Is.False);
            Assert.That(staleDirectRefusal,
                Is.EqualTo(DirectControlProposalRefusal.TimestampStale));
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
            var leftIndexTip = controller.IkTargetBindPosition(
                NeuralifeDemoController.DemoHand.Left, 1);
            var leftTargets = new List<FingertipIkTarget>
            {
                new FingertipIkTarget
                {
                    Digit = 1,
                    Position = leftIndexTip + new Vector3(0f, -0.002f, 0f),
                }
            };
            double leftIkTimestamp = Time.realtimeSinceStartupAsDouble;
            Assert.That(controller.SubmitIkTargets(
                NeuralifeDemoController.DemoHand.Left, 1, leftIkTimestamp,
                leftTargets, out var leftIkResult), Is.True,
                controller.LastIkStatus(NeuralifeDemoController.DemoHand.Left));
            Assert.That(leftIkResult.AllReached, Is.True);
            deadline = Time.realtimeSinceStartup + 2f;
            AuthorizedHandInputSnapshot leftIkSnapshot = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                controller.TryGetSnapshot(SeatedHandSide.Left, out leftIkSnapshot);
                if (leftIkSnapshot.Source == AuthorizedHandInputSource.Inference &&
                    leftIkSnapshot.Lanes.Any(l => l.Source == AuthorizedHandInputSource.Inference && l.Active))
                    break;
                yield return null;
            }
            Assert.That(leftIkSnapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Inference));
            var leftDriver = UnityEngine.Object.FindObjectsByType<HandRigDriver>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single(
                    driver => driver.IsMirrored);
            var leftSampler = leftDriver.GetComponent<ElenaSkinContactSampler>();
            Assert.That(leftSampler, Is.Not.Null);
            Assert.That(leftSampler.TryGetTipTransform(FingerContactFinger.Index,
                out Transform leftIndexMarker, out _), Is.True);
            float leftMetricScale =
                leftDriver.transform.TransformVector(Vector3.right).magnitude;
            deadline = Time.realtimeSinceStartup + 2f;
            NeuralifeDemoController.FingertipIkActualReadback leftActual = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                leftActual = controller.LastIkActualReadback(
                    NeuralifeDemoController.DemoHand.Left);
                if (leftActual != null && leftActual.ActualCaptured)
                    break;
                yield return null;
            }
            Assert.That(leftActual, Is.Not.Null);
            Assert.That(leftActual.ActualCaptured, Is.True,
                leftActual.Refusal ?? controller.LastIkStatus(
                    NeuralifeDemoController.DemoHand.Left));
            var actualLeftIndex = leftActual.Tips.Single(tip => tip.Digit == 1);
            Vector3 routedLeftMarkerM =
                leftDriver.transform.InverseTransformPoint(leftIndexMarker.position) *
                leftMetricScale;
            Assert.That(Vector3.Distance(actualLeftIndex.ActualM, routedLeftMarkerM),
                Is.LessThan(1e-5f),
                "left Actual must sample its own Elena fingertip end marker");
            var leftIkLane = leftIkSnapshot.Lanes.First(l =>
                l.Source == AuthorizedHandInputSource.Inference);
            Assert.That(leftIkLane.SourceId,
                Is.EqualTo("software-solver:fingertip-ik@H05-102-38bc5f3+h02-endmarker-adapter-r1:inference"));
            Assert.That(leftIkLane.TimestampS, Is.EqualTo(leftIkTimestamp).Within(1e-6));
            Assert.That(controller.TryGetSnapshot(SeatedHandSide.Right, out var rightAfterLeftIk),
                Is.True);
            Assert.That(rightAfterLeftIk.ProductionWrites, Is.EqualTo(ikSnapshot.ProductionWrites),
                "a left solver proposal must not publish a right-hand write");
            Assert.That(rightAfterLeftIk.ComposedControls20, Is.EqualTo(accepted));

            Assert.That(controller.EnterMode(NeuralifeDemoController.DemoMode.SynergyControl), Is.True);
            Assert.That(controller.SetSynergySourceMode(
                NeuralifeDemoController.SynergySourceMode.ModelPrediction), Is.True);
            Assert.That(controller.SetSynergyModelSourceIdentity("study-model-v1"), Is.True);
            var replayedOldEpoch = new LowDimensionalIntentFrame(
                SeatedHandSide.Right, IntentSourceCategory.ModelPrediction,
                "study-model-v1", "study-build-7", controller.SynergyBasisId,
                42, 1, synergyTimestamp, coefficients, assistance, 0.5f);
            Assert.That(controller.SubmitModelPrediction(
                NeuralifeDemoController.DemoHand.Right, replayedOldEpoch, out _), Is.False,
                "Host reuses the producer watermark after mode reconfiguration");
        }
    }
}
