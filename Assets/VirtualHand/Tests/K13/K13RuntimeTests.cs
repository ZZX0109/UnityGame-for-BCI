using System;
using System.Linq;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static Neuralife.VirtualHand.Interaction.FingerContactEventType;
using static Neuralife.VirtualHand.Interaction.FingerContactFinger;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class K13RuntimeTests
    {
        [Serializable]
        sealed class Oracle { public OracleCase[] cases; }

        [Serializable]
        sealed class OracleCase
        {
            public float[] user, assist, userOnly, command, final, counterfactual;
            public float authority;
        }

        static TextAsset BasisAsset() => Resources.Load<TextAsset>("Control/H15SyntheticBasis");

        [Test]
        public void FrozenBasisMatchesPinnedPythonForAllFourOutputs()
        {
            var basis = HandSynergyBasis.Load(BasisAsset());
            var decoder = new HandSynergyDecoder(HandSynergyBasis.LoadJson(basis.ToJson()));
            var fixture = AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/VirtualHand/Tests/K13/H15PythonExpected.json");
            var oracle = JsonUtility.FromJson<Oracle>(fixture.text);
            Assert.That(basis.Rank, Is.EqualTo(4));
            Assert.That(oracle.cases, Has.Length.EqualTo(4));
            foreach (var c in oracle.cases)
            {
                var result = decoder.Decode(c.user, c.assist, c.authority);
                Assert.That(result.IsSyntheticBasis, Is.True);
                Assert.That(result.UserOnlyProvenance, Is.EqualTo(SynergyOutputProvenance.ModelPrediction));
                Assert.That(result.AssistanceProvenance, Is.EqualTo(SynergyOutputProvenance.AssistanceCommand));
                Assert.That(result.FinalOutputProvenance, Is.EqualTo(SynergyOutputProvenance.FinalOutput));
                AssertVector(c.userOnly, result.UserOnly);
                AssertVector(c.command, result.AssistanceCommand);
                AssertVector(c.final, result.FinalOutput);
                AssertVector(c.counterfactual, result.CounterfactualNoAssistance);
                Assert.That(HandRigDriver.IsValidControlArray(result.FinalOutput), Is.True);
                Assert.That(result.CounterfactualNoAssistance.Select(BitConverter.SingleToInt32Bits),
                    Is.EqualTo(result.UserOnly.Select(BitConverter.SingleToInt32Bits)));
                if (c.authority == 0)
                    Assert.That(result.FinalOutput.Select(BitConverter.SingleToInt32Bits),
                        Is.EqualTo(result.UserOnly.Select(BitConverter.SingleToInt32Bits)));
            }
            Assert.That(decoder.Decode(new float[0], oracle.cases.Last().assist, 1)
                .AssistanceCommand.Any(value => Mathf.Abs(value) > 1), Is.True);
        }

        static void AssertVector(float[] expected, float[] actual)
        {
            Assert.That(actual, Has.Length.EqualTo(20));
            for (int i = 0; i < 20; i++)
                Assert.That(actual[i], Is.EqualTo(expected[i]).Within(2e-6), $"channel {i}");
        }

        [Test]
        public void FreezeAndRuntimeRejectInvalidMetadataAndInputs()
        {
            var asset = BasisAsset();
            var decoder = new HandSynergyDecoder(HandSynergyBasis.Load(asset));
            Assert.Throws<ArgumentException>(() => HandSynergyBasis.LoadJson(asset.text.Replace("/v1", "/v2")));
            Assert.Throws<ArgumentException>(() => decoder.Decode(new float[5]));
            Assert.Throws<ArgumentException>(() => decoder.Decode(new[] { float.NaN }));
            Assert.Throws<ArgumentException>(() => decoder.Decode(new float[0], new float[5]));
            Assert.Throws<ArgumentOutOfRangeException>(() => decoder.Decode(new float[0], authority: 1.01f));
            var row = new float[20];
            row[4] = 1;
            Assert.Throws<ArgumentException>(() => new HandSynergyBasis(new float[20], new[] { row, row },
                new[] { 1f, 1f }, null, null, -1, 2, true));
            var huge = new HandSynergyDecoder(new HandSynergyBasis(new float[20], new[] { row },
                new[] { float.MaxValue }, null, null, -1, 1, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => huge.AssistanceCommand(new[] { 2f }));
            Assert.Throws<ArgumentException>(() => new HandSynergyDecoder.ControlBound(-.01f, 1f));

            var signedZero = new float[20];
            signedZero[0] = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            Assert.That(BitConverter.SingleToInt32Bits(decoder.Arbitrate(signedZero, new float[20], 0)[0]),
                Is.EqualTo(unchecked((int)0x80000000)));
        }

        [TestCase(FingerContactHand.Left)]
        [TestCase(FingerContactHand.Right)]
        public void CompleteHandoverOnlyWhenReceiverRemainsQualified(FingerContactHand owner)
        {
            var h = new GraspFixture();
            var receiver = owner == FingerContactHand.Left ? FingerContactHand.Right : FingerContactHand.Left;
            h.Event(owner, Thumb, Down);
            Assert.That(h.Event(owner, FingerContactFinger.Index, Down).Single().Type, Is.EqualTo(GraspTransitionType.GraspAcquired));
            Assert.That(h.Event(receiver, FingerContactFinger.Index, Up), Is.Empty);
            h.Event(receiver, Thumb, Down);
            var pending = h.Event(receiver, FingerContactFinger.Index, Down).Single();
            Assert.That(pending.Type, Is.EqualTo(GraspTransitionType.HandoverPending));
            Assert.That(pending.ReceiverHand, Is.EqualTo(receiver));
            Assert.That(h.IsOwner(owner), Is.True);
            var complete = h.Event(owner, Thumb, Up).Single();
            Assert.That(complete.Type, Is.EqualTo(GraspTransitionType.HandoverCompleted));
            Assert.That(complete.TransitionSequence, Is.GreaterThan(pending.TransitionSequence));
            Assert.That(h.IsOwner(receiver), Is.True);
            Assert.That(h.Event(owner, FingerContactFinger.Index, Up), Is.Empty);
        }

        [Test]
        public void LostCancelledOrChangedObjectContactsCannotCompleteHandover()
        {
            var h = new GraspFixture();
            var left = FingerContactHand.Left;
            var right = FingerContactHand.Right;
            h.Pinch(left);
            h.Pinch(right);
            var changed = h.Event(right, Thumb, Down, 99);
            Assert.That(changed.Single().Reason, Is.EqualTo(GraspTransitionReason.ObjectIdChanged));
            Assert.That(h.IsOwner(left), Is.True);
            h.Event(right, Thumb, Down);
            var aborted = h.Event(left, Thumb, Cancel);
            Assert.That(aborted.Select(x => x.Type), Is.EqualTo(new[]
                { GraspTransitionType.HandoverAborted, GraspTransitionType.GraspCancelled }));
            h.Event(right, Thumb, Cancel);
            h.Event(right, FingerContactFinger.Index, Cancel);
            Assert.That(h.Coordinator.TryGetOwner(7, out _), Is.False);
        }

        [Test]
        public void ContactAndHeldDoNotCreateGraspsAndWeakReceiverCannotTakeOwnership()
        {
            var h = new GraspFixture();
            var left = FingerContactHand.Left;
            var right = FingerContactHand.Right;
            h.Event(left, Thumb, Contact);
            h.Event(left, FingerContactFinger.Index, Held);
            h.Event(left, Thumb, Down, -1);
            Assert.That(h.Event(left, FingerContactFinger.Index, Down), Is.Empty);
            h.Event(left, Thumb, Down);
            h.Event(left, Middle, Down);
            Assert.That(h.Event(left, Ring, Down).Single().Mode, Is.EqualTo(GraspMode.Power));
            Assert.That(h.Event(left, Ring, Up).Single().Mode, Is.EqualTo(GraspMode.Tripod));
            h.Event(right, Thumb, Down);
            var result = h.Event(left, Thumb, Up);
            Assert.That(result.Select(x => x.Type), Is.EqualTo(new[]
                { GraspTransitionType.HandoverAborted, GraspTransitionType.GraspReleased }));
            Assert.That(h.Coordinator.TryGetOwner(7, out _), Is.False);
        }

        [Test]
        public void ResetReceiverAndReplayedPacketsCannotRecreateOwnership()
        {
            var h = new GraspFixture();
            var left = FingerContactHand.Left;
            var right = FingerContactHand.Right;
            h.Pinch(left);
            h.Pinch(right);
            var aborted = h.Coordinator.ResetHand(right).Single();
            Assert.That(aborted.Type, Is.EqualTo(GraspTransitionType.HandoverAborted));
            Assert.That(h.Event(right, Thumb, Down, sequence: 3), Is.Empty);
            h.Event(right, FingerContactFinger.Index, Held);
            h.Event(left, FingerContactFinger.Index, Up);
            Assert.That(h.Coordinator.TryGetOwner(7, out _), Is.False);
        }

        [Test]
        public void SimultaneousWithdrawalDoesNotCompleteHandoverInEitherOrder()
        {
            foreach (bool ownerFirst in new[] { true, false })
            {
                var h = new GraspFixture();
                h.Pinch(FingerContactHand.Left);
                h.Pinch(FingerContactHand.Right);
                var first = new FingerContactEvent { Hand = ownerFirst ? FingerContactHand.Left : FingerContactHand.Right,
                    Finger = Thumb, ObjectId = 7, Time = 5, Sequence = 5, Type = Up };
                var second = first;
                second.Hand = ownerFirst ? FingerContactHand.Right : FingerContactHand.Left;
                second.Sequence++;
                var events = h.Coordinator.ConsumeAuthorizedFrame(new[] { first, second });
                Assert.That(events.Select(e => e.Type), Is.EqualTo(new[]
                    { GraspTransitionType.HandoverAborted, GraspTransitionType.GraspReleased }));
                Assert.That(h.Coordinator.TryGetOwner(7, out _), Is.False);
            }
        }

        sealed class GraspFixture
        {
            ulong _sequence;
            public readonly BimanualGraspCoordinator Coordinator = new BimanualGraspCoordinator();
            public bool IsOwner(FingerContactHand hand) =>
                Coordinator.TryGetOwner(7, out var owner) && hand == owner;

            public void Pinch(FingerContactHand hand)
            {
                Event(hand, Thumb, Down);
                Event(hand, FingerContactFinger.Index, Down);
            }

            public System.Collections.Generic.IReadOnlyList<GraspTransition> Event(
                FingerContactHand hand, FingerContactFinger finger, FingerContactEventType type,
                int objectId = 7, ulong? sequence = null) =>
                Coordinator.ConsumeAuthorizedEvents(new FingerContactEvent
                {
                    Hand = hand, Finger = finger, Type = type, ObjectId = objectId,
                    Sequence = sequence ?? ++_sequence, Time = _sequence,
                });
        }
    }
}
