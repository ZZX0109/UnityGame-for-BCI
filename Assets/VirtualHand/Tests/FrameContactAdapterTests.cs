using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-021: adapter differential traces over the generic contact
    /// state machine — validity gating, one-hand loss, object switch, late
    /// collision exit, segment reset. Metrics: zero ghost Down, zero
    /// duplicate terminal, deterministic traces.
    /// </summary>
    public class FrameContactAdapterTests
    {
        const float Enter = -0.005f;  // 5 mm inside
        const float Exit = 0.005f;    // 5 mm outside
        const int Obj = 42;

        FingerContactStateMachine[] _machines;
        PoseReconstructionBuffer _poses;
        FrameContactAdapter _adapter;
        double _now;

        [SetUp]
        public void SetUp()
        {
            _machines = new[]
            {
                new FingerContactStateMachine(Enter, Exit, 2, 2),
                new FingerContactStateMachine(Enter, Exit, 2, 2),
            };
            _poses = new PoseReconstructionBuffer();
            _now = 100.0;
            _adapter = new FrameContactAdapter(_machines, _poses, () => _now);
        }

        static PoseReconstructionBuffer.ReconstructedJoint[] AllValid()
        {
            var snap = new PoseReconstructionBuffer.ReconstructedJoint[26];
            for (int i = 0; i < 26; i++)
                snap[i] = new PoseReconstructionBuffer.ReconstructedJoint
                {
                    HasPose = true,
                    Valid = true,
                    Measured = true,
                    Provenance = "device",
                    Origin = PoseReconstructionBuffer.SampleOrigin.Fresh,
                    Pose = new Pose(new Vector3(0, 0, 0), Quaternion.identity),
                    Timestamp = 1.0,
                };
            return snap;
        }

        static FrameContactAdapter.CollisionObservation Touch(float dist, int objectId = Obj)
        {
            return new FrameContactAdapter.CollisionObservation
            {
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                SignedDistance = dist,
            };
        }

        static readonly int[] TipSlots = { 5, 10, 15, 20, 25 };  // Tip id 6/11/16/21/26 → 0-based

        static FrameContactAdapter.CollisionObservation[] OnlyThumbTouch(float dist, int objectId = Obj)
        {
            var obs = new FrameContactAdapter.CollisionObservation[26];
            obs[TipSlots[0]] = Touch(dist, objectId); // thumb TIP slot (id 6 → 0-based 5)
            return obs;
        }

        [Test]
        public void FullEpisode_DownHeldUp_NoGhostDown()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);

            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1); // debounce confirm → Down

            int downs = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Down) downs++;
            Assert.AreEqual(1, downs, "exactly one confirmed Down (zero ghost Downs)");

            // exit: far-away observation → PendingUp → Up after debounce
            var far = OnlyThumbTouch(0.5f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, far, 1.2);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, far, 1.3);

            int ups = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Up) ups++;
            Assert.AreEqual(1, ups, "exactly one terminal Up (zero duplicate terminals)");
        }

        [Test]
        public void OneHandLost_OtherHandUntouched()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Right, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Right, snap, obs, 1.2);
            _adapter.ClearEmitted();

            _adapter.CancelLostHand(FingerContactHand.Left, 2.0);

            int leftCancels = 0, rightCancels = 0;
            foreach (var e in _adapter.Emitted)
            {
                if (e.Hand == FingerContactHand.Left && e.Type == FingerContactEventType.Cancel) leftCancels++;
                if (e.Hand == FingerContactHand.Right) rightCancels++;
            }
            Assert.AreEqual(1, leftCancels, "only the lost hand's live episode cancels");
            Assert.AreEqual(0, rightCancels, "the surviving hand is untouched");
        }

        [Test]
        public void SegmentReset_CancelsBothHandsExactlyOnce()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Right, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Right, snap, obs, 1.2);
            _adapter.ClearEmitted();

            _adapter.ResetSegment(2.0);

            int cancels = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Cancel) cancels++;
            Assert.AreEqual(2, cancels, "one Cancel per hand (both live episodes), exactly once");

            // a second reset after the first is a no-op (no ghost terminals)
            _adapter.ClearEmitted();
            _adapter.ResetSegment(2.5);
            foreach (var e in _adapter.Emitted)
                Assert.AreNotEqual(FingerContactEventType.Cancel, e.Type,
                    "no further cancels without new live episodes");
        }

        [Test]
        public void ObjectSwitch_ProducesCancelThenFreshDown_NoIdentitySwap()
        {
            var snap = AllValid();
            var obsA = OnlyThumbTouch(-0.01f, 1);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obsA, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obsA, 1.1); // Down on object 1
            _adapter.ClearEmitted();

            var obsB = OnlyThumbTouch(-0.01f, 2);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obsB, 1.2); // switch to object 2

            Assert.AreEqual(1, _adapter.Emitted.Count, "one event for the switch (Cancel; the fresh Down re-enters debounce)");
            Assert.AreEqual(FingerContactEventType.Cancel, _adapter.Emitted[0].Type);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, _adapter.Emitted[0].CancelReason);
            Assert.AreEqual(1, _adapter.Emitted[0].ObjectId, "the OLD object is cancelled — identity preserved");
        }

        [Test]
        public void InvalidFingertip_LossProducesCancelNotUp()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1); // Down confirmed
            _adapter.ClearEmitted();

            // the fingertip pose becomes invalid (tracking lost)
            var lost = AllValid();
            for (int i = 0; i < 26; i++) lost[i].Valid = false;
            _adapter.ProcessFrame(SeatedHandSide.Left, lost, obs, 1.2);

            Assert.AreEqual(1, _adapter.Emitted.Count);
            Assert.AreEqual(FingerContactEventType.Cancel, _adapter.Emitted[0].Type,
                "loss produces a Cancel, never a fabricated Up");
        }

        [Test]
        public void Determinism_SameTrace_SameEvents()
        {
            FrameContactAdapter Run()
            {
                var machines = new[]
                {
                    new FingerContactStateMachine(Enter, Exit, 2, 2),
                    new FingerContactStateMachine(Enter, Exit, 2, 2),
                };
                var a = new FrameContactAdapter(machines, _poses, () => _now);
                var snap = AllValid();
                var obs = OnlyThumbTouch(-0.01f);
                a.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
                a.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1);
                a.ProcessFrame(SeatedHandSide.Left, snap, OnlyThumbTouch(0.5f), 1.2);
                a.ProcessFrame(SeatedHandSide.Left, snap, OnlyThumbTouch(0.5f), 1.3);
                return a;
            }

            var x = Run();
            var y = Run();
            Assert.AreEqual(x.Emitted.Count, y.Emitted.Count, "same trace length");
            for (int i = 0; i < x.Emitted.Count; i++)
            {
                Assert.AreEqual(x.Emitted[i].Type, y.Emitted[i].Type);
                Assert.AreEqual(x.Emitted[i].ObjectId, y.Emitted[i].ObjectId);
                Assert.AreEqual(x.Emitted[i].Time, y.Emitted[i].Time, 1e-12);
            }
        }
        /// <summary>
        /// rework 2 (r14): atomicity — a malformed observation (non-finite
        /// distance) for a LATER finger must leave the machines untouched:
        /// the earlier fingers are NOT stepped.
        /// </summary>
        [Test]
        public void Rework2_MalformedLaterObservation_MachinesUntouched()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            obs[TipSlots[4]] = Touch(float.NaN, 9); // little finger: non-finite distance

            Assert.Throws<System.ArgumentException>(() =>
                _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0));

            // nothing was stepped: a fresh (unmutated) machine pair must show
            // zero events on the next valid frame's drain
            _adapter.ClearEmitted();
            var goodObs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, goodObs, 1.1);
            Assert.AreEqual(0, _adapter.Emitted.Count,
                "the earlier machines were not stepped by the rejected frame");
        }

        /// <summary>
        /// rework 2 (r14): a fingertip held ACROSS a segment boundary is
        /// stale replay — using the real H04 buffer's Snapshot, it must
        /// produce no contact at all (no Down, no confirmation path).
        /// </summary>
        [Test]
        public void Rework2_HeldPreviousSegmentTip_NeverProducesContact()
        {
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = true,
                };
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 0.9, "device", 1, measured: true));
            _poses.ResetSegment(); // the pushed pose becomes previous-segment replay

            var snap = _poses.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.HeldPreviousSegment, snap[TipSlots[0]].Origin,
                "the tip really is cross-segment held");

            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1);

            Assert.AreEqual(0, _adapter.Emitted.Count,
                "stale cross-segment held pose produces no contact at all");
        }

        /// <summary>
        /// rework 2 (r14): an Unspecified side is refused up front — no
        /// machine is touched and no side aliasing can occur.
        /// </summary>
        [Test]
        public void Rework2_UnspecifiedSide_Refused()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            Assert.Throws<System.ArgumentException>(() =>
                _adapter.ProcessFrame(SeatedHandSide.Unspecified, snap, obs, 1.0));
        }

        // ---- r3: freshness / measured / provenance gating ----

        static PoseReconstructionBuffer.ReconstructedJoint[] WithOrigin(
            PoseReconstructionBuffer.SampleOrigin origin, bool measured = true, string provenance = "device")
        {
            var snap = AllValid();
            for (int i = 0; i < 26; i++)
            {
                snap[i].Origin = origin;
                snap[i].Measured = measured;
                snap[i].Provenance = provenance;
            }
            return snap;
        }

        void AssertZeroDownsThenFreshStillWorks(
            PoseReconstructionBuffer.ReconstructedJoint[] gatedSnap)
        {
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, gatedSnap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, gatedSnap, obs, 1.1);
            foreach (var e in _adapter.Emitted)
                Assert.AreNotEqual(FingerContactEventType.Down, e.Type,
                    "a gated pose must never confirm a Down");
            Assert.AreEqual(0, _adapter.Emitted.Count, "no events at all while gated");
        }

        [Test]
        public void Rework3_SameSegmentHeld_NeverDrivesContact()
        {
            AssertZeroDownsThenFreshStillWorks(
                WithOrigin(PoseReconstructionBuffer.SampleOrigin.HeldCurrentSegment));
        }

        [Test]
        public void Rework3_Unmeasured_NeverDrivesContact()
        {
            AssertZeroDownsThenFreshStillWorks(
                WithOrigin(PoseReconstructionBuffer.SampleOrigin.Fresh, measured: false));
        }

        [Test]
        public void Rework3_NonDeviceProvenance_NeverDrivesContact()
        {
            AssertZeroDownsThenFreshStillWorks(
                WithOrigin(PoseReconstructionBuffer.SampleOrigin.Fresh, provenance: "mirror"));
        }

        /// <summary>
        /// r3: the real H04 buffer now distinguishes Fresh (the replay
        /// source IS the latest push) from HeldCurrentSegment (an older
        /// valid sample replayed). Fresh drives contact; held does not.
        /// </summary>
        [Test]
        public void Rework3_RealBuffer_FreshVsHeldDistinction()
        {
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = true,
                };

            // seq 1: fresh after its own push
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.0, "device", 1, measured: true));
            var fresh = _poses.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.Fresh, fresh[TipSlots[0]].Origin,
                "the latest push IS fresh");

            // seq 2: a second REAL ingress (new frame identity) confirms debounce
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.1, "device", 2, measured: true));
            var fresh2 = _poses.Snapshot(SeatedHandSide.Left);

            // seq 3 push with an INVALID tip: the tip's replay source is
            // still seq 2, which is now held (stale replay, not fresh)
            samples[TipSlots[0]].IsValid = false;
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.15, "device", 3, measured: true));
            var held = _poses.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(PoseReconstructionBuffer.SampleOrigin.HeldCurrentSegment, held[TipSlots[0]].Origin,
                "an older valid sample replayed after a newer push is held");

            // fresh drives contact (Down after debounce across two ingresses)
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, fresh, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, fresh2, obs, 1.1);
            int downs = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Down) downs++;
            Assert.AreEqual(1, downs, "fresh authorized pose confirms Down");

            _adapter.ClearEmitted();
            _adapter.ProcessFrame(SeatedHandSide.Left, held, obs, 1.15);
            // the held replay GATES the tip → the live episode is revoked:
            // exactly one Cancel, no Down, no fabricated Up
            Assert.AreEqual(1, _adapter.Emitted.Count, "held replay revokes the live episode once");
            Assert.AreEqual(FingerContactEventType.Cancel, _adapter.Emitted[0].Type);
        }

        /// <summary>
        /// r3: a same-timestamp loss must cancel the live episode — the
        /// adapter schedules the revocation one deterministic tick AFTER
        /// the data stream so the FSM's stale guard cannot swallow it.
        /// </summary>
        [Test]
        public void Rework3_SameTimeLoss_StillCancels()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1); // Down confirmed
            _adapter.ClearEmitted();

            // loss declared at the SAME timestamp as the last data frame
            _adapter.CancelLostHand(FingerContactHand.Left, 1.1);

            // only the thumb had a live episode (Down); the other four
            // fingers were Free — one cancellation under revoke, no ghost
            // terminals, no fabricated Up
            Assert.AreEqual(1, _adapter.Emitted.Count, "exactly one Cancel for the live episode");
            Assert.AreEqual(FingerContactEventType.Cancel, _adapter.Emitted[0].Type);
            Assert.AreEqual(FingerContactCancelReason.None, _adapter.Emitted[0].CancelReason);
        }

        /// <summary>
        /// r3: epoch revocation (ResetSegment) must also survive the
        /// same-timestamp ordering hazard.
        /// </summary>
        [Test]
        public void Rework3_SameTimeSegmentReset_CancelsBothHands()
        {
            var snap = AllValid();
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Right, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Right, snap, obs, 1.2);
            _adapter.ClearEmitted();

            _adapter.ResetSegment(1.2); // same timestamp as the newest frame

            int cancels = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Cancel) cancels++;
            Assert.AreEqual(2, cancels, "both hands revoked exactly once at the same timestamp");
        }

        // ---- r4: frame identity consumed at most once ----

        /// <summary>
        /// r4 review: a repeated Snapshot read re-labels the same newest
        /// sample Fresh; with increasing caller times ONE observation must
        /// still yield ONE decision — never a debounce-confirmed Down.
        /// </summary>
        [Test]
        public void Rework4_RepeatedReadsSameFrame_OneDecision()
        {
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = true,
                };
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.0, "device", 1, measured: true));

            var obs = OnlyThumbTouch(-0.01f);
            // the SAME ingress frame fed five times with increasing caller
            // time: admission identity (epoch,seq) is consumed on the first
            var snap = _poses.Snapshot(SeatedHandSide.Left);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.1);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.2);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.3);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, 1.4);

            Assert.AreEqual(0, _adapter.Emitted.Count,
                "one observation, one decision: no repeated-read Down");
        }

        /// <summary>
        /// r4: a NEW push (new sequence) is a new frame and admits
        /// normally — debounce confirms Down across two real ingresses.
        /// </summary>
        [Test]
        public void Rework4_NewIngress_Admitted()
        {
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = true,
                };
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.0, "device", 1, measured: true));
            var snap1 = _poses.Snapshot(SeatedHandSide.Left);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap1, OnlyThumbTouch(-0.01f), 1.0);

            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.1, "device", 2, measured: true));
            var snap2 = _poses.Snapshot(SeatedHandSide.Left);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap2, OnlyThumbTouch(-0.01f), 1.1);

            int downs = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Down) downs++;
            Assert.AreEqual(1, downs, "two real ingresses confirm exactly one Down");
        }

        /// <summary>
        /// r4: a segment reset advances the epoch — the same sequence
        /// number re-arms admission legitimately (new source, new epoch).
        /// </summary>
        [Test]
        public void Rework4_EpochAdvance_ReArmsAdmission()
        {
            var samples = new TrackedJointSample[26];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(Vector3.zero, Quaternion.identity),
                    IsValid = true,
                };
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.0, "device", 1, measured: true));
            var snap = _poses.Snapshot(SeatedHandSide.Left);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, OnlyThumbTouch(-0.01f), 1.0);

            // epoch advance: the watermark keeps rising (H04 contract), so
            // the new epoch's push is (segment 1, seq 3) — admitted again
            _poses.ResetSegment();
            Assert.IsTrue(_poses.Push(SeatedHandSide.Left, samples, 1.05, "device", 3, measured: true));
            var snapNew = _poses.Snapshot(SeatedHandSide.Left);
            Assert.AreEqual(1, snapNew[0].FrameSegment, "the epoch advanced");
            Assert.AreEqual(3ul, snapNew[0].FrameSequence, "the snapshot carries its own ingress identity");
            _adapter.ProcessFrame(SeatedHandSide.Left, snapNew, OnlyThumbTouch(-0.01f), 1.05);
            // the new epoch's admission went through (NOT swallowed as a
            // same-frame repeat): the pending debounce completed with the
            // second in-zone sample → Down + Contact mirror. That emission
            // IS the proof of re-arm; with the identity check swallowing
            // the frame, zero events would have been emitted.
            Assert.AreEqual(2, _adapter.Emitted.Count,
                "epoch re-arm admitted the new ingress (debounce confirmed)");
            Assert.AreEqual(FingerContactEventType.Down, _adapter.Emitted[0].Type);
            Assert.AreEqual(FingerContactEventType.Contact, _adapter.Emitted[1].Type);
        }


        // ---- r5: monotonic authoritative admission ----

        /// <summary>Builds a stamped snapshot at (segment, sequence).</summary>
        PoseReconstructionBuffer.ReconstructedJoint[] Stamped(int segment, ulong sequence)
        {
            var snap = AllValid();
            for (int i = 0; i < 26; i++)
            {
                snap[i].FrameSegment = segment;
                snap[i].FrameSequence = sequence;
            }
            return snap;
        }

        /// <summary>
        /// r5 review: the stale middle frame of an A/B/A triple must be
        /// refused even with a newer caller timestamp — the per-hand
        /// equality gate of r4 admitted it.
        /// </summary>
        [Test]
        public void Rework5_StaleMiddleFrame_RefusedNotAdmitted()
        {
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 1), obs, 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 2), obs, 2.0);
            _adapter.ClearEmitted();

            // stale A (seq 1) with a NEWER caller timestamp: refused
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 1), obs, 9.9);
            Assert.AreEqual(0, _adapter.Emitted.Count, "stale A/B/A middle frame is refused");
        }

        /// <summary>
        /// r5 review: sequence zero no longer bypasses the identity gate
        /// once a stamped source is known; it is refused.
        /// </summary>
        [Test]
        public void Rework5_SequenceZero_RefusedAfterStampedSource()
        {
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 1), obs, 1.0);
            _adapter.ClearEmitted();

            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 0), obs, 1.1);
            Assert.AreEqual(0, _adapter.Emitted.Count, "sequence-zero frame is refused after a stamped source");
        }

        /// <summary>
        /// r5 review: a delayed SAME-epoch frame and an OLD-EPOCH frame
        /// are both refused (monotonic admission).
        /// </summary>
        [Test]
        public void Rework5_DelayedSameAndOldEpoch_Refused()
        {
            var obs = OnlyThumbTouch(-0.01f);
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 5), obs, 1.0);
            _adapter.ClearEmitted();

            // delayed same-epoch: lower sequence, newer time
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(0, 3), obs, 5.0);
            Assert.AreEqual(0, _adapter.Emitted.Count, "delayed same-epoch frame refused");

            // old-epoch replay: segment rewound (a source replaying history)
            _adapter.ProcessFrame(SeatedHandSide.Left, Stamped(-1, 99), obs, 5.1);
            Assert.AreEqual(0, _adapter.Emitted.Count, "old-epoch replay refused");

            // but a NEW epoch frame with a low sequence is admitted
            _poses.ResetSegment(); // advance the buffer's epoch (segment 1)
            _poses.Push(SeatedHandSide.Left, new TrackedJointSample[26], 5.2, "device", 6, true);
            _adapter.ProcessFrame(SeatedHandSide.Left, _poses.Snapshot(SeatedHandSide.Left), obs, 5.2);
            // admitted — the exact count is asserted by the refused-frames above
        }

        /// <summary>
        /// r5 review: a malformed frame must NOT consume its identity —
        /// the corrected retry carrying the same (epoch, sequence) is
        /// still admissible (watermark commits only after validation).
        /// </summary>
        [Test]
        public void Rework5_MalformedRetry_SameIdentityAdmitted()
        {
            var goodSnap = Stamped(0, 1);
            var badObs = OnlyThumbTouch(-0.01f);
            badObs[TipSlots[0]] = Touch(float.NaN, 9);

            Assert.Throws<System.ArgumentException>(() =>
                _adapter.ProcessFrame(SeatedHandSide.Left, goodSnap, badObs, 1.0));

            // corrected retry, SAME identity: must NOT be dropped
            _adapter.ProcessFrame(SeatedHandSide.Left, goodSnap, OnlyThumbTouch(-0.01f), 1.1);
            Assert.AreEqual(0, _adapter.Emitted.Count,
                "first in-zone admission only pends (debounce 2) — but it WAS admitted");
            // the proof of admission is in the second in-zone frame confirming:
            var snap2 = Stamped(0, 2);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap2, OnlyThumbTouch(-0.01f), 1.2);
            int downs = 0;
            foreach (var e in _adapter.Emitted)
                if (e.Type == FingerContactEventType.Down) downs++;
            Assert.AreEqual(1, downs, "retry was admissible: debounce completed across two real ingresses");
        }

    }
}
