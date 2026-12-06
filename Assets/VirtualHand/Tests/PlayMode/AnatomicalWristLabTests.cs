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
        }
    }
}
