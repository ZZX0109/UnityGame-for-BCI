using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.Piano
{
    /// <summary>
    /// GLM-H12-105 (rework 3, hb-20261202-1814): the PRODUCTION caller of
    /// <see cref="PianoLabSceneDriver.ConsumeAuthorizedBatch"/>. Owns the
    /// two per-hand <see cref="FingerContactStateMachine"/>s (the accepted
    /// contact-authority line), steps them from the scene's key-proximity
    /// queries each host frame, and delivers EVERY drained batch of
    /// authorized contact events through the scene driver's ONE explicit
    /// entry. EditMode tests may drive the driver directly; the production
    /// path is this bridge, end to end.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Piano Contact Host Bridge")]
    [DisallowMultipleComponent]
    public sealed class PianoContactHostBridge : MonoBehaviour, IHostFrameTick
    {
        [Tooltip("The scene piano driver that owns the note ledger (auto-found when null).")]
        public PianoLabSceneDriver driver;

        [Tooltip("r6: the host whose TryGetContactFrame authorizes the Elena fingertip frame (auto-found on the root when null; legacy scenes run without it).")]
        public VirtualHandHost hostFrameSource;

        /// <summary>r6: when TRUE a routed host-authorized frame is REQUIRED
        /// (a rig is present); samples from frames the host refuses are
        /// invalid. Default false: the isolated lab's engine-truth probes
        /// remain the declared software source.</summary>
        public bool requireAuthorizedFrame = false;

        [Tooltip("Key root holding Key_<note>_<id> children (auto-found when null).")]
        public Transform keysRoot;

        private readonly Dictionary<int, Transform> _keysByObjectId =
            new Dictionary<int, Transform>();

        [Tooltip("Probe points per (hand, finger) slot; left slots 0-4, right slots 5-9.")]
        public Transform[] fingerProbes = new Transform[10];

        private FingerContactStateMachine[] _machines =
        {
            new FingerContactStateMachine(),
            new FingerContactStateMachine(),
        };

        /// <summary>
        /// r6 (hb-20261202-2219): inject the SHARED per-hand machines (the
        /// accepted contact-authority line's own instances) — the bridge
        /// stops self-instantiating when a shared pair is provided.
        /// </summary>
        public void InjectMachines(FingerContactStateMachine left,
            FingerContactStateMachine right)
        {
            if (left == null || right == null)
                throw new System.ArgumentNullException(
                    left == null ? nameof(left) : nameof(right));
            _machines = new[] { left, right };
        }

        /// <summary>The per-hand machines (index 0 = left, 1 = right).</summary>
        public FingerContactStateMachine Machine(FingerContactHand hand) =>
            _machines[hand == FingerContactHand.Left ? 0 : 1];

        /// <summary>Host frames processed through the bridge (denominator).</summary>
        public int FramesBridged { get; private set; }

        /// <summary>
        /// r8 (hb-20261203 review): test-only seam - re-injects an OLD
        /// Down event (given sequence/time) directly into the driver's
        /// player, bypassing the probes. The per-channel watermarks in
        /// PianoContactPlayer must refuse it: zero new onsets.
        /// </summary>
        public void ReplayOldDownForTest(int fingerSlot, int objectId, double time)
        {
            var hand = fingerSlot < 5 ? FingerContactHand.Left : FingerContactHand.Right;
            var finger = (FingerContactFinger)(fingerSlot % 5);
            var evt = new FingerContactEvent
        {
                Type = FingerContactEventType.Down,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Time = time,
                Sequence = 1, // the OLD first-Down sequence
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
            EnsureDriver();
            driver.ConsumeAuthorizedBatch(new[] { evt });
        }
        /// <summary>Authorization batches delivered into the scene driver.</summary>
        public int BatchesDelivered { get; private set; }

        /// <summary>r4: the REAL host chain calls this every host frame
        /// (VirtualHandHost.Update -> IHostFrameTick) — no test-only path.</summary>
        public void HostTick(double hostTimeSeconds)
        {
            TickHandFrame(hostTimeSeconds);
        }

        private void Awake()
        {
            EnsureDriver();
            RebuildKeyTable();
        }

        /// <summary>
        /// r3: the key table is REBUILT from the scene naming convention
        /// (Key_&lt;note&gt;_&lt;id&gt;) — deterministic, survives scene
        /// (de)serialization, never hand-maintained.
        /// </summary>
        public void RebuildKeyTable()
        {
            _keysByObjectId.Clear();
            var root = keysRoot != null ? keysRoot : transform;
            foreach (Transform child in root)
            {
                var parts = child.name.Split('_');
                if (parts.Length != 3 || parts[0] != "Key") continue;
                int objectId;
                if (int.TryParse(parts[2], out objectId))
                    _keysByObjectId[objectId] = child;
            }
        }

        public bool HasKey(int objectId) => _keysByObjectId.ContainsKey(objectId);

        /// <summary>r3: world position of a registered key (for probes).</summary>
        public bool TryGetKeyPosition(int objectId, out Vector3 position)
        {
            Transform t;
            if (_keysByObjectId.TryGetValue(objectId, out t) && t != null)
            {
                position = t.position;
                return true;
            }
            position = Vector3.zero;
            return false;
        }

        private void EnsureDriver()
        {
            if (driver == null) driver = GetComponent<PianoLabSceneDriver>();
            if (driver == null) driver = GetComponentInChildren<PianoLabSceneDriver>();
            if (hostFrameSource == null) hostFrameSource = GetComponent<VirtualHandHost>();
        }

        IDisposable _contactSubscription;

        /// <summary>
        /// r10: subscribes to the host's single-drain fan-out while the
        /// bridge runs in production mode. OnEnable/OnDisable manage the
        /// lifetime; the host never holds a dead reference.
        /// </summary>
        void OnEnable()
        {
            if (requireAuthorizedFrame && hostFrameSource != null && _contactSubscription == null)
                _contactSubscription = hostFrameSource.SubscribeFingerContactConsumer(
                    OnHostContactBatch);
        }

        void OnDisable()
        {
            _contactSubscription?.Dispose();
            _contactSubscription = null;
        }

        /// <summary>
        /// r10: the fan-out delivery — a COPY of the host's authorized batch
        /// for this frame, forwarded into the piano driver verbatim (the
        /// events keep their hand/finger/object identity and sequence).
        /// </summary>
        [UnityEngine.Tooltip("r10: invoked by the host fan-out subscription; public for cross-assembly test observation")]
        public void OnHostContactBatch(FingerContactEvent[] batch)
        {
            if (batch == null || batch.Length == 0) return;
            EnsureDriver();
            if (driver == null) return;
            driver.ConsumeAuthorizedBatch(batch);
            BatchesDelivered++;
        }

        /// <summary>
        /// One host frame: for every finger probe, run the engine-truth
        /// proximity query against the registered keys, step that hand's
        /// machine (EngineCollision truth — the authorized source), and
        /// deliver every drained event batch into the scene driver's
        /// ConsumeAuthorizedBatch. A key the probes do not report cannot
        /// produce an onset — false onsets are structurally impossible.
        /// r9 (hb-20261203 review): authorization is PER SIDE — the left
        /// probes require a left-authorized host frame and the right probes
        /// a right-authorized one; left authority can never authorize a
        /// right-hand note, and a valid right-only frame refuses only the
        /// left probes.
        /// </summary>
        public void TickHandFrame(double timestamp)
        {
            EnsureDriver();
            if (driver == null) return;

            // r10 (hb-20261203 review): production mode consumes the host's
            // authorized batch through the SUBSCRIPTION fan-out — the host
            // Update performs the ONE destructive drain and delivers a copy
            // to every subscriber, so the bridge cannot steal events from
            // ContactGraspLabDriver or any other consumer. No drain call
            // exists on this path; events arrive via OnHostContactBatch.
            if (requireAuthorizedFrame)
            {
                // Lazy subscription: the flag can be flipped after enable.
                if (hostFrameSource != null && _contactSubscription == null)
                    _contactSubscription = hostFrameSource.SubscribeFingerContactConsumer(
                        OnHostContactBatch);
                FramesBridged++;
                return;
            }

            // r9: PER-SIDE authorization, evaluated lazily (a side with no
            // probes never queries the host). Left authority and right
            // authority are independent host decisions. (Isolated lab mode:
            // the engine-truth probes remain the declared software source.)
            bool? leftAuthorized = null;
            bool? rightAuthorized = null;

            for (int slot = 0; slot < fingerProbes.Length; slot++)
            {
                var probe = fingerProbes[slot];
                if (probe == null) continue;
                var hand = slot < 5 ? FingerContactHand.Left : FingerContactHand.Right;
                var finger = (FingerContactFinger)(slot % 5);

                bool frameAuthorized;
                if (!requireAuthorizedFrame)
                {
                    // The isolated lab's engine-truth probes remain the
                    // declared software source (legacy behavior).
                    frameAuthorized = true;
                }
                else if (hand == FingerContactHand.Left)
                {
                    frameAuthorized = leftAuthorized ??= IsSideAuthorized(
                        Neuralife.VirtualHand.SeatedHandSide.Left);
                }
                else
                {
                    frameAuthorized = rightAuthorized ??= IsSideAuthorized(
                        Neuralife.VirtualHand.SeatedHandSide.Right);
                }

                int hitObjectId = 0;
                Vector3 point = probe.position, normal = Vector3.up;
                float signedDistance = 1f;

                // r3: ENGINE-TRUTH proximity via the physics engine — a
                // 6 mm query sphere around the probe. Only a real collider
                // under the probe can produce a hit; false onsets are
                // structurally impossible.
                // EditMode/early-frame safety: physics must see the CURRENT
                // transforms, not a stale broadphase state (all keys would
                // otherwise still sit at the origin).
                Physics.SyncTransforms();
                var hits = Physics.OverlapSphere(probe.position, 0.006f);
                foreach (var hit in hits)
                {
                    var child = hit.transform;
                    var parts = child.name.Split('_');
                    if (parts.Length != 3 || parts[0] != "Key") continue;
                    int objectId;
                    if (!int.TryParse(parts[2], out objectId)) continue;
                    hitObjectId = objectId;
                    Vector3 closest = hit.ClosestPoint(probe.position);
                    float distance = Vector3.Distance(closest, probe.position);
                    normal = (probe.position - closest).normalized;
                    // FSM signed distance: NEGATIVE = inside the enter zone
                    // (penetration depth into the 6 mm shell).
                    signedDistance = -(0.006f - distance);
                    point = closest;
                    break;
                }

                Machine(hand).Step(new FingerContactSample
                {
                    Hand = hand,
                    Finger = finger,
                    ObjectId = hitObjectId,
                    SignedDistance = signedDistance,
                    Point = point,
                    Normal = normal,
                    Time = timestamp,
                    Valid = frameAuthorized,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                });
            }

            DrainToDriver();
            FramesBridged++;
        }

        /// <summary>
        /// r9: the per-side host authorization decision — a side is
        /// authorized exactly when the host's routed, non-mirrored contact
        /// gate admits THAT side's frame.
        /// </summary>
        private bool IsSideAuthorized(Neuralife.VirtualHand.SeatedHandSide side)
        {
            return hostFrameSource != null &&
                   hostFrameSource.TryGetContactFrame(side, out _, out _, out _);
        }

        private void DrainToDriver()
        {
            // r7: the two slots may hold the SAME host-owned FSM instance
            // (one state machine serves both hands internally) — drain each
            // DISTINCT instance exactly once, or every event batch doubles.
            FingerContactStateMachine seen = null;
            for (int i = 0; i < _machines.Length; i++)
            {
                var machine = _machines[i];
                if (machine == null || ReferenceEquals(machine, seen)) continue;
                seen = machine;
                var events = machine.DrainEvents();
                if (events == null || events.Length == 0) continue;
                driver.ConsumeAuthorizedBatch(events);
                BatchesDelivered++;
            }
        }
    }
}
