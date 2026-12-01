using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-102 targeted EditMode tests (rework r3): the hysteresis layer
    /// is a NON-EMITTING admission filter — the canonical
    /// FingerContactStateMachine is the single source of confirmed
    /// transitions. Verdicts, guards and end-to-end event correctness.
    /// </summary>
    public class GLMH08102Tests
    {
        private const int ObjectIdA = 11;
        private const int ObjectIdB = 12;

        private static FingerContactSample S(FingerContactFinger f, int objectId, float distance, double t,
            bool valid = true, FingerContactHand hand = FingerContactHand.Left)
        {
            return new FingerContactSample
            {
                Hand = hand, Finger = f, ObjectId = objectId,
                SignedDistance = distance, Point = Vector3.zero, Normal = Vector3.up,
                Time = t, Valid = valid, TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        private static GLMH08102Runtime NewRt()
        {
            return new GLMH08102Runtime(FingerContactHand.Left,
                enterDistanceMeters: -0.005f, exitDistanceMeters: 0.005f,
                debounceFrames: 2, neighbourWindowMeters: 0.02f,
                hostStateMachine: new FingerContactStateMachine(-0.005f, 0.005f, 2, 2));
        }

        private static int CountEvents(IReadOnlyList<FingerContactEvent> events,
            FingerContactEventType type, FingerContactCancelReason? reason = null)
        {
            int n = 0;
            foreach (var e in events)
                if (e.Type == type && (reason == null || e.CancelReason == reason.Value))
                    n++;
            return n;
        }

        [Test]
        public void FilterAdmits_StaleAndSameTimestampSamples_AreRefused()
        {
            var rt = NewRt();
            Assert.AreEqual(HysteresisDecision.Admit, rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0)).Decision);
            Assert.AreEqual(HysteresisDecision.Refused, rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0)).Decision,
                "same-timestamp duplicate is refused");
            Assert.AreEqual(HysteresisDecision.Refused, rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 0.9)).Decision,
                "older sample is refused");
            Assert.AreEqual(2, rt.InvalidRefusals);
        }

        [Test]
        public void OldInvalidSample_CannotCancelNewerEpisode()
        {
            var rt = NewRt();
            // Open an episode on A.
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0));
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1));
            rt.StateMachine.DrainEvents();

            // A stale INVALID sample arrives: refused at frame identity; the
            // forwarded invalidated copy must not disturb the newer episode.
            var staleInvalid = S(FingerContactFinger.Index, ObjectIdA, 5f, 0.5, valid: false);
            Assert.AreEqual(HysteresisDecision.Refused, rt.Supervise(staleInvalid).Decision);

            // The episode survives: the next in-band sample is a Held, not a Cancel.
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.2));
            var events = rt.StateMachine.DrainEvents();
            Assert.AreEqual(0, CountEvents(events, FingerContactEventType.Cancel),
                "a stale invalid sample must not cancel a newer episode");
            Assert.AreEqual(1, CountEvents(events, FingerContactEventType.Held));
        }

        [Test]
        public void ValidEpisode_ProducesDownHeldUp_FromTheStateMachineOnly()
        {
            var rt = NewRt();
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0)); // debounce 1
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1)); // debounce 2 -> confirm
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.2)); // held
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, +0.5f, 1.3));  // exit latched
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, +0.5f, 1.4));  // exit debounce -> Up

            var events = rt.StateMachine.DrainEvents();
            Assert.AreEqual(1, CountEvents(events, FingerContactEventType.Down), "exactly one Down");
            Assert.GreaterOrEqual(CountEvents(events, FingerContactEventType.Held), 1);
            Assert.AreEqual(1, CountEvents(events, FingerContactEventType.Up), "exactly one Up");
            Assert.AreEqual(0, CountEvents(events, FingerContactEventType.Cancel));
        }

        [Test]
        public void ObjectSwitch_ProducesCanonicalCancelObjectSwitch()
        {
            var rt = NewRt();
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0));
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1)); // Down(A) confirmed

            // Object B while A's episode is open: the machine itself emits
            // Cancel(ObjectSwitch) and starts fresh on B.
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdB, -0.01f, 1.2));

            var events = rt.StateMachine.DrainEvents();
            Assert.AreEqual(1, CountEvents(events, FingerContactEventType.Cancel, FingerContactCancelReason.ObjectSwitch),
                "the canonical state machine emits Cancel(ObjectSwitch) itself");
            Assert.AreEqual(ObjectIdA, FindEvent(events, FingerContactEventType.Cancel).ObjectId,
                "the cancel names the OLD object");
        }

        [Test]
        public void InvalidSampleDuringEpisode_MachineEmitsCancelNotGhostUp()
        {
            var rt = NewRt();
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0));
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1)); // Down(A)

            // A fresh invalid sample (new timestamp): the machine's tracking-
            // loss path emits Cancel — never a fabricated Up.
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, 0f, 1.2, valid: false));

            var events = rt.StateMachine.DrainEvents();
            Assert.AreEqual(1, CountEvents(events, FingerContactEventType.Cancel));
            Assert.AreEqual(0, CountEvents(events, FingerContactEventType.Up),
                "invalid tracking ends in Cancel, never a ghost Up");
        }

        [Test]
        public void NeighbourGuard_RefusesSecondFingerOnNearbyObjectId()
        {
            var both = NewRt();
            // Index holds object 11.
            both.Supervise(S(FingerContactFinger.Index, 11, -0.01f, 1.0));
            both.Supervise(S(FingerContactFinger.Index, 11, -0.01f, 1.1)); // episode open on 11

            // Middle presses object 12 (delta 1 within the window): the guard
            // refuses the confirming sample.
            both.Supervise(S(FingerContactFinger.Middle, 12, -0.01f, 1.0));
            var guarded = both.Supervise(S(FingerContactFinger.Middle, 12, -0.01f, 1.1));
            Assert.AreEqual(HysteresisDecision.Refused, guarded.Decision);
            Assert.IsTrue(guarded.NeighbourGuarded, "the refusal is neighbour-guard typed");
            Assert.AreEqual(1, both.NeighbourRefusals);

            // And no Down for the guarded finger reached the machine:
            foreach (var e in both.StateMachine.Events)
                Assert.False(e.Type == FingerContactEventType.Down && e.Finger == FingerContactFinger.Middle,
                    "a neighbour-guarded finger never produces a Down");
        }

        [Test]
        public void FilterNeverGeneratesEvents_OnlyTheStateMachineDoes()
        {
            var rt = NewRt();
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0));
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1));
            rt.Supervise(S(FingerContactFinger.Ring, ObjectIdB, -0.02f, 1.2));
            rt.Supervise(S(FingerContactFinger.Ring, ObjectIdB, -0.02f, 1.3));

            // Every event in the machine's buffer carries the machine's own
            // monotonic sequence — the filter added none of its own.
            ulong last = 0;
            foreach (var e in rt.StateMachine.Events)
            {
                Assert.Greater(e.Sequence, last, "events come only from the single state-machine source");
                last = e.Sequence;
            }
        }

        [Test]
        public void TwoFingers_IndependentEpisodes_OneSourceOfTransitions()
        {
            var rt = NewRt();
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0));
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1)); // Down(A) index
            // Object 99: far from A (11) so the neighbour guard does not fire.
            rt.Supervise(S(FingerContactFinger.Middle, 99, -0.01f, 1.2));
            rt.Supervise(S(FingerContactFinger.Middle, 99, -0.01f, 1.3)); // Down(99) middle

            var events = rt.StateMachine.DrainEvents();
            int downs = 0;
            foreach (var e in events)
                if (e.Type == FingerContactEventType.Down) downs++;
            Assert.AreEqual(2, downs, "two independent episode Downs, one source");
        }

        // ------------------------------------------------------------------
        // Rework r4: Host-owned state machine + single submission path
        // ------------------------------------------------------------------

        [Test]
        public void R4_NullHostMachine_IsRefusedAtConstruction()
        {
            // The filter must NOT construct its own machine: the Host's
            // canonical state ownership is required explicitly.
            Assert.Throws<System.ArgumentNullException>(() =>
                new GLMH08102Runtime(FingerContactHand.Left,
                    -0.005f, 0.005f, 2, 0.02f, hostStateMachine: null));
        }

        [Test]
        public void R4_SuperviseIsTheSingleFeedPath_HostSeesSameMachine()
        {
            var hostMachine = new FingerContactStateMachine(-0.005f, 0.005f, 2, 2);
            var rt = new GLMH08102Runtime(FingerContactHand.Left,
                -0.005f, 0.005f, 2, 0.02f, hostStateMachine: hostMachine);

            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.0));
            rt.Supervise(S(FingerContactFinger.Index, ObjectIdA, -0.01f, 1.1)); // Down(A)

            // The machine the filter feeds IS the Host's instance: events
            // appear on the Host's own reference.
            Assert.AreSame(hostMachine, rt.StateMachine, "no private machine is constructed");
            Assert.GreaterOrEqual(hostMachine.Events.Count, 1, "the Host machine received the feed");
            int downs = 0;
            foreach (var e in hostMachine.Events)
                if (e.Type == FingerContactEventType.Down) downs++;
            Assert.AreEqual(1, downs, "exactly one Down through the single submission path");
        }

        private static FingerContactEvent FindEvent(IReadOnlyList<FingerContactEvent> events, FingerContactEventType type)
        {
            foreach (var e in events)
                if (e.Type == type)
                    return e;
            return default;
        }
    }
}
