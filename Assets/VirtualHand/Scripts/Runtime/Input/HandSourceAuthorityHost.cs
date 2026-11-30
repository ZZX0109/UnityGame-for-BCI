using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.SourceArbitration
{
    /// <summary>
    /// GLM-H13-021 rework 8: the production owner of the source-arbiter
    /// runtime hooks. Unity calls <see cref="Update"/> every frame on the
    /// real host object — this is the non-test instantiation and tick of
    /// <see cref="SourceArbiterRuntimeHook"/> the review required.
    ///
    /// Per hand it builds one arbiter (left/right) whose only candidate is
    /// the shared H03 hand-tracking provider, ticks both hooks on the SAME
    /// shared Update tick, and applies each decision to a REAL downstream
    /// authority consumer: the side's <see cref="HandRigDriver"/> GameObject
    /// is authoritative (visible/driving) exactly while that hand's
    /// authority decision has a driver, and drops out when the lease
    /// expires. A held display frame never re-arms the authority.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Hand Source Authority Host")]
    [DisallowMultipleComponent]
    public sealed class HandSourceAuthorityHost : MonoBehaviour
    {
        [Header("Source (H03 seam)")]
        [Tooltip("The shared hand-tracking provider; auto-found on this object when empty.")]
        public XRHandsPoseProvider sourceProvider;

        [Tooltip("Lease seconds without a fresh accepted frame before authority is lost.")]
        public double leaseSeconds = 3.0;

        [Header("Downstream authority consumers")]
        [Tooltip("Left-hand rig driver; enabled exactly while the left-hand authority has a driver.")]
        public HandRigDriver leftDriver;
        [Tooltip("Right-hand rig driver; enabled exactly while the right-hand authority has a driver.")]
        public HandRigDriver rightDriver;

        HandSourceArbiter _leftArbiter, _rightArbiter;
        SourceArbiterRuntimeHook _leftHook, _rightHook;
        System.Func<double> _clock = () => Time.timeAsDouble;

        /// <summary>
        /// Test-only: pin the host's independent arrival clock
        /// deterministically before Awake; production never calls this (the
        /// clock is Time.timeAsDouble through the arbiter default).
        /// </summary>
        public void SetClockForTest(System.Func<double> clock)
        {
            if (clock == null) throw new System.ArgumentNullException(nameof(clock));
            _clock = clock;
        }

        /// <summary>Latest decision for each hand (diagnostics/tests).</summary>
        public HandSourceDecision LastLeftDecision => _leftHook?.LastDecision;
        public HandSourceDecision LastRightDecision => _rightHook?.LastDecision;

        void Awake()
        {
            if (!sourceProvider) sourceProvider = GetComponentInChildren<XRHandsPoseProvider>(true);

            // rework 11: a host without a real provider (a composition root
            // that only carries controllers/replay today) must NOT throw and
            // must NOT hold the drivers closed — arbitration needs a source
            // to arbitrate. The host degrades to a no-op pass-through and
            // logs once, leaving the drivers' gates exactly as they were.
            if (!sourceProvider)
            {
                Debug.LogWarning($"[HandSourceAuthorityHost] no XRHandsPoseProvider found under '{name}'; " +
                                 "authority arbitration disabled (drivers keep their current gates).");
                enabled = false;
                return;
            }

            _leftArbiter = new HandSourceArbiter("left");
            _leftArbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hand-tracking-left", "device", leaseSeconds, 0.0);
            _leftHook = new SourceArbiterRuntimeHook(
                _leftArbiter, sourceProvider, HandSourceType.HandTracking, "hand-tracking-left", leaseSeconds);

            _rightArbiter = new HandSourceArbiter("right");
            _rightArbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hand-tracking-right", "device", leaseSeconds, 0.0);
            _rightHook = new SourceArbiterRuntimeHook(
                _rightArbiter, sourceProvider, HandSourceType.HandTracking, "hand-tracking-right", leaseSeconds);

            // the host owns ONE independent arrival clock shared by both
            // hands' arbiters (Time.timeAsDouble in production; tests may
            // pin it via SetClockForTest)
            _leftArbiter.SetArrivalClock(_clock);
            _rightArbiter.SetArrivalClock(_clock);

            if (!leftDriver || !rightDriver)
            {
                var drivers = GetComponentsInChildren<HandRigDriver>(true);
                foreach (var d in drivers)
                {
                    if (d.IsMirrored && !leftDriver) leftDriver = d;
                    if (!d.IsMirrored && !rightDriver) rightDriver = d;
                }
            }
        }

        /// <summary>The real shared production tick (Unity Update).</summary>
        void Update()
        {
            if (_leftHook == null || _rightHook == null)
                return;

            // rework 9: ONE bilateral poll for BOTH hooks — the shared
            // provider is pulled exactly once per frame and both side hooks
            // consume the pulled snapshot (no double poll).
            double nowSeconds = _clock();
            sourceProvider.UpdateFromSource();
            var leftDecision = _leftHook.TickPolled(nowSeconds);
            var rightDecision = _rightHook.TickPolled(nowSeconds);

            ApplyAuthority(leftDriver, leftDecision);
            ApplyAuthority(rightDriver, rightDecision);
        }

        /// <summary>
        /// rework 9/10: the downstream authority consumption gates the DRIVE
        /// at the ACTUAL WRITE POINT — the rig driver's authority gate closes
        /// on authority loss, so even a DIRECT SetControls call is rejected
        /// and the rig pose freezes (held display stays readable); the
        /// component's enabled state follows for consistency. Loss drops the
        /// drive; recovery re-arms both.
        /// </summary>
        static void ApplyAuthority(HandRigDriver driver, HandSourceDecision decision)
        {
            if (!driver) return;
            bool authoritative = decision.HasDriver;
            driver.SetAuthorityOpen(authoritative);
            if (driver.enabled != authoritative)
                driver.enabled = authoritative;
        }
    }
}
