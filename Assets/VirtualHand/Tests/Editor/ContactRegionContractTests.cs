using System;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class ContactRegionContractTests
    {
        static FingerContactSample Sample(double time, int objectId,
            FingerContactRegion region, float distance = -0.01f,
            bool valid = true, FingerContactTruthSource truth = FingerContactTruthSource.EngineCollision)
        {
            return new FingerContactSample {
                Hand = FingerContactHand.Left, Finger = FingerContactFinger.Index,
                ObjectId = objectId, Region = region, SignedDistance = distance,
                Point = new Vector3(objectId, 0, 0), Normal = Vector3.up,
                Time = time, Valid = valid, TruthSource = truth,
            };
        }

        static FingerContactStateMachine Machine() =>
            new FingerContactStateMachine(enterDebounceSamples: 1, exitDebounceSamples: 1);

        [Test]
        public void LegacySampleAndEventJson_DefaultToUnknown()
        {
            var sample = JsonUtility.FromJson<FingerContactSample>(
                "{\"Hand\":0,\"Finger\":1,\"ObjectId\":4,\"SignedDistance\":-0.01,\"Time\":1,\"Valid\":true}");
            Assert.That(sample.Region, Is.EqualTo(FingerContactRegion.Unknown));
            var oldEvent = JsonUtility.FromJson<FingerContactEvent>(
                "{\"Type\":1,\"Hand\":0,\"Finger\":1,\"ObjectId\":4,\"Sequence\":1}");
            Assert.That(oldEvent.Region, Is.EqualTo(FingerContactRegion.Unknown));

            var machine = Machine();
            machine.Step(sample);
            sample.Time = 2;
            machine.Step(sample);
            Assert.That(machine.Events.Single(e => e.Type == FingerContactEventType.Down).Region,
                Is.EqualTo(FingerContactRegion.Unknown));
        }

        [Test]
        public void EveryDeclaredRegion_PropagatesWithoutChangingTruthOrOrder()
        {
            foreach (FingerContactRegion region in Enum.GetValues(typeof(FingerContactRegion)))
            {
                var machine = Machine();
                machine.Step(Sample(1, 4, region));
                machine.Step(Sample(2, 4, region));
                machine.Step(Sample(3, 4, region));
                machine.Step(Sample(4, 4, region, distance: 0.02f));
                var events = machine.Events.ToArray();
                CollectionAssert.AreEqual(new[] {
                    FingerContactEventType.Down, FingerContactEventType.Contact,
                    FingerContactEventType.Held, FingerContactEventType.Contact,
                    FingerContactEventType.Up,
                }, events.Select(e => e.Type).ToArray());
                CollectionAssert.AreEqual(new ulong[] { 1, 2, 3, 4, 5 },
                    events.Select(e => e.Sequence).ToArray());
                Assert.That(events.All(e => e.Region == region &&
                    e.TruthSource == FingerContactTruthSource.EngineCollision));
                var restored = JsonUtility.FromJson<FingerContactEvent>(
                    JsonUtility.ToJson(events[0]));
                Assert.That(restored.Region, Is.EqualTo(region));
            }
        }

        [Test]
        public void ObjectSwitch_CancelsOldEpisodeWithOldRegionAndTruth()
        {
            var machine = Machine();
            machine.Step(Sample(1, 4, FingerContactRegion.Pad));
            machine.Step(Sample(2, 4, FingerContactRegion.Pad));
            machine.Step(Sample(3, 9, FingerContactRegion.Side,
                truth: FingerContactTruthSource.InferredContact));
            machine.Step(Sample(4, 9, FingerContactRegion.Side,
                truth: FingerContactTruthSource.InferredContact));
            var events = machine.Events.ToArray();
            var cancelled = events.Single(e => e.Type == FingerContactEventType.Cancel);
            Assert.That(cancelled.ObjectId, Is.EqualTo(4));
            Assert.That(cancelled.Region, Is.EqualTo(FingerContactRegion.Pad));
            Assert.That(cancelled.Point.x, Is.EqualTo(4));
            Assert.That(cancelled.TruthSource, Is.EqualTo(FingerContactTruthSource.EngineCollision));
            Assert.That(cancelled.CancelReason, Is.EqualTo(FingerContactCancelReason.ObjectSwitch));
            var next = events.Last(e => e.Type == FingerContactEventType.Down);
            Assert.That(next.ObjectId, Is.EqualTo(9));
            Assert.That(next.Region, Is.EqualTo(FingerContactRegion.Side));
            Assert.That(next.TruthSource, Is.EqualTo(FingerContactTruthSource.InferredContact));
        }

        [Test]
        public void TrackingLossAndExplicitCancel_KeepLastConfirmedRegion()
        {
            var machine = Machine();
            machine.Step(Sample(1, 4, FingerContactRegion.Tip));
            machine.Step(Sample(2, 4, FingerContactRegion.Tip));
            machine.Step(Sample(3, 4, FingerContactRegion.Unknown, valid: false));
            var cancelled = machine.Events.Last();
            Assert.That(cancelled.Type, Is.EqualTo(FingerContactEventType.Cancel));
            Assert.That(cancelled.Region, Is.EqualTo(FingerContactRegion.Tip));
            machine.Step(Sample(4, 4, FingerContactRegion.Palm));
            machine.Step(Sample(5, 4, FingerContactRegion.Palm));
            machine.CancelHand(FingerContactHand.Left, FingerContactFinger.Index, 6);
            Assert.That(machine.Events.Last().Region, Is.EqualTo(FingerContactRegion.Palm));
        }

        [Test]
        public void ExitWithUnknownLocation_EmitsUpForLastContactRegion()
        {
            var machine = Machine();
            machine.Step(Sample(1, 4, FingerContactRegion.Pad));
            machine.Step(Sample(2, 4, FingerContactRegion.Pad));
            machine.Step(Sample(3, 4, FingerContactRegion.Unknown, distance: 0.02f));
            var released = machine.Events.Last();
            Assert.That(released.Type, Is.EqualTo(FingerContactEventType.Up));
            Assert.That(released.Region, Is.EqualTo(FingerContactRegion.Pad));
        }

        [Test]
        public void InvalidRegion_IsRefusedWithoutConsumingTimestamp()
        {
            var machine = Machine();
            machine.Step(Sample(1, 4, FingerContactRegion.Pad));
            machine.Step(Sample(2, 4, FingerContactRegion.Pad));
            machine.Step(Sample(3, 4, (FingerContactRegion)999));
            Assert.That(machine.Events.Count, Is.EqualTo(2));
            machine.Step(Sample(3, 4, FingerContactRegion.Side));
            Assert.That(machine.Events.Last().Region, Is.EqualTo(FingerContactRegion.Side));
        }

        [Test]
        public void ElenaSidecarLabels_MapByName_NotByDifferentEnumOrdinals()
        {
            foreach (ElenaSkinContactSampler.SkinRegion skin in
                Enum.GetValues(typeof(ElenaSkinContactSampler.SkinRegion)))
            {
                Assert.That(Enum.TryParse(skin.ToString(), out FingerContactRegion region), Is.True);
                Assert.That(region, Is.Not.EqualTo(FingerContactRegion.Unknown));
            }
            Assert.That((int)ElenaSkinContactSampler.SkinRegion.Palm,
                Is.Not.EqualTo((int)FingerContactRegion.Palm));
        }
    }
}
