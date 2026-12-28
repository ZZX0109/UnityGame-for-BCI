// The intent gate can only grant a software permit. No device acknowledgement or motion is inferred.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(14)] // runtime (10) → intent (14) → assessment (15)
    public sealed class GloveIntentAssist : MonoBehaviour
    {
        public GloveRehabRuntime runtime;

        [Tooltip("Reference hand for motion observations.")]
        public GloveAssessmentController assessment;

        [Tooltip("BCI intent confidence 0..1. PRESET stand-in until a " +
                 "real classifier adapter is wired.")]
        [Range(0f, 1f)] public float intentConfidence;

        [Tooltip("EMG corroboration required to arm the gate.")]
        public bool requireEmg = true;

        public IAuxSensorSource auxSource;

        [Range(0.1f, 1f)] public float intentThreshold = 0.7f;
        [Range(0.1f, 1f)] public float emgThreshold = 0.3f;
        [Range(0.1f, 3f)] public float armSeconds = 1f;
        [Range(0f, 2f)] public float releaseSeconds = 0.5f;

        GloveIntentGate _gate;
        double _lastTimeS = double.NaN;
        float _previousMean = -1f;

        public GloveIntentGate Gate => EnsureGate();

        public bool Permit => _gate != null && _gate.Permit;

        /// <summary>Lazy gate construction: EditMode tests drive the
        /// mount via TickIntent without Awake running, so the gate
        /// must build itself on first use (same pattern as the
        /// runtime's lazy source). Rebuilds when the operator changed
        /// the tuning since the last build.</summary>
        GloveIntentGate EnsureGate()
        {
            if (_gate == null ||
                _gate.IntentThreshold != intentThreshold ||
                _gate.EmgThreshold != emgThreshold ||
                _gate.ArmSeconds != armSeconds ||
                _gate.ReleaseSeconds != releaseSeconds ||
                _gate.RequireEmg != requireEmg)
                _gate = new GloveIntentGate(intentThreshold,
                    emgThreshold, armSeconds, releaseSeconds, requireEmg);
            return _gate;
        }

        void Awake() => EnsureGate();

        /// <summary>One gate decision tick. Update() delegates here;
        /// tests drive it with a synthetic clock.</summary>
        public void TickIntent(double timeS)
        {
            if (EnsureGate() == null || runtime == null) return;
            if (!double.IsNaN(_lastTimeS) && timeS <= _lastTimeS) return;
            _lastTimeS = timeS;

            // motion present: the assessed hand's mean bend left rest
            var motion = false;
            var frame=assessment?runtime.Processed[assessment.assessedHand==SeatedHandSide.Left?0:1]:null;
            if(frame!=null && !frame.Mirror)
            {
                var bends=frame.Bend;
                var mean=0f;
                for (var f = 0; f < GloveFingers.Count; f++)
                    mean += bends[f];
                mean /= GloveFingers.Count;
                motion = mean > 0.05f || (_previousMean >= 0f &&
                          Mathf.Abs(mean - _previousMean) > 0.01f);
                _previousMean = mean;
            }

            var emg = -1f;
            if (auxSource != null && auxSource.TryReadActivation(
                    assessment != null
                        ? assessment.assessedHand
                        : SeatedHandSide.Right, timeS, out var sample))
                emg = sample.EmgActivation;

            _gate.Update(timeS, intentConfidence, emg < 0f ? 0f : emg,
                motion);

        }

        void Update() => TickIntent(Time.timeAsDouble);
    }
}
