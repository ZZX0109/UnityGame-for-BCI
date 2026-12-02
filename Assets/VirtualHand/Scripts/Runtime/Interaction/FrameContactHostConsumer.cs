using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// GLM-H08-022 (rework 4): the REAL production call site for
    /// <see cref="FrameContactAdapter.ProcessFrame"/>. Lives on the host
    /// chain — the host's Update ticks the interaction router, and this
    /// consumer (when present) is flushed in the same frame from the
    /// <see cref="PoseReconstructionBuffer"/> snapshot, so contact
    /// episodes are driven by actual host frames, never by tests alone.
    /// The adapter and evidence logger are created and owned here.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Frame Contact Host Consumer")]
    [DisallowMultipleComponent]
    public sealed class FrameContactHostConsumer : MonoBehaviour
    {
        [Tooltip("The pose buffer whose snapshots drive the contact machines (auto-found when null).")]
        public PoseReconstructionBuffer buffer;

        readonly FrameContactAdapter _adapter;
        readonly FrameContactAdapter.CollisionObservation[] _observations =
            new FrameContactAdapter.CollisionObservation[26];

        public FrameContactAdapter Adapter => _adapter;
        public int FlushedFrames { get; private set; }
        public double LastTimestamp { get; private set; }

        public FrameContactHostConsumer()
        {
            _adapter = new FrameContactAdapter(
                new[] { new FingerContactStateMachine(), new FingerContactStateMachine() },
                new PoseReconstructionBuffer(), () => UnityEngine.Time.time,
                new ContactEpisodeEvidenceLogger());
        }

        /// <summary>
        /// Advances the contact machines for ONE side from the buffer's
        /// latest snapshot. Called by the host frame loop (and idempotent:
        /// a snapshot that does not advance identity is refused by the
        /// adapter's admission gate).
        /// </summary>
        public void FlushFromBuffer(SeatedHandSide side, double timestamp)
        {
            var buf = buffer;
            if (buf == null) return; // no buffer wired: consume nothing, fabricate nothing
            var snapshot = buf.Snapshot(side);
            if (snapshot == null) return;
            _adapter.ProcessFrame(side, snapshot, _observations, timestamp);
            FlushedFrames++;
            LastTimestamp = timestamp;
        }
    }
}
