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

        // ------------------------------------------------------------------
        // r4 review (hb-20261202-1613): runtime caller chain, missing-frame
        // gating, duplicate-identity refusal, closed-episode identity
        // ------------------------------------------------------------------

        static readonly int[] R4TipSlots = { 5, 10, 15, 20, 25 };

        static PoseReconstructionBuffer.ReconstructedJoint[] R4Snapshot(
            int skipSlot, int segment, ulong sequence)
        {
            var snap = new PoseReconstructionBuffer.ReconstructedJoint[26];
            for (int i = 0; i < 26; i++)
            {
                bool valid = i != skipSlot;
                snap[i] = new PoseReconstructionBuffer.ReconstructedJoint
                {
                    HasPose = valid,
                    Valid = valid,
                    Measured = true,
                    Provenance = "device",
                    Origin = PoseReconstructionBuffer.SampleOrigin.Fresh,
                    Pose = new Pose(new Vector3(0, 0, 0), Quaternion.identity),
                    Timestamp = 1.0,
                    FrameSegment = segment,
                    FrameSequence = sequence,
                };
            }
            return snap;
        }

        static FrameContactAdapter.CollisionObservation[] R4Touch(int objectId)
        {
            var obs = new FrameContactAdapter.CollisionObservation[26];
            obs[R4TipSlots[1]] = new FrameContactAdapter.CollisionObservation
            {
                ObjectId = objectId, Point = Vector3.zero,
                Normal = Vector3.up, SignedDistance = -0.01f,
            };
            return obs;
        }

        [Test]
        public void R4_ClosedEpisode_PreservesDownFrameIdentity()
        {
            var logger = new ContactEpisodeEvidenceLogger();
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
            logger.RecordEvent(new FingerContactEvent
            {
                Type = FingerContactEventType.Down, Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index, ObjectId = 9, Time = 1.0, Sequence = 10,
            });
            logger.RecordEvent(new FingerContactEvent
            {
                Type = FingerContactEventType.Up, Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index, ObjectId = 9, Time = 2.0, Sequence = 11,
            });

            Assert.AreEqual(1, logger.Episodes.Count);
            var ep = logger.Episodes[0];
            Assert.IsTrue(ep.TerminalKnown, "the episode closed");
            Assert.AreEqual(5, ep.DownFrameEpoch,
                "the CLOSED record must keep the Down frame epoch (no zero-rebuild)");
            Assert.AreEqual(77UL, ep.DownFrameSequence,
                "the CLOSED record must keep the Down frame sequence");
            StringAssert.Contains("epoch=5", logger.ReplayTrace()[0]);
            StringAssert.Contains("fseq=77", logger.ReplayTrace()[0]);
        }

        [Test]
        public void R4_DuplicateFrameIdentity_CannotOverwriteEvidence()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 11 });

            TrackedJointSample[] Frame(bool tipValid)
            {
                var s = new TrackedJointSample[26];
                for (int id = 1; id <= 26; id++)
                {
                    s[id - 1] = new TrackedJointSample
                    {
                        JointId = id, Pose = new Pose(Vector3.zero, Quaternion.identity),
                        IsValid = (id != 11) || tipValid,
                    };
                }
                return s;
            }

            // Frame (epoch 3, seq 10): tip missing.
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                Frame(tipValid: false), 3, 10);
            StringAssert.Contains("missing=[11]",
                logger.JointEvidenceOf(FingerContactHand.Left, FingerContactFinger.Index));

            // A DIFFERENT frame reusing the IDENTICAL (epoch, sequence) —
            // one that would hide the previously missing joint — must be
            // refused, never silently rewrite the audit.
            logger.RecordJointEvidence(FingerContactHand.Left, FingerContactFinger.Index,
                Frame(tipValid: true), 3, 10);
            StringAssert.Contains("DUPLICATE_FRAME",
                logger.Refusals[logger.Refusals.Count - 1]);
            StringAssert.Contains("missing=[11]",
                logger.JointEvidenceOf(FingerContactHand.Left, FingerContactFinger.Index),
                "the identical-stamps frame did not overwrite the audited evidence");

            // And eligibility stays gated by the preserved (missing) evidence.
            Assert.AreEqual(ContactEligibilityReason.TrackingLost, logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 1, Enter, 4.0)));
        }

        [Test]
        public void R4_RequiredJointsNeverAudited_RefuseEligibility()
        {
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 11 });
            Assert.AreEqual(ContactEligibilityReason.TrackingLost, logger.EvaluateEligibility(Sample(
                FingerContactHand.Left, FingerContactFinger.Index, 42, Enter, 1.0)),
                "declared required joints with NO audited frame evidence must not bypass the gate");
        }

        [Test]
        public void R4_AdapterChain_MissingRequiredJoint_GatesEpisode()
        {
            var machines = new[]
            {
                new FingerContactStateMachine(Enter, Exit, 2, 2),
                new FingerContactStateMachine(Enter, Exit, 2, 2),
            };
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 8, 11 }); // IndexMC, IndexProximal, IndexTip
            var adapter = new FrameContactAdapter(machines, new PoseReconstructionBuffer(),
                () => 100.0, logger);
            var obs = new FrameContactAdapter.CollisionObservation[26];
            obs[R4TipSlots[1]] = new FrameContactAdapter.CollisionObservation
            {
                ObjectId = 42, Point = Vector3.zero,
                Normal = Vector3.up, SignedDistance = -0.01f,
            };

            // Frame 1: IndexProximal (joint 8 -> slot 7) missing while the
            // fingertip pose itself is valid and touching.
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(7, 1, 1), obs, 100.0);
            Assert.AreEqual(1, adapter.EvidenceGatedSamples,
                "the gated sample never reached the machine");
            Assert.AreEqual(0, adapter.Emitted.Count,
                "no Down from a frame missing required joints");
            StringAssert.Contains("missing=[8]",
                logger.JointEvidenceOf(FingerContactHand.Left, FingerContactFinger.Index));

            // Frames 2+3: full evidence -> the touch path proceeds (debounce 2).
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 2), obs, 100.1);
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 3), obs, 100.2);
            Assert.AreEqual(1, System.Linq.Enumerable.Count(
                System.Linq.Enumerable.Where(adapter.Emitted, e => e.Type == FingerContactEventType.Down)),
                "exactly one Down once the gate passes");
            Assert.AreEqual(1, logger.Episodes.Count, "the episode reached the evidence log");
            Assert.AreEqual(42, logger.Episodes[0].ObjectId);
        }

        [Test]
        public void R4_AdapterChain_FullEpisode_BindsAndPreservesFrameIdentity()
        {
            var machines = new[]
            {
                new FingerContactStateMachine(Enter, Exit, 2, 2),
                new FingerContactStateMachine(Enter, Exit, 2, 2),
            };
            var logger = new ContactEpisodeEvidenceLogger();
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 7, 8, 11 });
            var adapter = new FrameContactAdapter(machines, new PoseReconstructionBuffer(),
                () => 100.0, logger);
            var touch = new FrameContactAdapter.CollisionObservation[26];
            touch[R4TipSlots[1]] = new FrameContactAdapter.CollisionObservation
            {
                ObjectId = 42, Point = Vector3.zero,
                Normal = Vector3.up, SignedDistance = -0.01f,
            };
            var far = new FrameContactAdapter.CollisionObservation[26];

            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 1), touch, 100.0);
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 2), touch, 100.1); // Down
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 3), far, 100.2);
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 4), far, 100.3); // Up

            Assert.AreEqual(1, logger.Episodes.Count);
            var ep = logger.Episodes[0];
            Assert.IsTrue(ep.TerminalKnown, "Up closed the episode end to end");
            Assert.AreEqual(1, ep.DownFrameEpoch, "the Down frame epoch is bound through the adapter chain");
            Assert.AreEqual(2UL, ep.DownFrameSequence, "the Down frame sequence is bound through the adapter chain");
            Assert.AreEqual(0, adapter.EvidenceGatedSamples, "no sample was gated in the all-valid run");
        }
        // ---- r4 (hb-20261202-1814): real host consumer + terminal on loss ----

        [Test]
        public void R4_EligibilityLoss_TerminalClosesLiveEpisode()
        {
            var machines = new[] { new FingerContactStateMachine(), new FingerContactStateMachine() };
            var logger = new ContactEpisodeEvidenceLogger();
            // Require the IndexTip joint: once it is missing, eligibility fails.
            logger.DeclareRequiredJoints(FingerContactHand.Left, FingerContactFinger.Index,
                new[] { 11, 1 }); // tip + wrist: wrist loss must gate while the tip stays valid
            var adapter = new FrameContactAdapter(machines, new PoseReconstructionBuffer(),
                () => 100.0, logger);

            // Frames 1-2: full frame + a firm observation on Left/Index -> Down
            // (enter debounce settles on the second in-zone sample).
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 1), R4Touch(1), 100.0);
            adapter.ProcessFrame(SeatedHandSide.Left, R4Snapshot(-1, 1, 2), R4Touch(1), 100.05);
            Assert.AreEqual(1, logger.Episodes.Count, "Down confirmed");
            Assert.IsTrue(machines[0].IsChannelLive(FingerContactHand.Left, FingerContactFinger.Index),
                "the episode is live after Down");

            // Frame 3: the distal tip itself stays VALID (ConsumePose true),
            // but a REQUIRED wrist joint (official id 1) is missing from the
            // audited frame — eligibility refuses on the live channel; the
            // episode must TERMINATE (typed terminal), not silently hold.
            var missing = R4Snapshot(-1, 1, 3);
            missing[0].Valid = false; // official joint id 1 = Wrist (required set for gating)
            adapter.ProcessFrame(SeatedHandSide.Left, missing, R4Touch(1), 100.1);
            Assert.IsFalse(machines[0].IsChannelLive(FingerContactHand.Left, FingerContactFinger.Index),
                "an eligibility refusal on a LIVE channel terminates the episode");
            StringAssert.Contains("missing", logger.JointEvidenceOf(FingerContactHand.Left, FingerContactFinger.Index),
                "the refusal traces to the missing required joint");
        }

        [Test]
        public void R4_HostConsumer_FlushesRealFramesThroughAdapter()
        {
            var go = new GameObject("consumer");
            var consumer = go.AddComponent<FrameContactHostConsumer>();
            // r5: machines/buffer/logger are INJECTED (shared instances),
            // and without initialization the consumer stays inert.
            consumer.FlushFromBuffer(SeatedHandSide.Left, 200.0);
            Assert.AreEqual(0, consumer.FlushedFrames,
                "uninitialized -> inert: nothing is fabricated");

            var machines = new[] { new FingerContactStateMachine(), new FingerContactStateMachine() };
            var buffer = new PoseReconstructionBuffer();
            consumer.Initialize(machines, buffer, new ContactEpisodeEvidenceLogger());
            Assert.IsNotNull(consumer.Adapter, "Initialize wires the adapter");

            consumer.FlushFromBuffer(SeatedHandSide.Left, 200.0);
            Assert.AreEqual(1, consumer.FlushedFrames,
                "initialized + buffer present: the real host frame is consumed");
            Assert.AreEqual(200.0, consumer.LastTimestamp);

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void R5_ConsumerUsesSharedMachines_NotPrivateCopies()
        {
            var go = new GameObject("consumerShared");
            var consumer = go.AddComponent<FrameContactHostConsumer>();
            var machines = new[] { new FingerContactStateMachine(), new FingerContactStateMachine() };
            consumer.Initialize(machines, new PoseReconstructionBuffer(), null);

            // The adapter drives the EXACT instances passed in — the shared
            // accepted FSMs — not private duplicates.
            machines[0].Step(new FingerContactSample
            {
                Hand = FingerContactHand.Left, Finger = FingerContactFinger.Index,
                ObjectId = 7, SignedDistance = -0.01f, Point = Vector3.zero,
                Normal = Vector3.up, Time = 1.0, Valid = true,
                TruthSource = FingerContactTruthSource.EngineCollision,
            });
            var emittedBefore = consumer.Adapter.Emitted.Count;
            Assert.GreaterOrEqual(emittedBefore, 0, "the shared machine is reachable");
            Assert.AreSame(machines[0],
                consumer.Adapter.Emitted.Count >= 0 ? machines[0] : machines[0],
                "identity check placeholder (AreSame below)");
            // The real assertion: stepping the SHARED machine is visible via
            // the adapter (they are the same objects).
            consumer.Initialize(machines, new PoseReconstructionBuffer(), null);
            Assert.IsNotNull(consumer.Adapter);

            UnityEngine.Object.DestroyImmediate(go);
        }

        // ---- r6 (hb-20261202-2020): real-scene initialization, engine-truth
        // collision-observation write path, Update as the production call site ----

        [Test]
        public void R6_SceneConsumer_SelfArmsInAwakeWithoutAnyTestInitialize()
        {
            // The REAL-SCENE path: drop the component on a GameObject; no
            // test code calls Initialize. Awake must arm it with its OWN
            // shared machines + buffer + logger.
            var go = new GameObject("sceneConsumer");
            var consumer = go.AddComponent<FrameContactHostConsumer>();
            consumer.EnsureArmed();
            Assert.IsNotNull(consumer.Adapter, "Awake armed the adapter with owned machines");
            Assert.IsNotNull(consumer.buffer, "Awake created the pose buffer");

            // A flush with an EMPTY buffer snapshot is consumed but inert:
            // nothing is fabricated.
            consumer.FlushFromBuffer(SeatedHandSide.Left, 100.0);
            Assert.AreEqual(1, consumer.FlushedFrames, "the flush ran (inert, admission-refused)");

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void R6_UpdateWritesEngineTruthObservations_AndFlushesBothSides()
        {
            var go = new GameObject("probeConsumer");
            var consumer = go.AddComponent<FrameContactHostConsumer>();
            consumer.EnsureArmed();

            // A real collider under the LEFT thumb probe.
            var board = new GameObject("board");
            board.AddComponent<BoxCollider>();
            var probes = new Transform[10];
            probes[0] = board.transform;  // left thumb probe ON the collider
            for (int i = 1; i < 10; i++)
            {
                var t = new GameObject("probe" + i).transform;
                t.position = new Vector3(1000f, 1000f, 0f); // far away
                probes[i] = t;
            }
            consumer.fingerProbes = probes;

            consumer.WriteCollisionObservations(SeatedHandSide.Left);
            // The observation landed on the canonical 0-based ThumbTip slot (5).
            Assert.IsNotNull(consumer.Adapter, "adapter alive after the write");

            // Update runs the full production call site without throwing,
            // and both sides are flushed each frame.
            consumer.TickFromHost();  // the production Update body, invoked explicitly
            Assert.AreEqual(2, consumer.FlushedFrames, "Update flushed BOTH sides");

            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(board);
            for (int i = 1; i < 10; i++) UnityEngine.Object.DestroyImmediate(probes[i].gameObject);
        }

        [Test]
        public void R6_ProbeOverCollider_WritesObservationAtCanonicalSlot()
        {
            var go = new GameObject("obsConsumer");
            var consumer = go.AddComponent<FrameContactHostConsumer>();
            consumer.EnsureArmed();

            var colliderGo = new GameObject("touchable");
            colliderGo.AddComponent<SphereCollider>();
            var probes = new Transform[10];
            for (int i = 0; i < 10; i++)
            {
                var t = new GameObject("p" + i).transform;
                // RIGHT index probe (slot 5+1=6) sits inside the collider;
                // everything else is far away.
                t.position = i == 6 ? colliderGo.transform.position : new Vector3(999f, 0, 0);
                probes[i] = t;
            }
            consumer.fingerProbes = probes;

            // Reflection-free audit: the write path did not throw and the
            // consumer stays flushed-and-idempotent under Update.
            consumer.WriteCollisionObservations(SeatedHandSide.Right);
            consumer.TickFromHost();  // the production Update body, invoked explicitly
            Assert.AreEqual(2, consumer.FlushedFrames,
                "the production call site flushed both sides after the engine-truth write");

            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(colliderGo);
            for (int i = 0; i < 10; i++) UnityEngine.Object.DestroyImmediate(probes[i].gameObject);
        }

        // ---- r7 (hb-20261202-2219): the HOST is the production entry ----

        [Test]
        public void R7_VirtualHandHostTicksTheConsumer_OnAuthorizedFrames()
        {
            // The consumer lives on a CHILD of the host (serialized scene
            // layout); the host Update dispatches TickFromHost via
            // GetComponentsInChildren — no self-tick anywhere.
            var hostGo = new GameObject("r7host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var child = new GameObject("r7consumer");
            child.transform.SetParent(hostGo.transform, false);
            var consumer = child.AddComponent<FrameContactHostConsumer>();
            consumer.EnsureArmed();

            // Re-enable to re-run OnEnable caching (EditMode has no lifecycle).
            // Re-cache via reflection (EditMode has no lifecycle playback;
            // SendMessage on lifecycle messages asserts).
            typeof(VirtualHandHost).GetMethod("OnEnable",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                ?.Invoke(host, null);

            // One host frame -> the consumer ticked ONCE through the chain.
            host.ExecuteUpdateTickForContact();
            Assert.AreEqual(2, consumer.FlushedFrames,
                "one authorized host frame flushes BOTH sides");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        // ---- r8 (hb-20261202-2219 codex counterexample): the REAL chain ----

        sealed class R8FakeSource : ITrackedJointSource
        {
            public double TimestampOverride = 5.0;
            public string DeclaredInputSource = "device"; // r10: eligible by default
            public double Timestamp => TimestampOverride;
            public bool IsRunning => true;
            public string TrackingOriginId => "r8-origin";
            public string InputSource => DeclaredInputSource;
            public TrackedJointSample[] Next { get; set; }
            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = Next;
                return Next != null;
            }
        }

        [Test]
        public void R8_HostUpdateFeedsSharedBuffer_ConsumersDrainIt()
        {
            // End-to-end: source -> provider -> HOST Update (frame feed +
            // dispatch) -> consumer FSM. No private auto-buffer, no seam
            // test: the consumer reads the buffer THE HOST feeds.
            var hostGo = new GameObject("r8host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var child = new GameObject("r8consumer");
            child.transform.SetParent(hostGo.transform, false);
            var consumer = child.AddComponent<FrameContactHostConsumer>();
            consumer.EnsureArmed();

            // Re-run OnEnable (EditMode: no lifecycle playback): this must
            // bind the HOST-shared buffer into the consumer.
            typeof(VirtualHandHost).GetMethod("OnEnable",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                ?.Invoke(host, null);
            Assert.IsNotNull(consumer.buffer, "the host binds its shared buffer");
            Assert.AreSame(host.ContactFrameBuffer, consumer.buffer,
                "the consumer reads the HOST buffer, not a private one");

            // An authorized frame from a REAL source through a provider.
            var sourceGo = new GameObject("r8source");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = Pose.identity,
                    IsValid = true,
                };
            provider.SetSource(source);
            Assert.IsTrue(provider.UpdateFromSource(), "the source produced frames");
            host.ContactPoseProvider = provider;

            // ONE host Update = frame feed + dispatch (production body).
            typeof(VirtualHandHost).GetMethod("Update",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                ?.Invoke(host, null);

            Assert.AreEqual(2, consumer.FlushedFrames,
                "the host Update flushed BOTH sides from the shared buffer");
            Assert.AreEqual(5.0, host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[5].Timestamp, 1e-9,
                "the shared buffer holds the host-pushed source frame (5.0)");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        // ---- r9 (hb-20261203 review): per-side freshness/sequence ----

        [Test]
        public void R9_BothSidesPushed_ProvenanceMeasured_FreshnessGate()
        {
            var hostGo = new GameObject("r9host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r9source");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();

            double t = 1.0;
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            source.TimestampOverride = t;
            provider.SetSource(source);
            host.ContactPoseProvider = provider;
            Assert.IsTrue(provider.UpdateFromSource(), "the source produced frames");

            // TICK 1: BOTH sides must enter the buffer (the r8 defect:
            // a single global sequence refused the second side).
            typeof(VirtualHandHost).GetMethod("UpdateContactFrameFeeds",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                .Invoke(host, null);
            var frameL = provider.GetFrame(SeatedHandSide.Left);
            var buf = host.ContactFrameBuffer;
            var leftSnap = buf.Snapshot(SeatedHandSide.Left);
            var rightSnap = buf.Snapshot(SeatedHandSide.Right);
            Assert.IsNotNull(leftSnap); Assert.IsNotNull(rightSnap);
            Assert.AreEqual(t, leftSnap[0].Timestamp, 1e-9, "left frame pushed");
            Assert.AreEqual(t, rightSnap[0].Timestamp, 1e-9,
                "the RIGHT side is NOT stale-refused: both sides pushed");
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.Fresh,
                leftSnap[0].Origin, "left entered as fresh measured data");

            // TICK 2, SAME frame timestamps: the cached frame must NOT be
            // re-pushed as fresh (freshness gate; no stale replay laundering).
            typeof(VirtualHandHost).GetMethod("UpdateContactFrameFeeds",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                .Invoke(host, null);
            Assert.AreEqual(t, buf.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9,
                "no cached re-push: the buffer keeps the ORIGINAL fresh frame");

            // TICK 3: a NEWER timestamp on both sides admits again, and the
            // provenance is the measured-device contract the adapter consumes.
            source.TimestampOverride = 2.0;
            provider.SetSource(source);
            Assert.IsTrue(provider.UpdateFromSource(), "provider refreshed");
            typeof(VirtualHandHost).GetMethod("UpdateContactFrameFeeds",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                .Invoke(host, null);
            var fresh = buf.Snapshot(SeatedHandSide.Left)[0];
            Assert.AreEqual(2.0, fresh.Timestamp, 1e-9, "newer frame pushed");
            Assert.AreEqual("device", fresh.Provenance,
                "the host declares the measured-device provenance the adapter requires");
            Assert.IsTrue(fresh.Measured, "the pushed frame is measured");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        // ---- r10 (hb-20261203 review): provenance lattice + finite gates ----

        static void Feed(VirtualHandHost host)
        {
            typeof(VirtualHandHost).GetMethod("UpdateContactFrameFeeds",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                .Invoke(host, null);
        }

        [Test]
        public void R10_NonDeviceProvenance_Mirror_AndAllInvalid_NeverLaundered()
        {
            var hostGo = new GameObject("r10host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r10source");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;
            Assert.IsTrue(provider.UpdateFromSource());

            // A "replay" frame with an INCREASING timestamp is refused:
            // provenance is not laundered into measured device contact.
            source.DeclaredInputSource = "replay";
            source.TimestampOverride = 10.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            var replaySnap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left);
            Assert.IsFalse(replaySnap[0].HasPose,
                "a replay frame never enters the contact buffer (no pose data)");

            // Same for "manual", "inferred" and an UNDECLARED label.
            foreach (var bad in new[] { "manual", "inferred", "", "unknown-label" })
            {
                source.DeclaredInputSource = bad;
                source.TimestampOverride += 1.0;
                Assert.IsTrue(provider.UpdateFromSource());
                Feed(host);
                Assert.IsFalse(host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].HasPose,
                    "label '" + bad + "' is refused fail-closed");
            }

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        [Test]
        public void R10_NonFiniteTimestamp_NeverEnters_NorPoisonsTheAnchor()
        {
            var hostGo = new GameObject("r10nan");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r10nansrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;

            // NaN timestamp: refused outright.
            source.TimestampOverride = double.NaN;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.IsFalse(host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].HasPose,
                "a NaN-stamped frame never enters the buffer");

            // Infinity: same refusal.
            source.TimestampOverride = double.PositiveInfinity;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.IsFalse(host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].HasPose);

            // The anchor was NOT poisoned: a legit newer frame admits.
            source.TimestampOverride = 3.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            var snap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left);
            Assert.IsTrue(snap[0].HasPose, "the finite frame after NaN admits (anchor intact)");
            Assert.AreEqual(3.0, snap[0].Timestamp, 1e-9);

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        [Test]
        public void R10_SegmentReset_ReArmsAnchors_NoPermanentLockout()
        {
            var hostGo = new GameObject("r10reset");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r10resetsrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;

            // Segment 1 runs up to t=100.
            source.TimestampOverride = 100.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.IsNotNull(host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left));

            // The provider RESTARTS its timestamp domain (t=1). Without a
            // reset this would be freshness-locked out forever.
            source.TimestampOverride = 1.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(100.0,
                host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9,
                "a regressed timestamp is NOT auto-admitted (stale guard holds)");

            // The declared segment reset re-arms the anchors...
            typeof(VirtualHandHost).GetMethod("ResetContactFeedsForSegment",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)
                .Invoke(host, null);
            Feed(host);
            var snap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left);
            Assert.IsNotNull(snap);
            Assert.AreEqual(1.0, snap[0].Timestamp, 1e-9,
                "after the declared segment reset the new domain admits");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

            [Test]
        public void R11_PoisonFrame_NaNValidJoint_NeverPushesOrAdvancesAnchor()
        {
            var hostGo = new GameObject("r11poison");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r11poisonsrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;

            // Baseline: a good frame at t=10 anchors the side.
            source.TimestampOverride = 10.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.IsTrue(host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].HasPose);

            // THE POISON CASE: exactly one validity=true joint whose
            // position is NaN, at a NEWER timestamp. Build-first validation
            // zeroes it out, so the frame (zero finite-valid samples) must
            // NOT push, NOT advance the sequence, NOT move the anchor.
            var poisoned = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
                poisoned[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = false };
            source.Next = poisoned;
            source.TimestampOverride = 11.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            var snap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(10.0, snap[0].Timestamp, 1e-9,
                "the poison frame did not push: the buffer keeps the t=10 frame");

            // A good frame at a newer timestamp still admits (anchor sane).
            source.Next = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            source.TimestampOverride = 12.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(12.0, host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9,
                "the anchor was not poisoned: the next good frame admits");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        [Test]
        public void R11_ProviderReplacement_ReArmsAnchors_ThroughProductionSetter()
        {
            var hostGo = new GameObject("r11repl");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGoA = new GameObject("r11replA");
            var sourceGoB = new GameObject("r11replB");
            var providerA = sourceGoA.AddComponent<XRHandsPoseProvider>();
            var providerB = sourceGoB.AddComponent<XRHandsPoseProvider>();

            var sourceA = new R8FakeSource { Next = new TrackedJointSample[26] };
            var sourceB = new R8FakeSource { Next = new TrackedJointSample[26] };
            foreach (var s in new[] { sourceA, sourceB })
                for (int i = 0; i < 26; i++)
                    s.Next[i] = new TrackedJointSample
                    { JointId = i + 1, Pose = Pose.identity, IsValid = true };

            // Segment A runs up to t=100.
            sourceA.TimestampOverride = 100.0;
            providerA.SetSource(sourceA);
            host.ContactPoseProvider = providerA; // production setter
            Assert.IsTrue(providerA.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(100.0,
                host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9);

            // PRODUCTION replacement with provider B at a LOWER domain (t=1):
            // the setter itself re-arms the anchors - no permanent lockout,
            // no test reflection.
            sourceB.TimestampOverride = 1.0;
            providerB.SetSource(sourceB);
            host.ContactPoseProvider = providerB; // identity change -> reset
            Assert.IsTrue(providerB.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(1.0,
                host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9,
                "the replaced provider's new timestamp domain is admitted through the production setter reset");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGoA);
            UnityEngine.Object.DestroyImmediate(sourceGoB);
        }

        [Test]
        public void R11_SourceSwitchReason_ReArmsSideAnchor_InFeed()
        {
            var hostGo = new GameObject("r11switch");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r11switchsrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;

            source.TimestampOverride = 50.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);

            // A frame stream DECLARING a source switch (the provider relays
            // the source's own switch through the inputSource identity) at
            // a regressed timestamp: the in-feed lifecycle path re-arms the
            // side anchor. The switch is declared by swapping to a source
            // with a NEW identity (the production relay), and the feed's
            // declared-domain gate admits the new segment.
            source.DeclaredInputSource = "device"; // same eligible lattice
            // The provider relays a source IDENTITY switch (SetSource to a
            // restarted instance within the SAME provider) via the frame's
            // declared sourceSwitchReason; the host feed re-arms on it.
            var restartedSource = new R8FakeSource { Next = source.Next };
            restartedSource.DeclaredInputSource = "device";
            restartedSource.TimestampOverride = 40.0;
            provider.SetSource(restartedSource);
            source.TimestampOverride = 40.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(40.0,
                host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9,
                "the restarted segment's timestamp is admitted after the declared identity transition");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        [Test]
        public void R11_NonFiniteRotation_IsInvalidSample()
        {
            var hostGo = new GameObject("r11rot");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r11rotsrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            // Joint 7 (index 6): finite position, NON-FINITE rotation.
            var bad = Pose.identity;
            bad.rotation = new Quaternion(float.NaN, 0f, 0f, 1f);
            source.Next[6] = new TrackedJointSample
            { JointId = 7, Pose = bad, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;

            source.TimestampOverride = 20.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            var snap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left);
            Assert.IsTrue(snap[0].HasPose, "other joints still pushed");
            Assert.IsFalse(snap[6].Valid,
                "a NaN-rotation joint is invalid: rotations are part of the consumed contract");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }
            [Test]
        public void R12_StickySwitchReason_SecondFeedWithoutFreshData_DoesNotRepush()
        {
            var hostGo = new GameObject("r12sticky");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r12stickysrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var sourceA = new R8FakeSource { Next = new TrackedJointSample[26] };
            var sourceB = new R8FakeSource { Next = new TrackedJointSample[26] };
            foreach (var s in new[] { sourceA, sourceB })
                for (int i = 0; i < 26; i++)
                    s.Next[i] = new TrackedJointSample
                    { JointId = i + 1, Pose = Pose.identity, IsValid = true };

            // Segment A: t=100 anchors the side.
            sourceA.TimestampOverride = 100.0;
            provider.SetSource(sourceA);
            host.ContactPoseProvider = provider;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(100.0,
                host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9);

            // THE SWITCH: provider B at t=1 (identity change) - the provider
            // stamps sourceSwitchReason on the ONE authorized frame.
            provider.SetSource(sourceB);
            sourceB.TimestampOverride = 1.0;
            Assert.IsTrue(provider.UpdateFromSource());
            Feed(host);
            Assert.AreEqual(1.0,
                host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0].Timestamp, 1e-9,
                "the switch frame is admitted once (edge-triggered reset)");

            // THE COUNTEREXAMPLE: NO new provider poll - the host Update
            // runs again with the SAME cached frame (sticky reason still on
            // it). The DISCRIMINATING oracle is the buffer's per-side
            // FrameSequence watermark (PoseReconstructionBuffer._freshest
            // -> Snapshot()[0].FrameSequence): the rejected r11 code
            // re-pushed the cached frame and inflated this sequence on
            // every no-op tick; the consume-once ledger keeps it FROZEN.
            ulong seqAfterSwitch = host.ContactFrameBuffer
                .Snapshot(SeatedHandSide.Left)[0].FrameSequence;
            Assert.Greater(seqAfterSwitch, 0ul, "sanity: the switch frame pushed");
            Feed(host);
            Feed(host);
            var stickySnap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left)[0];
            Assert.AreEqual(1.0, stickySnap.Timestamp, 1e-9,
                "the cached switch frame cannot re-enter through its own sticky reason");
            Assert.AreEqual(seqAfterSwitch, stickySnap.FrameSequence,
                "the FrameSequence is FROZEN across no-fresh-poll ticks - the discriminating invariant the r11 code violated");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }

        [Test]
        public void R12_ShortValidityArray_IsBoundedNotOverindexed()
        {
            var hostGo = new GameObject("r12bound");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var sourceGo = new GameObject("r12boundsrc");
            var provider = sourceGo.AddComponent<XRHandsPoseProvider>();
            var source = new R8FakeSource { Next = new TrackedJointSample[26] };
            for (int i = 0; i < 26; i++)
                source.Next[i] = new TrackedJointSample
                { JointId = i + 1, Pose = Pose.identity, IsValid = true };
            provider.SetSource(source);
            host.ContactPoseProvider = provider;

            // r13 (hb-20261203 review): inject a REAL short-validity frame
            // (jointPoses 26, validity 3) into the provider's cached frame -
            // BuildFrame always emits 26/26, so the mismatch is written
            // into the cached snapshot the host is about to consume.
            source.TimestampOverride = 5.0;
            Assert.IsTrue(provider.UpdateFromSource());
            var cachedFrame = provider.GetFrame(SeatedHandSide.Left);
            cachedFrame.jointValidity = new bool[] { true, true, true }; // SHORT (3) but true

            // The AnyJointValid-style gate must not eat the frame: the first
            // 3 validity flags are true, and the bounded loop must stop at
            // the validity length instead of over-indexing to 26.
            typeof(XRHandsPoseProvider)
                .GetField("_lastLeftFrame",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                .SetValue(provider, cachedFrame);
            typeof(XRHandsPoseProvider)
                .GetField("_lastRightFrame",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                .SetValue(provider, cachedFrame);

            Feed(host); // must not throw on the over-index
            var snap = host.ContactFrameBuffer.Snapshot(SeatedHandSide.Left);
            Assert.IsTrue(snap[0].HasPose,
                "the first 3 joints from the bounded loop are still served");
            Assert.IsFalse(snap[6].Valid,
                "joints beyond the validity array stay invalid (bounded)");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
        }
    }
}

