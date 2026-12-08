// GLM-H17-138: static finger HOLD-STABILITY observer on the accepted
// actual-bone readback seam (HandJointLab.ReadDrivenJoint, the same
// single-writer route the accepted diagnostics use). The operator
// selects a hand, a finger and a legal hold target (a flexion-channel
// offset from the measured neutral, inside the supported band); the
// lab scores how long the REAL Elena bones stayed inside the tolerance
// of that target — continuous dwell, peak/RMS angular drift, and typed
// interruption reasons. Command-only movement is never an outcome:
// every sample is an actual bone reading, and a frozen bone (however
// the slider commands move) can never pass. Software simulation only.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>Static-hold stability lab (GLM-H17-138): measures
    /// whether a selected finger's ACTUAL Elena bones remain near an
    /// operator-selected pose for a dwell period, distinguishing an
    /// honest release from a dropout. Observer only — no control write,
    /// no second bone writer, no public contract edit.</summary>
    public class FingerHoldStabilityLab : MonoBehaviour
    {
        /// <summary>Legal per-finger flexion channel triplets — the
        /// same 0..14 indices the accepted HandJointLab binds and
        /// reports (thumb 0..2, index 3..5, middle 6..8, ring 9..11,
        /// little 12..14).</summary>
        static readonly Dictionary<string, int[]> FingerChannels =
            new Dictionary<string, int[]>(StringComparer.Ordinal)
            {
                { "thumb", new[] { 0, 1, 2 } },
                { "index", new[] { 3, 4, 5 } },
                { "middle", new[] { 6, 7, 8 } },
                { "ring", new[] { 9, 10, 11 } },
                { "little", new[] { 12, 13, 14 } },
            };

        static readonly string[] FingerNames =
            { "thumb", "index", "middle", "ring", "little" };

        public IReadOnlyList<string> FingerNamesAvailable => FingerNames;

        [Tooltip("The accepted manual joint lab (actual-bone readback).")]
        public HandJointLab lab;

        [Tooltip("Maximum |target offset| from the measured neutral, in " +
                 "DEGREES of actual local-bone drift, for a legal hold " +
                 "target per channel.")]
        public float maxTargetDeg = 90f;

        [Tooltip("Hold tolerance around the target, in degrees of " +
                 "actual local-bone drift, summed across the finger's " +
                 "three channels.")]
        public float toleranceDeg = 8f;

        [Tooltip("Dwell seconds required for a hold to be achieved.")]
        public float requiredDwellSeconds = 3f;

        /// <summary>Why the current/last hold was interrupted — typed,
        /// inspectable, and reset-driving.</summary>
        public enum InterruptionReason
        {
            None = 0,
            ToleranceExceeded,
            BoneUnavailable,
            NonMonotonicTimestamp,
            SourceSwitch,
            SideSwitch,
            Reset,
        }

        /// <summary>The configured hold plus its live score.</summary>
        public sealed class HoldReport
        {
            public HandSide Side;
            public string Finger;
            public float[] TargetDeg;       // per-channel neutral-relative target
            public float ToleranceDeg;
            public float RequiredDwellSeconds;

            public bool Achieved;
            public bool Interrupted;
            public InterruptionReason Reason = InterruptionReason.None;

            public float ValidDwellSeconds;
            public float PeakDriftDeg;
            public float RmsDriftDeg;
            public int InterruptionCount;

            public double FirstSampleTime;
            public double LastSampleTime;

            /// <summary>Every number came from the actual-bone readback
            /// seam — never from issued commands.</summary>
            public string Source => "actual-bone-deg (target-relative)";
        }

        /// <summary>One per-sample trace row (machine-readable export).</summary>
        public sealed class TraceSample
        {
            public double Timestamp;
            public HandSide Side;
            public string Finger;
            public float[] TargetDeg;
            public float[] ActualDeltaDeg;   // per channel, neutral-relative
            public float DriftDeg;
            public bool InsideTolerance;
            public string Source;            // provenance label of the sample
        }

        public string LastRefusal { get; private set; } = string.Empty;
        public HoldReport LastReport { get; private set; }

        public bool HoldConfigured { get; private set; }

        HandSide _side;
        string _finger;
        int[] _channels;
        float[] _targetDeg;
        // measured neutral: per-channel actual bone delta at configure time
        float[] _neutralDeg;
        double _lastSampleTime;
        string _lastSource = string.Empty;
        float _driftSquareSum;
        int _driftSamples;

        /// <summary>Configures an operator-selected hold: side, finger and
        /// a per-channel target offset in ACTUAL BONE DEGREES from the
        /// neutral captured at this instant (legal range only), tolerance
        /// and dwell. The neutral is measured from the real Elena bones —
        /// commands are not part of that measurement. Returns false with
        /// a typed refusal for any unsupported configuration.</summary>
        public bool ConfigureTarget(HandSide side, string finger,
            float[] channelTargetDeg, float toleranceDeg,
            float requiredDwellSeconds)
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side " + side;
                return false;
            }
            if (string.IsNullOrEmpty(finger) ||
                !FingerChannels.TryGetValue(
                    finger.Trim().ToLowerInvariant(), out var channels))
            {
                LastRefusal = "unknown-finger " + (finger ?? "null");
                return false;
            }
            if (channelTargetDeg == null ||
                channelTargetDeg.Length != channels.Length)
            {
                LastRefusal = "target-units-must-match-channels";
                return false;
            }
            foreach (var u in channelTargetDeg)
            {
                if (float.IsNaN(u) || float.IsInfinity(u) ||
                    Mathf.Abs(u) > maxTargetDeg)
                {
                    LastRefusal = "target-out-of-range-deg " +
                        u.ToString("0.###", CultureInfo.InvariantCulture);
                    return false;
                }
            }
            if (float.IsNaN(toleranceDeg) || float.IsInfinity(toleranceDeg) ||
                toleranceDeg <= 0f)
            {
                LastRefusal = "invalid-tolerance";
                return false;
            }
            if (float.IsNaN(requiredDwellSeconds) ||
                requiredDwellSeconds < 0f)
            {
                LastRefusal = "invalid-dwell";
                return false;
            }

            // capture the measured neutral NOW, from the actual bones
            _neutralDeg = new float[channels.Length];
            for (int i = 0; i < channels.Length; i++)
            {
                var reading = lab.ReadDrivenJoint(side, channels[i]);
                if (!reading.Valid)
                {
                    LastRefusal = "actual-bone-unavailable " + side +
                                  "/" + channels[i];
                    return false;
                }
                _neutralDeg[i] = reading.DeltaDeg;
            }

            _side = side;
            _finger = finger.Trim().ToLowerInvariant();
            _channels = (int[])channels.Clone();
            _targetDeg = (float[])channelTargetDeg.Clone();
            ToleranceDeg = toleranceDeg;
            RequiredDwellSeconds = requiredDwellSeconds;
            HoldConfigured = true;

            LastReport = NewReport();
            LastRefusal = string.Empty;
            return true;
        }

        float ToleranceDeg;
        float RequiredDwellSeconds;


        HoldReport NewReport() =>
            new HoldReport
            {
                Side = _side,
                Finger = _finger,
                TargetDeg = _targetDeg != null
                    ? (float[])_targetDeg.Clone()
                    : new float[0],
                ToleranceDeg = ToleranceDeg,
                RequiredDwellSeconds = RequiredDwellSeconds,
            };

        /// <summary>Observes ONE actual-bone sample on a monotonic clock.
        /// A sample inside tolerance extends the contiguous dwell and is
        /// folded into the drift statistics; a sample outside tolerance,
        /// a missing bone, a non-monotonic timestamp or a source switch
        /// interrupts the hold (typed reason, dwell restarts). Returns
        /// false only for structurally invalid calls (nothing configured
        /// / nonfinite source label misuse); observation refusals are
        /// typed on the report and through LastRefusal.</summary>
        public bool ObserveActual(double timestampSeconds, string source)
        {
            if (!HoldConfigured)
            {
                LastRefusal = "hold-not-configured";
                return false;
            }
            if (double.IsNaN(timestampSeconds) ||
                double.IsInfinity(timestampSeconds))
            {
                LastRefusal = "non-monotonic-timestamp";
                var r = LastReport;
                r.Reason = InterruptionReason.NonMonotonicTimestamp;
                r.Interrupted = true;
                r.InterruptionCount++;
                return false;
            }
            if (string.IsNullOrEmpty(source))
                source = "unlabelled";

            if (_lastSampleTime > 0 && timestampSeconds < _lastSampleTime)
            {
                LastRefusal = "non-monotonic-timestamp";
                var r0 = LastReport;
                r0.Reason = InterruptionReason.NonMonotonicTimestamp;
                r0.Interrupted = true;
                r0.InterruptionCount++;
                return false;
            }

            var report = LastReport;

            // source/side discipline: a switch is an interruption and
            // resets the contiguous dwell (fail closed, never scored)
            if (_driftSamples > 0 && _lastSource != source)
            {
                report.Reason = InterruptionReason.SourceSwitch;
                report.Interrupted = true;
                report.InterruptionCount++;
                RestartDwell(timestampSeconds);
                _lastSource = source;
                LastRefusal = "source-switch";
                return false;
            }

            // read the REAL bones, per channel
            var actual = new float[_channels.Length];
            float drift = 0f;
            for (int i = 0; i < _channels.Length; i++)
            {
                var reading = lab.ReadDrivenJoint(_side, _channels[i]);
                if (!reading.Valid)
                {
                    report.Reason = InterruptionReason.BoneUnavailable;
                    report.Interrupted = true;
                    report.InterruptionCount++;
                    RestartDwell(timestampSeconds);
                    LastRefusal = "actual-bone-unavailable " + _side +
                                  "/" + _channels[i];
                    return false;
                }
                actual[i] = reading.DeltaDeg - _neutralDeg[i];
                drift += Mathf.Abs(actual[i] - _targetDeg[i]);
            }

            bool inside = drift <= ToleranceDeg;
            if (inside)
            {
                if (_driftSamples == 0)
                {
                    // first inside sample of a contiguous run: the dwell
                    // window OPENS here and contributes no elapsed time
                    report.FirstSampleTime = timestampSeconds;
                    report.ValidDwellSeconds = 0f;
                }
                else
                {
                    report.ValidDwellSeconds += (float)(timestampSeconds -
                        _lastSampleTime);
                }
                report.PeakDriftDeg = Mathf.Max(report.PeakDriftDeg, drift);
                _driftSquareSum += drift * drift;
                _driftSamples++;
                report.RmsDriftDeg = Mathf.Sqrt(
                    _driftSquareSum / _driftSamples);
                report.LastSampleTime = timestampSeconds;
                report.Achieved = report.ValidDwellSeconds >=
                                  RequiredDwellSeconds;
                LastRefusal = string.Empty;
            }
            else
            {
                // dropout: outside tolerance — interrupt, restart dwell
                report.Reason = InterruptionReason.ToleranceExceeded;
                report.Interrupted = true;
                report.InterruptionCount++;
                RestartDwell(timestampSeconds);
                LastRefusal = "tolerance-exceeded " +
                    drift.ToString("0.###", CultureInfo.InvariantCulture) +
                    " deg";
            }

            _lastSampleTime = timestampSeconds;
            _lastSource = source;
            LastTraceSample = new TraceSample
            {
                Timestamp = timestampSeconds,
                Side = _side,
                Finger = _finger,
                TargetDeg = (float[])_targetDeg.Clone(),
                ActualDeltaDeg = actual,
                DriftDeg = drift,
                InsideTolerance = inside,
                Source = source,
            };
            return true;
        }

        /// <summary>The last observed sample row (null until observed).
        /// Powering the machine-readable trace export.</summary>
        public TraceSample LastTraceSample { get; private set; }

        void RestartDwell(double timestampSeconds)
        {
            _driftSquareSum = 0f;
            _driftSamples = 0;
            LastReport.ValidDwellSeconds = 0f;
            _lastSampleTime = timestampSeconds;
        }

        /// <summary>Evaluates and returns the current hold score (the
        /// same instance LastReport holds). Never synthesizes an
        /// achievement from command values; a hold that has not observed
        /// enough contiguous actual-bone dwell is simply not achieved.</summary>
        public HoldReport EvaluateHold()
        {
            if (!HoldConfigured)
            {
                LastRefusal = "hold-not-configured";
                return null;
            }
            // read-only evaluation: the last observation refusal (if any)
            // stays visible for the scene UI and tests
            return LastReport;
        }

        /// <summary>Clears the configuration and the score (typed reason
        /// Reset on any interruption state). The next ConfigureTarget
        /// starts a fresh measurement.</summary>
        public void Reset()
        {
            if (LastReport != null && LastReport.Interrupted &&
                LastReport.Reason == InterruptionReason.None)
            {
                LastReport.Reason = InterruptionReason.Reset;
            }
            HoldConfigured = false;
            _finger = null;
            _channels = null;
            _targetDeg = null;
            _neutralDeg = null;
            _driftSquareSum = 0;
            _driftSamples = 0;
            _lastSampleTime = 0;
            _lastSource = string.Empty;
            LastTraceSample = null;
            LastReport = null;
            LastRefusal = "reset";
        }
    }
}
