// Rehab glove module r13: the intent-driven mode's gate (module 6,
// item 2 — P2). GloveIntentGate decides when device assistance may
// drive the hand from three inputs:
//
//   intentConfidence — the BCI classifier's 0..1 confidence that the
//                      player intends a movement;
//   emgProxy         — optional corroborating muscle activation 0..1
//                      (from the r12 seam); when enabled it must ALSO
//                      clear its threshold before the gate arms;
//   motionPresent    — whether the hand is actually moving (from the
//                      pipeline; a gate without motion is idle).
//
// Arming is debounced: the intent condition must hold for armSeconds
// before assist is permitted, and it must fail for releaseSeconds
// before assist is revoked — transient classifier spikes neither
// trigger nor stall a session. Every tick is fail-safe: an invalid
// input (NaN, out of range) immediately revokes assist.
//
// The gate outputs a permit flag and a state; the ASSISTED lane label
// on frames is applied by the caller when the permit is true. This is
// a software interlock, not a clinical safety system; no patient
// data, no clinical claim, no therapy effect.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum GloveIntentState
    {
        Idle,     // below thresholds
        Arming,   // condition held, debounce not elapsed
        Engaged,  // assist permitted
        Released, // was engaged, condition recently lost (debounce out)
    }

    public sealed class GloveIntentGate
    {
        readonly float _intentThreshold;
        readonly float _emgThreshold;
        readonly float _armSeconds;
        readonly float _releaseSeconds;
        readonly bool _requireEmg;

        GloveIntentState _state = GloveIntentState.Idle;
        double _conditionHeldSince = double.NaN;
        double _lastTimeS = double.NaN;
        bool _permit;

        public GloveIntentGate(float intentThreshold = 0.7f,
            float emgThreshold = 0.3f, float armSeconds = 1.0f,
            float releaseSeconds = 0.5f, bool requireEmg = false)
        {
            if (intentThreshold <= 0f || intentThreshold > 1f)
                throw new ArgumentException(
                    "intentThreshold must be within (0,1]");
            if (emgThreshold < 0f || emgThreshold > 1f)
                throw new ArgumentException(
                    "emgThreshold must be within [0,1]");
            if (armSeconds <= 0f)
                throw new ArgumentException("armSeconds must be positive");
            if (releaseSeconds < 0f)
                throw new ArgumentException(
                    "releaseSeconds must be >= 0");
            _intentThreshold = intentThreshold;
            _emgThreshold = emgThreshold;
            _armSeconds = armSeconds;
            _releaseSeconds = releaseSeconds;
            _requireEmg = requireEmg;
        }

        public GloveIntentState State => _state;

        /// <summary>The configured thresholds/tuning (read-back for
        /// mounts that rebuild the gate on tuning changes).</summary>
        public float IntentThreshold => _intentThreshold;
        public float EmgThreshold => _emgThreshold;
        public float ArmSeconds => _armSeconds;
        public float ReleaseSeconds => _releaseSeconds;
        public bool RequireEmg => _requireEmg;

        /// <summary>True when device assistance may drive the hand.</summary>
        public bool Permit => _permit;

        /// <summary>Feeds one gate decision tick. Returns the permit
        /// after the update. Invalid inputs revoke assist immediately
        /// (fail-safe) and are reported as false.</summary>
        public bool Update(double timeS, float intentConfidence,
            float emgProxy, bool motionPresent)
        {
            var dt = double.IsNaN(_lastTimeS) ? 0.0 : timeS - _lastTimeS;
            if (dt < 0)
            {
                // rewound clock: treat as invalid input, fail-safe
                Revoke(timeS);
                return false;
            }
            _lastTimeS = timeS;

            if (float.IsNaN(intentConfidence) ||
                float.IsInfinity(intentConfidence) ||
                intentConfidence < 0f || intentConfidence > 1f ||
                float.IsNaN(emgProxy) || float.IsInfinity(emgProxy) ||
                emgProxy < 0f || emgProxy > 1f)
            {
                Revoke(timeS);
                return false;
            }

            var intentOk = intentConfidence >= _intentThreshold;
            var emgOk = !_requireEmg || emgProxy >= _emgThreshold;
            var condition = intentOk && emgOk && motionPresent;

            switch (_state)
            {
                case GloveIntentState.Idle:
                case GloveIntentState.Released:
                    if (condition)
                    {
                        if (_state == GloveIntentState.Idle ||
                            double.IsNaN(_conditionHeldSince))
                            _conditionHeldSince = timeS;
                        _state = GloveIntentState.Arming;
                        if (timeS - _conditionHeldSince >= _armSeconds)
                            Engage(timeS);
                    }
                    else
                    {
                        _state = GloveIntentState.Idle;
                        _conditionHeldSince = double.NaN;
                    }
                    break;

                case GloveIntentState.Arming:
                    if (condition)
                    {
                        if (timeS - _conditionHeldSince >= _armSeconds)
                            Engage(timeS);
                    }
                    else
                    {
                        _state = GloveIntentState.Idle;
                        _conditionHeldSince = double.NaN;
                    }
                    break;

                case GloveIntentState.Engaged:
                    if (!condition)
                    {
                        // debounce the release: a brief classifier dip
                        // must not stall the session
                        if (double.IsNaN(_conditionHeldSince))
                            _conditionHeldSince = timeS;
                        if (timeS - _conditionHeldSince >= _releaseSeconds)
                            Revoke(timeS);
                    }
                    else
                    {
                        _conditionHeldSince = double.NaN;
                    }
                    break;
            }
            return _permit;
        }

        void Engage(double timeS)
        {
            _permit = true;
            _state = GloveIntentState.Engaged;
            _conditionHeldSince = double.NaN;
        }

        void Revoke(double timeS)
        {
            _permit = false;
            _state = _state == GloveIntentState.Engaged
                ? GloveIntentState.Released
                : GloveIntentState.Idle;
            _conditionHeldSince = double.NaN;
            _lastTimeS = timeS;
        }
    }
}
