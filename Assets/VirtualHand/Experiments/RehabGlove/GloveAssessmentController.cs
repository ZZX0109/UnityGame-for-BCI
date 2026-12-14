// Rehab glove module r9: the assessment-chain mount. Bridges the pure
// analyzers (r5 performance, r6 participation, r7 classifier) to the
// live GloveRehabRuntime frame flow, one assessed hand per controller.
//
// The assist classification comes from the operator's deviceAssisted
// toggle — the assessment protocol knows which mode (自主/被动/意图) is
// running; the controller does not guess. All three analyzers see the
// same pipeline frames (ESTIMATED lane through the smoothing stage);
// the participation index splits by the toggle, the performance
// session keeps its single lane, the classifier logs segments.
//
// Descriptive software numbers only; no patient data, no clinical
// claim, no therapy effect.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(15)] // after the runtime tick (10)
    public sealed class GloveAssessmentController : MonoBehaviour
    {
        public GloveRehabRuntime runtime;

        [Tooltip("The hand under assessment.")]
        public SeatedHandSide assessedHand = SeatedHandSide.Right;

        [Tooltip("Whether the device is currently driving the assessed " +
                 "hand (被动/意图 mode). Toggled by the operator during " +
                 "the session; each tick is booked under this flag.")]
        public bool deviceAssisted;

        [Tooltip("Optional EMG activation proxy 0..1 wired by the P2 " +
                 "module; -1 = absent. Ignored when auxSource is set.")]
        [Range(-1f, 1f)] public float emgActivation = -1f;

        [Tooltip("Optional multimodal device (EEG/EMG/eye seam). When " +
                 "connected, the EMG proxy is polled from here instead " +
                 "of the manual field.")]
        public IAuxSensorSource auxSource;

        GlovePerformanceAnalyzer _performance;
        GloveParticipationAnalyzer _participation;
        GloveSessionClassifier _classifier;
        GloveFrame _scratch;
        double _lastTimeS = double.NaN;
        bool _started;

        public GloveSessionClassifier Classifier => _classifier;
        public int FramesObserved => _performance?.FrameCount ?? 0;

        void Awake() => ResetSession(GloveProvenance.Estimated);

        /// <summary>Starts a fresh assessment session for one lane.
        /// Call after the runtime's pipeline lane is known (the
        /// smoothed pipeline reports ESTIMATED).</summary>
        public void ResetSession(GloveProvenance lane)
        {
            _performance = new GlovePerformanceAnalyzer(assessedHand,
                lane);
            _participation = new GloveParticipationAnalyzer(assessedHand);
            _classifier = new GloveSessionClassifier(assessedHand);
            _scratch = new GloveFrame
            {
                Hand = assessedHand,
                Bend = new float[GloveFingers.Count],
            };
            _lastTimeS = double.NaN;
            _started = true;
        }

        /// <summary>Feeds the runtime's latest pipeline frame of the
        /// assessed hand into all three analyzers. Update() calls this
        /// after the runtime tick; tests call it directly.</summary>
        public void TickAssessment(double timeS)
        {
            if (!_started || runtime == null) return;
            if (!runtime.TryGetBends(assessedHand, out var bends)) return;
            if (!double.IsNaN(_lastTimeS) && timeS <= _lastTimeS) return;
            _lastTimeS = timeS;

            _scratch.TimeS = timeS;
            _scratch.Provenance = runtime.GetLastProvenance(assessedHand);
            _scratch.SourceId = "assessment";
            for (var f = 0; f < GloveFingers.Count; f++)
                _scratch.Bend[f] = bends[f];

            _performance.Observe(_scratch);
            _participation.Observe(_scratch, deviceAssisted,
                PollEmg(timeS));
            _classifier.Observe(_scratch, deviceAssisted);
        }

        /// <summary>EMG proxy priority: a connected aux source wins,
        /// then the manual field. Absent stays -1 (the participation
        /// analyzer treats <0 as "no EMG this tick").</summary>
        double PollEmg(double timeS)
        {
            if (auxSource != null &&
                auxSource.TryReadActivation(assessedHand, timeS,
                    out var sample))
                return sample.EmgActivation;
            return emgActivation;
        }

        void Update() => TickAssessment(Time.timeAsDouble);

        /// <summary>The session's performance snapshot (Build).</summary>
        public GlovePerformanceMetrics BuildPerformance() =>
            _performance.Build();

        public GloveParticipationMetrics BuildParticipation() =>
            _participation.Build();

        /// <summary>Before/after helper: the comparison report between
        /// a stored baseline and the live session.</summary>
        public string BuildComparisonCsv(
            GlovePerformanceMetrics baseline) =>
            GloveComparisonReport.BuildCsv(baseline, BuildPerformance());
    }
}
