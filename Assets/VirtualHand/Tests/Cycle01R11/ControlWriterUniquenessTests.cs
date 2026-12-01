using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class ControlWriterUniquenessTests
    {
        [Test]
        public void CompetingWritersAndDisablingRouterCannotMoveClaimedHand()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(index: 35), h.Pose(), 1);
            var index = ActualRigDriveTests.Bone(h.Left, "index_01");
            var frozen = index.localRotation;
            var hand = h.Root.AddComponent<ControllerHandPair>();
            hand.leftHand = h.Left;
            var wristObject = new GameObject("Controller wrist");
            wristObject.transform.SetParent(h.Root.transform, false);
            hand.trackingOrigin = h.Root.transform;
            hand.leftWrist = wristObject.AddComponent<FirstPersonWrist>();
            var visual = new GameObject("Controller visual");
            visual.transform.SetParent(wristObject.transform, false);
            hand.leftWrist.visualRoot = visual.transform;
            var grip = new ControllerHandPair.GripSample { tracked = true, grip = 1, pose = Pose.identity };
            hand.ApplyControllerSamples(grip, default);
            Assert.That(hand.LeftSource, Is.EqualTo(ControllerHandPair.PoseSource.Controller),
                "Exercise the competing controller path, not only an inactive controller.");
            h.Left.SetControls(new float[20]);
            h.Left.UpdateControls(h.Left.ProfileFist, 0.08f, 1f);
            h.Left.ResetControls();
            Assert.That(Quaternion.Angle(frozen, index.localRotation), Is.LessThan(0.01f));

            h.Router.enabled = false;
            h.Feed(h.Pose(index: 90), h.Pose(), 2);
            Assert.That(Quaternion.Angle(frozen, index.localRotation), Is.LessThan(0.01f));
            h.Router.enabled = true;
            h.Router.RouteInput(1f / 60);
            Assert.That(Quaternion.Angle(frozen, index.localRotation), Is.GreaterThan(1f));
        }
    }
}
