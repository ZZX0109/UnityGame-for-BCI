using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class SourceSwitchTests
    {
        [Test]
        public void LeftOriginCanSwitchAndReturnWithoutResettingRightHistory()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(index: 75), h.Pose(index: 70), 20);
            h.Advance(0.01);
            h.Source.Left = new R11ReplayFixture.ReplaySource.Packet(h.Pose(index: 15), 5, "left-b");
            h.Source.Right = new R11ReplayFixture.ReplaySource.Packet(h.Pose(index: 12), 20.01, "right-a");
            h.Tick();
            Assert.That(h.Left.LastControls[4], Is.EqualTo(15f / 90).Within(0.005));
            Assert.That(h.Right.LastControls[4], Is.GreaterThan(0.6f));
            Assert.That(h.Provider.GetFrame(SeatedHandSide.Right).trackingOriginId, Is.EqualTo("right-a"));
            h.Advance(0.01);
            h.Source.Left = new R11ReplayFixture.ReplaySource.Packet(h.Pose(index: 35), 2, "left-a");
            h.Source.Right.Fresh = false;
            h.Tick();
            Assert.That(h.Left.LastControls[4], Is.EqualTo(35f / 90).Within(0.005));
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Right), Is.EqualTo(2));
        }
    }
}
