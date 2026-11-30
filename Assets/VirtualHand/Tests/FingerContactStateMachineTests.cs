using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-014: keyboard-agnostic bimanual ten-finger contact core tests.
    /// Fixtures are a plane (ObjectId=101) and a sphere (ObjectId=202) — no
    /// letters, key codes or fixed-text logic anywhere.
    /// Events accumulate across Steps; Drain() delimits each inspected act.
    /// </summary>
    public class FingerContactStateMachineTests
    {
        private const int PlaneId = 101;
        private const int SphereId = 202;
        private const float Enter = -0.005f;
        private const float Exit = +0.005f;

        private FingerContactStateMachine _m;

        [SetUp]
        public void SetUp()
        {
            _m = new FingerContactStateMachine(Enter, Exit, 2, 2);
        }

        private void Drain() => _m.DrainEvents();

        private static FingerContactSample Sample(
            FingerContactHand hand, FingerContactFinger finger, int objectId,
            float distance, double time,
            FingerContactTruthSource src = FingerContactTruthSource.EngineCollision,
            bool valid = true)
        {
            return new FingerContactSample
            {
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                SignedDistance = distance,
                Point = new Vector3(0.1f, 0.2f, 0.3f),
                Normal = new Vector3(0f, 1f, 0f),
                Time = time,
                Valid = valid,
                TruthSource = src,
            };
        }

        private static List<FingerContactEventType> Types(FingerContactStateMachine m)
        {
            var t = new List<FingerContactEventType>();
            foreach (var e in m.Events) t.Add(e.Type);
            return t;
        }

        private static FingerContactSample DownSample(FingerContactHand h, FingerContactFinger f, int obj, double t)
        {
            return Sample(h, f, obj, -0.02f, t);
        }

        private static FingerContactSample UpSample(FingerContactHand h, FingerContactFinger f, int obj, double t)
        {
            return Sample(h, f, obj, +0.02f, t);
        }

        // ---------- Schmitt hysteresis + debounce ----------

        [Test]
        public void EnterExit_RequireDebounceSamples_BeforeEdges()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.0));
            Assert.IsEmpty(Types(_m), "enter pending is silent under the differential contract");

            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 2.0));
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Down, FingerContactEventType.Contact }, Types(_m));
            Drain();

            // Jitter into the hysteresis band: still Down, no event.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, 0f, 3.0));
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, +0.02f, 4.0)); // exit debounce 1
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Held, FingerContactEventType.Contact }, Types(_m),
                "Held + Contact mirror stay latched while the release debounce counts");

            // Second out-of-zone sample: Up confirmed (list is cumulative).
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, +0.02f, 5.0));
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Held, FingerContactEventType.Contact, FingerContactEventType.Up }, Types(_m));
        }

        [Test]
        public void Hysteresis_BandBetweenThresholds_ContinuesAsHeld()
        {
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, 1.0));
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, 2.0));
            Drain(); // Contact+Down consumed

            // Band sample: neither re-enter nor exit — no event.
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, 0f, 3.0));
            Assert.IsEmpty(Types(_m));

            // Back deep in-zone: Held continuation with its Contact mirror
            // (DS canonical: every confirmed-contact frame carries both), still
            // not a second Down.
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, -0.03f, 4.0));
            CollectionAssert.AreEqual(
                new[] { FingerContactEventType.Held, FingerContactEventType.Contact }, Types(_m));
        }

        [Test]
        public void JitterAroundThresholds_ProducesExactlyOneDown()
        {
            var times = new[] { 1.0, 1.1, 1.2, 1.3, 1.4, 1.5 };
            var dists = new[] { -0.02f, -0.01f, +0.002f, -0.02f, -0.03f, -0.01f };
            for (int i = 0; i < times.Length; i++)
                _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Middle, SphereId, dists[i], times[i]));
            var downs = _m.Events.Count(e => e.Type == FingerContactEventType.Down);
            Assert.AreEqual(1, downs, "exactly one Down across jitter");
        }

        // ---------- Same-frame idempotence ----------

        [Test]
        public void SameFrame_MultipleSamples_EmitAtMostOneEvent()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.0));
            Assert.IsEmpty(_m.Events.ToList(), "enter pending is silent under the differential contract");

            // Same timestamp resubmitted: ignored entirely.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.0));
            Assert.AreEqual(0, _m.Events.Count, "same-frame duplicate adds nothing");

            // Next timestamp: Down confirms with its Contact mirror.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 2.0));
            Assert.AreEqual(FingerContactEventType.Down, _m.Events[0].Type);
            Assert.AreEqual(FingerContactEventType.Contact, _m.Events[1].Type);
            Assert.AreEqual(2, _m.Events.Count);
        }

        // ---------- Object switching ----------

        [Test]
        public void ObjectSwitch_WhileDown_UpDownInOrder()
        {
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, 1.0));
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, 2.0));
            Drain(); // Down + Contact(mirror) on plane consumed

            // Switch to sphere while down: differential contract — the old episode is
            // cancelled with reason=OBJECT_SWITCH (never a fabricated Up), then the new
            // object starts its own episode.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, SphereId, -0.02f, 3.0));
            var types = Types(_m);
            Assert.AreEqual(FingerContactEventType.Cancel, types[0]);
            Assert.AreEqual(PlaneId, _m.Events[0].ObjectId);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, _m.Events[0].CancelReason);
            Assert.AreEqual(1, types.Count,
                "the replacement episode pends silently — no premature Contact mirror");
            Drain();

            // New object has a fresh episode: second in-zone sample confirms Down on sphere.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, SphereId, -0.02f, 4.0));
            types = Types(_m);
            Assert.AreEqual(FingerContactEventType.Down, types[0]);
            Assert.AreEqual(SphereId, _m.Events[0].ObjectId);
        }

        [Test]
        public void ObjectSwitch_WhilePendingDown_CancelsPendingThenRestarts()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Thumb, PlaneId, -0.02f, 1.0)); // silent pend
            Drain();

            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Thumb, SphereId, -0.02f, 2.0)); // switch pre-Down
            var types = Types(_m);
            Assert.AreEqual(FingerContactEventType.Cancel, types[0]);
            Assert.AreEqual(PlaneId, _m.Events[0].ObjectId);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, _m.Events[0].CancelReason);
            Assert.AreEqual(1, types.Count, "the new episode stays pending (silent) under the differential contract");
        }

        // ---------- Tracking loss → Cancel, never Up ----------

        [Test]
        public void TrackingLoss_WhileDown_EmitsCancelNotUp()
        {
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Index, SphereId, 1.0));
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Index, SphereId, 2.0));
            Drain();

            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Index, SphereId, -0.02f, 3.0, valid: false));
            var types = Types(_m);
            Assert.AreEqual(1, types.Count);
            Assert.AreEqual(FingerContactEventType.Cancel, types[0]);
            Assert.IsFalse(types.Contains(FingerContactEventType.Up), "loss must not fabricate Up");
        }

        [Test]
        public void TrackingLoss_WhilePendingUp_AlsoCancels()
        {
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, 1.0));
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, 2.0));
            Drain();

            _m.Step(UpSample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, 3.0)); // exit debounce 1
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Held, FingerContactEventType.Contact }, Types(_m),
                "Held + Contact mirror latch on the first out-of-zone frame while release is pending");
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, PlaneId, +0.02f, 4.0, valid: false));
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Held, FingerContactEventType.Contact, FingerContactEventType.Cancel }, Types(_m));
        }

        [Test]
        public void LossThenReacquisition_StartsFreshContactEpisode()
        {
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Little, PlaneId, 1.0));
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Little, PlaneId, 2.0));
            Drain(); // Contact + Down consumed

            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Little, PlaneId, -0.02f, 3.0, valid: false));
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Cancel }, Types(_m));
            Drain();

            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Little, PlaneId, -0.02f, 4.0)); // fresh pend, silent
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Little, PlaneId, -0.02f, 5.0)); // fresh Down
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Down, FingerContactEventType.Contact }, Types(_m));
        }

        [Test]
        public void CancelHand_FingerExplicit_ClearsOnlyThatFinger()
        {
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, 1.0));
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, 2.0)); // Index Down
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Thumb, PlaneId, 3.0));
            _m.Step(DownSample(FingerContactHand.Left, FingerContactFinger.Thumb, PlaneId, 4.0)); // Thumb Down
            Drain();

            _m.CancelHand(FingerContactHand.Left, FingerContactFinger.Index, 5.0);
            CollectionAssert.AreEqual(new[] { FingerContactEventType.Cancel }, Types(_m));
            Drain();

            // Index free again; Thumb untouched (no event from it). The fresh
            // episode stays pending and silent until its debounce completes.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 6.0));
            Assert.IsEmpty(Types(_m), "fresh episode pends silently under the differential contract");
        }

        // ---------- Bimanual + ten-finger ----------

        [Test]
        public void TenFingers_BothHands_SameObject_IsolatedStates()
        {
            foreach (var hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
                foreach (var f in Fingers())
                    _m.Step(Sample(hand, f, PlaneId, -0.02f, 1.0));
            Assert.AreEqual(0, _m.Events.Count, "enter pending is silent under the differential contract");

            foreach (var hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
                foreach (var f in Fingers())
                    _m.Step(Sample(hand, f, PlaneId, -0.02f, 2.0));
            Assert.AreEqual(10, _m.Events.Count(e => e.Type == FingerContactEventType.Down), "ten Downs");
            Assert.AreEqual(10, _m.Events.Count(e => e.Type == FingerContactEventType.Contact), "ten Contact mirrors");
            Assert.AreEqual(20, _m.Events.Select(e => e.Sequence).Distinct().Count(), "unique sequences");
        }

        [Test]
        public void LeftRightIsolation_SameFinger_SameObject_NoCrossTalk()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.0));
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 2.0)); // Left Down
            Drain();

            // Right same finger, same object, later time: independent lifecycle,
            // and its first in-zone sample pends silently.
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Index, PlaneId, -0.02f, 3.0));
            Assert.IsEmpty(Types(_m), "right hand pend is silent under the differential contract");
        }

        // ---------- Event order & sequence ----------

        [Test]
        public void Sequence_IsGloballyMonotonic_AcrossHandsAndEvents()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.0));
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, SphereId, -0.02f, 1.1));
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.2)); // Down
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, SphereId, -0.02f, 1.3)); // Down
            Drain();

            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, SphereId, +0.03f, 1.4));
            _m.Step(Sample(FingerContactHand.Right, FingerContactFinger.Thumb, SphereId, +0.03f, 1.5)); // Up

            var seq = _m.Events.Select(e => e.Sequence).ToList();
            Assert.AreEqual(seq.Count, seq.Distinct().Count(), "sequences unique");
            Assert.AreEqual(FingerContactEventType.Up, _m.Events[_m.Events.Count - 1].Type);
        }

        // ---------- Non-finite and out-of-order inputs ----------

        [Test]
        public void NonFiniteInputs_AreIgnoredDefensively()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, float.NaN, 1.0));
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, float.PositiveInfinity, 2.0));
            var s = Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 3.0);
            s.Point = new Vector3(float.NaN, 0f, 0f);
            _m.Step(s);
            Assert.IsEmpty(_m.Events.ToList());

            // Machine still works afterwards: the valid sample pends silently
            // (differential contract — no Contact before confirmation).
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 4.0));
            Assert.IsEmpty(_m.Events.ToList(), "a single in-zone sample stays pending and silent");
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 5.0));
            CollectionAssert.AreEqual(
                new[] { FingerContactEventType.Down, FingerContactEventType.Contact },
                Types(_m), "confirmation emits Down with its Contact mirror");
        }

        [Test]
        public void OutOfOrderTime_IsRejected()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 5.0));
            Assert.IsEmpty(_m.Events.ToList(), "enter pending is silent under the differential contract");

            // Earlier timestamp: rejected.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 4.0));
            Assert.AreEqual(0, _m.Events.Count, "out-of-order sample adds nothing");

            // Monotonic flow resumes: Down confirms with its Contact mirror.
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 6.0));
            Assert.AreEqual(FingerContactEventType.Down, _m.Events[0].Type);
            Assert.AreEqual(FingerContactEventType.Contact, _m.Events[1].Type);
        }

        // ---------- Provenance ----------

        [Test]
        public void TruthSources_AreCarriedThrough_AndKeptDistinct()
        {
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 1.0,
                FingerContactTruthSource.ExternalTruth));
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 2.0,
                FingerContactTruthSource.InferredContact));
            _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, PlaneId, -0.02f, 3.0,
                FingerContactTruthSource.EngineCollision));

            // Confirmation happens at t=2.0 (EnterDebounceSamples=2) and emits
            // Down + Contact carrying THAT confirming sample's provenance.
            var events = _m.Events;
            Assert.AreEqual(FingerContactEventType.Down, events[0].Type);
            Assert.AreEqual(FingerContactEventType.Contact, events[1].Type);
            Assert.AreEqual(FingerContactTruthSource.InferredContact, events[0].TruthSource);
            Assert.AreEqual(FingerContactTruthSource.InferredContact, events[1].TruthSource);
            Assert.AreEqual(FingerContactEventType.Held, events[2].Type);
            Assert.AreEqual(FingerContactTruthSource.EngineCollision, events[2].TruthSource);
        }

        [Test]
        public void CoreTypes_ExposeNoKeyboardVocabulary()
        {
            var coreTypes = new[] { typeof(FingerContactEvent), typeof(FingerContactStateMachine) };
            foreach (var t in coreTypes)
            {
                foreach (var p in t.GetProperties())
                    StringAssert.DoesNotContain("key", p.Name.ToLowerInvariant(), t.Name + "." + p.Name);
                foreach (var mth in t.GetMethods())
                    StringAssert.DoesNotContain("key", mth.Name.ToLowerInvariant(), t.Name + "." + mth.Name);
                foreach (var fld in t.GetFields())
                    StringAssert.DoesNotContain("key", fld.Name.ToLowerInvariant(), t.Name + "." + fld.Name);
            }
        }

        // ---------- Plane and sphere fixtures both work ----------

        [Test]
        public void PlaneAndSphere_Fixtures_BothProduceSameLifecycle()
        {
            foreach (var objId in new[] { PlaneId, SphereId })
            {
                _m.Reset();
                _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Ring, objId, -0.02f, 1.0));
                _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Ring, objId, -0.02f, 2.0)); // Down
                _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Ring, objId, +0.02f, 3.0)); // Held + Contact latch
                _m.Step(Sample(FingerContactHand.Left, FingerContactFinger.Ring, objId, +0.02f, 4.0)); // Up
                CollectionAssert.AreEqual(new[]
                {
                    FingerContactEventType.Down, FingerContactEventType.Contact,
                    FingerContactEventType.Held, FingerContactEventType.Contact, FingerContactEventType.Up,
                }, Types(_m), "fixture objectId=" + objId);
            }
        }

        [Test]
        public void DownFollowedByCleanUp_LifecycleHasNoDuplicates()
        {
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Ring, SphereId, 1.0));
            _m.Step(DownSample(FingerContactHand.Right, FingerContactFinger.Ring, SphereId, 2.0));
            _m.Step(UpSample(FingerContactHand.Right, FingerContactFinger.Ring, SphereId, 3.0));
            _m.Step(UpSample(FingerContactHand.Right, FingerContactFinger.Ring, SphereId, 4.0));

            var downs = _m.Events.Count(e => e.Type == FingerContactEventType.Down
                                          && e.Hand == FingerContactHand.Right
                                          && e.Finger == FingerContactFinger.Ring);
            var ups = _m.Events.Count(e => e.Type == FingerContactEventType.Up
                                        && e.Hand == FingerContactHand.Right
                                        && e.Finger == FingerContactFinger.Ring);
            Assert.AreEqual(1, downs, "zero duplicate Down");
            Assert.AreEqual(1, ups, "each Down has at most one Up");
        }

        [Test]
        public void InvalidConstructorArguments_AreRejected()
        {
            Assert.Throws<ArgumentException>(() => new FingerContactStateMachine(+0.01f, -0.01f, 2, 2));
            Assert.Throws<ArgumentException>(() => new FingerContactStateMachine(Enter, Exit, 0, 2));
            Assert.Throws<ArgumentException>(() => new FingerContactStateMachine(Enter, Exit, 2, 0));
        }

        private static IEnumerable<FingerContactFinger> Fingers()
        {
            return new[]
            {
                FingerContactFinger.Thumb, FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring, FingerContactFinger.Little,
            };
        }
    }
}
