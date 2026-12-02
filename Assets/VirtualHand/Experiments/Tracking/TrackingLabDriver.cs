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
            public Vector3 RawInput;       // r6: the ACTUAL filter feed (post cross-fault)
            public Vector3 InputPosition;  // raw input into the filter
            public Quaternion InputRotation;
            public bool Valid;             // per-frame validity
            public string SourceCode;      // provenance letter ("m" measured, "l" loss, "r" recovery)
            /// <summary>r4: explicit arrival order — a STALE old-segment
            /// replay arrives LAST but carries a REGRESSED clock, which the
            /// supervisor must refuse.</summary>
            public double SortKey = -1;   // negative: fall back to TimeSeconds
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

        [Tooltip("r3 fault contrast: crosses the FEEDS at the stream junction (each side's filter receives the other side's input) so the detector must count NON-ZERO cross-talk.")]
        public bool injectSideSwapFault = false;

        [Tooltip("r3 scene entry: build the standard fixtures and replay on Start (the committed TrackingLab.unity sets this true).")]
        public bool autoBuildAndPlay = false;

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
            public Vector3 RawInput;       // r6: the ACTUAL filter feed (post cross-fault)
            public Vector3 FilteredPosition;
            public float PositionErrorMeters; // |filtered - truth|
            public string SourceCode;
            // r3 denominators and provenance (recomputable per frame):
            public long PlayEpoch;           // replay identity (1..N per PlayScenario)
            public int SideFrameIndex;       // 1-based ordinal within this side
            public int SideInputTotal;       // denominator: total frames of this side
            public bool CrossTalk;           // detector fired on this record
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
        // r3: the cross-talk detector — a PERSISTENT streak of filtered
        // samples closer (by a 1 cm margin) to the OTHER side's input than
        // to this side's own input is the numeric signature of a crossed
        // feed. A genuine hand CROSSING transits the ambiguous zone for a
        // couple of frames only; the streak requirement keeps that at zero.
        const float CrossTalkMarginMeters = 0.01f;
        const int CrossTalkStreakFrames = 8;
        int _crossTalkCount;
        readonly Dictionary<SeatedHandSide, int> _sideOrdinal =
            new Dictionary<SeatedHandSide, int>();
        readonly Dictionary<SeatedHandSide, ReplayFrame> _latestOtherFrame =
            new Dictionary<SeatedHandSide, ReplayFrame>();
        readonly Dictionary<SeatedHandSide, int> _streak =
            new Dictionary<SeatedHandSide, int>();
        readonly Dictionary<SeatedHandSide, ulong> _firstRecoverySeq =
            new Dictionary<SeatedHandSide, ulong>();
        readonly HashSet<SeatedHandSide> _sawLoss = new HashSet<SeatedHandSide>();
        long _playEpoch;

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
            _sideOrdinal.Clear(); _latestOtherFrame.Clear();
            _streak.Clear(); _firstRecoverySeq.Clear(); _sawLoss.Clear();
            // r5 (hb-20261202-2020): the SCENE auto-play must exercise the
            // accepted INDEPENDENT loss contrast (left loses 12, right
            // streams 0 missing, then one stale refusal) — the both-sides
            // standard fixture was the r2 draft, not the reviewed scenario.
            if (autoBuildAndPlay) BuildIndependentLossFixtures();
            _playEpoch++;

            foreach (var fixture in new[] { left, right })
            {
                _filters[fixture.Side] = new TrackingStabilityFilter(jointCount);
                _supervisors[fixture.Side] = new GLMH07102Runtime(
                    fixture.Side == SeatedHandSide.Left ? FingerContactHand.Left : FingerContactHand.Right);
                _valid[fixture.Side] = 0; _refused[fixture.Side] = 0; _missing[fixture.Side] = 0;
            }

            // Merge both sides into one timeline in original time order.
            var timeline = new List<(double t, SideFixture f, ReplayFrame fr)>();
            if (left != null) foreach (var f in left.Frames) timeline.Add(
                (f.SortKey < 0 ? f.TimeSeconds : f.SortKey, left, f));
            if (right != null) foreach (var f in right.Frames) timeline.Add(
                (f.SortKey < 0 ? f.TimeSeconds : f.SortKey, right, f));
            timeline.Sort((a, b) => a.t.CompareTo(b.t));

            var positions = new Vector3[jointCount];
            var rotations = new Quaternion[jointCount];
            var validity = new bool[jointCount];

            var lastFrameTime = new Dictionary<SeatedHandSide, double>();
            foreach (var (t, fixture, frame) in timeline)
            {
                var filter = _filters[fixture.Side];
                var supervisor = _supervisors[fixture.Side];
                _sideOrdinal.TryGetValue(fixture.Side, out var ordinal);
                ordinal++;
                _sideOrdinal[fixture.Side] = ordinal;

                // Supervisor first: the measured flag gates the filter feed.
                // r4: the supervisor clock is the FRAME clock (TimeSeconds),
                // never the arrival-order key — a stale replay arrives last
                // with a regressed clock and must be refused as stale.
                var report = supervisor.Report(frame.Measured, frame.TimeSeconds);
                bool supervisedOk = report.Accepted;

                // r5 (hb-20261202-2020): a REFUSED frame is not filter
                // input — it reaches neither ProcessWithRotations nor the
                // lastFrameTime ledger, so the next ACCEPTED frame keeps a
                // causal dt against the last frame the filter actually saw.
                double dt = 0.001; // first frame: minimal positive dt
                if (lastFrameTime.TryGetValue(fixture.Side, out var prevT))
                    dt = Math.Max(0.001, t - prevT);

                // r3 fault contrast: crossed FEED — this side's filter
                // receives the OTHER side's latest input (the cross-side
                // fault class the detector must catch).
                var feedPos = frame.InputPosition;
                if (injectSideSwapFault && frame.Measured &&
                    _latestOtherFrame.TryGetValue(fixture.Side, out var otherFeed))
                {
                    feedPos = otherFeed.InputPosition;
                }

                for (int j = 0; j < jointCount; j++)
                {
                    positions[j] = feedPos;
                    rotations[j] = frame.InputRotation;
                    validity[j] = frame.Valid && frame.Measured;
                }

                TrackingStabilityFilter.FrameOut outFrame = null;
                if (supervisedOk)
                {
                    lastFrameTime[fixture.Side] = t;
                    outFrame = filter.ProcessWithRotations(positions, rotations, validity, dt);
                }
                else
                {
                    // Typed refusal: the filter state is UNTOUCHED. The
                    // output record still carries the refusal code.
                    outFrame = null;
                }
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
                    RawInput = feedPos,
                    FilteredPosition = filter.FilteredPosition(0),
                    PositionErrorMeters =
                        Vector3.Distance(filter.FilteredPosition(0), frame.TruthPosition),
                    SourceCode = frame.SourceCode,
                    PlayEpoch = _playEpoch,
                    SideFrameIndex = ordinal,
                    SideInputTotal = fixture.Frames.Count,
                };
                // r3 cross-talk DETECTOR (see field docs): margin + streak.
                int streak = 0;
                _streak.TryGetValue(fixture.Side, out streak);
                if (frame.Measured && _latestOtherFrame.TryGetValue(fixture.Side, out var otherF) &&
                    Vector3.Distance(rec.FilteredPosition, otherF.InputPosition) + CrossTalkMarginMeters
                        < Vector3.Distance(rec.FilteredPosition, frame.InputPosition))
                {
                    streak++;
                    _streak[fixture.Side] = streak;
                    if (streak >= CrossTalkStreakFrames)
                    {
                        rec.CrossTalk = true;
                        _crossTalkCount++;
                    }
                }
                else if (frame.Measured)
                {
                    _streak[fixture.Side] = 0;
                }
                if (frame.Measured)
                {
                    var other = fixture.Side == SeatedHandSide.Left
                        ? SeatedHandSide.Right : SeatedHandSide.Left;
                    _latestOtherFrame[other] = frame;
                }
                // r3 recovery evidence: first admitted frame after a loss.
                if (rec.Supervised && !_firstRecoverySeq.ContainsKey(fixture.Side) &&
                    _sawLoss.Contains(fixture.Side))
                {
                    _firstRecoverySeq[fixture.Side] = (ulong)ordinal;
                }
                if (!rec.Supervised) _sawLoss.Add(fixture.Side);
                _outputs.Add(rec);

                if (!frame.Measured) _missing[fixture.Side]++;
                else if (frame.Valid && supervisedOk &&
                         outFrame != null && outFrame.Measured) _valid[fixture.Side]++;
                else _refused[fixture.Side]++;
            }
        }

        /// <summary>
        /// r3: the 1-based side ordinal of the FIRST admitted output after
        /// a loss (0 when no loss occurred) — recovery evidence tied to the
        /// exported frame ledger, not just to a seconds figure.
        /// </summary>
        public ulong FirstRecoveryOutputSequence(SeatedHandSide side)
        {
            return _firstRecoverySeq.TryGetValue(side, out var v) ? v : 0UL;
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

        /// <summary>
        /// r3: exports the per-frame ledger as JSON (seconds clock, metre
        /// lengths) with the denominators and recovery evidence inline, so
        /// the numbers are RECOMPUTABLE from the file alone. Returns the
        /// frame count written.
        /// </summary>
        public int ExportTrace(string path)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("{ \"task\": \"GLM-H07-103\", \"playEpoch\": "
                + _playEpoch.ToString(inv));
            sb.Append(", \"units\": { \"time\": \"s\", \"length\": \"m\" }");
            sb.Append(", \"crossTalkCount\": " + _crossTalkCount.ToString(inv));
            sb.Append(", \"denominators\": { ");
            AppendSideDenominator(sb, SeatedHandSide.Left);
            sb.Append(", ");
            AppendSideDenominator(sb, SeatedHandSide.Right);
            sb.Append(" }");
            sb.Append(", \"recovery\": { ");
            AppendSideRecovery(sb, SeatedHandSide.Left);
            sb.Append(", ");
            AppendSideRecovery(sb, SeatedHandSide.Right);
            sb.Append(" }");
            sb.Append(", \"frames\": [");
            for (int i = 0; i < _outputs.Count; i++)
            {
                var o = _outputs[i];
                if (i > 0) sb.Append(", ");
                sb.Append("{ \"side\": \"");
                sb.Append(o.Side == SeatedHandSide.Left ? "left" : "right");
                sb.Append("\", \"seq\": "); sb.Append(o.SideFrameIndex.ToString(inv));
                sb.Append(", \"epoch\": "); sb.Append(o.PlayEpoch.ToString(inv));
                sb.Append(", \"t\": ");
                sb.Append(o.TimeSeconds.ToString("R", inv));
                sb.Append(", \"measured\": "); sb.Append(o.Measured ? "true" : "false");
                sb.Append(", \"supervised\": "); sb.Append(o.Supervised ? "true" : "false");
                sb.Append(", \"code\": \""); sb.Append(o.SupervisionCode ?? "");
                sb.Append("\", \"truth\": [");
                sb.Append(o.TruthPosition.x.ToString("R", inv)); sb.Append(',');
                sb.Append(o.TruthPosition.y.ToString("R", inv)); sb.Append(',');
                sb.Append(o.TruthPosition.z.ToString("R", inv)); sb.Append(']');
                sb.Append(", \"raw\": [");
                sb.Append(o.RawInput.x.ToString("R", inv)); sb.Append(',');
                sb.Append(o.RawInput.y.ToString("R", inv)); sb.Append(',');
                sb.Append(o.RawInput.z.ToString("R", inv)); sb.Append(']');
                sb.Append(", \"filtered\": [");
                sb.Append(o.FilteredPosition.x.ToString("R", inv)); sb.Append(',');
                sb.Append(o.FilteredPosition.y.ToString("R", inv)); sb.Append(',');
                sb.Append(o.FilteredPosition.z.ToString("R", inv)); sb.Append(']');
                sb.Append(", \"errM\": ");
                sb.Append(o.PositionErrorMeters.ToString("R", inv));
                sb.Append(", \"source\": \""); sb.Append(o.SourceCode ?? "");
                sb.Append("\", \"crossTalk\": "); sb.Append(o.CrossTalk ? "true" : "false");
                sb.Append(" }");
            }
            sb.Append("] }");
            System.IO.File.WriteAllText(path, sb.ToString());
            return _outputs.Count;
        }

        void AppendSideDenominator(System.Text.StringBuilder sb, SeatedHandSide side)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.Append("\"");
            sb.Append(side == SeatedHandSide.Left ? "left" : "right");
            sb.Append("\": { \"inputFrames\": ");
            sb.Append((side == SeatedHandSide.Left ? left : right).Frames.Count.ToString(inv));
            sb.Append(", \"valid\": ");  sb.Append(ValidCount(side).ToString(inv));
            sb.Append(", \"refused\": "); sb.Append(RefusedCount(side).ToString(inv));
            sb.Append(", \"missing\": "); sb.Append(MissingCount(side).ToString(inv));
            sb.Append(" }");
        }

        void AppendSideRecovery(System.Text.StringBuilder sb, SeatedHandSide side)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.Append("\"");
            sb.Append(side == SeatedHandSide.Left ? "left" : "right");
            sb.Append("\": { \"seconds\": ");
            sb.Append(RecoveryTimeSeconds(side).ToString("R", inv));
            sb.Append(", \"firstOutputSequence\": ");
            sb.Append(FirstRecoveryOutputSequence(side).ToString(inv));
            sb.Append(" }");
        }

        /// <summary>
        /// r4 (hb-20261202-1914): INDEPENDENT per-side loss contrast. LEFT
        /// loses tracking for the gap window while RIGHT streams
        /// continuously valid frames; LEFT recovers and a STALE old-epoch
        /// frame is then offered (admission-gate refusal). Recomputable:
        /// left.missing == gap width, right.missing == 0, right.valid
        /// spans the whole window.
        /// </summary>
        public void BuildIndependentLossFixtures()
        {
            if (left == null) left = new SideFixture { Side = SeatedHandSide.Left };
            if (right == null) right = new SideFixture { Side = SeatedHandSide.Right };
            left.Frames.Clear(); right.Frames.Clear();

            double t = 0.0;
            const double dt = 0.0166;

            // Baseline: both valid (60 frames).
            for (int i = 0; i < 60; i++)
            {
                AddPair(t, new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), true, "m");
                t += dt;
            }

            // Independent loss: LEFT not-measured for 12 frames; RIGHT keeps
            // streaming valid frames (different anchor, real content).
            for (int i = 0; i < 12; i++)
            {
                left.Frames.Add(new ReplayFrame
                {
                    TimeSeconds = t, Measured = false, TruthPosition = Vector3.zero,
                    InputPosition = Vector3.zero, InputRotation = Quaternion.identity,
                    Valid = false, SourceCode = "l",
                });
                right.Frames.Add(new ReplayFrame
                {
                    TimeSeconds = t, Measured = true, TruthPosition = new Vector3(-0.3f, 1.0f, 0.4f),
                    InputPosition = new Vector3(-0.3f, 1.0f, 0.4f), InputRotation = Quaternion.identity,
                    Valid = true, SourceCode = "m",
                });
                t += dt;
            }

            // LEFT recovers (source "r"); RIGHT continues (18 more frames).
            for (int i = 0; i < 18; i++)
            {
                left.Frames.Add(new ReplayFrame
                {
                    TimeSeconds = t, Measured = true, TruthPosition = new Vector3(0.1f, 1.0f, 0.2f),
                    InputPosition = new Vector3(0.1f, 1.0f, 0.2f), InputRotation = Quaternion.identity,
                    Valid = true, SourceCode = "r",
                });
                right.Frames.Add(new ReplayFrame
                {
                    TimeSeconds = t, Measured = true, TruthPosition = new Vector3(-0.3f, 1.0f, 0.4f),
                    InputPosition = new Vector3(-0.3f, 1.0f, 0.4f), InputRotation = Quaternion.identity,
                    Valid = true, SourceCode = "m",
                });
                t += dt;
            }

            // Stale old-segment replay: a frame carrying the OLD sequence
            // (from the loss window) is offered AFTER recovery — the
            // admission gate must refuse it without touching the machines.
            // The stale old-segment replay ARRIVES LAST but carries a
            // timestamp from the GAP WINDOW (clock regression) — the
            // supervisor must refuse it as STALE_TIMESTAMP.
            left.Frames.Add(new ReplayFrame
            {
                TimeSeconds = t - 12 * dt, SortKey = t + dt,
                Measured = true, TruthPosition = Vector3.zero,
                InputPosition = Vector3.zero, InputRotation = Quaternion.identity,
                Valid = true, SourceCode = "s", // stale replay marker
            });
            right.Frames.Add(new ReplayFrame
            {
                TimeSeconds = t, Measured = true, TruthPosition = new Vector3(-0.3f, 1.0f, 0.4f),
                InputPosition = new Vector3(-0.3f, 1.0f, 0.4f), InputRotation = Quaternion.identity,
                Valid = true, SourceCode = "m",
            });

            // r6 (hb-20261202-2219): the SAME replayable path now also
            // carries the LONG coverage roster — a 3000-frame measured
            //名单, a CROSS-SIDE (side-swap fault) burst and a HIGH-SPEED
            // REVERSAL sequence — all deterministic, all exported.
            const int longRosterFrames = 3000;
            float phase = 0f;
            for (int i = 0; i < longRosterFrames; i++)
            {
                bool crossBurst = i >= 100 && i < 112;      // 12-frame cross burst
                bool reversal = i >= 200 && i < 204;        // high-speed reversal
                float x = 0.1f + 0.002f * ((i % 50) - 25);  // slow sweep
                if (reversal)
                    x = (i % 2 == 0) ? 0.5f : -0.5f;        // fast alternation
                var pos = new Vector3(x, 1.0f, 0.2f);
                left.Frames.Add(new ReplayFrame
                {
                    TimeSeconds = t, Measured = true, TruthPosition = pos,
                    InputPosition = crossBurst ? new Vector3(-x, 1.0f, 0.2f) : pos,
                    InputRotation = Quaternion.identity,
                    Valid = true,
                    SourceCode = crossBurst ? "x" : (reversal ? "v" : "m"),
                });
                right.Frames.Add(new ReplayFrame
                {
                    TimeSeconds = t, Measured = true, TruthPosition = new Vector3(-0.3f, 1.0f, 0.4f),
                    InputPosition = new Vector3(-0.3f, 1.0f, 0.4f), InputRotation = Quaternion.identity,
                    Valid = true, SourceCode = "m",
                });
                t += dt;
                phase += (float)dt;
            }
        }

        /// <summary>
        /// r3: the standard fixtures, available at RUNTIME so the committed
        /// TrackingLab.unity is a real executable scene entry: baseline
        /// hold, crossover occlusion, high-speed switch, clock gap,
        /// recovery, then a >=3000-frame-per-side long replay. Deterministic.
        /// </summary>
        public void BuildStandardFixtures()
        {
            if (left == null) left = new SideFixture { Side = SeatedHandSide.Left };
            if (right == null) right = new SideFixture { Side = SeatedHandSide.Right };
            left.Frames.Clear(); right.Frames.Clear();

            double t = 0.0;
            const double dt = 0.0166;
            const int longFrames = 3000;

            // Phase 1 (0..1s): baseline hold at distinct anchors.
            for (int i = 0; i < 60; i++)
            {
                AddPair(t, new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), true, "m");
                t += dt;
            }
            // Phase 2 (1..1.5s): crossover — the two hands swap positions
            // (crossing occlusion); both remain measured.
            for (int i = 0; i < 30; i++)
            {
                float k = i / 30f;
                var l = Vector3.Lerp(new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), k);
                var r = Vector3.Lerp(new Vector3(-0.1f, 1.0f, 0.2f), new Vector3(0.1f, 1.0f, 0.2f), k);
                AddPair(t, l, r, true, "m");
                t += dt;
            }
            // Phase 3 (1.5..2s): high-speed back-and-forth switch (left only).
            for (int i = 0; i < 30; i++)
            {
                var jitter = new Vector3(0.1f + 0.02f * (i % 2), 1.0f, 0.2f);
                AddPair(t, jitter, new Vector3(-0.1f, 1.0f, 0.2f), true, "m");
                t += dt;
            }
            // Phase 4 (2..2.2s): clock gap — missing frames (not measured).
            for (int i = 0; i < 12; i++)
            {
                AddPair(t, Vector3.zero, Vector3.zero, false, "l");
                t += dt;
            }
            // Phase 5 (2.2..2.5s): recovery back to the anchors.
            for (int i = 0; i < 18; i++)
            {
                AddPair(t, new Vector3(0.1f, 1.0f, 0.2f), new Vector3(-0.1f, 1.0f, 0.2f), true, "r");
                t += dt;
            }
            // Phase 6 (2.5s..): long replay sweep, >= 3000 frames per side.
            for (int i = 0; i < longFrames; i++)
            {
                float x = 0.1f + 0.4f * (i / (float)longFrames);
                AddPair(t, new Vector3(x, 1.0f, 0.2f), new Vector3(-x, 1.0f, 0.2f), true, "m");
                t += dt;
            }
        }

        void AddPair(double t, Vector3 leftPos, Vector3 rightPos, bool measured, string source)
        {
            left.Frames.Add(new ReplayFrame
            {
                TimeSeconds = t, Measured = measured, TruthPosition = leftPos,
                InputPosition = leftPos, InputRotation = Quaternion.identity,
                Valid = measured, SourceCode = source,
            });
            right.Frames.Add(new ReplayFrame
            {
                TimeSeconds = t, Measured = measured, TruthPosition = rightPos,
                InputPosition = rightPos, InputRotation = Quaternion.identity,
                Valid = measured, SourceCode = source,
            });
        }

        /// <summary>r3 scene entry: the committed TrackingLab.unity carries
        /// autoBuildAndPlay=true, so opening the scene and pressing Play
        /// replays the standard scenario and prints the summary.</summary>
        private void Start()
        {
            if (autoBuildAndPlay)
            {
                PlayScenario();
                Debug.Log("[TrackingLabDriver] " + Summary());
            }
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
