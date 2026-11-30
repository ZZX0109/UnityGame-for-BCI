using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Routes exactly one active pose provider per hand to the driver,
    /// respecting the provider priority order. Two providers must not write
    /// the same hand in the same frame.
    ///
    /// GLM-H13-021 rework 4 (r13 migration): this router is the SINGLE
    /// production owner of per-hand authority. Its priority-ordered
    /// provider list (index 0 = highest, e.g. optical tracking above
    /// controller above replay) already guarantees one write per frame —
    /// the first valid active provider wins and the loop returns. The
    /// authority write gate (HandRigDriver.SetAuthorityOpen, rework 11) is
    /// now MANAGED HERE, at the router, per hand:
    ///  - the router opens the gate only while the winning provider has a
    ///    valid pose this frame and closes it when the side goes stale
    ///    (stale replay refused = no provider update), so a direct
    ///    SetControls/UpdateControls/ResetControls from anywhere else is
    ///    rejected at the driver write point;
    ///  - the per-finger contact-permission and intent layers (K13) stay
    ///    downstream consumers and are not re-owned here.
    /// The former standalone HandSourceAuthorityHost is retired from the
    /// production wiring (d06a32b migration note): R13's own router owns
    /// priority/epoch/contact authority; this router now does the same in
    /// this codebase. The host class remains compiled for its isolation
    /// tests but is no longer referenced by any prefab or scene builder.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Hand Input Router")]
    [DisallowMultipleComponent]
    public sealed class HandInputRouter : MonoBehaviour
    {
        [Header("Providers (priority top-to-bottom)")]
        [Tooltip("Higher-index providers override lower ones for the same hand.")]
        public IHandPoseProvider[] providers;

        [Header("Authority (GLM-H13-021 rework 4)")]
        [Tooltip("Seconds without a valid pose from ANY provider before the side's authority gate closes (pose held).")]
        public float staleGateSeconds = 3f;

        HandRigDriver _left, _right;
        IHandPoseProvider _activeLeft, _activeRight;
        float _lastValidLeft, _lastValidRight;
        System.Func<float> _clock = () => Time.time;

        /// <summary>
        /// Test seam: pin the router's staleness clock (EditMode SendMessage
        /// does not advance Time.time). Production never calls this.
        /// </summary>
        public void SetClockForTest(System.Func<float> clock)
        {
            if (clock == null) throw new System.ArgumentNullException(nameof(clock));
            _clock = clock;
        }

        public IHandPoseProvider ActiveProviderLeft => _activeLeft;
        public IHandPoseProvider ActiveProviderRight => _activeRight;

        void Awake()
        {
            var drivers = GetComponentsInChildren<HandRigDriver>(true);
            foreach (var d in drivers)
            {
                if (d.IsMirrored) _left = d;
                else _right = d;
            }
        }

        void Update()
        {
            if (!_left && !_right)
                return;

            float dt = Time.deltaTime;
            float now = _clock();
            ApplySide(ref _left, ref _activeLeft, SeatedHandSide.Left, dt, ref _lastValidLeft, now);
            ApplySide(ref _right, ref _activeRight, SeatedHandSide.Right, dt, ref _lastValidRight, now);
        }

        void ApplySide(ref HandRigDriver driver, ref IHandPoseProvider active,
                        SeatedHandSide side, float dt, ref float lastValidTime, float now)
        {
            if (!driver)
                return;

            for (int i = (providers != null ? providers.Length : 0) - 1; i >= 0; i--)
            {
                var p = providers[i];
                if (p == null || !p.IsActive)
                    continue;

                float[] pose = p.GetPose(side);
                if (pose == null || !HandRigDriver.IsValidControlArray(pose))
                    continue;

                active = p;
                lastValidTime = now;
                driver.SetAuthorityOpen(true);  // fresh valid pose: this side's authority is live
                driver.UpdateControls(pose, 0.08f, dt);
                return;  // highest-priority active provider wins — one write per frame
            }

            // No valid provider this frame: hold the last pose at the WRITE
            // POINT — after staleGateSeconds without ANY provider update the
            // authority gate closes, so nothing else (replay teardown, a
            // stray direct call) can move the bones either.
            if (now - lastValidTime > staleGateSeconds)
                driver.SetAuthorityOpen(false);
        }
    }
}
