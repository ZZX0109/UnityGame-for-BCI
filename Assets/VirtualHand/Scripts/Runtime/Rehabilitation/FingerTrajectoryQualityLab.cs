// GLM-H17-133: single-finger trajectory quality. After an explicit user
// start, the lab samples ONE selected actual Elena driven joint (accepted
// HandJointLab readback, not a command echo) at monotonic software
// timestamps on every active frame, and scores the shape of the time
// series: displacement, peak overshoot beyond the user target band, sign
// reversals after a stated noise tolerance, movement duration and a
// discrete smoothness proxy. Raw samples and parameters travel with the
// trace. All values are virtual software output — never a patient
// measurement or device input.
using System;
using System.Globalization;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerTrajectoryQualityLab : MonoBehaviour
    {
        public const int MaxSamples = 4096;
        public const float DefaultReversalToleranceDeg = 2f;

        [SerializeField] HandJointLab jointLab;
        [SerializeField] public float reversalToleranceDeg = DefaultReversalToleranceDeg;

        /// <summary>Minimum movement duration for a scored window. A
        /// sub-frame window cannot support a stable metric (r3 review:
        /// duration 0.00 s, huge smoothness) — it is a typed refusal.</summary>
        public const int MinimumSamples = 3;

        /// <summary>Minimum wall-clock window length for a scored
        /// movement (r4 review: the jerk denominator needs physical
        /// time). 0.005 s excludes the degenerate all-in-one-frame
        /// window while staying reachable at any frame pacing.</summary>
        public const float MinimumDurationSeconds = 0.005f;

        /// <summary>r6: the fixed realtime step of the automatic sampler
        /// (seconds). Decoupled from the frame count entirely - batchmode
        /// frames are not wall-clock paced, but Time.unscaledDeltaTime
        /// accumulates to real seconds, so a window opened for 2 s spans
        /// 2 s of physical time at ANY frame pacing.</summary>
        public const float SamplerStepSeconds = 0.05f;

        /// <summary>r8 (review v19): upper bound on the reported
        /// smoothness, in the RMS(jerk)·T³/|displacement| convention.
        /// The score is DIMENSIONLESS: RMS jerk is deg/s³, times T³
        /// gives deg, divided by the displacement in deg cancels the
        /// angle — a pure shape cost. A measured clean rig ramp scores
        /// O(10^4) here (the r6 bound of 1000 was calibrated for the
        /// old displacement-SQUARED denominator, whose values are
        /// O(disp) smaller); a cost above the bound is reported
        /// UNAVAILABLE rather than an astronomical number.</summary>
        public const float SmoothnessUnbounded = 100000f;

        float _tickerAccumulator;

        /// <summary>Wiring point for the builder and tests: the accepted
        /// HandJointLab whose ReadDrivenJoint is the actual bone read.</summary>
        public HandJointLab JointLab
        {
            get => jointLab;
            set => jointLab = value;
        }

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>One raw sample: monotonic software time and the actual
        /// joint angle in degrees (signed delta from the trial start).</summary>
        public struct Sample
        {
            public double TimeSeconds;
            public float AngleDeg;
        }

        readonly List<Sample> _samples = new List<Sample>();
        double _startTime;
        bool _armed;
        HandSide _side;
        int _channel;
        float _startAngle;
        float _targetDeg;
        float _targetBandDeg;

        // ---- read-only trial state -------------------------------------
        public bool IsArmed => _armed;
        public HandSide ActiveSide => _side;
        public int Channel => _channel;
        public float TargetDeg => _targetDeg;
        public float TargetBandDeg => _targetBandDeg;
        public IReadOnlyList<Sample> Samples => _samples;

        public bool Scored { get; private set; }
        public float StartAngleDeg { get; private set; }
        public float EndAngleDeg { get; private set; }
        public float DisplacementDeg { get; private set; }
        public float PeakOvershootDeg { get; private set; }
        public int ReversalCount { get; private set; }
        public float DurationSeconds { get; private set; }
        public float SmoothnessProxy { get; private set; }

        /// <summary>(Spec function: SelectSideAndJoint.) Arms the lab on
        /// one side + sparse flexion channel. Typed refusals: invalid side,
        /// channel range, unwired lab, unbound lab.</summary>
        public bool SelectSideAndJoint(HandSide side, int channel)
        {
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side";
                return false;
            }
            if (channel < 0 || channel >= HandJointLab.FlexionChannelCount)
            {
                LastRefusal = "invalid-channel-" + channel;
                return false;
            }
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }
            if (!jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            _side = side;
            _channel = channel;
            _armed = true;
            _samples.Clear();
            Scored = false;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: BeginTrial.) Records the explicit user
        /// start: the actual angle now is the trace origin; reaching the
        /// target band later only counts from genuine movement. A command
        /// echo cannot pass because the scored angles come from the bone,
        /// not from SetFlexionControl.</summary>
        public bool BeginTrial(float targetDeg, float targetBandDeg)
        {
            if (!_armed)
            {
                LastRefusal = "not-armed";
                return false;
            }
            if (float.IsNaN(targetDeg) || float.IsInfinity(targetDeg) ||
                targetDeg <= 0f)
            {
                LastRefusal = "invalid-target";
                return false;
            }
            if (float.IsNaN(targetBandDeg) || float.IsInfinity(targetBandDeg) ||
                targetBandDeg < 0f)
            {
                LastRefusal = "invalid-band";
                return false;
            }
            // read the origin angle DIRECTLY (not through SampleActualJoint:
            // the clock baseline must be taken BEFORE the origin sample, or
            // the first real sample's timestamp regresses behind the huge
            // pre-baseline value and the monotonic gate eats every sample)
            var origin = jointLab.ReadDrivenJoint(_side, _channel);
            if (!origin.Valid)
            {
                LastRefusal = "bone-read-unavailable";
                return false;
            }
            float angle = origin.DeltaDeg;
            if (float.IsNaN(angle) || float.IsInfinity(angle))
            {
                LastRefusal = "nonfinite-sample";
                return false;
            }

            _targetDeg = targetDeg;
            _targetBandDeg = targetBandDeg;
            _startTime = SampleClock();
            _startAngle = angle;
            StartAngleDeg = angle;
            _samples.Clear();
            _samples.Add(new Sample { TimeSeconds = 0.0, AngleDeg = 0f });
            Scored = false;
            EndAngleDeg = float.NaN;
            DisplacementDeg = float.NaN;
            PeakOvershootDeg = float.NaN;
            ReversalCount = 0;
            DurationSeconds = float.NaN;
            SmoothnessProxy = float.NaN;
            LastRefusal = "none";
            return true;
        }

        /// <summary>High-resolution monotonic software clock. DateTime is
        /// too coarse on Windows Mono (~1ms) — a batchmode frame can be
        /// FASTER than that, so consecutive samples would tie and the
        /// monotonic gate would eat the whole series.</summary>
        static readonly System.Diagnostics.Stopwatch Clock =
            System.Diagnostics.Stopwatch.StartNew();

        static double SampleClock() => Clock.Elapsed.TotalSeconds;

        /// <summary>(Spec function: SampleActualJoint.) One actual-bone
        /// readback step: reads the driven joint, stores the delta from the
        /// trial start with a monotonic timestamp, and refuses nonfinite,
        /// stale, duplicate-time or wrong-side samples with typed reasons.
        /// Returns the raw delta-degrees from the trial start.</summary>
        public bool SampleActualJoint(out float angleDeg, out double timeSeconds)
        {
            angleDeg = float.NaN;
            timeSeconds = double.NaN;
            if (!_armed)
            {
                LastRefusal = "not-armed";
                return false;
            }
            var reading = jointLab.ReadDrivenJoint(_side, _channel);
            if (!reading.Valid)
            {
                LastRefusal = "bone-read-unavailable";
                return false;
            }
            float angle = reading.DeltaDeg - _startAngle;
            if (float.IsNaN(angle) || float.IsInfinity(angle))
            {
                LastRefusal = "nonfinite-sample";
                return false;
            }
            double t = SampleClock() - _startTime;
            if (_samples.Count > 0 && t <= _samples[_samples.Count - 1].TimeSeconds)
            {
                LastRefusal = "non-monotonic-time";
                return false;
            }
            // r6: cadence gate - samples landing closer together than
            // half the sampler step are ABSORBED (the call succeeds
            // without adding a sample) so a burst of manual calls or
            // Update ticks never injects near-duplicate points that
            // compress the window and make the jerk denominator
            // unphysical.
            if (_samples.Count > 0 &&
                t - _samples[_samples.Count - 1].TimeSeconds <
                SamplerStepSeconds * 0.5)
            {
                angleDeg = _samples[_samples.Count - 1].AngleDeg;
                timeSeconds = _samples[_samples.Count - 1].TimeSeconds;
                LastRefusal = "sample-absorbed-cadence";
                return true;
            }
            if (_samples.Count >= MaxSamples)
            {
                LastRefusal = "sample-buffer-full";
                return false;
            }
            _samples.Add(new Sample { TimeSeconds = t, AngleDeg = angle });
            angleDeg = angle;
            timeSeconds = t;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: EvaluateTrajectory.) Scores the stored
        /// samples ONCE a complete movement interval exists: the actual
        /// angle entered the target band. Scoring never comes from the
        /// command echo — the samples ARE the actual bone readout. Peak
        /// overshoot is the largest excursion beyond target+band BEFORE the
        /// final settling read; reversals count direction flips of the
        /// (tolerance-filtered) series; the smoothness proxy is the mean
        /// |jerk| of the resampled series in deg/s^3 (lower is smoother);
        /// duration is the time of the first entry into the band.</summary>
        public bool EvaluateTrajectory()
        {
            if (!_armed || _samples.Count < 2)
            {
                LastRefusal = "not-enough-samples";
                return false;
            }

            // find the FIRST entry into the target band
            int bandIndex = -1;
            for (int i = 0; i < _samples.Count; i++)
            {
                if (_samples[i].AngleDeg >= _targetDeg - _targetBandDeg)
                {
                    bandIndex = i;
                    break;
                }
            }
            if (bandIndex < 0)
            {
                // the actual bone never reached the band: a stationary bone
                // or command echo cannot complete — refuse honestly
                LastRefusal = "target-band-not-reached";
                return false;
            }

            // duration (r3 review): the WINDOW length — last sample time
            // minus the baseline. A sub-frame window (duration 0.00 s with
            // a huge smoothness value) cannot support a stable metric.
            // STABILITY RULE: batchmode frames are NOT wall-clock paced
            // (a 6-frame window can measure 0.001 s), so the stable
            // gate is the SAMPLE COUNT (>= MinimumSamples distinct
            // active-frame samples) plus a strictly-positive window time.
            float duration = (float)
                (_samples[_samples.Count - 1].TimeSeconds -
                 _samples[0].TimeSeconds);
            // r4: BOTH gates — the sample count stabilizes frame pacing,
            // the wall-clock minimum keeps the jerk denominator physical
            // (deg/s^3 over a 0.001 s window would be meaningless).
            if (_samples.Count < MinimumSamples || duration <= 0f ||
                duration < MinimumDurationSeconds)
            {
                LastRefusal = "window-too-short samples=" + _samples.Count +
                    " duration=" + duration.ToString("0.000",
                        CultureInfo.InvariantCulture) + " s (min " +
                    MinimumSamples + " samples / " +
                    MinimumDurationSeconds.ToString("0.000",
                        CultureInfo.InvariantCulture) + " s)";
                return false;
            }
            DurationSeconds = duration;

            // displacement and end angle at the LAST sample
            EndAngleDeg = _samples[_samples.Count - 1].AngleDeg;
            DisplacementDeg = EndAngleDeg - _samples[0].AngleDeg;

            // peak overshoot: max excursion beyond target+band over the
            // whole trace (transient overshoot later corrected still shows)
            float beyond = _targetDeg + _targetBandDeg;
            float peak = 0f;
            for (int i = 0; i < _samples.Count; i++)
                peak = Mathf.Max(peak, _samples[i].AngleDeg - beyond);
            PeakOvershootDeg = peak;

            // reversals: direction flips of the delta series with a noise
            // tolerance — steps smaller than the tolerance never flip
            ReversalCount = CountReversals(_samples, reversalToleranceDeg);

            // smoothness proxy: normalized jerk cost, convention
            // RMS(jerk)·T³/|displacement| — DIMENSIONLESS (r8 review
            // v19: deg/s³ · s³ = deg, divided by the deg displacement
            // cancels; the r7 comment saying 1/deg was wrong).
            // r7: fewer than 4 effective samples or a near-zero
            // displacement is a TYPED smoothness-unavailable refusal
            // (never a fake perfect 0).
            SmoothnessProxy = ComputeNormalizedJerk(_samples, DurationSeconds);
            // r6/r7: NaN (too few samples, no displacement) or a value
            // beyond the bound is reported UNAVAILABLE with the exact
            // reason - the metric stays interpretable.
            if (float.IsNaN(SmoothnessProxy))
            {
                SmoothnessProxy = float.NaN;
                LastRefusal =
                    "smoothness-unavailable insufficient-effective-samples";
                return false;
            }
            if (SmoothnessProxy >= SmoothnessUnbounded)
            {
                float raw = SmoothnessProxy;
                SmoothnessProxy = float.NaN;
                LastRefusal = "smoothness-unavailable window-too-energetic " +
                    "(score=" + raw.ToString("0.0##") +
                    ", bound=" + SmoothnessUnbounded.ToString("0") + ")";
                return false;
            }

            Scored = true;
            LastRefusal = "none";
            return true;
        }

        /// <summary>Direction flips of the series after a dead-zone filter:
        /// moves smaller than the tolerance never count as a direction
        /// change, so band-limited noise cannot fake reversals.</summary>
        public static int CountReversals(IReadOnlyList<Sample> samples, float toleranceDeg)
        {
            int reversals = 0;
            float lastExtreme = samples[0].AngleDeg;
            int direction = 0; // -1 down, +1 up, 0 unknown
            for (int i = 1; i < samples.Count; i++)
            {
                float delta = samples[i].AngleDeg - lastExtreme;
                if (delta > toleranceDeg)
                {
                    if (direction < 0) reversals++;
                    direction = 1;
                    lastExtreme = samples[i].AngleDeg;
                }
                else if (delta < -toleranceDeg)
                {
                    if (direction > 0) reversals++;
                    direction = -1;
                    lastExtreme = samples[i].AngleDeg;
                }
            }
            return reversals;
        }

        /// <summary>Discrete smoothness proxy: the normalized jerk cost
        /// with the EXPLICIT convention RMS(jerk) · T³ / |displacement|,
        /// DIMENSIONLESS (r8, review v19: the r7 comment claiming units
        /// 1/deg was wrong — RMS jerk is deg/s³, times T³ gives deg, and
        /// dividing by the displacement in deg cancels the angle
        /// entirely. What the first-power displacement DOES buy, per the
        /// r7 review, is scale invariance: the previous
        /// RMS·T³/displacement² form had units 1/deg² and HALVED when the
        /// same trajectory was angle-scaled 2x; an amplitude-scaled copy
        /// of a trajectory now scores the SAME within float tolerance).
        /// Sampling-density independent. Typed
        /// unavailable: fewer than 4 effective samples (no jerk estimate
        /// — r7: a three-sample trial can no longer score a fake perfect
        /// 0) and near-zero displacement return NaN, never a fake
        /// 0.</summary>
        public static float ComputeNormalizedJerk(IReadOnlyList<Sample> samples, float duration)
        {
            // r7: NaN = typed smoothness-unavailable; 4 samples are the
            // minimum a third finite difference needs (n-3 jerk estimates)
            if (samples == null || samples.Count < 4 || duration <= 0f)
                return float.NaN;
            float displacement = Mathf.Abs(
                samples[samples.Count - 1].AngleDeg - samples[0].AngleDeg);
            // r7: near-zero displacement is typed unavailable (the
            // normalization denominator would explode or vanish)
            if (displacement < 1e-3f) return float.NaN;
            int n = samples.Count;
            float dt = duration / (n - 1);
            // uniform resample of the angle series
            var angle = new float[n];
            int idx = 0;
            for (int i = 0; i < n; i++)
            {
                double t = i * dt;
                while (idx < n - 2 && samples[idx + 1].TimeSeconds < t) idx++;
                double span = samples[idx + 1].TimeSeconds - samples[idx].TimeSeconds;
                float frac = span > 0
                    ? (float)((t - samples[idx].TimeSeconds) / span) : 0f;
                angle[i] = Mathf.Lerp(samples[idx].AngleDeg,
                    samples[idx + 1].AngleDeg, Mathf.Clamp01(frac));
            }
            // third finite difference -> jerk series
            double sum = 0.0;
            int jerkCount = 0;
            for (int i = 3; i < n; i++)
            {
                float jerk = (angle[i] - 3f * angle[i - 1] +
                              3f * angle[i - 2] - angle[i - 3]) /
                             (float)(dt * dt * dt);
                sum += jerk * jerk;
                jerkCount++;
            }
            if (jerkCount == 0) return float.NaN;
            double rmsJerk = Math.Sqrt(sum / jerkCount);
            // r8 convention (dimensionless): RMS(jerk) · T³ / |Δangle|
            // — scale-invariant: both numerator and displacement scale
            // linearly with the trajectory amplitude
            return (float)(rmsJerk * duration * duration * duration /
                           displacement);
        }

        /// <summary>(Spec function: ExportTrace.) The machine-readable
        /// record: provenance labels, parameters, raw samples and metrics —
        /// software output only.</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"source\": \"MANUAL software - actual virtual bone" +
                      " readout, not patient measurement or DEVICE input\"");
            sb.Append(", \"side\": \"").Append(_side).Append('"');
            sb.Append(", \"channel\": ").Append(_channel);
            sb.Append(", \"sampleCount\": ").Append(_samples.Count);
            sb.Append(", \"targetDeg\": ").Append(_targetDeg.ToString("0.#"));
            sb.Append(", \"targetBandDeg\": ").Append(_targetBandDeg.ToString("0.#"));
            sb.Append(", \"reversalToleranceDeg\": ")
                .Append(reversalToleranceDeg.ToString("0.#"));
            sb.Append(", \"scored\": ").Append(Scored ? "true" : "false");
            sb.Append(", \"durationSeconds\": ").Append(DurationSeconds.ToString("0.000"));
            sb.Append(", \"startAngleDeg\": ").Append(StartAngleDeg.ToString("0.#"));
            sb.Append(", \"endAngleDeg\": ").Append(EndAngleDeg.ToString("0.#"));
            sb.Append(", \"displacementDeg\": ").Append(DisplacementDeg.ToString("0.#"));
            sb.Append(", \"peakOvershootDeg\": ").Append(PeakOvershootDeg.ToString("0.#"));
            sb.Append(", \"reversals\": ").Append(ReversalCount);
            sb.Append(", \"normalizedJerkCost\": ")
                .Append(SmoothnessProxy.ToString("0.0##"));
            sb.Append(", \"refusal\": \"").Append(LastRefusal).Append('"');
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation\"");
            sb.Append(", \"patientMeasurement\": \"none — no human movement" +
                      " is measured or claimed\"");
            sb.Append(", \"rawSamplesDeg\": [");
            for (int i = 0; i < _samples.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(_samples[i].AngleDeg.ToString("0.##"));
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>Resets the whole lab (a side/joint/source switch aborts
        /// the active trial; old samples are never reused).</summary>
        public void Reset()
        {
            _armed = false;
            _samples.Clear();
            Scored = false;
            EndAngleDeg = float.NaN;
            DisplacementDeg = float.NaN;
            PeakOvershootDeg = float.NaN;
            DurationSeconds = float.NaN;
            SmoothnessProxy = float.NaN;
            LastRefusal = "none";
        }
        // ---- r2 operator layer (review: no runtime input/status) ----

        TextMesh _display;
        HandSide _selectedSide = HandSide.Right;
        int _selectedChannel = 3;   // index MCP
        float _selectedTargetDeg = 20f;
        float _selectedBandDeg = 5f;

        /// <summary>
        /// One frame of the saved-scene USER ACTION: ramps the selected
        /// joint's control by direction x 0.02 through the authorized
        /// <see cref="HandJointLab.SetFlexionControl"/> seam (direction
        /// +1 = flex, -1 = extend). The ArrowUp/ArrowDown keys drive this
        /// while held; the window (if armed) merely observes it.
        /// </summary>
        public bool ApplyUserRamp(float direction)
        {
            if (jointLab == null || !jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            if (Mathf.Abs(direction) < 0.0001f) return true;
            float step = Mathf.Clamp(direction, -1f, 1f) * 0.02f;
            float current = jointLab.GetFlexionControl(_side, _channel);
            if (!jointLab.SetFlexionControl(_side, _channel,
                    Mathf.Clamp01(current + step)))
            {
                LastRefusal = "user-ramp-refused-channel-" + _channel;
                return false;
            }
            LastRefusal = "none";
            return true;
        }

        /// <summary>Operator keys: G begins the trial, H evaluates, Tab
        /// toggles side, 1-5 pick the joint (MCP row per finger),
        /// +/- adjust the target, V toggles the band, ArrowUp/Down ramp
        /// the joint. Every frame the scene's own ProvenanceLabel is
        /// refreshed with the live status (display absence never affects
        /// measurement).</summary>
        void Update()
        {
            if (jointLab == null || !jointLab.IsBound) return;

            float ramp = 0f;
            if (Input.GetKey(KeyCode.UpArrow)) ramp = 1f;
            else if (Input.GetKey(KeyCode.DownArrow)) ramp = -1f;
            if (ramp != 0f) ApplyUserRamp(ramp);

            // the frozen spec wants sampling while a window is open
            // (monotonic times, actual bone readback). r6: the sampler is
            // a FIXED-REALTIME-STEP ticker (0.05 s, decoupled from the
            // frame count) so a scored window spans REAL wall-clock time
            // and the jerk denominator stays physical at any frame pacing.
            if (_armed)
            {
                float a; double t;
                _tickerAccumulator += Time.unscaledDeltaTime;
                if (_tickerAccumulator >= SamplerStepSeconds)
                {
                    _tickerAccumulator = 0f;
                    SampleActualJoint(out a, out t);
                }
            }

            if (Input.GetKeyDown(KeyCode.G))
                BeginTrial(_selectedTargetDeg, _selectedBandDeg);
            if (Input.GetKeyDown(KeyCode.H))
                EvaluateTrajectory();
            // r3: a selection change COMMITS through SelectSideAndJoint
            // so the active _side/_channel fields follow (hour0319
            // follow-up: stale active fields made selection a no-op).
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                _selectedSide = _selectedSide == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
                SelectSideAndJoint(_selectedSide, _selectedChannel);
            }
            if (Input.GetKeyDown(KeyCode.V))
                _selectedBandDeg = _selectedBandDeg >= 10f ? 5f : 10f;
            if (Input.GetKeyDown(KeyCode.Equals)) _selectedTargetDeg += 5f;
            if (Input.GetKeyDown(KeyCode.Minus)) _selectedTargetDeg -= 5f;
            // r4: keys 1-4 select the four finger MCP channels (3/6/9/12
            // in the accepted layout). Alpha5 previously produced 15 —
            // outside FlexionChannelCount — so the thumb is excluded.
            for (int i = 0; i < 4; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                {
                    _selectedChannel = (i + 1) * 3;
                    SelectSideAndJoint(_selectedSide, _selectedChannel);
                }

            if (_display == null)
            {
                var labelGo = GameObject.Find("StatusScreen");
                if (labelGo != null)
                    _display = labelGo.GetComponent<TextMesh>();
            }
            if (_display != null) _display.text = FunctionalStatus();
        }

        /// <summary>
        /// Multi-line status text for the scene's own ProvenanceLabel:
        /// selected side/joint, target band, window state, live sample
        /// count, last classification, the data source and the refusal.
        /// Never hard-coded - derived from the actual lab state.
        /// </summary>
        public string FunctionalStatus()
        {
            var inv = CultureInfo.InvariantCulture;
            string s = "FINGER TRAJECTORY QUALITY - operator";
            s += "\n";
            s += "selected side=" + _side + " joint(channel)=" + _channel +
                " target=" +
                _selectedTargetDeg.ToString("0.0", inv) + " deg band=" +
                _selectedBandDeg.ToString("0.0", inv) + " deg";
            s += "\n";
            s += _armed
                ? "window ARMED samples=" + _samples.Count
                : "window idle (G begin / H evaluate / arrows move)";
            s += "\n";
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "refusal: " + LastRefusal + "\n";
            if (Scored)
            {
                s += "start=" + StartAngleDeg.ToString("0.0", inv) +
                    " end=" + EndAngleDeg.ToString("0.0", inv) +
                    " displacement=" + DisplacementDeg.ToString("0.0", inv) + " deg";
                s += "\n";
                s += "overshoot=" + PeakOvershootDeg.ToString("0.0", inv) +
                    " deg reversals=" + ReversalCount + " duration=" +
                    DurationSeconds.ToString("0.000", inv) + " s samples=" +
                    Samples.Count;
                s += "\n";
                s += "smoothness=" + SmoothnessProxy.ToString("0.000", inv);
                s += "\n";
            }
            s += "source: actual-bone-deg (baseline-relative)";
            s += "\n";
            s += "command echo is not movement data";
            return s;
        }
    }
}
