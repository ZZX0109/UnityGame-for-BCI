using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.H08;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-102 targeted EditMode tests: ten-finger spatial/temporal
    /// hysteresis, multi-finger concurrency and neighbour mis-touch handling.
    /// Core metric: per-finger Down/Held/Up/Cancel exactly-once and
    /// simultaneous-fire tests; zero ghost/duplicate terminal events.
    /// </summary>
    public class GLMH08102Tests
    {
        private const float Enter = -0.002f;
        private const float Exit = 0.002f;

        private static FingerContactSample Sample(FingerContactFinger f, int objectId,
            float distance, double t,
            FingerContactHand hand = FingerContactHand.Left,
            FingerContactTruthSource source = FingerContactTruthSource.EngineCollision)
        {
            return new FingerContactSample
            {
                Hand = hand,
                Finger = f,
                ObjectId = objectId,
                SignedDistance = distance,
                Point = new Vector3(0f, 0f, 0f),
                Normal = new Vector3(0f, 1f, 0f),
                Time = t,
                Valid = true,
                TruthSource = source,
            };
        }

        private static GLMH08102Runtime NewRuntime()
        {
            return new GLMH08102Runtime(FingerContactHand.Left,
                enterDistanceMeters: Enter, exitDistanceMeters: Exit,
                debounceFrames: 2, neighbourWindowMeters: 0.004f);
        }

        // ------------------------------------------------------------------
        // Spatial + temporal hysteresis: Down exactly once, Up exactly once
        // ------------------------------------------------------------------

        [Test]
        public void Hysteresis_EnterThenExit_ProducesExactlyOneDownOneUp()
        {
            var rt = NewRuntime();

            // Approach: contact notice, then debounce confirmation.
            var s1 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            Assert.AreEqual(HysteresisDecision.EnterCandidate, s1.Decision);
            Assert.AreEqual(FingerContactEventType.Contact, s1.Event.Type);

            var s2 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1));
            Assert.AreEqual(HysteresisDecision.Down, s2.Decision);
            Assert.AreEqual(FingerContactEventType.Down, s2.Event.Type);

            // Inside the exit zone: Held continues the episode, at most once
            // per timestamp — a duplicate sample at the SAME time relays nothing.
            var s3 = rt.Step(Sample(FingerContactFinger.Index, 101, 0.001f, 1.2));
            Assert.AreEqual(HysteresisDecision.Held, s3.Decision);
            Assert.AreEqual(FingerContactEventType.Held, s3.Event.Type);
            var s4 = rt.Step(Sample(FingerContactFinger.Index, 101, 0.001f, 1.2));
            Assert.AreEqual(HysteresisDecision.RefusedStaleTime, s4.Decision,
                "a same-timestamp re-delivery is refused as a duplicate frame");
            Assert.AreEqual(0UL, s4.Event.Sequence,
                "a second Held at the same timestamp must not relay a duplicate event");

            // Beyond the exit zone: Up, exactly once.
            var s5 = rt.Step(Sample(FingerContactFinger.Index, 101, 0.010f, 1.4));
            Assert.AreEqual(HysteresisDecision.Up, s5.Decision);
            Assert.AreEqual(FingerContactEventType.Up, s5.Event.Type);

            // Boundary chatter: between enter and exit thresholds, nothing fires.
            var s6 = rt.Step(Sample(FingerContactFinger.Index, 101, 0.000f, 1.5));
            Assert.AreEqual(HysteresisDecision.Idle, s6.Decision,
                "the dead zone between enter and exit must not reopen an episode");
            Assert.AreEqual(0, rt.ActiveEpisodeCount);
        }

        [Test]
        public void Hysteresis_BoundaryChatter_DoesNotChatterTerminals()
        {
            var rt = NewRuntime();
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1)); // Down

            // Oscillate inside the hysteresis band 20 times: no terminals.
            double t = 1.2;
            for (int i = 0; i < 20; i++)
            {
                float d = i % 2 == 0 ? 0.001f : -0.001f; // inside exit/enter zone band
                var o = rt.Step(Sample(FingerContactFinger.Index, 101, d, t));
                Assert.AreEqual(HysteresisDecision.Held, o.Decision, $"chatter at step {i}");
                t += 0.1;
            }
            Assert.AreEqual(1, rt.ActiveEpisodeCount, "exactly one episode through the chatter");
        }

        // ------------------------------------------------------------------
        // Temporal debounce: transient blips never become Down (zero ghosts)
        // ------------------------------------------------------------------

        [Test]
        public void TemporalDebounce_TransientBlip_ClearsSilently_NoGhostUp()
        {
            var rt = NewRuntime();

            // One sample inside the enter zone, then gone: the candidate
            // never became a Down, so no Up may ever appear.
            var s1 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            Assert.AreEqual(HysteresisDecision.EnterCandidate, s1.Decision);
            var s2 = rt.Step(Sample(FingerContactFinger.Index, 101, 0.050f, 1.1));
            Assert.AreEqual(HysteresisDecision.Idle, s2.Decision);
            Assert.AreEqual(0, rt.ActiveEpisodeCount);

            // The finger re-enters: a fresh candidate starts from zero progress
            // and confirms on the second consecutive sample.
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.2));
            var s4 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.3));
            Assert.AreEqual(HysteresisDecision.Down, s4.Decision, "a persistent candidate confirms");
        }

        // ------------------------------------------------------------------
        // Multi-finger concurrency: ten fingers fire simultaneously
        // ------------------------------------------------------------------

        [Test]
        public void TenFingers_SimultaneousDown_EachExactlyOnce_WithGlobalSequence()
        {
            // Ten-finger concurrency = two hands × five fingers: independent
            // per-hand runtimes driven at the same timestamps.
            var left = NewRuntime();
            var right = new GLMH08102Runtime(FingerContactHand.Right,
                enterDistanceMeters: Enter, exitDistanceMeters: Exit,
                debounceFrames: 2, neighbourWindowMeters: 0.004f);
            var fingers = new[]
            {
                FingerContactFinger.Thumb, FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring, FingerContactFinger.Little,
            };
            ulong maxLeftSequence = 0;
            int leftDowns = 0;
            int rightDowns = 0;

            for (int phase = 0; phase < 2; phase++)
            {
                foreach (FingerContactFinger f in fingers)
                {
                    var o = left.Step(Sample(f, 500, -0.004f, 2.0 + phase * 0.1));
                    if (o.Decision == HysteresisDecision.Down)
                    {
                        leftDowns++;
                        Assert.Greater(o.Event.Sequence, maxLeftSequence,
                            "the global sequence must be strictly monotonic");
                        maxLeftSequence = o.Event.Sequence;
                    }
                    var r = right.Step(Sample(f, 600, -0.004f, 2.0 + phase * 0.1,
                        FingerContactHand.Right));
                    if (r.Decision == HysteresisDecision.Down) rightDowns++;
                }
            }
            Assert.AreEqual(5, leftDowns, "all five left fingers confirm Down concurrently");
            Assert.AreEqual(5, rightDowns, "all five right fingers confirm Down concurrently");
            Assert.AreEqual(5, left.ActiveEpisodeCount);
            Assert.AreEqual(5, right.ActiveEpisodeCount);

            // Simultaneous Up: all episodes close exactly once.
            int leftUps = 0;
            int rightUps = 0;
            foreach (FingerContactFinger f in fingers)
            {
                if (left.Step(Sample(f, 500, 0.020f, 2.3)).Decision == HysteresisDecision.Up) leftUps++;
                if (right.Step(Sample(f, 600, 0.020f, 2.3, FingerContactHand.Right)).Decision == HysteresisDecision.Up) rightUps++;
            }
            Assert.AreEqual(5, leftUps, "left episodes close concurrently, one Up each");
            Assert.AreEqual(5, rightUps, "right episodes close concurrently, one Up each");
            Assert.AreEqual(0, left.ActiveEpisodeCount);
            Assert.AreEqual(0, right.ActiveEpisodeCount);
        }

        // ------------------------------------------------------------------
        // Neighbour mis-touch guard
        // ------------------------------------------------------------------

        [Test]
        public void NeighbourGuard_AdjacentObjectWhileNeighbourActive_IsRefusedAsMisTouch()
        {
            var rt = NewRuntime();
            // Index confirmed on object 101.
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1));

            // Middle finger detects a *different* object while the neighbour
            // holds an episode: the FIRST confirmation is refused (likely
            // mis-touch — adjacent fingers share the contact frame).
            var s1 = rt.Step(Sample(FingerContactFinger.Middle, 202, -0.003f, 1.2));
            Assert.AreEqual(HysteresisDecision.EnterCandidate, s1.Decision);
            var s2 = rt.Step(Sample(FingerContactFinger.Middle, 202, -0.003f, 1.3));
            Assert.AreEqual(HysteresisDecision.RefusedNeighbourGuard, s2.Decision,
                "an adjacent-object confirmation while a neighbour is active must be refused once");
            Assert.AreEqual(1, rt.NeighbourRefusals);

            // The candidate persists (still in the enter zone): the next
            // debounce window confirms — a persistent press is deliberate.
            var s3 = rt.Step(Sample(FingerContactFinger.Middle, 202, -0.003f, 1.4));
            Assert.AreEqual(HysteresisDecision.EnterCandidate, s3.Decision);
            var s4 = rt.Step(Sample(FingerContactFinger.Middle, 202, -0.003f, 1.5));
            Assert.AreEqual(HysteresisDecision.Down, s4.Decision,
                "a persistent press is deliberate and confirms after the guard refusal");
            Assert.AreEqual(2, rt.ActiveEpisodeCount, "two episodes now (index + middle)");
        }

        [Test]
        public void NeighbourGuard_SameObjectMultiFingerGrip_IsAlwaysAllowed()
        {
            var rt = NewRuntime();
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1)); // index Down on 101

            // Thumb on the SAME object: a legal multi-finger grip, never guarded.
            rt.Step(Sample(FingerContactFinger.Thumb, 101, -0.003f, 1.2));
            var s = rt.Step(Sample(FingerContactFinger.Thumb, 101, -0.003f, 1.3));
            Assert.AreEqual(HysteresisDecision.Down, s.Decision);
            Assert.AreEqual(2, rt.ActiveEpisodeCount);
            Assert.AreEqual(0, rt.NeighbourRefusals);
        }

        // ------------------------------------------------------------------
        // Invalid / stale input: typed refusals, zero state change
        // ------------------------------------------------------------------

        [Test]
        public void InvalidAndStaleInput_TypedRefusal_NoStateChange()
        {
            var rt = NewRuntime();
            Assert.AreEqual(HysteresisDecision.RefusedInvalid,
                rt.Step(Sample(FingerContactFinger.Index, 101, float.NaN, 1.0)).Decision);
            Assert.AreEqual(HysteresisDecision.RefusedInvalid,
                rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, double.NaN)).Decision);

            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 2.0));
            Assert.AreEqual(HysteresisDecision.RefusedStaleTime,
                rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0)).Decision,
                "an older timestamp after a newer sample must be refused");

            Assert.AreEqual(0, rt.ActiveEpisodeCount, "refusals never open episodes");
        }

        // ------------------------------------------------------------------
        // Tracking loss: exactly-once Cancel with the frozen sample clock
        // ------------------------------------------------------------------

        [Test]
        public void CancelAll_ExactlyOneCancelPerEpisode_PendingCandidatesSilent()
        {
            var rt = NewRuntime();
            // Two confirmed episodes. The thumb's different-object confirmation
            // is guard-refused once (index is already active on 101), so the
            // thumb presses persistently and confirms on the next window.
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1));
            rt.Step(Sample(FingerContactFinger.Thumb, 102, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Thumb, 102, -0.003f, 1.1)); // guard refusal
            rt.Step(Sample(FingerContactFinger.Thumb, 102, -0.003f, 1.2));
            rt.Step(Sample(FingerContactFinger.Thumb, 102, -0.003f, 1.3)); // persistent: Down
            rt.Step(Sample(FingerContactFinger.Middle, 103, -0.003f, 1.4)); // pending only

            var cancelled = rt.CancelAll(5.0);
            Assert.AreEqual(2, cancelled.Count, "only confirmed episodes get a Cancel");
            foreach (var e in cancelled)
            {
                Assert.AreEqual(FingerContactEventType.Cancel, e.Type);
                Assert.AreEqual(5.0, e.Time, 1e-12, "Cancel carries the loss clock");
                Assert.AreEqual(FingerContactTruthSource.InferredContact, e.TruthSource,
                    "supervisor-injected Cancels are labelled inferred, never engine truth");
            }
            Assert.AreEqual(0, rt.ActiveEpisodeCount);

            // Idempotent: a second loss with no episodes cancels nothing.
            Assert.AreEqual(0, rt.CancelAll(5.1).Count);
        }

        // ------------------------------------------------------------------
        // Construction guards + side identity
        // ------------------------------------------------------------------

        [Test]
        public void InvalidSample_TerminatesEpisodeWithCancel_NamingEpisodeObject()
        {
            var rt = NewRuntime();
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1)); // Down

            // An invalid (Valid=false) sample must safely terminate the live
            // episode with a Cancel naming the EPISODE object, never a ghost Up.
            var invalid = Sample(FingerContactFinger.Index, 101, -0.003f, 1.2);
            invalid.Valid = false;
            var o = rt.Step(invalid);
            Assert.AreEqual(HysteresisDecision.Up, o.Decision,
                "the safe-termination path surfaces as the typed Up/terminal decision");
            Assert.AreEqual(FingerContactEventType.Cancel, o.Event.Type,
                "an invalid-sample termination is a Cancel, never a fabricated Up");
            Assert.AreEqual(101, o.Event.ObjectId, "the terminal names the episode object");
            Assert.AreEqual(FingerContactTruthSource.InferredContact, o.Event.TruthSource);
            Assert.AreEqual(0, rt.ActiveEpisodeCount);
        }

        [Test]
        public void SameTimestampDuplicate_NeverAdvancesDebounce()
        {
            var rt = NewRuntime();
            // First sample: Contact notice (debounce 1/2).
            var s1 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            Assert.AreEqual(HysteresisDecision.EnterCandidate, s1.Decision);

            // Re-delivery at the SAME timestamp: must be ignored entirely.
            var dup = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            Assert.AreEqual(HysteresisDecision.RefusedStaleTime, dup.Decision);

            // Only a strictly newer sample advances debounce to confirm.
            var s2 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1));
            Assert.AreEqual(HysteresisDecision.Down, s2.Decision);
        }

        [Test]
        public void DifferentObjectObservation_ProducesUpForEpisodeObject_ThenFreshCandidate()
        {
            var rt = NewRuntime();
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1)); // Down on A=101

            // An observation of object B while A is active: canonical
            // Cancel(ObjectSwitch) for A — B can never produce a Held or
            // terminal naming A.
            var o = rt.Step(Sample(FingerContactFinger.Index, 202, 0.001f, 1.2));
            Assert.AreEqual(HysteresisDecision.Up, o.Decision,
                "the object-switch termination surfaces through the terminal decision");
            Assert.AreEqual(FingerContactEventType.Cancel, o.Event.Type);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, o.Event.CancelReason,
                "the switch must carry the canonical ObjectSwitch reason");
            Assert.AreEqual(101, o.Event.ObjectId, "the Cancel names the episode object A");
            Assert.AreEqual(FingerContactTruthSource.InferredContact, o.Event.TruthSource,
                "an inferred terminal is labelled inferred, not engine truth");

            // B becomes a fresh candidate only from the next samples.
            rt.Step(Sample(FingerContactFinger.Index, 202, -0.003f, 1.3));
            var down = rt.Step(Sample(FingerContactFinger.Index, 202, -0.003f, 1.4));
            Assert.AreEqual(HysteresisDecision.Down, down.Decision);
            Assert.AreEqual(202, down.Event.ObjectId, "the new episode names B");
        }

        [Test]
        public void StaleInvalidSample_CannotCancelNewerHold()
        {
            var rt = NewRuntime();
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1)); // Down on A=101

            // A delayed VALID observation of object B (different object) first
            // closes A with Cancel(ObjectSwitch)...
            var switchSample = rt.Step(Sample(FingerContactFinger.Index, 202, -0.003f, 1.2));
            Assert.AreEqual(FingerContactEventType.Cancel, switchSample.Event.Type);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, switchSample.Event.CancelReason);

            // ...then a fresh Down on B and a NEW hold.
            rt.Step(Sample(FingerContactFinger.Index, 202, -0.003f, 1.3));
            rt.Step(Sample(FingerContactFinger.Index, 202, -0.003f, 1.4)); // Down on B=202

            // An OLD invalid sample (timestamp 1.0, before the switch) arrives
            // late: the chronological check runs FIRST, so it is refused as a
            // duplicate/stale frame and can NOT cancel the newer B hold.
            var staleInvalid = Sample(FingerContactFinger.Index, 202, -0.003f, 1.0);
            staleInvalid.Valid = false;
            var o = rt.Step(staleInvalid);
            Assert.AreEqual(HysteresisDecision.RefusedStaleTime, o.Decision);
            Assert.AreEqual(1, rt.ActiveEpisodeCount, "the newer B hold survives the stale invalid sample");
        }

        [Test]
        public void InvalidSample_SafeCancel_BeforeChronologicalRefusalPaths()
        {
            var rt = NewRuntime();
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0));
            rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1)); // Down

            // A CURRENT invalid sample safely cancels the live episode.
            var invalid = Sample(FingerContactFinger.Index, 101, -0.003f, 1.2);
            invalid.Valid = false;
            var o = rt.Step(invalid);
            Assert.AreEqual(FingerContactEventType.Cancel, o.Event.Type);
            Assert.AreEqual(101, o.Event.ObjectId);
            Assert.AreEqual(0, rt.ActiveEpisodeCount);
        }

        [Test]
        public void Constructor_GuardsHysteresisAndSide()
        {
            Assert.Throws<ArgumentException>(() => new GLMH08102Runtime(
                FingerContactHand.Left, enterDistanceMeters: 0.0f, exitDistanceMeters: 0.0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GLMH08102Runtime(
                FingerContactHand.Left, debounceFrames: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GLMH08102Runtime(
                (FingerContactHand)7));
        }

        [Test]
        public void CrossedHandSample_IsTypedRefused()
        {
            var left = NewRuntime();
            Assert.AreEqual(HysteresisDecision.RefusedInvalid,
                left.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0,
                    FingerContactHand.Right)).Decision,
                "a right-hand sample submitted to the left runtime must be refused");
        }

        [Test]
        public void Provenance_PreservedFromSample()
        {
            var rt = NewRuntime();
            var s1 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.0,
                source: FingerContactTruthSource.ExternalTruth));
            Assert.AreEqual(FingerContactTruthSource.ExternalTruth, s1.Event.TruthSource,
                "relayed raw notices keep the sample's own provenance");
            var s2 = rt.Step(Sample(FingerContactFinger.Index, 101, -0.003f, 1.1,
                source: FingerContactTruthSource.ExternalTruth));
            Assert.AreEqual(FingerContactTruthSource.ExternalTruth, s2.Event.TruthSource,
                "Down keeps the sample's provenance; no upgrade to engine truth");
        }
    }
}
