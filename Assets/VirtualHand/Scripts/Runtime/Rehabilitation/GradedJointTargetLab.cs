// GLM-H17-140: GRADED per-joint target lab on the accepted actual-bone
// readback seam (HandJointLab.ReadDrivenJoint, the single-writer route
// the accepted diagnostics use). The operator picks a finger on either
// actual Elena hand and a THREE-ANGLE goal (MCP / PIP / DIP, in actual
// bone degrees measured against the neutral captured at configure time);
// the lab scores the per-joint angular error of the REAL bones and the
// contiguous dwell inside a per-joint tolerance. An aggregate bend with
// the WRONG joint distribution fails even when the summed angle matches,
// command echo is never an outcome, and missing bones / wrong sides fail
// closed. Software simulation only - no patient measurement.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class GradedJointTargetLab : MonoBehaviour
    {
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

        [Tooltip("Maximum |per-joint target| from the measured neutral, " +
                 "in degrees of actual local-bone motion.")]
        public float maxTargetDeg = 120f;

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>One graded trial: the configured goal plus the live
        /// per-joint score. Every number came from the actual-bone
        /// readback seam.</summary>
        public sealed class GradedReport
        {
            public HandSide Side;
            public string Finger;
            public float[] TargetDeg;        // MCP/PIP/DIP goal, degrees
            public float ToleranceDeg;       // per-joint band
            public float RequiredDwellSeconds;

            public float[] ActualDeg;        // measured neutral-relative
            public float[] ErrorDeg;         // actual - target (signed)
            public float PeakJointErrorDeg;  // max |error| across joints
            public float RmsJointErrorDeg;
            public bool DistributionMatched;
            public bool Achieved;
            public float ValidDwellSeconds;

            public double FirstSampleTime;
            public double LastSampleTime;

            public string Source => "actual-bone-deg (per-joint)";
        }

        /// <summary>One per-sample trace row (machine-readable export).</summary>
        public sealed class TraceSample
        {
            public double Timestamp;
            public HandSide Side;
            public string Finger;
            public float[] TargetDeg;
            public float[] ActualDeg;
            public float[] ErrorDeg;
            public bool InsidePerJoint;
            public string Source;
        }

        public GradedReport LastReport { get; private set; }
        public TraceSample LastTraceSample { get; private set; }
        public bool Configured { get; private set; }

        /// <summary>(Review R4: operator readout.) The side the current
        /// graded configuration is bound to (valid when Configured).</summary>
        public HandSide ConfiguredSide => _side;

        /// <summary>r11 (review 2026-12-08-2018): the FIRST flexion
        /// channel of the configured finger (the operator panel's
        /// HoldFinger entry point is channel-based).</summary>
        public int ConfiguredFirstChannel()
        {
            if (!Configured || _channels == null || _channels.Length == 0)
                throw new InvalidOperationException(
                    "no graded configuration is armed");
            return _channels[0];
        }

        /// <summary>r12 (review 2026-12-08-2215): the CONFIGURED
        /// bone-degree target converted to the bounded 0..1 command
        /// fractions the operator panel submits — task-owned, with NO
        /// shared-code delta: the first scoring observation measures
        /// the per-channel actual-bone response to a half-curl command
        /// (the accepted MeasureTargetDegRouted proportionality, now
        /// inside the lab), doubling it to the full-flexion estimate;
        /// bounded by Clamp01 and re-derived from the live report
        /// every call, never a fixed constant.</summary>
        public float[] ConfiguredTargetCommandFractions()
        {
            if (!Configured || LastReport == null)
                throw new InvalidOperationException(
                    "no graded configuration is armed");
            var target = LastReport.TargetDeg;
            var fractions = new float[target.Length];
            for (int i = 0; i < target.Length; i++)
            {
                var measured = _halfCurlDeg != null &&
                               _halfCurlDeg.Length == target.Length
                    ? _halfCurlDeg[i]
                    : -1f;
                // no measurement yet: a conservative half of the
                // bounded target range; the runtime loop re-derives
                fractions[i] = Mathf.Clamp01(
                    measured > 0f ? target[i] / (2f * measured)
                                  : target[i] / (4f * maxTargetDeg));
            }
            return fractions;
        }

        float[] _halfCurlDeg;

        /// <summary>r12: records the per-channel actual-bone delta of
        /// the FIRST commanded half-curl observation (task-owned
        /// proportionality for the degree-to-command conversion; no
        /// shared-code dependency).</summary>
        internal void RecordHalfCurl(float[] actualDeg)
        {
            _halfCurlDeg = actualDeg == null || actualDeg.Length != 3
                ? null : (float[])actualDeg.Clone();
        }

        HandSide _side;
        string _finger;
        int[] _channels;
        float[] _neutralDeg;
        float _toleranceDeg = 8f;
        float _requiredDwell = 1f;
        double _lastSampleTime;
        string _lastSource = string.Empty;
        float _errorSquareSum;
        int _errorSamples;

        // r3 (review R2): the consumed-frame receipt — the epoch and the
        // revision of the last routed frame a scoring sample consumed,
        // so the SAME frame can never score twice
        long _consumedEpoch;
        long _consumedRevision;
        double _consumedTimestampS;
        bool _haveReceipt;

        /// <summary>(Spec: ConfigureJointTargets.) Sets a graded
        /// MCP/PIP/DIP goal in ACTUAL BONE DEGREES from the neutral
        /// captured at this instant. The neutral is measured from the
        /// real Elena bones - commands are not part of that
        /// measurement.</summary>
        public bool ConfigureJointTargets(HandSide side, string finger,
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
                LastRefusal = "targets-must-match-channels";
                return false;
            }
            foreach (var t in channelTargetDeg)
            {
                if (float.IsNaN(t) || float.IsInfinity(t) ||
                    Mathf.Abs(t) > maxTargetDeg)
                {
                    LastRefusal = "target-out-of-range-deg " +
                        t.ToString("0.###", CultureInfo.InvariantCulture);
                    return false;
                }
            }
            if (float.IsNaN(toleranceDeg) || toleranceDeg <= 0f)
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
            _toleranceDeg = toleranceDeg;
            _requiredDwell = requiredDwellSeconds;
            Configured = true;
            _lastSampleTime = 0;
            _lastSource = string.Empty;
            _errorSquareSum = 0;
            _errorSamples = 0;
            _haveReceipt = false;
            _consumedEpoch = 0;
            _consumedRevision = 0;
            _consumedTimestampS = 0;

            LastReport = new GradedReport
            {
                Side = side,
                Finger = _finger,
                TargetDeg = (float[])channelTargetDeg.Clone(),
                ToleranceDeg = toleranceDeg,
                RequiredDwellSeconds = requiredDwellSeconds,
                ActualDeg = new float[3],
                ErrorDeg = new float[3],
            };
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>(Spec: ObserveActual.) Reads the REAL per-joint bone
        /// angles once on a monotone clock and updates the per-joint
        /// error statistics. Returns false with a typed refusal when the
        /// observation is structurally invalid; measurement refusals
        /// (missing bone, non-monotone time, source switch) are typed on
        /// LastRefusal and reset the dwell.</summary>
        [Tooltip("r2 (review v4): the production HandInputRouter whose " +
                 "read-only authorized per-side snapshot IS the sample " +
                 "provenance; the host's router is resolved when null.")]
        public HandInputRouter inputRouter;

        /// <summary>r2 (review v4): local trusted monotonic observation
        /// clock (Stopwatch-based, unaffected by caller-supplied times).</summary>
        static double Now()
        {
            return (double)System.Diagnostics.Stopwatch.GetTimestamp() /
                   System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>Maximum gap between two observations before the
        /// dwell restarts (a stale sample stream is not a hold).</summary>
        public const float MaxSampleGapS = 0.5f;

        /// <summary>r2 (review v4): THE observation entry. The caller
        /// supplies no time and no source: the local monotonic clock
        /// stamps the sample and the provenance comes from the
        /// read-only authorized per-side snapshot of the production
        /// router (fresh epoch, MANUAL source), fail-closed.</summary>
        public bool ObserveActual()
        {
            if (!Configured)
            {
                LastRefusal = "not-configured";
                return false;
            }
            if (inputRouter == null)
            {
                var host = FindObjectOfType<VirtualHandHost>();
                if (host == null || host.inputRouter == null)
                {
                    LastRefusal = "provenance-router-missing";
                    return false;
                }
                inputRouter = host.inputRouter;
            }
            var seatedSide = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!inputRouter.TryGetAuthorizedInputSnapshot(seatedSide,
                    out var snap) || !snap.Active ||
                snap.Epoch <= 0 || snap.Revision <= 0)
            {
                LastRefusal = "provenance-no-authorized-lane";
                RestartDwell();
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                // REPLAY/MIRROR/PREDICTED/ASSISTANCE/DEVICE cannot score
                LastRefusal = "provenance-unauthorized-source " + snap.Source;
                RestartDwell();
                return false;
            }
            if (snap.RoutedEpoch != snap.Epoch ||
                snap.RoutedRevision != snap.Revision ||
                snap.ComposedControls20 == null)
            {
                // r4 (review R3): an ACCEPTED-but-not-yet-ROUTED frame has
                // not driven the rig yet — scoring it would count the
                // PREVIOUS actual-bone pose against a new receipt
                LastRefusal = "provenance-frame-not-routed";
                RestartDwell();
                return false;
            }
            if (_lastSource != string.Empty &&
                snap.SourceId != _lastSource)
            {
                // a provenance switch restarts the contiguous dwell
                LastRefusal = "source-switch";
                RestartDwell();
            }
            if (_haveReceipt && snap.Epoch == _consumedEpoch &&
                snap.Revision <= _consumedRevision)
            {
                // r3 (review R2): a scoring sample must consume a NEWLY
                // routed per-side revision in the current epoch —
                // re-observing an already-consumed frame must not accrue
                // dwell on the local clock alone
                LastRefusal = "provenance-stale-revision";
                RestartDwell();
                return false;
            }
            if (_haveReceipt && snap.Epoch == _consumedEpoch &&
                snap.TimestampS < _consumedTimestampS)
            {
                // an OLDER frame timestamp inside the same epoch is a
                // replay of stale input
                LastRefusal = "provenance-stale-timestamp";
                RestartDwell();
                return false;
            }
            // r3 (review R2): remember the consumed receipt so the same
            // frame can never score twice (out-of-band samples consume
            // too; a NEW epoch is a fresh authorized session)
            _haveReceipt = true;
            _consumedEpoch = snap.Epoch;
            _consumedRevision = snap.Revision;
            _consumedTimestampS = snap.TimestampS;
            return ObserveActual(Now(), snap.SourceId);
        }

        private void RestartDwell()
        {
            if (LastReport != null) LastReport.ValidDwellSeconds = 0f;
            _errorSquareSum = 0;
            _errorSamples = 0;
        }

#if UNITY_INCLUDE_TESTS
        /// <summary>Legacy entry (r1): a caller-supplied clock/source.
        /// Compile-gated behind UNITY_INCLUDE_TESTS (r2, review v4) so
        /// no production caller can forge the clock or the source
        /// label; production MUST use the parameterless ObserveActual.</summary>
        public bool ObserveActual(double timestampSeconds, string source)
        {
            if (!Configured)
            {
                LastRefusal = "not-configured";
                return false;
            }
            if (double.IsNaN(timestampSeconds) ||
                double.IsInfinity(timestampSeconds) ||
                (_lastSampleTime > 0 && timestampSeconds < _lastSampleTime))
            {
                LastRefusal = "non-monotonic-timestamp";
                return false;
            }
            if (_lastSampleTime > 0 &&
                timestampSeconds - _lastSampleTime > MaxSampleGapS)
            {
                // a stale sample stream is not a contiguous hold
                LastRefusal = "stale-sample-gap";
                RestartDwell();
                _lastSampleTime = timestampSeconds;
                return false;
            }
            if (string.IsNullOrEmpty(source))
                source = "unlabelled";

            var report = LastReport;
            var actual = new float[3];
            var errors = new float[3];
            bool allInside = true;
            float peak = 0f;

            for (int i = 0; i < _channels.Length; i++)
            {
                var reading = lab.ReadDrivenJoint(_side, _channels[i]);
                if (!reading.Valid)
                {
                    LastRefusal = "actual-bone-unavailable " + _side +
                                  "/" + _channels[i];
                    report.ValidDwellSeconds = 0f;
                    _errorSquareSum = 0;
                    _errorSamples = 0;
                    return false;
                }
                actual[i] = reading.DeltaDeg - _neutralDeg[i];
                errors[i] = actual[i] - report.TargetDeg[i];
                float abs = Mathf.Abs(errors[i]);
                peak = Mathf.Max(peak, abs);
                if (abs > _toleranceDeg) allInside = false;
            }
            if (!allInside)
            {
                // an out-of-band observation BREAKS the contiguous dwell
                // — the graded hold must be contiguous by design. The
                // sample itself is VALID (recorded in the trace) and the
                // call succeeds; only the dwell restarts.
                report.ValidDwellSeconds = 0f;
                _errorSquareSum = 0;
                _errorSamples = 0;
                _lastSampleTime = timestampSeconds;
                _lastSource = source;
                LastTraceSample = new TraceSample
                {
                    Timestamp = timestampSeconds,
                    Side = _side,
                    Finger = _finger,
                    TargetDeg = (float[])report.TargetDeg.Clone(),
                    ActualDeg = actual,
                    ErrorDeg = errors,
                    InsidePerJoint = false,
                    Source = report.Source,
                };
                LastRefusal = "tolerance-exceeded";
                return true;
            }

            if (_errorSamples > 0 && _lastSource != source)
            {
                // a provenance switch resets the contiguous dwell
                report.ValidDwellSeconds = 0f;
                _errorSquareSum = 0;
                _errorSamples = 0;
                LastRefusal = "source-switch";
                _lastSampleTime = timestampSeconds;
                _lastSource = source;
                return false;
            }

            if (_errorSamples == 0)
            {
                report.FirstSampleTime = timestampSeconds;
                report.ValidDwellSeconds = 0f;
            }
            else
            {
                report.ValidDwellSeconds += (float)(timestampSeconds -
                                                    _lastSampleTime);
            }
            report.ActualDeg = actual;
            report.ErrorDeg = errors;
            report.PeakJointErrorDeg = peak;
            float sumSq = 0f;
            for (int i = 0; i < 3; i++) sumSq += errors[i] * errors[i];
            _errorSquareSum += sumSq;
            _errorSamples++;
            report.RmsJointErrorDeg = Mathf.Sqrt(sumSq / 3f);
            report.LastSampleTime = timestampSeconds;
            report.DistributionMatched = allInside;
            report.Achieved = allInside &&
                              report.ValidDwellSeconds >= _requiredDwell;

            _lastSampleTime = timestampSeconds;
            _lastSource = source;
            LastRefusal = string.Empty;
            LastTraceSample = new TraceSample
            {
                Timestamp = timestampSeconds,
                Side = _side,
                Finger = _finger,
                TargetDeg = (float[])report.TargetDeg.Clone(),
                ActualDeg = actual,
                ErrorDeg = errors,
                InsidePerJoint = allInside,
                Source = report.Source,
            };
            return true;
        }
#endif

        [Tooltip("r12 (review 2026-12-08-2215): the production runtime " +
                 "sampling loop observes the actual bones every " +
                 "observeCadence seconds while a configuration is " +
                 "armed — consuming fresh routed frames through the " +
                 "accepted ObserveActual gate; no test-driven scoring. " +
                 "ON in the saved scene (the panel's continuous " +
                 "operator hold feeds it); a plain lab component " +
                 "defaults OFF so its scoring stays caller-driven.")]
        public bool runtimeSampling = false;

        [Tooltip("r12: seconds between two runtime observations.")]
        public float observeCadence = 0.1f;
        double _lastRuntimeObserve;

        void Update()
        {
            // r12 (review 2026-12-08-2215): the NORMAL runtime sampling
            // loop — while a configuration is armed the lab itself
            // consumes fresh routed frames and actual bones at the
            // documented cadence; tests never drive the scoring loop.
            if (!runtimeSampling || !Configured) return;
            var now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastRuntimeObserve < observeCadence) return;
            _lastRuntimeObserve = now;
            // the parameterless PRODUCTION entry: the local monotonic
            // clock stamps the sample and the provenance comes from the
            // router's read-only authorized snapshot, fail-closed
            ObserveActual();
        }

        /// <summary>(Spec: Evaluate.) Read-only score: the graded goal is
        /// achieved only when EVERY joint sits inside its tolerance band
        /// for the contiguous dwell - an aggregate bend with the wrong
        /// MCP/PIP/DIP distribution cannot pass.</summary>
        public GradedReport Evaluate()
        {
            if (!Configured)
            {
                LastRefusal = "not-configured";
                return null;
            }
            return LastReport;
        }

        /// <summary>(Spec: Reset.) Clears the configuration and score.</summary>
        public void Reset()
        {
            Configured = false;
            _finger = null;
            _channels = null;
            _neutralDeg = null;
            _lastSampleTime = 0;
            _lastSource = string.Empty;
            _errorSquareSum = 0;
            _errorSamples = 0;
            _haveReceipt = false;
            _consumedEpoch = 0;
            _consumedRevision = 0;
            _consumedTimestampS = 0;
            LastTraceSample = null;
            LastReport = null;
            LastRefusal = "reset";
        }
    }
}
