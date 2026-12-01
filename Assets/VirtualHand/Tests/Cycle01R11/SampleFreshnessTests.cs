using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class SampleFreshnessTests
    {
        [Test]
        public void SilentDuplicateAndOutOfOrderDoNotRenewButHoldTheDisplayedPose()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(index: 65), h.Pose(index: 20), 1);
            var displayed = h.Left.LastControls[4];
            h.Advance(0.10);
            h.Feed(h.Pose(index: 5), h.Pose(index: 75), 1);
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
            Assert.That(h.Left.LastControls[4], Is.EqualTo(displayed));
            h.Source.Left.Time = 0.5;
            h.Tick();
            h.Source.Left.Fresh = h.Source.Right.Fresh = false;
            h.Advance(0.1);
            h.Tick();
            Assert.That(h.Router.ActiveProviderLeft, Is.SameAs(h.Provider));
            h.Advance(0.06);
            h.Tick();
            Assert.That(h.Router.ActiveProviderLeft, Is.Null);
            Assert.That(h.Provider.GetPose(SeatedHandSide.Right), Is.Null);
            Assert.That(h.Left.gameObject.activeInHierarchy, Is.True);
            Assert.That(h.Left.LastControls[4], Is.EqualTo(displayed));
            Assert.That(h.Source.PollsLeft, Is.EqualTo(5));
            Assert.That(h.Source.PollsRight, Is.EqualTo(5));
            h.Source.Left.Fresh = true;
            h.Source.Left.Time = 1;
            h.Tick();
            Assert.That(h.Provider.GetPose(SeatedHandSide.Left), Is.Null,
                "A held sample remains a duplicate even after timeout.");
        }

        [Test]
        public void ExplicitNullAndStoppedStreamRevokeWithoutDrivingTheCache()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(index: 55), h.Pose(middle: 50), 1);
            var held = h.Left.LastControls[4];
            h.Feed(null, h.Pose(middle: 30), 2);
            Assert.That(h.Router.ActiveProviderLeft, Is.Null);
            Assert.That(h.Router.ActiveProviderRight, Is.SameAs(h.Provider));
            Assert.That(h.Left.LastControls[4], Is.EqualTo(held));
            h.Source.Running = false;
            h.Tick();
            Assert.That(h.Router.ActiveProviderRight, Is.Null);
        }
    }
}
