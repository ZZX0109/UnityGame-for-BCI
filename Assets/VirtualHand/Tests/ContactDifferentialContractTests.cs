using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-023: differential-contract parity tests, mirroring the frozen
    /// DS-H08-001 reference semantics that CODEX-H08-002 proved divergent in
    /// 3f7536e. Canonical scenarios: press-confirm-release and cross-object
    /// drag. Every comparator must produce zero divergences; the event
    /// grammar must hold (zero duplicate Down, at most one terminal per Down,
    /// Contact mirrors only in confirmed states).
    /// </summary>
    public class ContactDifferentialContractTests
    {
        FingerContactStateMachine _m;

        [SetUp]
        public void SetUp()
        {
            _m = new FingerContactStateMachine(-0.005f, 0.005f, 2, 2);
        }

        static FingerContactSample S(FingerContactHand hand, FingerContactFinger finger, int obj,
            float distance, double time, bool valid = true)
        {
            return new FingerContactSample
            {
                Hand = hand,
                Finger = finger,
                ObjectId = obj,
                SignedDistance = distance,
                Point = new Vector3(0.1f, 0.2f, 0.3f),
                Normal = Vector3.up,
                Time = time,
                Valid = valid,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        static List<FingerContactEventType> Types(FingerContactStateMachine m)
        {
            var t = new List<FingerContactEventType>();
            foreach (var e in m.Events) t.Add(e.Type);
            return t;
        }

        // ---------- canonical scenario 1: press, confirm, hold, release ----------

        [Test]
        public void CanonicalPressRelease_NoPrematureContactMirrorAndLatchedHeld()
        {
            // pending enter: silent (divergence 1 of CODEX-H08-002: 3f7536e emitted Contact here)
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            CollectionAssert.AreEqual(Array.Empty<FingerContactEventType>(), Types(_m),
                "Contact during pending enter is a divergence");

            // confirmed: Down then its Contact mirror
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            CollectionAssert.AreEqual(
                new[] { FingerContactEventType.Down, FingerContactEventType.Contact },
                Types(_m), "confirmation emits Down with its mirror");

            // pending release: Held + Contact latched each frame (DS canonical)
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 3.0));
            var latched = Types(_m);
            Assert.AreEqual(FingerContactEventType.Held, latched[2],
                "release-pending must keep emitting Held until Up fires");
            Assert.AreEqual(FingerContactEventType.Contact, latched[3],
                "DS canonical: every latched frame carries its Contact mirror");

            // release confirmed
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 4.0));
            CollectionAssert.AreEqual(
                new[] { FingerContactEventType.Down, FingerContactEventType.Contact, FingerContactEventType.Held, FingerContactEventType.Contact, FingerContactEventType.Up },
                Types(_m));
        }

        // ---------- canonical scenario 2: cross-object drag ----------

        [Test]
        public void CrossObjectDrag_CancelObjectSwitchNeverUp()
        {
            // confirmed on plane
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            _m.DrainEvents();

            // slide onto sphere while confirmed: Cancel(reason=OBJECT_SWITCH), never Up
            // (divergence 3 of CODEX-H08-002: 3f7536e emitted Up here)
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 202, -0.02f, 3.0));
            var events = _m.Events;
            Assert.AreEqual(FingerContactEventType.Cancel, events[0].Type);
            Assert.AreEqual(101, events[0].ObjectId);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, events[0].CancelReason);
            Assert.IsFalse(events.Any(e => e.Type == FingerContactEventType.Up),
                "an object switch must not report the old object as released");
        }

        // ---------- grammar invariants ----------

        [Test]
        public void Grammar_ZeroDuplicateDown_AndAtMostOneTerminalPerDown()
        {
            // enter debounce one and two, rebound, switch, loss, release: a
            // long chaotic stream must still obey the grammar
            var samples = new[]
            {
                S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0),   // pend
                S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0),   // Down
                S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 3.0),   // Held (pending up)
                S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 4.0),   // rebound: Held
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, -0.02f, 5.0),   // Cancel(switch)
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, -0.02f, 6.0),   // Down on 202
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, +0.02f, 7.0, valid: false), // Cancel(loss)
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, -0.02f, 8.0),   // pend again
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, -0.02f, 9.0),   // Down
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, +0.02f, 10.0),  // Held
                S(FingerContactHand.Right, FingerContactFinger.Index, 202, +0.02f, 11.0),  // Up
            };
            foreach (var s in samples) _m.Step(s);

            var downs = _m.Events.Where(e => e.Type == FingerContactEventType.Down).ToList();
            Assert.AreEqual(3, downs.Count,
                "one Down per episode: 101, then 202 (pre-loss), then 202 again after loss-cancel");

            foreach (var d in downs)
            {
                var terminals = _m.Events.Count(e =>
                    (e.Type == FingerContactEventType.Up || e.Type == FingerContactEventType.Cancel)
                    && e.ObjectId == d.ObjectId
                    && e.Sequence > d.Sequence
                    && e.Sequence < (downs.Where(x => x.Sequence > d.Sequence).Select(x => x.Sequence).Cast<ulong?>().Min() ?? ulong.MaxValue));
                Assert.AreEqual(1, terminals, "Down at " + d.Sequence + " has exactly one terminal");
            }

            // A duplicate Down means two Downs inside ONE uninterrupted episode.
            // Every Down here belongs to a distinct episode (101; 202 pre-loss;
            // 202 re-acquired after the loss Cancel), so Downs - episodes = 0.
            int episodeCount = 3;
            Assert.AreEqual(0, _m.Events.Count(e => e.Type == FingerContactEventType.Down) - episodeCount,
                "zero duplicate Down: each Down opens its own episode");
        }

        [Test]
        public void Grammar_ContactMirrorsOnlyInConfirmedStates()
        {
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            Assert.IsFalse(_m.Events.Any(e => e.Type == FingerContactEventType.Contact),
                "no Contact while pending");
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            var types = Types(_m);
            Assert.AreEqual(FingerContactEventType.Down, types[0],
                "Contact mirror follows its Down, never precedes it");
            Assert.AreEqual(FingerContactEventType.Contact, types[1]);
        }

        // ---------- edge cases from the spec ----------

        [Test]
        public void EnterDebounce_One_ConfirmsOnSecondSample()
        {
            var m1 = new FingerContactStateMachine(-0.005f, 0.005f, 1, 2);
            m1.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            // DebounceCount is seeded at 1 on enter; the next in-zone sample
            // (1 >= EnterDebounceSamples) confirms.
            m1.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            Assert.AreEqual(FingerContactEventType.Down, m1.Events[0].Type,
                "EnterDebounceSamples=1 confirms on the second in-zone sample");
            Assert.AreEqual(FingerContactEventType.Contact, m1.Events[1].Type);
        }

        [Test]
        public void EnterDebounce_Two_NeedsTwoConsecutive()
        {
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            Assert.AreEqual(0, _m.Events.Count);
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            Assert.AreEqual(2, _m.Events.Count);
        }

        [Test]
        public void ReleaseRebound_RestoresConfirmedDownWithoutDuplicate()
        {
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0)); // Down
            _m.DrainEvents();

            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 3.0)); // Held latch
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 4.0)); // rebound

            Assert.IsFalse(_m.Events.Any(e => e.Type == FingerContactEventType.Up),
                "rebound never fabricates Up");
            Assert.IsFalse(_m.Events.Any(e => e.Type == FingerContactEventType.Down),
                "rebound never re-Downs the same episode");
            Assert.AreEqual(FingerContactEventType.Held, _m.Events[0].Type);
            Assert.AreEqual(FingerContactEventType.Contact, _m.Events[1].Type,
                "DS canonical: the latch frame carries its Contact mirror");
            Assert.AreEqual(FingerContactEventType.Held, _m.Events[2].Type,
                "the rebound frame re-enters as confirmed Down emitting Held");
            Assert.AreEqual(FingerContactEventType.Contact, _m.Events[3].Type,
                "every Held frame carries the frozen Contact state mirror");
        }

        [Test]
        public void TrackingLossDuringPendingExit_Cancels()
        {
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            _m.DrainEvents();

            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 3.0)); // Held latch
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 4.0, valid: false));

            var last = _m.Events[_m.Events.Count - 1];
            Assert.AreEqual(FingerContactEventType.Cancel, last.Type);
            Assert.AreEqual(FingerContactCancelReason.None, last.CancelReason,
                "a tracking-loss cancel is not an object switch");
        }

        [Test]
        public void SameTimestampDuplicate_IsIgnored()
        {
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            Assert.AreEqual(0, _m.Events.Count, "one timestamp, one decision, zero events while pending");
        }

        [Test]
        public void TenSimultaneousFingers_ConfirmIndependently()
        {
            var hands = new[] { FingerContactHand.Left, FingerContactHand.Right };
            var fingers = new[]
            {
                FingerContactFinger.Thumb, FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring, FingerContactFinger.Little,
            };
            foreach (var h in hands)
                foreach (var f in fingers)
                    _m.Step(S(h, f, 101, -0.02f, 1.0));
            Assert.AreEqual(0, _m.Events.Count);

            foreach (var h in hands)
                foreach (var f in fingers)
                    _m.Step(S(h, f, 101, -0.02f, 2.0));

            Assert.AreEqual(10, _m.Events.Count(e => e.Type == FingerContactEventType.Down));
            Assert.AreEqual(10, _m.Events.Count(e => e.Type == FingerContactEventType.Contact));
            Assert.AreEqual(20, _m.Events.Select(e => e.Sequence).Distinct().Count());
        }

        // ---------- comparator equivalence vs the accepted DS-H08-001 reference ----------

        [Test]
        public void ReferenceTraceEquivalence_BothCanonicalScenarios()
        {
            // The accepted DS-H08-001 reference grammar (contact mirror on confirmed
            // states, Held latch while release pending, Cancel(OBJECT_SWITCH)) is the
            // expected event stream; our machine must produce exactly it.
            // Scenario A: press-confirm-hold-release.
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 3.0)); // latch
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 4.0)); // Up (debounce 2 done)
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, +0.02f, 5.0)); // nothing

            var actual = Types(_m);
            var reference = new[]
            {
                FingerContactEventType.Down, FingerContactEventType.Contact,
                FingerContactEventType.Held, FingerContactEventType.Contact,
                FingerContactEventType.Up,
            };
            CollectionAssert.AreEqual(reference, actual, "scenario A: zero comparator divergences");
            Assert.AreEqual(0, CountDivergences(reference, actual));
        }

        [Test]
        public void ReferenceTraceEquivalence_ObjectSwitchScenario()
        {
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 1.0));
            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 101, -0.02f, 2.0));
            _m.DrainEvents();

            _m.Step(S(FingerContactHand.Right, FingerContactFinger.Index, 202, -0.02f, 3.0));

            var reference = new[]
            {
                FingerContactEventType.Cancel,      // old object, reason=OBJECT_SWITCH
                FingerContactEventType.Contact,     // new object raw mirror is NOT emitted while pending...
            };
            // ...per the reference, the switch cancels the old and the new episode pends
            // silently; the expected stream here is Cancel only.
            Assert.AreEqual(1, Types(_m).Count);
            Assert.AreEqual(FingerContactEventType.Cancel, Types(_m)[0]);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, _m.Events[0].CancelReason);
            Assert.AreEqual(0, CountDivergences(new[] { FingerContactEventType.Cancel }, Types(_m)));
        }

        static int CountDivergences(FingerContactEventType[] reference, List<FingerContactEventType> actual)
        {
            int n = Math.Min(reference.Length, actual.Count);
            int divergences = 0;
            for (int i = 0; i < n; i++)
                if (reference[i] != actual[i]) divergences++;
            divergences += Math.Abs(reference.Length - actual.Count);
            return divergences;
        }
    }
}
