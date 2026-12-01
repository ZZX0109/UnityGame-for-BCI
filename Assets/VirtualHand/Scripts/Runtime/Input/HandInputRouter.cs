using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Routes exactly one active pose provider per hand to the driver,
    /// respecting the provider priority order. Two providers must not write
    /// the same hand in the same frame.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Hand Input Router")]
    [DisallowMultipleComponent]
    public sealed class HandInputRouter : MonoBehaviour
    {
        [Header("Providers (priority top-to-bottom)")]
        [Tooltip("Higher-index providers override lower ones for the same hand.")]
        public IHandPoseProvider[] providers;

        HandRigDriver _left, _right;
        IHandPoseProvider _activeLeft, _activeRight;
        XRHandsPoseProvider _trackedSource;
        long _writtenLeft, _writtenRight;

        /// <summary>Route an injected bilateral stream to two explicitly chosen rigs.</summary>
        public void ConfigureTrackedReplay(XRHandsPoseProvider provider, HandRigDriver left, HandRigDriver right)
        {
            if (_trackedSource || !provider || !left || !right || left == right ||
                !left.IsMirrored || right.IsMirrored)
                throw new ArgumentException("Expected an unused router, a tracked source, and distinct left/right rigs.");
            if (!left.TryClaimControlWriter(this))
                throw new InvalidOperationException("The left rig already has a control writer.");
            if (!right.TryClaimControlWriter(this))
            {
                left.ReleaseControlWriter(this);
                throw new InvalidOperationException("The right rig already has a control writer.");
            }

            _left = left;
            _right = right;
            _trackedSource = provider;
        }

        void OnDisable() => _activeLeft = _activeRight = null;

        void OnDestroy()
        {
            if (_left) _left.ReleaseControlWriter(this);
            if (_right) _right.ReleaseControlWriter(this);
        }

        public IHandPoseProvider ActiveProviderLeft => _activeLeft;
        public IHandPoseProvider ActiveProviderRight => _activeRight;

        void Awake()
        {
            if (!ReferenceEquals(_trackedSource, null))
                return;
            var drivers = GetComponentsInChildren<HandRigDriver>(true);
            foreach (var d in drivers)
            {
                if (d.IsMirrored) _left = d;
                else _right = d;
            }
        }

        void Update() => RouteInput(Time.deltaTime);

        /// <summary>Run the same routing step used by Unity Update.</summary>
        public void RouteInput(float deltaTime)
        {
            if (!isActiveAndEnabled)
                return;
            if (!ReferenceEquals(_trackedSource, null))
            {
                if (!_trackedSource)
                {
                    _activeLeft = _activeRight = null;
                    return;
                }
                ApplyTrackedSide(_left, SeatedHandSide.Left, ref _activeLeft, ref _writtenLeft);
                ApplyTrackedSide(_right, SeatedHandSide.Right, ref _activeRight, ref _writtenRight);
                return;
            }
            if (!_left && !_right)
                return;

            float dt = deltaTime;
            ApplySide(ref _left, ref _activeLeft, SeatedHandSide.Left, dt);
            ApplySide(ref _right, ref _activeRight, SeatedHandSide.Right, dt);
        }

        void ApplyTrackedSide(HandRigDriver driver, SeatedHandSide side,
                              ref IHandPoseProvider active, ref long lastWritten)
        {
            if (!driver)
                return;
            var controls = _trackedSource.GetPose(side);
            active = controls == null ? null : _trackedSource;
            long revision = _trackedSource.AcceptedSamples(side);
            if (controls != null && revision != lastWritten && driver.ApplyRoutedControls(this, controls))
                lastWritten = revision;
        }

        void ApplySide(ref HandRigDriver driver, ref IHandPoseProvider active,
                        SeatedHandSide side, float dt)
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
                driver.UpdateControls(pose, 0.08f, dt);
                return;  // highest-priority active provider wins
            }

            active = null; // No valid provider: hold last pose.
        }
    }
}
