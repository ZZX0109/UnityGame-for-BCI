// Rehab glove module r15: the intent-driven mount (module 6, item 3).
// GloveIntentAssist drives the r13 GloveIntentGate from live inputs and
// writes its permit into the assessment chain's assist flag — the
// scene-side realization of 意图驱动模式 (mode 4):
//
//   BCI intent (demo: manual field; real: a confidence adapter)
//   + optional EMG corroboration (r12 seam)
//   + motion present (from the runtime pipeline)
//   → debounced permit → deviceAssisted on the assessment controller
//
// The demo confidence field is explicitly a PRESET stand-in: a real
// BCI classifier adapter will replace it behind the same property.
// Software interlock only; no patient data, no clinical claim.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(14)] // runtime (10) → intent (14) → assessment (15)
    public sealed class GloveIntentAssist : MonoBehaviour
    {
        public GloveRehabRuntime runtime;

        [Tooltip("The assessment whose assist flag this gate drives.")]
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
            if (assessment != null &&
                runtime.TryGetBends(assessment.assessedHand,
                    out var bends))
            {
                var mean = 0f;
                for (var f = 0; f < GloveFingers.Count; f++)
                    mean += bends[f];
                mean /= GloveFingers.Count;
                motion = mean > 0.05f || (_previousMean >= 0f &&
                          Mathf.Abs(mean - _previousMean) > 0.01f);
                _previousMean = mean;
            }

            var emg = -1f;
            if (auxSource == null)
                auxSource = new SimulatedEmgSource(); // scene default
            if (auxSource.TryReadActivation(
                    assessment != null
                        ? assessment.assessedHand
                        : SeatedHandSide.Right, timeS, out var sample))
                emg = sample.EmgActivation;

            _gate.Update(timeS, intentConfidence, emg < 0f ? 0f : emg,
                motion);

            // the permit IS the assist flag of the assessment chain in
            // intent-driven mode (mode 4)
            if (assessment != null)
                assessment.deviceAssisted = Permit;
        }

        void Update() => TickIntent(Time.timeAsDouble);
    }
}
