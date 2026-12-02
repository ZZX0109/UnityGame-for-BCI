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

        FrameContactAdapter _adapter;
        readonly FrameContactAdapter.CollisionObservation[] _observations =
            new FrameContactAdapter.CollisionObservation[26];

        public FrameContactAdapter Adapter => _adapter;
        public int FlushedFrames { get; private set; }
        public double LastTimestamp { get; private set; }

        /// <summary>
        /// r5 (hb-20261202-1914): the machines come from the CALLER — the
        /// accepted shared instances (the host's own contact FSMs), never
        /// private duplicates created here. The buffer and evidence logger
        /// are likewise injected; a null buffer keeps the consumer inert.
        /// </summary>
        public void Initialize(FingerContactStateMachine[] sharedMachines,
            PoseReconstructionBuffer sharedBuffer,
            ContactEpisodeEvidenceLogger sharedLogger)
        {
            if (sharedMachines == null || sharedMachines.Length != 2)
                throw new ArgumentException("two per-hand machines are required");
            _adapter = new FrameContactAdapter(
                sharedMachines,
                sharedBuffer ?? throw new ArgumentNullException(nameof(sharedBuffer)),
                () => UnityEngine.Time.time,
                sharedLogger);
            buffer = sharedBuffer; // r5: the injected buffer IS the flush source
        }

        /// <summary>
        /// Advances the contact machines for ONE side from the buffer's
        /// latest snapshot. Called by the host frame loop (and idempotent:
        /// a snapshot that does not advance identity is refused by the
        /// adapter's admission gate).
        /// </summary>
        public void FlushFromBuffer(SeatedHandSide side, double timestamp)
        {
            if (_adapter == null) return; // not initialized: inert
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
