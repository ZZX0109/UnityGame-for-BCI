// Rehab glove module: the scene driver. Wires source -> smoother ->
// calibration -> channel mapping, displays connection state, and feeds
// the mapped channels into the accepted HandRigDriver SetControls
// path so the virtual hand mirrors the real one in first person. One
// HandRigDriver per hand (assign left, right, or both); a null driver
// simply means that hand is not visualised. The accepted driver
// rejects NaN/out-of-range frames by contract, so this class clamps
// nothing silently — the mapped channels are already normalized 0..1
// by construction.
//
// r2 additions: Tick(timeS) makes the whole update path drivable from
// EditMode tests; a read-out API (TryGetBends / GetLastProvenance /
// DataSource) feeds the HUD; opt-in CSV recording keeps the raw source
// frame next to the pipeline's ESTIMATED output; and mirror mode lets
// the healthy hand drive the affected hand (ESTIMATED lane, see
// GloveMirror). The simulated source is created lazily so tests and
// early access never depend on Awake timing.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(10)]
    public sealed class GloveRehabRuntime : MonoBehaviour
    {
        [Tooltip("Virtual hand visualised from the LEFT glove hand.")]
        public HandRigDriver leftDriver;
        [Tooltip("Virtual hand visualised from the RIGHT glove hand.")]
        public HandRigDriver rightDriver;

        [Header("Simulated device (PRESET lane)")]
        [Tooltip("Editor-only handle; the runtime source is created on demand.")]
        public SimulatedGloveSource.Mode initialMode =
            SimulatedGloveSource.Mode.Continuous;

        [Header("Mirror mode (r2)")]
        [Tooltip("The healthy hand drives the other hand (ESTIMATED lane).")]
        public bool mirrorEnabled;
        [Tooltip("The side the player moves voluntarily.")]
        public SeatedHandSide mirrorHealthyHand = SeatedHandSide.Right;
        [Tooltip("ROM scaling applied on the mirrored side (1 = same span).")]
        [Range(0.5f, 1.5f)] public float mirrorGain = 1f;

        [Header("Experiment recording (r2)")]
        [Tooltip("Record the raw source frame and the pipeline frame of " +
                 "each connected hand every tick (lane-tagged CSV).")]
        public bool recordFrames;

        [Header("Kinematic constraints (r3)")]
        [Tooltip("Max bend change per second per finger; 0 disables " +
                 "rate limiting.")]
        [Range(0f, 4f)] public float rateLimitPerSec;

        [Range(0.05f, 1f)] public float smoothingAlpha = 0.35f;

        GloveSmoother _smoother = new GloveSmoother(0.35f);
        GloveCalibration _calibration = new GloveCalibration();
        IGloveDataSource _source;
        public readonly GloveFrame[] Raw = new GloveFrame[2], Processed = new GloveFrame[2];
        public readonly SampleStatus[] Status = new SampleStatus[2];
        public readonly FitProfile[] Fit = new FitProfile[2];
        public bool personalized;
        public Exercise presentation = Exercise.Finger;
        readonly float[] bounded = new float[5];
        public double maxAge = .3;
        public void Bind(IGloveDataSource source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _smoother = new GloveSmoother(smoothingAlpha);
            _limiter = null;
            _calibration = new GloveCalibration();
            for (int i = 0; i < 2; i++)
            {
                Raw[i] = Processed[i] = null; _hasFrame[i] = false; Status[i] = SampleStatus.Missing;
                Fit[i] = null;
            }
        }
        public void Display(GloveFrame frame)
        {
            int i = frame.Hand == SeatedHandSide.Right ? 1 : 0;
            StoreFrame(i, frame);
            _hasFrame[i] = true;
            PoseChannels(frame);
        }
        internal void PoseChannels(GloveFrame frame)
        {
            int i = frame.Hand == SeatedHandSide.Right ? 1 : 0;
            if (personalized)
            {
                // Only constrain visual joint travel. Observations remain unchanged for scoring.
                for (int j = 0; j < 5; j++)
                {
                    float limit = presentation switch
                    {
                        Exercise.Ball => j == 0 ? .91f : j == 1 ? 1 : .76f,
                        Exercise.Opposition => j == 0 ? .57f : j == 1 ? .645f : 1,
                        Exercise.Cup => j == 0 ? .68f : j == 1 ? .958f : .699f,
                        _ => 1
                    };
                    bounded[j] = Mathf.Min(limit, FitProfile.Response(frame.Bend[j], Fit[i]?.middle[j] ?? .5f) * (presentation == Exercise.Cup ? 1.52f : 1));
                }
                FitProfile.Map(bounded, _channels[i], null);
            }
            else Array.Copy(GloveToChannels.Map(frame), _channels[i], 20);
            var rig = i == 1 ? rightDriver : leftDriver;
            if (rig != null) rig.SetControls(_channels[i]);
        }
        readonly GloveLatencyMonitor[] _latency =
        {
            new GloveLatencyMonitor(), new GloveLatencyMonitor(),
        };
        GloveKinematicLimiter _limiter;
        readonly float[][] _channels =
        {
            new float[GloveToChannels.ChannelCount],
            new float[GloveToChannels.ChannelCount],
        };
        readonly float[][] _bends =
        {
            new float[GloveFingers.Count],
            new float[GloveFingers.Count],
        };
        readonly GloveProvenance[] _lane =
        {
            GloveProvenance.Preset, GloveProvenance.Preset,
        };
        readonly bool[] _lastConnected = { true, true };
        readonly bool[] _hasFrame = { false, false };
        public float[] Channels(int side) => _channels[side];

        public bool IsCalibrated => _calibration.IsCalibrated;
        public bool LeftConnected { get; private set; }
        public bool RightConnected { get; private set; }
        public bool MirrorEnabled => mirrorEnabled;
        public SeatedHandSide MirrorHealthyHand => mirrorHealthyHand;
        public GloveCsvRecorder Recorder { get; } = new GloveCsvRecorder();
        public IGloveDataSource DataSource => EnsureSource();

        void Awake() => EnsureSource();

        void Update() => Tick(Time.timeAsDouble);

        /// <summary>One pipeline step. Update() delegates here; EditMode
        /// tests call this directly with a synthetic clock.</summary>
        public void Tick(double timeS)
        {
            PollHand(SeatedHandSide.Left, leftDriver, timeS);
            PollHand(SeatedHandSide.Right, rightDriver, timeS);
            if (mirrorEnabled) ApplyMirror(timeS);
        }

        IGloveDataSource EnsureSource() =>
            _source ??= new SimulatedGloveSource(initialMode);

        void PollHand(SeatedHandSide hand, HandRigDriver driver,
            double timeS)
        {
            var connected = EnsureSource().TryReadFrame(hand, timeS,
                out var raw);
            var idx = hand == SeatedHandSide.Left ? 0 : 1;
            var status = SampleGate.Check(connected, raw, Raw[idx], hand, timeS, maxAge, EnsureSource().IsConnected);
            if (status == SampleStatus.Fresh && raw.Provenance != _source.Provenance) status = SampleStatus.Invalid;
            Status[idx] = status;
            _lastConnected[idx] = status == SampleStatus.Fresh || status == SampleStatus.Missing;
            LeftConnected = _lastConnected[0]; RightConnected = _lastConnected[1];
            _hasFrame[idx] = false;
            Processed[idx] = null;
            if (status != SampleStatus.Fresh)
            {
                if (status == SampleStatus.Disconnected) Raw[idx] = null;
                if (status != SampleStatus.Missing) { _smoother.Clear(idx); _limiter?.Reset(idx); }
                return;
            }
            // A fresh sample may itself follow a long gap (e.g. app suspended).
            if (Raw[idx] != null && raw.TimeS - Raw[idx].TimeS > maxAge)
            {
                _smoother.Clear(idx);
                _limiter?.Reset(idx);
            }
            raw = raw.Clone();
            raw.Origin = raw.Provenance;
            Raw[idx] = raw;
            _latency[idx].Observe(raw.TimeS, timeS);
            if (recordFrames) Recorder.Record(raw);

            var frame = _smoother.Filter(raw, personalized);
            for (var f = 0; f < GloveFingers.Count; f++)
                frame.Bend[f] = Fit[idx] != null ? Fit[idx].Normalize(f, frame.Bend[f]) : _calibration.Normalize(hand, f,
                    frame.Bend[f]);
            if (rateLimitPerSec > 0f)
            {
                if (_limiter == null ||
                    _limiter.RatePerSec != rateLimitPerSec)
                    _limiter = new GloveKinematicLimiter(rateLimitPerSec);
                frame = _limiter.Apply(frame);
            }
            Processed[idx] = frame;
            if (recordFrames) Recorder.Record(frame);
            if (!mirrorEnabled || mirrorHealthyHand == hand) Display(frame);
        }

        void StoreFrame(int idx, GloveFrame frame)
        {
            for (var f = 0; f < GloveFingers.Count; f++)
                _bends[idx][f] = frame.Bend[f];
            _lane[idx] = frame.Provenance;
        }

        void ApplyMirror(double timeS)
        {
            var hIdx = mirrorHealthyHand == SeatedHandSide.Left ? 0 : 1;
            if (!_hasFrame[hIdx]) return; // nothing healthy-side yet
            var affected = GloveMirror.Other(mirrorHealthyHand);
            var aIdx = hIdx == 0 ? 1 : 0;

            var mirrored = GloveMirror.Mirror(Processed[hIdx], affected,
                mirrorGain);
            mirrored.Mirror = true;
            if (recordFrames) Recorder.Record(mirrored);
            Display(mirrored);
        }

        /// <summary>The pipeline's five bends of the last frame for one
        /// hand (post-filter, post-calibration; the mirrored frame on
        /// the affected side while mirror mode runs). A defensive copy:
        /// the HUD calls this per repaint.</summary>
        public bool TryGetBends(SeatedHandSide hand, out float[] bends)
        {
            var idx = hand == SeatedHandSide.Left ? 0 : 1;
            if (!_hasFrame[idx])
            {
                bends = null;
                return false;
            }
            bends = (float[])_bends[idx].Clone();
            return true;
        }

        /// <summary>The lane of the data TryGetBends returns.</summary>
        public GloveProvenance GetLastProvenance(SeatedHandSide hand) =>
            _lane[hand == SeatedHandSide.Left ? 0 : 1];

        /// <summary>Rolling source->consumer latency stats for one hand
        /// (time-sync analysis primitive; ~0 on the simulated source,
        /// meaningful once a real adapter stamps device-clock frames).</summary>
        public GloveLatencyStats LatencyStats(SeatedHandSide hand) =>
            _latency[hand == SeatedHandSide.Left ? 0 : 1].Stats();

        /// <summary>Calibration capture: observe the live raw frame of
        /// one hand into the personal ROM envelope (call repeatedly
        /// while the player sweeps their range).</summary>
        public bool CalibrateNow(SeatedHandSide hand)
        {
            if (!EnsureSource().TryReadFrame(hand, Time.timeAsDouble,
                    out var raw)) return false;
            _calibration.Observe(raw);
            return true;
        }

        public void SetSmoothing(float alpha)
        {
            smoothingAlpha = Mathf.Clamp(alpha, 0.05f, 1f);
            _smoother = new GloveSmoother(smoothingAlpha);
        }

        public void SetMode(SimulatedGloveSource.Mode mode) =>
            (EnsureSource() as SimulatedGloveSource)?.SetMode(mode);
    }
}
