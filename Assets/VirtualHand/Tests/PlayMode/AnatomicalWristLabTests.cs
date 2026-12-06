// GLM-H06-122: PlayMode acceptance for the operable anatomical wrist lab.
// Unplanned mixed-angle combinations, repeated side switching, pose
// save/restore, ROM refusal, and the accepted-readback-vs-target honesty —
// everything through the ACCEPTED SubmitWrist path (no Transform writes).
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Tests
{
    public class AnatomicalWristLabTests
    {
        GameObject _root;
        AnatomicalWristLabController _lab;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            AnatomicalWristLabController.EnsureInSceneBuildSettings();
            SceneManager.LoadScene(
                AnatomicalWristLabController.LabScenePath,
                LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
            _root = GameObject.Find(
                AnatomicalWristLabController.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved AnatomicalWristLab scene loads with the root");
            _lab = _root.GetComponent<AnatomicalWristLabController>();
            Assert.That(_lab, Is.Not.Null);
            Assert.That(_lab.demo, Is.Not.Null,
                "the saved scene wires the accepted demo controller " +
                "(the ONLY write path)");
            Assert.That(_lab.EnsureWristOutputPath(), Is.True,
                "both Elena wrists are wired to the existing output presenter");
            var pair = _root.GetComponent<ControllerHandPair>();
            Assert.That(pair, Is.Not.Null);
            Assert.That(_root.GetComponent<HandInputRouter>().controllerPair,
                Is.SameAs(pair), "the Router owns the wrist presenter");
            Assert.That(pair.leftWrist.visualRoot.name, Is.EqualTo("ElenaHand_L"));
            Assert.That(pair.rightWrist.visualRoot.name, Is.EqualTo("ElenaHand_R"));

            // r1: the accepted demo session must be IN JointControl with a
            // MANUAL grant before SubmitWrist can accept anything — the
            // production EnterMode is the only way there (no grant
            // fabrication). The demo's Start() coroutine finishes AFTER
            // a few frames, so wait for LabReady first.
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_lab.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_lab.demo.LabReady, Is.True,
                "the demo production chain is ready (Host/Router/Executor)");
            Assert.That(_lab.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant" +
                " (status: " + _lab.demo.Status + ")");
            yield return null;
        }

        IEnumerator WaitForRouterOutput(SeatedHandSide side)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (_lab.LastRefusal(side) == "readback-pending" &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_lab.LastRefusal(side), Is.EqualTo("none"),
                "the authorized chain published the accepted wrist revision");
            Assert.That(_lab.TryGetManualRouterWristPose(side, out _, out _, out _),
                Is.True, "the routed output is a MANUAL source");
        }

        IEnumerator WaitForRouterPosition(SeatedHandSide side,
                                          Vector3 expectedPosition)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (_lab.TryGetManualRouterWristPose(side, out var routed,
                        out _, out _) &&
                    Vector3.Distance(routed.position, expectedPosition) < 0.0001f)
                    yield break;
                yield return null;
            }
            Assert.Fail("the Router did not publish the requested wrist position");
        }

        IEnumerator WaitForPresentedPose(SeatedHandSide side, Pose expected)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (_lab.TryGetActualWristPose(side, out var actual) &&
                    Vector3.Distance(actual.position, expected.position) < 0.0001f &&
                    Quaternion.Angle(actual.rotation, expected.rotation) < 0.1f)
                    yield break;
                yield return null;
            }
            Assert.Fail("the Elena wrist presenter did not apply the routed pose");
        }

        [UnityTest]
        public IEnumerator UnplannedMixedAngles_Accepted_ReadbackHonest()
        {
            // UNPLANNED combination: right side, mixed FE/RU/PS — not a
            // planned single-axis sweep.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(20.0, -12.0, 33.0), Is.True,
                "the mixed-angle input is accepted into the state");
            Assert.That(_lab.SubmitNext(), Is.True,
                "the composed quaternion is accepted by the authorized " +
                "SubmitWrist path; refusal=[" +
                _lab.LastRefusal(SeatedHandSide.Right) + "]");
            yield return WaitForRouterOutput(SeatedHandSide.Right);
            Assert.That(_lab.TryGetManualRouterWristPose(
                SeatedHandSide.Right, out var routerPose, out long epoch,
                out long revision), Is.True);
            yield return WaitForPresentedPose(SeatedHandSide.Right, routerPose);

            var readback = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(readback, Is.Not.Null,
                "the ACTUAL accepted pose is readable");
            // the accepted readback must match the TARGET within the
            // decomposition residual (the honesty requirement: the lab
            // shows what was accepted, not just the target)
            Assert.That(
                readback.Value.FlexionExtensionRad * 180.0 / System.Math.PI,
                Is.EqualTo(20.0).Within(1.0),
                "the accepted FE matches the target within 1 degree");
            Assert.That(
                readback.Value.RadialUlnarRad * 180.0 / System.Math.PI,
                Is.EqualTo(-12.0).Within(1.0),
                "the accepted RU matches the target within 1 degree");
            Assert.That(
                readback.Value.PronationSupinationRad * 180.0 / System.Math.PI,
                Is.EqualTo(33.0).Within(1.0),
                "the accepted PS matches the target within 1 degree");
            Assert.That(readback.Value.ResidualRad, Is.LessThan(0.01),
                "the reconstruction residual is tiny");
            Assert.That(epoch, Is.GreaterThan(0));
            Assert.That(revision, Is.GreaterThan(0));
            Assert.That(_lab.TryGetActualWristPose(
                SeatedHandSide.Right, out var actualPose), Is.True,
                "the Elena wrist presenter exposes its actual Transform pose");
            Assert.That(Vector3.Distance(actualPose.position, routerPose.position),
                Is.LessThan(0.0001f), "Router and Elena positions agree");
            Assert.That(Quaternion.Angle(actualPose.rotation, routerPose.rotation),
                Is.LessThan(0.1f), "Router and Elena rotations agree");
            Assert.That(_lab.ActualReadback(SeatedHandSide.Right), Is.Not.Null,
                "the actual Elena pose is decomposed separately from Router acceptance");
            Assert.That(_lab.RouterReadbackStatus(SeatedHandSide.Right),
                Does.Contain("MANUAL"));
        }

        [UnityTest]
        public IEnumerator WristOutput_PreservesPositionAndFingerChannels()
        {
            var side = SeatedHandSide.Left;
            var controls = new float[20];
            for (int i = 0; i < controls.Length; i++)
                controls[i] = 0.1f + i * 0.04f;
            Assert.That(_lab.demo.SubmitManual(
                NeuralifeDemoController.DemoHand.Left, controls), Is.True);

            var requestedPosition = new Vector3(-0.27f, 0.18f, 0.42f);
            Assert.That(_lab.demo.SubmitWrist(
                NeuralifeDemoController.DemoHand.Left, requestedPosition,
                Quaternion.identity), Is.True);
            yield return WaitForRouterPosition(side, requestedPosition);
            Assert.That(_lab.demo.TryGetSnapshot(side, out var before), Is.True);
            Assert.That(before.HasWrist, Is.True);
            Assert.That(before.ComposedControls20, Is.Not.Null);
            var beforeControls = before.ComposedControls20;

            _lab.SetNextSide(side);
            Assert.That(_lab.SetAnatomicalAngles(11.0, -7.0, 25.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True,
                "the anatomical wrist command is accepted through SubmitWrist");
            yield return WaitForRouterOutput(side);
            Assert.That(_lab.TryGetManualRouterWristPose(
                side, out var routedPose, out _, out _), Is.True);
            yield return WaitForPresentedPose(side, routedPose);

            Assert.That(_lab.demo.TryGetSnapshot(side, out var after), Is.True);
            Assert.That(Vector3.Distance(after.WristPositionM, requestedPosition),
                Is.LessThan(0.0001f), "the current wrist position is preserved");
            Assert.That(after.ComposedControls20, Is.EqualTo(beforeControls),
                "the wrist command leaves all 20 finger channels unchanged");
            Assert.That(_lab.TryGetActualWristPose(side, out var actual), Is.True);
            Assert.That(Vector3.Distance(actual.position, requestedPosition),
                Is.LessThan(0.0001f), "Elena receives the preserved position");
            Assert.That(Quaternion.Angle(actual.rotation, after.WristRotationXyzw),
                Is.LessThan(0.1f), "Elena receives the accepted rotation");
            Assert.That(_root.GetComponent<ControllerHandPair>().LeftSource,
                Is.EqualTo(ControllerHandPair.PoseSource.Authorized),
                "software output remains labelled as authorized software input");
        }

        [UnityTest]
        public IEnumerator DisconnectedPresenter_AuthorizedInputAdvances_ActualRigStaysPut()
        {
            var side = SeatedHandSide.Right;
            var pair = _root.GetComponent<ControllerHandPair>();
            _lab.SetNextSide(side);
            Assert.That(_lab.SetAnatomicalAngles(8.0, -6.0, 11.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitForRouterOutput(side);
            Assert.That(_lab.TryGetManualRouterWristPose(side,
                out var firstRouted, out _, out _), Is.True);
            yield return WaitForPresentedPose(side, firstRouted);

            var wristTransform = pair.rightWrist.transform;
            var beforePresenterTransform = new Pose(
                wristTransform.position, wristTransform.rotation);
            Assert.That(_lab.TryGetActualWristPose(side, out var beforeActual),
                Is.True);
            Assert.That(_lab.demo.TryGetSnapshot(side, out var beforeSnapshot),
                Is.True);
            pair.rightWrist = null; // disconnect only this wrist presenter

            _lab.SetNextSide(side);
            Assert.That(_lab.SetAnatomicalAngles(-13.0, 9.0, -16.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True,
                "the authorized MANUAL input remains admissible without its presenter");
            yield return WaitForRouterOutput(side);
            float actualDeadline = Time.realtimeSinceStartup + 5f;
            while (_lab.ActualReadback(side).HasValue &&
                   Time.realtimeSinceStartup < actualDeadline)
                yield return null; // wait for the actual sample to be cleared

            Assert.That(_lab.demo.TryGetSnapshot(side, out var afterSnapshot),
                Is.True);
            Assert.That(afterSnapshot.HasWrist, Is.True);
            Assert.That(afterSnapshot.WristSource,
                Is.EqualTo(AuthorizedHandInputSource.Manual));
            bool newerInput =
                afterSnapshot.WristEpoch > beforeSnapshot.WristEpoch ||
                (afterSnapshot.WristEpoch == beforeSnapshot.WristEpoch &&
                 afterSnapshot.WristRevision > beforeSnapshot.WristRevision);
            Assert.That(newerInput, Is.True,
                "the authorized input epoch/revision advances after disconnection");
            Assert.That(_lab.TryGetManualRouterWristPose(side, out var routed,
                out _, out _), Is.True);
            Assert.That(Quaternion.Angle(beforeActual.rotation, routed.rotation),
                Is.GreaterThan(5f),
                "the authorized routed pose moves while the presenter is disconnected");
            Assert.That(Vector3.Distance(wristTransform.position,
                beforePresenterTransform.position), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(wristTransform.rotation,
                beforePresenterTransform.rotation), Is.LessThan(0.1f),
                "the real wrist Transform does not follow the new authorized input");
            Assert.That(_lab.TryGetActualWristPose(side, out _), Is.False,
                "disconnected presenter has no actual Transform readback");
            Assert.That(_lab.ActualReadback(side), Is.Null,
                "the UI state must not retain a stale actual readback");
            Assert.That(_lab.ReadableStatus(),
                Does.Contain("RIG ACTUAL (Elena wrist Transform, software): unavailable"));

            pair.rightWrist = wristTransform.GetComponent<FirstPersonWrist>();
        }

        [UnityTest]
        public IEnumerator RepeatedSideSwitching_BothHandsIndependent()
        {
            // right first
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(15.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitForRouterOutput(SeatedHandSide.Right);

            // then LEFT with a different angle — the right side's state
            // must stay independent (side-specific slots).
            _lab.SetNextSide(SeatedHandSide.Left);
            Assert.That(_lab.SetAnatomicalAngles(-25.0, 10.0, 45.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitForRouterOutput(SeatedHandSide.Left);

            var left = _lab.AcceptedReadback(SeatedHandSide.Left);
            var right = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(left, Is.Not.Null, "left accepted");
            Assert.That(right, Is.Not.Null, "right accepted");
            Assert.That(
                left.Value.FlexionExtensionRad * 180.0 / System.Math.PI,
                Is.EqualTo(-25.0).Within(1.0),
                "the LEFT accepted FE is the left target");
            Assert.That(
                right.Value.FlexionExtensionRad * 180.0 / System.Math.PI,
                Is.EqualTo(15.0).Within(1.0),
                "the RIGHT accepted FE is untouched by the left submit " +
                "(side-specific slots)");

            // repeated switching still works
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(5.0, 5.0, 5.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True,
                "repeated side switching is accepted");
            yield return WaitForRouterOutput(SeatedHandSide.Right);
        }

        [UnityTest]
        public IEnumerator SaveRestore_RoundTripsThroughTheAuthorizedPath()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(30.0, -10.0, 60.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitForRouterOutput(SeatedHandSide.Right);

            Assert.That(_lab.SavePose(SeatedHandSide.Right, out string slot),
                Is.True, "the pose is saved into a named slot");

            // Move the wrist to a different physical position through the
            // accepted route; restoring angles must preserve this position.
            var movedPosition = new Vector3(0.31f, 0.22f, -0.19f);
            Assert.That(_lab.demo.SubmitWrist(
                NeuralifeDemoController.DemoHand.Right, movedPosition,
                Quaternion.identity), Is.True);
            yield return WaitForRouterPosition(SeatedHandSide.Right, movedPosition);

            // restore: the saved angles return AND are re-submitted
            Assert.That(_lab.RestorePose(SeatedHandSide.Right, slot),
                Is.True, "the saved pose restores through the authorized path");
            yield return WaitForRouterOutput(SeatedHandSide.Right);
            Assert.That(_lab.TryGetManualRouterWristPose(
                SeatedHandSide.Right, out var restoredPose, out _, out _), Is.True);
            yield return WaitForPresentedPose(SeatedHandSide.Right, restoredPose);
            var readback = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(readback, Is.Not.Null);
            Assert.That(
                readback.Value.PronationSupinationRad * 180.0 / System.Math.PI,
                Is.EqualTo(60.0).Within(1.0),
                "the restored PS matches the saved pose");
            Assert.That(_lab.demo.TryGetSnapshot(SeatedHandSide.Right,
                out var restored), Is.True);
            Assert.That(Vector3.Distance(restored.WristPositionM, movedPosition),
                Is.LessThan(0.0001f),
                "restoring saved angles preserves the current wrist position");
            Assert.That(_lab.TryGetActualWristPose(SeatedHandSide.Right,
                out var actual), Is.True);
            Assert.That(Vector3.Distance(actual.position, movedPosition),
                Is.LessThan(0.0001f),
                "the Elena output remains at the moved position");

            // unknown slots are refused
            Assert.That(_lab.RestorePose(SeatedHandSide.Right, "no-such-slot"),
                Is.False, "an unknown slot is a typed refusal");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Does.Contain("unknown-slot"));
        }

        [UnityTest]
        public IEnumerator RomViolation_IsRefused_StateUntouched()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(10.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitForRouterOutput(SeatedHandSide.Right);
            var lastGood = _lab.AcceptedReadback(SeatedHandSide.Right);

            // 200 degrees per channel is far outside the 135-degree ROM cone
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(200.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.False,
                "a 200-degree FE channel is OUTSIDE the accepted ROM cone " +
                "and is refused as a typed refusal");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Does.Contain("rom-violation"));

            // nonfinite angles are refused at the setter
            Assert.That(_lab.SetAnatomicalAngles(
                double.NaN, 0.0, 0.0), Is.False, "NaN is refused");
            Assert.That(_lab.SetAnatomicalAngles(
                double.PositiveInfinity, 0.0, 0.0), Is.False,
                "infinity is refused");

            yield return null;
            var after = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(after, Is.Not.Null);
            Assert.That(after.Value.FlexionExtensionRad * 180.0 /
                System.Math.PI, Is.EqualTo(10.0).Within(0.5),
                "a refused submit leaves the previously accepted pose " +
                "untouched");
        }

        [UnityTest]
        public IEnumerator ReadableStatus_ShowsProvenanceAndReadback()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(20.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitForRouterOutput(SeatedHandSide.Right);
            Assert.That(_lab.TryGetManualRouterWristPose(
                SeatedHandSide.Right, out var routedPose, out _, out _), Is.True);
            yield return WaitForPresentedPose(SeatedHandSide.Right, routedPose);
            var status = _lab.ReadableStatus();
            Assert.That(status, Does.Contain("MANUAL"),
                "the provenance label is MANUAL software command");
            Assert.That(status, Does.Contain("software-reference"),
                "the axis provenance is explicitly labelled");
            Assert.That(status, Does.Contain("CMD"),
                "the operator command draft is distinct");
            Assert.That(status, Does.Contain("AUTH INPUT"),
                "the authorized routed input is distinct");
            Assert.That(status, Does.Contain("@"),
                "the routed source timestamp is shown with epoch/revision");
            Assert.That(status, Does.Contain("RIG ACTUAL (Elena wrist Transform, software)"),
                "the actual virtual rig transform is separately labelled");
            Assert.That(status, Does.Contain("actual-auth error"),
                "the actual-to-authorized pose residual is displayed");
            Assert.That(status, Does.Contain("software rig only"),
                "the UI does not imply device measurement");
        }
    }
}
