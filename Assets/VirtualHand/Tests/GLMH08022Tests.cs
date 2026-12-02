using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-022: contact eligibility separation + one-terminal-per-episode
    /// evidence log over the accepted H08-021 state machine. Scenario matrix:
    /// 2 comparators (eligible vs display-only), fault families (invalid
    /// sample / refused source / excluded joint / stale clock / ghost
    /// terminal), and the five frozen edge cases.
    /// </summary>
    public class GLMH08022Tests
    {
        const float Enter = -0.005f;
        const float Exit = 0.005f;

        static FingerContactSample Sample(FingerContactHand hand, FingerContactFinger finger,
            int objectId, float distance, double time,
            FingerContactTruthSource source = FingerContactTruthSource.EngineCollision,
            bool valid = true)
        {
            return new FingerContactSample
            {
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                SignedDistance = distance,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = time,
                Valid = valid,
                TruthSource = source,
            };
        }

        /// <summary>Drives one finger deep enough to confirm a Down (enter debounce = 2).</summary>
        static FingerContactStateMachine ConfirmDown(FingerContactStateMachine sm, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double t0)
        {
            sm.Step(Sample(hand, finger, objectId, -0.010f, t0));
            sm.Step(Sample(hand, finger, objectId, -0.010f, t0 + 0.01));
            return sm;
        }

        // ------------------------------------------------------------------
        // Eligibility separation: display-only samples never become evidence
        // ------------------------------------------------------------------

        [Test]
        public void Eligibility_JointMaskExcluded_NeverReachesStateMachine()
        {
            var mask = new bool[2, 5];
            mask[(int)FingerContactHand.Left, (int)FingerContactFinger.Index] = true; // only the index is necessary
            var log = new ContactEpisodeEvidenceLogger(jointMask: mask);

            Assert.AreEqual(ContactEligibilityReason.Eligible,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1, -0.01f, 1.0)));
            Assert.AreEqual(ContactEligibilityReason.JointMaskExcluded,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Thumb, 1, -0.01f, 1.0)),
                "an excluded finger is DISPLAY-only: typed refusal, never evidence");

            // correct usage: the caller checks eligibility BEFORE feeding the
            // state machine, so the excluded thumb's contact is never stepped
            // at all — its events can never reach the evidence layer.
            var sm = new FingerContactStateMachine(Enter, Exit);
            var thumbSample = Sample(FingerContactHand.Left, FingerContactFinger.Thumb, 1, -0.010f, 1.0);
            if (log.EvaluateEligibility(thumbSample) == ContactEligibilityReason.Eligible)
            {
                sm.Step(thumbSample);
            }
            log.Record(sm.DrainEvents());
            Assert.AreEqual(0, log.Episodes.Count, "excluded-joint contact never opens an episode");
        }

        [Test]
        public void Eligibility_TruthSourceRefused_BeforeStateMachine()
        {
            var log = new ContactEpisodeEvidenceLogger(
                acceptedSources: new[] { FingerContactTruthSource.EngineCollision });

            Assert.AreEqual(ContactEligibilityReason.TruthSourceRefused,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1,
                    -0.01f, 1.0, source: FingerContactTruthSource.InferredContact)),
                "an unaccepted truth source is refused before it can create evidence");
        }

        [Test]
        public void Eligibility_FaultFamilies_TypedAndDistinct()
        {
            var log = new ContactEpisodeEvidenceLogger();
            Assert.AreEqual(ContactEligibilityReason.TrackingLost,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1, -0.01f, 1.0, valid: false)));
            Assert.AreEqual(ContactEligibilityReason.NonFiniteSample,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1, float.NaN, 1.0)));
            Assert.AreEqual(ContactEligibilityReason.Eligible,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1, -0.01f, 2.0)),
                "the first valid sample sets the monotonic watermark");
            Assert.AreEqual(ContactEligibilityReason.StaleTimestamp,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1, -0.01f, 2.0)),
                "same timestamp again is stale (monotonic watermark)");
            Assert.AreEqual(ContactEligibilityReason.Eligible,
                log.EvaluateEligibility(Sample(FingerContactHand.Left, FingerContactFinger.Index, 1, -0.01f, 2.5)),
                "a strictly later time is eligible again");
        }

        // ------------------------------------------------------------------
        // One terminal per episode + ghost refusal
        // ------------------------------------------------------------------

        [Test]
        public void Episode_OpenedOnDown_ClosedOnUp_ExactlyOnce()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            log.Record(sm.DrainEvents());
            Assert.AreEqual(1, log.Episodes.Count);
            Assert.IsFalse(log.Episodes[0].TerminalKnown, "open episode: terminal is an explicit UNKNOWN");
            Assert.AreEqual(1, log.OpenEpisodeCount);

            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 7, +0.020f, 2.0));
            log.Record(sm.DrainEvents());
            Assert.IsTrue(log.Episodes[0].TerminalKnown);
            Assert.AreEqual(FingerContactEventType.Up, log.Episodes[0].Terminal.Value.Type);
            Assert.AreEqual(0, log.OpenEpisodeCount);
            Assert.AreEqual(0, log.GhostTerminalRefused);
        }

        [Test]
        public void Episode_ReplayedTerminal_IsGhostRefused_NeverLogged()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            log.Record(sm.DrainEvents());
            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 7, +0.020f, 2.0));
            log.Record(sm.DrainEvents());
            Assert.AreEqual(1, log.Episodes.Count);
            Assert.IsTrue(log.Episodes[0].TerminalKnown);

            // REPLAY the same terminal: must be refused as a ghost, not re-logged
            log.RecordEvent(new FingerContactEvent
            {
                Type = FingerContactEventType.Up,
                Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index,
                ObjectId = 7,
                Time = 2.0,
                Sequence = 999,
            });
            Assert.AreEqual(1, log.GhostTerminalRefused, "the replayed terminal is a counted anomaly");
            Assert.AreEqual(1, log.Episodes.Count, "no second evidence line appears");
        }

        [Test]
        public void TerminalWithoutOpenEpisode_IsGhostRefused()
        {
            var log = new ContactEpisodeEvidenceLogger();

            // a CANCEL with no open episode is the state machine's pre-confirmation
            // path — absorbed silently (r-review semantics), NOT a ghost
            log.RecordEvent(new FingerContactEvent
            {
                Type = FingerContactEventType.Cancel,
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Little,
                ObjectId = 3,
                Time = 1.0,
                Sequence = 1,
                CancelReason = FingerContactCancelReason.ObjectSwitch,
            });
            Assert.AreEqual(0, log.GhostTerminalRefused, "pre-confirmation Cancels are absorbed, not anomalies");
            Assert.AreEqual(0, log.Episodes.Count, "no episode, no evidence");

            // an UP with no open episode IS a genuine ghost: Up is only ever
            // emitted from the confirmed-Down path
            log.RecordEvent(new FingerContactEvent
            {
                Type = FingerContactEventType.Up,
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Little,
                ObjectId = 3,
                Time = 2.0,
                Sequence = 2,
            });
            Assert.AreEqual(1, log.GhostTerminalRefused, "a replayed/duplicate Up is a counted anomaly");
            Assert.AreEqual(0, log.Episodes.Count, "still no evidence line");
        }

        // ------------------------------------------------------------------
        // The five frozen edge cases (differential corpus alignment)
        // ------------------------------------------------------------------

        [Test]
        public void EdgeCase_ConfirmedObjectSwitch_OldEpisodeCancelledNewOpened()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            log.Record(sm.DrainEvents());
            // switch object: Cancel(ObjectSwitch) for the old episode, then the
            // new object starts its OWN enter debounce (fresh episode)
            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 8, -0.010f, 2.0));
            log.Record(sm.DrainEvents());
            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 8, 2.1);
            log.Record(sm.DrainEvents());

            Assert.AreEqual(2, log.Episodes.Count, "old episode closed by Cancel + fresh episode on the new object");
            Assert.IsTrue(log.Episodes[0].TerminalKnown);
            Assert.AreEqual(FingerContactEventType.Cancel, log.Episodes[0].Terminal.Value.Type);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, log.Episodes[0].Terminal.Value.CancelReason);
            Assert.IsFalse(log.Episodes[1].TerminalKnown);
        }

        [Test]
        public void EdgeCase_TrackingLoss_CancelsNeverFabricatesUp()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            log.Record(sm.DrainEvents());
            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 7, -0.010f, 2.0, valid: false));
            log.Record(sm.DrainEvents());

            Assert.IsTrue(log.Episodes[0].TerminalKnown);
            Assert.AreEqual(FingerContactEventType.Cancel, log.Episodes[0].Terminal.Value.Type,
                "tracking loss is a Cancel — the evidence layer never records a fabricated Up");
        }

        [Test]
        public void EdgeCase_RecoverInside_AfterLoss_OpensFreshEpisode()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            log.Record(sm.DrainEvents());
            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 7, -0.010f, 2.0, valid: false)); // loss
            log.Record(sm.DrainEvents());
            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 3.0); // recover, still inside
            log.Record(sm.DrainEvents());

            Assert.AreEqual(2, log.Episodes.Count, "recovery opens a FRESH episode with its own id");
            Assert.AreNotEqual(log.Episodes[0].EpisodeId, log.Episodes[1].EpisodeId);
            Assert.AreEqual(FingerContactEventType.Cancel, log.Episodes[0].Terminal.Value.Type);
            Assert.IsFalse(log.Episodes[1].TerminalKnown);
        }

        [Test]
        public void EdgeCase_ImplicitSwitch_PendingDownCancelledBeforeConfirm()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 2, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            // first sample: pending (debounce 2 needed)
            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 7, -0.010f, 1.0));
            log.Record(sm.DrainEvents());
            Assert.AreEqual(0, log.Episodes.Count, "pending Down is not yet evidence");

            // switch object BEFORE confirmation: Cancel(ObjectSwitch), no episode ever opened
            sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 8, -0.010f, 2.0));
            log.Record(sm.DrainEvents());
            Assert.AreEqual(0, log.Episodes.Count, "a pending episode that never confirmed leaves NO evidence line");
            Assert.AreEqual(0, log.GhostTerminalRefused,
                "the pre-confirmation Cancel is absorbed by the state machine, never surfacing as a ghost");
        }

        [Test]
        public void EdgeCase_SegmentReset_ClosedByResetPath()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            log.Record(sm.DrainEvents());
            // explicit hand cancel = the segment-reset path (CancelHand)
            sm.CancelHand(FingerContactHand.Left, FingerContactFinger.Index, 2.0);
            log.Record(sm.DrainEvents());

            Assert.IsTrue(log.Episodes[0].TerminalKnown);
            Assert.AreEqual(FingerContactEventType.Cancel, log.Episodes[0].Terminal.Value.Type);
        }

        // ------------------------------------------------------------------
        // Replayability: deterministic trace
        // ------------------------------------------------------------------

        [Test]
        public void ReplayTrace_DeterministicAcrossRuns()
        {
            FingerContactStateMachine Build()
            {
                var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
                ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
                sm.Step(Sample(FingerContactHand.Left, FingerContactFinger.Index, 7, +0.020f, 2.0));
                ConfirmDown(sm, FingerContactHand.Right, FingerContactFinger.Thumb, 9, 3.0);
                return sm;
            }

            var a = new ContactEpisodeEvidenceLogger();
            a.Record(Build().DrainEvents());
            var b = new ContactEpisodeEvidenceLogger();
            b.Record(Build().DrainEvents());

            var ta = a.ReplayTrace();
            var tb = b.ReplayTrace();
            Assert.AreEqual(ta.Count, tb.Count);
            for (int i = 0; i < ta.Count; i++)
            {
                Assert.AreEqual(ta[i], tb[i], "same input corpus -> byte-identical trace lines");
            }
            Assert.AreEqual(2, ta.Count);
        }

        [Test]
        public void BothHands_IndependentEpisodes()
        {
            var sm = new FingerContactStateMachine(Enter, Exit, enterDebounceSamples: 1, exitDebounceSamples: 1);
            var log = new ContactEpisodeEvidenceLogger();

            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0);
            ConfirmDown(sm, FingerContactHand.Right, FingerContactFinger.Index, 9, 1.1);
            log.Record(sm.DrainEvents());
            Assert.AreEqual(2, log.Episodes.Count);
            Assert.AreEqual(2, log.OpenEpisodeCount, "left and right episode evidence are independent");
        }

        [Test]
        public void R2_InferredContact_NotAcceptedByDefault()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            var reason = logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, 1.0,
                FingerContactTruthSource.InferredContact));
            Assert.AreEqual(ContactEligibilityReason.TruthSourceRefused, reason,
                "inferred contact is a display concern, not evidence truth — refused by default");
        }

        [Test]
        public void R2_NonFiniteTime_IsRefused()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            var reason = logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, double.NaN));
            Assert.AreEqual(ContactEligibilityReason.NonFiniteSample, reason,
                "a non-finite timestamp can neither watermark nor evidence");
        }

        [Test]
        public void R2_TerminalObjectMismatch_PreservesDownIdentity()
        {
            var sm = new FingerContactStateMachine();
            var logger = new ContactEpisodeEvidenceLogger();
            // Confirm Down on object 1 for Left/Index.
            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0);
            logger.Record(sm.DrainEvents());

            // A terminal carrying a DIFFERENT object id (2) must NOT close
            // episode A nor be recorded as A's terminal.
            var foreignTerminal = new FingerContactEvent
            {
                Type = FingerContactEventType.Up, Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index, ObjectId = 2, Time = 2.0, Sequence = 99,
            };
            logger.RecordEvent(foreignTerminal);

            Assert.AreEqual(1, logger.OpenEpisodeCount, "episode A stays open after a foreign-object terminal");
            StringAssert.Contains("IDENTITY_MISMATCH", logger.Refusals[logger.Refusals.Count - 1],
                "the mismatch is a typed refusal");

            // The CORRECT terminal still closes A by its original identity.
            var correct = new FingerContactEvent
            {
                Type = FingerContactEventType.Up, Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index, ObjectId = 1, Time = 2.5, Sequence = 100,
            };
            logger.RecordEvent(correct);
            Assert.AreEqual(0, logger.OpenEpisodeCount);
            Assert.AreEqual(1, logger.Episodes[0].ObjectId, "A's identity preserved end to end");
        }

        [Test]
        public void R2_JointEvidence_RecordsRequiredValidMissingWithEpochSequence()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 8, 11 }); // IndexMC, IndexProximal, IndexTip

            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
            {
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = id != 11, // IndexTip missing
                };
            }
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                samples, frameEpoch: 7, frameSequence: 42);

            var line = logger.JointEvidenceOf(FingerContactHand.Left, FingerContactFinger.Index);
            StringAssert.Contains("required=3", line);
            StringAssert.Contains("valid=2", line);
            StringAssert.Contains("missing=[11]", line);
            StringAssert.Contains("epoch=7", line);
            StringAssert.Contains("seq=42", line);
            Assert.AreEqual(7, logger.LastFrameEpoch);
            Assert.AreEqual(42UL, logger.LastFrameSequence);
        }

        [Test]
        public void R3_MissingRequiredJoints_GateEligibility()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 8, 11 });

            // Frame with IndexTip (11) missing: audit records it.
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
            {
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id, Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = id != 11,
                };
            }
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                samples, frameEpoch: 1, frameSequence: 1);

            // The gate: a sample for that finger is refused while the frame
            // evidence shows missing required joints.
            var reason = logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, 1.0));
            Assert.AreEqual(ContactEligibilityReason.TrackingLost, reason,
                "missing required joints GATE eligibility");
        }

        [Test]
        public void R3_StaleFrame_CannotReplaceLatestEvidence()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 8, 11 });

            TrackedJointSample[] FrameWithTipMissing()
            {
                var s = new TrackedJointSample[26];
                for (int id = 1; id <= 26; id++)
                {
                    s[id - 1] = new TrackedJointSample
                    {
                        JointId = id, Pose = new Pose(Vector3.zero, Quaternion.identity),
                        IsValid = id != 11,
                    };
                }
                return s;
            }

            TrackedJointSample[] FrameAllValid()
            {
                var s = new TrackedJointSample[26];
                for (int id = 1; id <= 26; id++)
                {
                    s[id - 1] = new TrackedJointSample
                    {
                        JointId = id, Pose = new Pose(Vector3.zero, Quaternion.identity),
                        IsValid = true,
                    };
                }
                return s;
            }

            // Frame 1 (epoch 1, seq 1): tip missing -> gate refuses.
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                FrameWithTipMissing(), 1, 1);
            Assert.AreEqual(ContactEligibilityReason.TrackingLost, logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, 1.0)));

            // Frame 2 (epoch 1, seq 2): all valid -> gate opens.
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                FrameAllValid(), 1, 2);
            Assert.AreEqual(ContactEligibilityReason.Eligible, logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, 2.0)));

            // STALE frame (epoch 1, seq 1 — older than the audited seq 2):
            // must be REFUSED and must not replace the latest (valid) evidence.
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                FrameWithTipMissing(), 1, 1);
            StringAssert.Contains("STALE_FRAME", logger.Refusals[logger.Refusals.Count - 1]);
            Assert.AreEqual(ContactEligibilityReason.Eligible, logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, 3.0)),
                "the latest valid evidence is preserved; the stale frame did not replace it");
        }

        [Test]
        public void R3_ReplayTrace_CarriesEpochAndSequence()
        {
            var sm = new FingerContactStateMachine();
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 8, 11 });

            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
            {
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id, Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = true,
                };
            }
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                samples, frameEpoch: 5, frameSequence: 77);
            ConfirmDown(sm, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0);
            logger.Record(sm.DrainEvents());

            var trace = logger.ReplayTrace();
            StringAssert.Contains("epoch=5", trace[0]);
            StringAssert.Contains("fseq=77", trace[0]);
        }
    }
}
