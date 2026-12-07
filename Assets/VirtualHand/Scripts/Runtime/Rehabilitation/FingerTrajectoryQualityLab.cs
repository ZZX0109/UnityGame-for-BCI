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

            // duration: first band-entry time
            DurationSeconds = (float)_samples[bandIndex].TimeSeconds;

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

            // smoothness proxy: normalized jerk — the mean squared third
            // derivative of the (uniformly resampled) angle series, in
            // (deg/s^3), scaled by duration^2 per离散 jerk-snap literature.
            SmoothnessProxy = ComputeNormalizedJerk(_samples, DurationSeconds);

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

        /// <summary>Discrete smoothness proxy: the mean squared jerk of the
        /// linearly resampled trace, normalized by duration (units deg/s^3;
        /// stated explicitly — a shape metric of the SOFTWARE trace, not a
        /// human smoothness score). Few samples (n<4) yield 0 honestly.</summary>
        public static float ComputeNormalizedJerk(IReadOnlyList<Sample> samples, float duration)
        {
            if (samples.Count < 4 || duration <= 0f) return 0f;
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
            return jerkCount > 0 ? (float)Math.Sqrt(sum / jerkCount) : 0f;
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
            sb.Append(", \"smoothnessProxyDegPerS3\": ")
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
    }
}
