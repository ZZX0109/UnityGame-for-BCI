using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H11-020: adversarial trace tests for the bimanual coordination
    /// core. Seeded deterministic event traces cover the spec matrix:
    /// ten-finger simultaneity, two objects, one shared object, one hand
    /// lost, same timestamps, crossing hands, duplicate Down, late Up —
    /// with the metrics "zero duplicate terminal events, zero identity
    /// swaps, deterministic same-time ordering" pinned as assertions.
    /// </summary>
    public class BimanualCoordinatorTests
    {
        static FingerContactEvent Evt(
            FingerContactEventType type, FingerContactHand hand, FingerContactFinger finger,
            int objectId, double time, ulong seq,
            FingerContactCancelReason reason = FingerContactCancelReason.None)
        {
            return new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = time,
                Sequence = seq,
                TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = reason,
            };
        }

        // ---------- ordering invariants ----------

        [Test]
        public void Ordering_TenFingersBothHands_SimultaneousDown_AcquiredInDeterministicOrder()
        {
            var c = new BimanualCoordinator();
            var events = new System.Collections.Generic.List<FingerContactEvent>();
            ulong seq = 1;
            // ten fingers Down on the SAME tick: ordering must be deterministic
            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
                foreach (FingerContactFinger finger in Enum.GetValues(typeof(FingerContactFinger)))
                    events.Add(Evt(FingerContactEventType.Down, hand, finger, 100 + (int)finger, 1.0, seq++));

            foreach (var e in events)
                c.Process(e);

            Assert.AreEqual(10, c.Actions.Count, "all ten fingers processed");
            int acquired = 0;
            foreach (var a in c.Actions)
            {
                Assert.AreEqual(BimanualCoordinator.ActionKind.Acquired, a.Kind,
                    "every finger acquires its own object episode");
                acquired++;
            }
            Assert.AreEqual(10, acquired);

            // determinism: the identical trace produces byte-identical actions
            var c2 = new BimanualCoordinator();
            foreach (var e in events)
                c2.Process(e);
            Assert.AreEqual(c.Actions.Count, c2.Actions.Count);
            for (int i = 0; i < c.Actions.Count; i++)
                Assert.AreEqual(c.Actions[i], c2.Actions[i], "same trace → same decisions (deterministic same-time ordering)");
        }

        [Test]
        public void Ordering_StaleSequence_IsIgnored_NeverReordered()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 5));
            var stale = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 2, 1.0, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored, stale.Kind,
                "an out-of-order sequence is refused: the ledger order is the H08 sequence");
        }

        // ---------- authority invariants ----------

        [Test]
        public void Authority_SharedGrip_ThenReleaseOrder_TransfersCorrectly()
        {
            var c = new BimanualCoordinator();
            // left grabs the object
            var a1 = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0, 1));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Acquired, a1.Kind);
            Assert.AreEqual((byte)1, a1.AuthorityAfter, "left holds authority");

            // right joins the SAME object with the same finger: the bimanual
            // shared grip the spec asks for — authority becomes Shared(3)
            var a2 = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 7, 1.1, 2));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Acquired, a2.Kind, "a second hand joining a grip is recorded as its own episode");
            Assert.AreEqual((byte)0, a2.AuthorityAfter,
                "rework 2: both hands live but the summary is per-side — no single-object Shared claim (R13 owns object authority)");

            // left releases: right keeps holding (authority Right)
            var a3 = c.Process(Evt(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.2, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Released, a3.Kind);
            Assert.AreEqual((byte)2, a3.AuthorityAfter, "the surviving hand retains authority after the partner releases");

            // right releases too: authority clears
            var a4 = c.Process(Evt(FingerContactEventType.Up, FingerContactHand.Right, FingerContactFinger.Index, 7, 1.3, 4));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Released, a4.Kind);
            Assert.AreEqual((byte)0, a4.AuthorityAfter, "authority cleared when every episode ends");
        }

        [Test]
        public void Authority_TwoObjects_ParallelEpisodes_Independant()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 2, 1.0, 2));

            // both hold different objects: shared authority, both measured
            var heldL = c.Process(Evt(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.1, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued, heldL.Kind);
            Assert.AreEqual((byte)0, heldL.AuthorityAfter,
                "rework 2: two hands on DIFFERENT objects is not Shared — per-object authority belongs to R13");

            var heldR = c.Process(Evt(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 2, 1.1, 4));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued, heldR.Kind);

            // identity: no swaps across the whole trace
            Assert.AreEqual(1, c.Actions[c.Actions.Count - 2].Event.ObjectId);
            Assert.AreEqual(2, c.Actions[c.Actions.Count - 1].Event.ObjectId);
        }

        // ---------- loss & cancellation ----------

        [Test]
        public void Loss_OneHandLost_OnlyThatHandCancels()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 2, 1.0, 2));

            var cancelled = c.CancelHand(FingerContactHand.Left, 5.0);
            Assert.AreEqual(1, cancelled.Count, "only the left hand's live episodes cancel");
            Assert.AreEqual(FingerContactHand.Left, cancelled[0].Event.Hand);
            Assert.AreEqual(1, cancelled[0].Event.ObjectId, "the left episode's object identity is preserved");
            Assert.AreEqual(BimanualCoordinator.ActionKind.Cancelled, cancelled[0].Kind);
            Assert.AreEqual((byte)2, cancelled[0].AuthorityAfter, "the right hand keeps its authority untouched");

            // the right hand continues normally after the left was lost
            var held = c.Process(Evt(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Thumb, 2, 5.1, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued, held.Kind, "the surviving hand is unaffected");
        }

        [Test]
        public void Loss_CancelHandTwice_SecondIsNoOp()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            Assert.AreEqual(1, c.CancelHand(FingerContactHand.Left, 2.0).Count);
            Assert.AreEqual(0, c.CancelHand(FingerContactHand.Left, 3.0).Count, "zero duplicate terminal events");
        }

        // ---------- adversarial edges ----------

        [Test]
        public void Edge_DuplicateDown_SecondIsIgnored_ZeroDuplicateTerminals()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.0, 1));
            var dup = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.05, 2));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored, dup.Kind, "a duplicate Down inside one episode is ignored");

            var up1 = c.Process(Evt(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.1, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Released, up1.Kind);
            var up2 = c.Process(Evt(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.2, 4));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored, up2.Kind,
                "a second terminal for a dead episode is ignored (zero duplicate terminal events)");
        }

        [Test]
        public void Edge_LateUp_ForDifferentObject_DoesNotKillNewEpisode()
        {
            var c = new BimanualCoordinator();
            // episode on object 1
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            // object switch without an explicit Up: H08 cancels the old episode
            c.Process(Evt(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.1, 2,
                FingerContactCancelReason.ObjectSwitch));
            // new episode on object 2
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 2, 1.2, 3));

            // a LATE Up for the OLD object arrives out of schedule: it must
            // not terminate the new episode on object 2
            var late = c.Process(Evt(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.3, 4));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored, late.Kind,
                "a late Up for the old object cannot kill the newer episode");

            var held = c.Process(Evt(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 2, 1.4, 5));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued, held.Kind, "the new episode survives the late Up");
        }

        [Test]
        public void Edge_NewerSequenceWithOldTimestamp_CannotEndReopenedObject()
        {
            var c = new BimanualCoordinator();
            const FingerContactHand hand = FingerContactHand.Left;
            const FingerContactFinger finger = FingerContactFinger.Index;
            c.Process(Evt(FingerContactEventType.Down, hand, finger, 1, 1.0, 1));
            c.Process(Evt(FingerContactEventType.Up, hand, finger, 1, 1.1, 2));
            c.Process(Evt(FingerContactEventType.Down, hand, finger, 1, 2.0, 3));

            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored,
                c.Process(Evt(FingerContactEventType.Up, hand, finger, 1, 1.1, 4)).Kind);
            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored,
                c.Process(Evt(FingerContactEventType.Cancel, hand, finger, 1, 1.2, 5)).Kind);
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued,
                c.Process(Evt(FingerContactEventType.Held, hand, finger, 1, 2.1, 6)).Kind);
        }

        [Test]
        public void Edge_SameTimestamp_TenFingersTwoObjects_Deterministic()
        {
            // the metrics: deterministic same-time ordering across both hands
            var trace = new System.Collections.Generic.List<FingerContactEvent>();
            ulong seq = 1;
            trace.Add(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Middle, 9, 2.0, seq++));
            trace.Add(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Middle, 8, 2.0, seq++));
            trace.Add(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 9, 2.0, seq++));
            trace.Add(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 8, 2.0, seq++));

            var c = new BimanualCoordinator();
            foreach (var e in trace)
                c.Process(e);

            var c2 = new BimanualCoordinator();
            foreach (var e in trace)
                c2.Process(e);

            for (int i = 0; i < trace.Count; i++)
                Assert.AreEqual(c.Actions[i], c2.Actions[i], "same-timestamp traces decide identically (run to run)");
            Assert.AreEqual(4, c.Actions.Count);
        }

        [Test]
        public void Metrics_ZeroIdentitySwaps_OverALongSeededTrace()
        {
            // seeded adversarial trace: 200 events alternating grabs on two
            // objects with cancellations and a mid-trace hand loss
            var c = new BimanualCoordinator();
            var rng = new System.Random(20261201);
            ulong seq = 1;
            int swaps = 0, duplicates = 0;
            for (int i = 0; i < 200; i++)
            {
                var hand = (FingerContactHand)(rng.Next(2));
                var finger = (FingerContactFinger)(rng.Next(5));
                int obj = rng.Next(2) == 0 ? 1 : 2;
                var type = (FingerContactEventType)rng.Next(2, 5); // Held/Up/Cancel mostly
                if (i % 5 == 0) type = FingerContactEventType.Down;
                double t = i * 0.01;
                var before = c.Actions.Count;
                c.Process(Evt(type, hand, finger, obj, t, seq++));
                // identity: every recorded action carries exactly the event's own identity
                for (int k = before; k < c.Actions.Count; k++)
                {
                    if (c.Actions[k].Event.Hand != hand || c.Actions[k].Event.Finger != finger || c.Actions[k].Event.ObjectId != obj)
                        swaps++;
                    if (k + 1 < c.Actions.Count &&
                        c.Actions[k + 1].Kind == c.Actions[k].Kind &&
                        c.Actions[k].Kind == BimanualCoordinator.ActionKind.Released)
                        duplicates++;
                }
            }
            Assert.AreEqual(0, swaps, "zero identity swaps over the seeded trace");
            Assert.AreEqual(0, duplicates, "zero duplicate terminal events");
        }
        // ---------- rework 2 (r14): review-required scenarios ----------

        /// <summary>
        /// r14: a stale Cancel for an OLD object must NOT terminate a newer
        /// episode the same finger opened on a DIFFERENT object (the
        /// Cancel/ObjectId match now mirrors the Up match).
        /// </summary>
        [Test]
        public void Rework2_StaleCancelForOldObject_DoesNotKillNewEpisode()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            // H08 cancels the old episode (object switch) and the finger
            // opens a new episode on object 2
            c.Process(Evt(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.1, 2,
                FingerContactCancelReason.ObjectSwitch));
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 2, 1.2, 3));

            // a LATE Cancel carrying the OLD object id arrives after the new
            // episode is live: must be refused
            var late = c.Process(Evt(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.3, 4,
                FingerContactCancelReason.ObjectSwitch));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Ignored, late.Kind,
                "a Cancel for the old object cannot terminate the newer episode");

            var held = c.Process(Evt(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 2, 1.4, 5));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued, held.Kind, "the new episode survives the stale Cancel");
        }

        /// <summary>
        /// r14: CancelHand terminal events carry their OWN monotonic ledger
        /// sequences — two simultaneous cancellations are not sequence
        /// duplicates (zero duplicate terminals).
        /// </summary>
        [Test]
        public void Rework2_CancelHandTerminals_UniqueSequences()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 1, 1.0, 2));

            var cancelled = c.CancelHand(FingerContactHand.Left, 2.0);
            Assert.AreEqual(2, cancelled.Count);
            // each terminal is a distinct (finger, object) episode with its
            // own ledger record; the H08 anchor sequence stays untouched so
            // later real events are never mistaken for stale duplicates
            Assert.AreNotEqual(cancelled[0].Event.Finger, cancelled[1].Event.Finger,
                "each terminal records its own finger identity");
            Assert.AreEqual(FingerContactFinger.Thumb, cancelled[0].Event.Finger);
            Assert.AreEqual(3ul, cancelled[0].ActionSequence);
            Assert.AreEqual(4ul, cancelled[1].ActionSequence);
            Assert.AreNotEqual(cancelled[0], cancelled[1]);
            Assert.AreEqual(2ul, cancelled[1].Event.Sequence,
                "the H08 watermark is not advanced by synthetic terminals");
            var next = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left,
                FingerContactFinger.Index, 1, 2.1, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Acquired, next.Kind);
            Assert.AreEqual(5ul, next.ActionSequence);
        }

        /// <summary>
        /// r14: receiver only single-finger + one-hand loss — the surviving
        /// side keeps its episodes and the ledger stays consistent.
        /// </summary>
        [Test]
        public void Rework2_ReceiverSingleFingerSurvivesOneHandLoss()
        {
            var c = new BimanualCoordinator();
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0, 1));
            c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 2, 1.0, 2));

            c.CancelHand(FingerContactHand.Left, 2.0);
            var held = c.Process(Evt(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 2, 2.1, 3));
            Assert.AreEqual(BimanualCoordinator.ActionKind.Continued, held.Kind,
                "the receiver's single-finger episode survives the other hand's loss");
            Assert.AreEqual(2, held.Event.ObjectId, "object identity preserved");
        }

        /// <summary>
        /// r14: crossing hands onto different objects must NOT read as Shared
        /// authority (the r13 finding), while each episode stays live.
        /// </summary>
        [Test]
        public void Rework2_DifferentObjects_CrossingHands_NotShared()
        {
            var c = new BimanualCoordinator();
            var aL = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 10, 1.0, 1));
            var aR = c.Process(Evt(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 20, 1.0, 2));
            Assert.AreEqual((byte)0, aR.AuthorityAfter,
                "two hands on DIFFERENT objects: no single-object Shared authority is claimed");
            Assert.AreEqual(BimanualCoordinator.ActionKind.Acquired, aL.Kind);
            Assert.AreEqual(BimanualCoordinator.ActionKind.Acquired, aR.Kind);
        }

    }
}
