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
            Assert.That(_root.transform.Find("ElenaHand_L"), Is.Not.Null,
                "the saved scene instantiates the LEFT Elena hand");
            Assert.That(_root.transform.Find("ElenaHand_R"), Is.Not.Null,
                "the saved scene instantiates the RIGHT Elena hand");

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
            yield return null;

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
        }

        [UnityTest]
        public IEnumerator RepeatedSideSwitching_BothHandsIndependent()
        {
            // right first
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(15.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            // then LEFT with a different angle — the right side's state
            // must stay independent (side-specific slots).
            _lab.SetNextSide(SeatedHandSide.Left);
            Assert.That(_lab.SetAnatomicalAngles(-25.0, 10.0, 45.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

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
        }

        [UnityTest]
        public IEnumerator SaveRestore_RoundTripsThroughTheAuthorizedPath()
        {
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(30.0, -10.0, 60.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            Assert.That(_lab.SavePose(SeatedHandSide.Right, out string slot),
                Is.True, "the pose is saved into a named slot");

            // move the side elsewhere
            Assert.That(_lab.SetAnatomicalAngles(0.0, 0.0, 0.0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return null;

            // restore: the saved angles return AND are re-submitted
            Assert.That(_lab.RestorePose(SeatedHandSide.Right, slot),
                Is.True, "the saved pose restores through the authorized path");
            yield return null;
            var readback = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(readback, Is.Not.Null);
            Assert.That(
                readback.Value.PronationSupinationRad * 180.0 / System.Math.PI,
                Is.EqualTo(60.0).Within(1.0),
                "the restored PS matches the saved pose");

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
            yield return null;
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
            yield return null;
            var status = _lab.ReadableStatus();
            Assert.That(status, Does.Contain("MANUAL"),
                "the provenance label is MANUAL software command");
            Assert.That(status, Does.Contain("software-reference"),
                "the axis provenance is explicitly labelled");
            Assert.That(status, Does.Contain("accepted"),
                "the status shows the accepted readback");
        }        // ---- r2 (review hour17): ACTUAL readback from the chain --------

        /// <summary>r2: the readback is ASYNCHRONOUS - the authorized chain
        /// publishes the accepted frame on a later tick. Wait for it.</summary>
        IEnumerator WaitReadback(SeatedHandSide side)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (_lab.LastRefusal(side) == "readback-pending" &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_lab.LastRefusal(side), Is.EqualTo("none"),
                "the authorized chain published the accepted wrist frame");
        }

        [UnityTest]
        public IEnumerator ActualReadback_ComesFromAuthorizedChain_NotCommand()
        {
            // r2: submit two DIFFERENT poses; after each, the readback must
            // match the ACCEPTED chain snapshot (rotation and position) -
            // the position must be the chain's, not the hardcoded default.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(0, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True, "first submit accepted");
            yield return WaitReadback(SeatedHandSide.Right);
            var first = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That(first, Is.Not.Null,
                "the chain snapshot's position is exposed as ACTUAL");
            Assert.That(first.Value, Is.Not.EqualTo(Vector3.zero),
                "the ACTUAL position is a real submitted position, not zero");
            // the position stays the chain's own on the NEXT submit too:
            // submit a different rotation and compare the two readbacks
            Assert.That(_lab.SetAnatomicalAngles(15, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True, "second submit accepted");

            // a different wrist rotation: the position must NOT teleport
            // to a hardcoded value; it stays the chain's own
            Assert.That(_lab.SetAnatomicalAngles(15, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True, "second submit accepted");
            yield return WaitReadback(SeatedHandSide.Right);
            var second = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That(Vector3.Distance(second.Value, first.Value),
                Is.LessThan(1e-6f),
                "the position persists from the chain, not from a constant");
            yield return null;
        }

        [UnityTest]
        public IEnumerator FingerWristDecoupling_UnderDifferentWristPositions()
        {
            // r2: move the wrist to TWO different positions; after each,
            // the finger channels stay the operator's own (decoupling)
            // and the accepted readback tracks each new position.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(0, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            var fingersBefore = _lab.demo.Controls(NeuralifeDemoController.DemoHand.Right);

            Assert.That(_lab.SetAnatomicalAngles(25, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            var firstPos = _lab.ActualPositionReadback(SeatedHandSide.Right);

            // physically move the wrist: a different position, same fingers
            Assert.That(_lab.demo.SubmitWrist(
                NeuralifeDemoController.DemoHand.Right,
                firstPos.Value + new Vector3(0.02f, 0.01f, 0f),
                Quaternion.identity), Is.True,
                "the wrist moves to a second position");
            for (int i = 0; i < 3; i++) yield return null;
            var fingersAfter = _lab.demo.Controls(NeuralifeDemoController.DemoHand.Right);

            Assert.That(fingersAfter, Is.EqualTo(fingersBefore),
                "the 20 finger channels survive the wrist move unchanged");
            // the manual move happened OUTSIDE the lab: mark the readback
            // pending so the refresh pulls the NEW chain position
            _lab.MarkReadbackPending(SeatedHandSide.Right);
            _lab.RefreshAllReadbacks();
            yield return WaitReadback(SeatedHandSide.Right);
            var movedPos = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That((movedPos.Value - firstPos.Value).magnitude,
                Is.GreaterThan(0.01f),
                "the second accepted position is genuinely different");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SaveRestore_HoldsAcrossDifferentWristPositions()
        {
            // r2: save at wrist position A, move to B, restore - the
            // restored pose must be the SAVED pose (angles) AND the
            // current chain position must reflect B's acceptance, not A's.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetAnatomicalAngles(10, 0, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            Assert.That(_lab.SavePose(SeatedHandSide.Right, out var slot), Is.True,
                "the pose saves under a slot id");

            Assert.That(_lab.SetAnatomicalAngles(30, 5, 0), Is.True);
            Assert.That(_lab.SubmitNext(), Is.True);
            yield return WaitReadback(SeatedHandSide.Right);
            var posAtB = _lab.ActualPositionReadback(SeatedHandSide.Right);

            Assert.That(_lab.RestorePose(SeatedHandSide.Right, slot), Is.True,
                "the restore replays the saved angles");
            yield return WaitReadback(SeatedHandSide.Right);
            var restored = _lab.AcceptedReadback(SeatedHandSide.Right);
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.Value.FlexionExtensionRad,
                Is.EqualTo(10.0 * System.Math.PI / 180.0).Within(1e-4),
                "the saved FE angle is the one restored");
            var posAfterRestore = _lab.ActualPositionReadback(SeatedHandSide.Right);
            Assert.That((posAfterRestore.Value - posAtB.Value).magnitude,
                Is.LessThan(0.05f),
                "the restore does not teleport the wrist away from the " +
                "current chain position");
            yield return null;
        }
    }
}
