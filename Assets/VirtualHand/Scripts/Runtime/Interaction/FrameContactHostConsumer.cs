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

        [Tooltip("r6: fingertip probes (left slots 0-4, right slots 5-9, thumb..little). A probe overlapping a collider writes the engine-truth CollisionObservation for its (hand, finger).")]

        public Transform[] fingerProbes = new Transform[10];



        [Tooltip("r6: probe query radius (metres) around each fingertip.")]

        public float probeRadius = 0.006f;



        [Tooltip("r6: layers the contact probe queries.")]

        public LayerMask probeLayers = ~0;

        FrameContactAdapter _adapter;
        readonly FrameContactAdapter.CollisionObservation[] _observations =
            new FrameContactAdapter.CollisionObservation[26];

        public FrameContactAdapter Adapter => _adapter;
        public int FlushedFrames { get; private set; }
        public double LastTimestamp { get; private set; }

        /// <summary>r6: the machines this component owns when nothing was injected (real-scene default).</summary>
        FingerContactStateMachine[] _ownedMachines;
        /// <summary>r9: the machines the CURRENT adapter runs (owned or injected).</summary>
        FingerContactStateMachine[] _boundMachines;
        ContactEpisodeEvidenceLogger _ownedLogger;

        /// <summary>
        /// r6 (hb-20261202-2020): REAL-SCENE INITIALIZATION. A consumer
        /// dropped on the host rig (FirstPersonHands) must WORK without any
        /// test calling Initialize: it creates its own two per-hand FSMs,
        /// its own pose buffer (when none is wired) and its own evidence
        /// logger. Injected shared instances (tests, or a host that owns
        /// them) still take precedence.
        /// </summary>
        private void Awake()
        {
            EnsureArmed();
        }

        /// <summary>
        /// r6: the arming body, PUBLIC so a real-scene component (and any
        /// EditMode test without lifecycle playback) can arm it explicitly.
        /// Idempotent: an injected/initialized adapter is kept.
        /// r8 (codex counterexample): a consumer standing ALONE still arms
        /// with its own buffer (self-standing scene default), but when the
        /// consumer is on a HOST chain the host's OnEnable re-binds the
        /// host-owned shared buffer via <see cref="BindSharedBuffer"/> —
        /// the buffer the host actually feeds. A private buffer can thus
        /// never silently swallow frames in production.
        /// </summary>
        public void EnsureArmed()
        {
            if (_adapter != null) return; // Initialize() already armed us
            _ownedMachines = new[] { new FingerContactStateMachine(), new FingerContactStateMachine() };
            _ownedLogger = new ContactEpisodeEvidenceLogger();
            if (buffer == null) buffer = new PoseReconstructionBuffer();
            Initialize(_ownedMachines, buffer, _ownedLogger);
        }

        /// <summary>
        /// r8: REBINDS the consumer onto the HOST-owned shared buffer and
        /// rebuilds the adapter around it (the owned FSMs are preserved —
        /// episode state stays on the machines, not the buffer). Safe to
        /// call repeatedly; an explicit test Initialize() is kept.
        /// </summary>
        public void BindSharedBuffer(PoseReconstructionBuffer sharedBuffer)
        {
            if (sharedBuffer == null || _adapter == null) return;
            if (ReferenceEquals(buffer, sharedBuffer)) return;
            buffer = sharedBuffer;
            // r9 (hb-20261203 review): _ownedMachines is null when the
            // machines were EXPLICITLY injected via Initialize() - rebind
            // around the machines the adapter currently runs (kept in
            // _boundMachines"), falling back to the owned pair.
            var machines = _boundMachines ?? _ownedMachines;
            if (machines == null) return; // nothing to rebuild around
            Initialize(machines, buffer, _ownedLogger);
        }

        /// <summary>
        /// r7 (hb-20261202-2219): NO self-tick. The PRODUCTION entry is the
        /// host chain: VirtualHandHost.Update calls TickFromHost() on this
        /// component (found via GetComponentsInChildren) for every
        /// authorized frame. Nothing here ticks itself any more.
        /// </summary>

        /// <summary>r6: the production frame body, PUBLIC — the host chain
        /// (and EditMode tests without lifecycle playback) invokes it
        /// explicitly. Update only forwards here.</summary>
        public void TickFromHost()
        {
            if (_adapter == null) return; // never armed: fabricate nothing
            WriteCollisionObservations(SeatedHandSide.Left);
            WriteCollisionObservations(SeatedHandSide.Right);
            FlushFromBuffer(SeatedHandSide.Left, UnityEngine.Time.time);
            FlushFromBuffer(SeatedHandSide.Right, UnityEngine.Time.time);
        }

        /// <summary>
        /// r6: COLLISION-OBSERVATION WRITE PATH (the accepted H12-105
        /// engine-truth pattern). For every existing probe of the side,
        /// Physics.SyncTransforms + OverlapSphere give the CURRENT collider
        /// truth - the observation array the adapter consumes is filled
        /// from the ENGINE, never from test scaffolding. The adapter reads
        /// the per-side fingertip slots from the array the flush passes;
        /// the write slot = hand*5 + finger mirrors the probe layout.
        /// </summary>
        public void WriteCollisionObservations(SeatedHandSide side)
        {
            // The adapter reads observations at the CANONICAL 0-based
            // distal slots 5/10/15/20/25 (thumb..little) for the side being
            // flushed; probes are laid out hand*5 + finger.
            int hand0 = side == SeatedHandSide.Left ? 0 : 5;
            int[] distal = { 5, 10, 15, 20, 25 };
            for (int i = 0; i < 5; i++)
            {
                var probe = (hand0 + i) < fingerProbes.Length ? fingerProbes[hand0 + i] : null;
                if (probe == null) continue;
                Physics.SyncTransforms();
                var hits = Physics.OverlapSphere(probe.position, probeRadius, probeLayers);
                if (hits == null || hits.Length == 0) continue;
                var hit = hits[0];
                Vector3 closest = hit.ClosestPoint(probe.position);
                _observations[distal[i]] = new FrameContactAdapter.CollisionObservation
                {
                    ObjectId = hit.gameObject.GetInstanceID(),
                    Point = closest,
                    Normal = (probe.position - closest).normalized,
                    SignedDistance = -(probeRadius - Vector3.Distance(closest, probe.position)),
                };
            }
        }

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
            _boundMachines = sharedMachines; // r9: remember for rebinds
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
