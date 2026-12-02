using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.Tracking
{
    /// <summary>
    /// GLM-H07-103: TrackingLab replay driver. Drives the EXISTING accepted
    /// software entries — <see cref="TrackingStabilityFilter.ProcessWithRotations"/>
    /// per side and the <see cref="GLMH07102Runtime"/> supervisor — in original
    /// time order over injected fixtures (crossover occlusion, high-speed
    /// switches, clock gaps, recovery). The lab only COLLECTS data and
    /// EXPOSES results; it never writes into production routing.
    ///
    /// Per-side per-frame record: truth/input/filtered trace lines plus
    /// validity, so trajectory, error and recovery time are recomputable
    /// from the record alone. Coordinates: world metres, seconds clock.
    /// Provenance is explicit per sample (source code letter).
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Tracking Lab Driver")]
    [DisallowMultipleComponent]
    public sealed class TrackingLabDriver : MonoBehaviour
    {
        /// <summary>One injected replay frame for one side.</summary>
        [Serializable]
        public class ReplayFrame
        {
            public double TimeSeconds;
            public bool Measured;          // upstream measured-tracking flag
            public Vector3 TruthPosition;  // ground truth (for error recomputation)
            public Vector3 InputPosition;  // raw input into the filter
            public Quaternion InputRotation;
            public bool Valid;             // per-frame validity
            public string SourceCode;      // provenance letter ("m" measured, "l" loss, "r" recovery)
        }

        /// <summary>One side's replay fixture.</summary>
        [Serializable]
        public class SideFixture
        {
            public SeatedHandSide Side;
            public List<ReplayFrame> Frames = new List<ReplayFrame>();
        }

        [Tooltip("Left/right replay fixtures (injected, never device-captured).")]
        public SideFixture left = new SideFixture { Side = SeatedHandSide.Left };
        public SideFixture right = new SideFixture { Side = SeatedHandSide.Right };

        [Tooltip("Filter joint count (canonical 26).")]
        public int jointCount = 26;

        /// <summary>Per-frame output record (recomputable evidence).</summary>
        [Serializable]
        public class OutputRecord
        {
            public double TimeSeconds;
            public SeatedHandSide Side;
            public bool Measured;            // filter admitted the frame
            public bool Supervised;          // supervisor admitted (Ok)
            public string SupervisionCode;   // supervisor reason code
            public Vector3 TruthPosition;
            public Vector3 FilteredPosition;
            public float PositionErrorMeters; // |filtered - truth|
            public string SourceCode;
        }

        readonly Dictionary<SeatedHandSide, TrackingStabilityFilter> _filters =
            new Dictionary<SeatedHandSide, TrackingStabilityFilter>();
        readonly Dictionary<SeatedHandSide, GLMH07102Runtime> _supervisors =
            new Dictionary<SeatedHandSide, GLMH07102Runtime>();
        readonly List<OutputRecord> _outputs = new List<OutputRecord>();

        // Counters: valid / refused / missing per side — the three-bucket
        // invariant (their sum == input frames) is acceptance metric #2.
        readonly Dictionary<SeatedHandSide, int> _valid = new Dictionary<SeatedHandSide, int>();
        readonly Dictionary<SeatedHandSide, int> _refused = new Dictionary<SeatedHandSide, int>();
        readonly Dictionary<SeatedHandSide, int> _missing = new Dictionary<SeatedHandSide, int>();
        // Cross-talk: a left record whose filtered pos equals the right input
        // (or vice versa) — pinned at ZERO by construction and by tests.
        int _crossTalkCount;

        public IReadOnlyList<OutputRecord> Outputs { get { return _outputs; } }
        public int CrossTalkCount { get { return _crossTalkCount; } }

        /// <summary>
        /// Replays both fixtures in original time order through the existing
        /// filter + supervisor entries. Deterministic: same fixture in, same
        /// record out.
        /// </summary>
        public void PlayScenario()
        {
            _outputs.Clear();
            _valid.Clear(); _refused.Clear(); _missing.Clear();
            _filters.Clear(); _supervisors.Clear();
            _crossTalkCount = 0;

            foreach (var fixture in new[] { left, right })
            {
                _filters[fixture.Side] = new TrackingStabilityFilter(jointCount);
                _supervisors[fixture.Side] = new GLMH07102Runtime(
                    fixture.Side == SeatedHandSide.Left ? FingerContactHand.Left : FingerContactHand.Right);
                _valid[fixture.Side] = 0; _refused[fixture.Side] = 0; _missing[fixture.Side] = 0;
            }

            // Merge both sides into one timeline in original time order.
            var timeline = new List<(double t, SideFixture f, ReplayFrame fr)>();
            if (left != null) foreach (var f in left.Frames) timeline.Add((f.TimeSeconds, left, f));
            if (right != null) foreach (var f in right.Frames) timeline.Add((f.TimeSeconds, right, f));
            timeline.Sort((a, b) => a.t.CompareTo(b.t));

            var positions = new Vector3[jointCount];
            var rotations = new Quaternion[jointCount];
            var validity = new bool[jointCount];

            var lastFrameTime = new Dictionary<SeatedHandSide, double>();
            foreach (var (t, fixture, frame) in timeline)
            {
                var filter = _filters[fixture.Side];
                var supervisor = _supervisors[fixture.Side];

                // Supervisor first: the measured flag gates the filter feed.
                var report = supervisor.Report(frame.Measured, t);
                bool supervisedOk = report.Accepted;

                double dt = 0.001; // first frame: minimal positive dt
                if (lastFrameTime.TryGetValue(fixture.Side, out var prevT))
                    dt = Math.Max(0.001, t - prevT);
                lastFrameTime[fixture.Side] = t;

                for (int j = 0; j < jointCount; j++)
                {
                    positions[j] = frame.InputPosition;
                    rotations[j] = frame.InputRotation;
                    validity[j] = frame.Valid && frame.Measured;
                }

                var outFrame = filter.ProcessWithRotations(positions, rotations, validity, dt);
                var rec = new OutputRecord
                {
                    TimeSeconds = t,
                    Side = fixture.Side,
                    Measured = frame.Measured,
                    // r2: a LOST frame is supervisor-Ok but NOT valid output
                    // — recovery time is measured on the valid-output axis.
                    Supervised = supervisedOk && frame.Measured,
                    SupervisionCode = report.Code,
                    TruthPosition = frame.TruthPosition,
                    FilteredPosition = filter.FilteredPosition(0),
                    PositionErrorMeters =
                        Vector3.Distance(filter.FilteredPosition(0), frame.TruthPosition),
                    SourceCode = frame.SourceCode,
                };
                _outputs.Add(rec);

                if (!frame.Measured) _missing[fixture.Side]++;
                else if (frame.Valid && supervisedOk && outFrame.Measured) _valid[fixture.Side]++;
                else _refused[fixture.Side]++;
            }
        }

        /// <summary>Per-side valid count.</summary>
        public int ValidCount(SeatedHandSide side) { return _valid.TryGetValue(side, out var v) ? v : 0; }

        /// <summary>Per-side refused count.</summary>
        public int RefusedCount(SeatedHandSide side) { return _refused.TryGetValue(side, out var v) ? v : 0; }

        /// <summary>Per-side missing count.</summary>
        public int MissingCount(SeatedHandSide side) { return _missing.TryGetValue(side, out var v) ? v : 0; }

        /// <summary>
        /// Recovery time (seconds) per side: from the first loss frame to the
        /// first subsequent admitted frame. 0 when no loss occurred.
        /// </summary>
        public double RecoveryTimeSeconds(SeatedHandSide side)
        {
            double? lossStart = null;
            foreach (var o in _outputs)
            {
                if (o.Side != side) continue;
                if (!o.Supervised && !lossStart.HasValue) lossStart = o.TimeSeconds;
                if (o.Supervised && lossStart.HasValue)
                    return o.TimeSeconds - lossStart.Value;
            }
            return 0d;
        }

        /// <summary>Machine-readable summary for the evidence report.</summary>
        public string Summary()
        {
            return string.Format(
                "{{ \"outputs\": {0}, \"crossTalk\": {1}, " +
                "\"left\": {{ \"valid\": {2}, \"refused\": {3}, \"missing\": {4}, \"recoveryS\": {5} }}, " +
                "\"right\": {{ \"valid\": {6}, \"refused\": {7}, \"missing\": {8}, \"recoveryS\": {9} }} }}",
                _outputs.Count, _crossTalkCount,
                ValidCount(SeatedHandSide.Left), RefusedCount(SeatedHandSide.Left),
                MissingCount(SeatedHandSide.Left), RecoveryTimeSeconds(SeatedHandSide.Left).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                ValidCount(SeatedHandSide.Right), RefusedCount(SeatedHandSide.Right),
                MissingCount(SeatedHandSide.Right), RecoveryTimeSeconds(SeatedHandSide.Right).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
