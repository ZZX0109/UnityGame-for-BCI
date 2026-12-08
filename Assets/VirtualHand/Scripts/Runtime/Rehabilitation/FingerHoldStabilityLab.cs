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
using System.Collections;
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
    [DefaultExecutionOrder(-20)]
    public class FingerHoldStabilityLab : MonoBehaviour
    {
        void Awake()
        {
            // r7: with the pair wiring SERIALIZED in the scene, the
            // router's Awake (-5) would claim the scored drivers before
            // any explicit Bind — the lab must calibrate first (the
            // CacheBones public gate refuses claimed writers), so the
            // bind runs at -20, ahead of the router claim.
            if (lab != null && !lab.IsBound) lab.Bind();
        }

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

        [Tooltip("r2 (review 2026-12-08-1115): the approved authorized " +
                 "ingress whose snapshot is the ONLY accepted provenance " +
                 "for a scored sample.")]
        public HandInputRouter authorizedRouter;

        [Tooltip("r2 scene operation: the host used by the keyboard route " +
                 "to admit one fresh authorized MANUAL frame per observed " +
                 "tick while the operator holds the hold key.")]
        public VirtualHandHost authorizationHost;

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
        /// <summary>r9 (review R8): mutually exclusive terminal
        /// outcomes. Achieved holds are not flipped by later
        /// post-completion samples; interrupted holds are not
        /// Achieved.</summary>
        public enum TerminalOutcome
        {
            None = 0,
            /// <summary>dwell completed inside tolerance (terminal).</summary>
            Achieved,
            /// <summary>the operator released after ACHIEVED - a
            /// post-completion event, never an in-trial interruption.
            /// </summary>
            ReleasedAfterAchieved,
            /// <summary>the hold was interrupted before ACHIEVED
            /// (dropout/authorization loss/frozen - reason carries
            /// which).</summary>
            Interrupted,
        }

        public enum InterruptionReason
        {
            None = 0,
            ToleranceExceeded,
            BoneUnavailable,
            NonMonotonicTimestamp,
            SourceSwitch,
            SideSwitch,
            Reset,
            /// <summary>r2: the authorized lane went inactive, was
            /// revoked, or stopped advancing epochs (a stale/replayed
            /// frame can never score).</summary>
            AuthorizationLost,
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

            // r9 (review R8): the TERMINAL outcome is immutable once
            // set - Achieved and Interrupted are mutually exclusive for
            // a scored trial, and the reason that ended the trial is
            // frozen against later post-terminal samples
            public TerminalOutcome Terminal = TerminalOutcome.None;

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
        // r2: the last consumed authorized epoch (samples must advance it)
        long _lastAuthorizedEpoch = -1;
        // r6: the per-epoch routed-revision ledger (replayed evidence
        // within one epoch can never score twice)
        long _lastConsumedRevision = -1;
        // r3: the authorized snapshot's own clock is the dwell clock
        double _lastAuthorizedTime;
        double _lastCallerTime;
        /// <summary>r5 (review R4): the sampling cadence is BOUNDED —
        /// the maximum authorized-sample gap is a fraction of the
        /// required dwell (a hold proven only at endpoints is not a
        /// continuous hold), floored at an absolute 100 ms so very
        /// short dwells still observe a realistic frame cadence.
        /// Recomputed on ConfigureTarget.</summary>
        public float MaxSampleGapSeconds { get; private set; } = 0.1f;

        /// <summary>Absolute cadence floor (seconds): even a sub-second
        /// hold must be sampled at least this often.</summary>
        public const float MinSampleGapSeconds = 0.1f;

        /// <summary>Maximum gap as a fraction of the required dwell.</summary>
        public const float MaxGapDwellFraction = 0.2f;

        void RecomputeSampleCap()
        {
            MaxSampleGapSeconds = Mathf.Max(
                MinSampleGapSeconds, RequiredDwellSeconds *
                MaxGapDwellFraction);
        }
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
                float.IsInfinity(requiredDwellSeconds) ||
                requiredDwellSeconds <= 0f)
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
            // r5 (review R4): bound the sampling cadence to this hold
            RecomputeSampleCap();

            // r6 (review 2026-12-08-1645): the causal chain — the rig the
            // lab SCORES must be exactly the rig the authorized router
            // writes; refuse typed when the router has not claimed the
            // scored driver (its first admitted frame does)
            if (authorizedRouter != null)
            {
                var seated = side == HandSide.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                var routedDriver = authorizedRouter.DriverFor(seated);
                var scoredDriver = side == HandSide.Left
                    ? lab.leftDriver : lab.rightDriver;
                if (routedDriver == null)
                {
                    LastRefusal = "causal-chain-broken: the authorized " +
                                  "router has no claimed driver for " +
                                  side + " (admit the neutral frame first)";
                    return false;
                }
                if (routedDriver != scoredDriver)
                {
                    LastRefusal = "causal-chain-broken: the scored " +
                                  side + " driver is not the router's " +
                                  "claimed write target";
                    return false;
                }
            }

            // r2 (review 2026-12-08-1115): a fresh trial starts from ZERO
            // observational state — the prior trial's last sample time,
            // source and authorized epoch must never leak in (a stale
            // timestamp from trial A must not gate or seed trial B).
            _lastSampleTime = 0;
            _lastSource = string.Empty;
            _driftSquareSum = 0f;
            _driftSamples = 0;
            _lastAuthorizedEpoch = -1;
            _lastConsumedRevision = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            LastTraceSample = null;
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

        /// <summary>Observes ONE actual-bone sample. r3 (review
        /// 2026-12-08-1254): the DWELL clock is the authorized snapshot's
        /// OWN TimestampS — a caller-controlled timestamp can no longer
        /// mint dwell (a time jump can never meet a hold instantly).
        /// The caller time is still validated as a monotonic local
        /// reference, but contributes nothing to the score. A gap beyond
        /// maxSampleGapSeconds between authorized samples interrupts the
        /// hold (the finger state between two distant frames is
        /// unobserved). Invalid-time branches now RESTART the dwell.</summary>
        public bool ObserveActual(double timestampSeconds)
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
                if (r.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                r.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                r.Reason = InterruptionReason.NonMonotonicTimestamp;
                                r.Interrupted = true;
                                r.Terminal = TerminalOutcome.Interrupted;
                }
                r.InterruptionCount++;
                RestartDwell(0);
                return false;
            }
            if (_lastCallerTime > 0 && timestampSeconds < _lastCallerTime)
            {
                LastRefusal = "non-monotonic-timestamp";
                var r0 = LastReport;
                if (r0.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                r0.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                r0.Reason = InterruptionReason.NonMonotonicTimestamp;
                                r0.Interrupted = true;
                                r0.Terminal = TerminalOutcome.Interrupted;
                }
                r0.InterruptionCount++;
                RestartDwell(0);
                return false;
            }

            // ---- authorized provenance gate (r2) ----
            if (authorizedRouter == null)
            {
                LastRefusal = "authorized-router-missing";
                return false;
            }
            var seatedSide = _side == HandSide.Left
                ? SeatedHandSide.Left
                : SeatedHandSide.Right;
            if (!authorizedRouter.TryGetAuthorizedInputSnapshot(
                    seatedSide, out var snap) || !snap.Active)
            {
                var ra = LastReport;
                if (ra.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                ra.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                ra.Reason = InterruptionReason.AuthorizationLost;
                                ra.Interrupted = true;
                                ra.Terminal = TerminalOutcome.Interrupted;
                }
                ra.InterruptionCount++;
                RestartDwell(0);
                LastRefusal = "refused: no active authorized ingress";
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                var rs = LastReport;
                if (rs.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                rs.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                rs.Reason = InterruptionReason.SourceSwitch;
                                rs.Interrupted = true;
                                rs.Terminal = TerminalOutcome.Interrupted;
                }
                rs.InterruptionCount++;
                RestartDwell(0);
                LastRefusal = "refused: authorized source is " + snap.Source +
                              ", not MANUAL";
                return false;
            }
            if (snap.Epoch != _lastAuthorizedEpoch)
            {
                // r6 (review 2026-12-08-1645): production lanes keep a
                // STABLE epoch and advance REVISIONS within it — the
                // per-sample epoch-advance gate contradicted the router's
                // own admission contract. An epoch CHANGE means the lane
                // was lost and recovered (the router enforces strict
                // epoch advance at admission): the discontinuity resets
                // the temporal state and the new epoch scores normally.
                RestartDwell(0);
                _lastAuthorizedEpoch = snap.Epoch;
                _lastConsumedRevision = -1;
            }
            if (snap.RoutedEpoch != snap.Epoch ||
                snap.RoutedRevision != snap.Revision)
            {
                // causal freshness: the scored sample must be the frame
                // the router actually wrote onto the claimed rig — an
                // admitted-but-unrouted frame is not evidence yet
                LastRefusal = "refused: admitted revision " +
                              snap.Revision +
                              " is not the frame routed onto the " +
                              "claimed rig (routed: " +
                              snap.RoutedRevision + ")";
                return false;
            }
            if (snap.Revision <= _lastConsumedRevision)
            {
                LastRefusal = "refused: authorized revision " +
                              snap.Revision +
                              " did not advance within epoch " +
                              snap.Epoch;
                return false;
            }
            _lastConsumedRevision = snap.Revision;
            // r4 (review 2026-12-08-1315): the DWELL clock is the lab's
            // OWN trusted monotonic RECEIPT clock — Time.
            // realtimeSinceStartupAsDouble at the moment the sample is
            // consumed. The frame's TimestampS comes from a producer
            // clock domain the lab cannot trust: two back-to-back
            // admitted frames may carry spoofed timestamps separated by
            // the whole required dwell. The frame timestamp is therefore
            // only CROSS-VALIDATED against the receipt clock (domain
            // skew beyond MaxSampleGapSeconds refuses); it never
            // contributes to dwell math.
            var frameTime = snap.TimestampS;
            if (double.IsNaN(frameTime) || double.IsInfinity(frameTime))
            {
                var rt = LastReport;
                if (rt.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                rt.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                rt.Reason = InterruptionReason.NonMonotonicTimestamp;
                                rt.Interrupted = true;
                                rt.Terminal = TerminalOutcome.Interrupted;
                }
                rt.InterruptionCount++;
                RestartDwell(0);
                LastRefusal = "refused: invalid authorized timestamp " +
                              frameTime;
                return false;
            }
            var authorizedTime = Time.realtimeSinceStartupAsDouble;
            if (authorizedTime <= 0 ||
                (_lastAuthorizedTime > 0 &&
                 authorizedTime < _lastAuthorizedTime))
            {
                var rt2 = LastReport;
                if (rt2.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                rt2.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                rt2.Reason = InterruptionReason.NonMonotonicTimestamp;
                                rt2.Interrupted = true;
                                rt2.Terminal = TerminalOutcome.Interrupted;
                }
                rt2.InterruptionCount++;
                RestartDwell(0);
                LastRefusal = "refused: non-monotonic receipt clock " +
                              authorizedTime;
                return false;
            }
            // r4 cross-validation: |frame clock − receipt clock| beyond
            // the cap means the producer clock domain is unusable for
            // this hold (spoofed or drifting) — fail closed
            var skew = frameTime > authorizedTime
                ? frameTime - authorizedTime
                : authorizedTime - frameTime;
            if (skew > MaxSampleGapSeconds)
            {
                var rs = LastReport;
                if (rs.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                rs.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                rs.Reason = InterruptionReason.NonMonotonicTimestamp;
                                rs.Interrupted = true;
                                rs.Terminal = TerminalOutcome.Interrupted;
                }
                rs.InterruptionCount++;
                RestartDwell(0);
                LastRefusal = "refused: authorized frame clock skew " +
                              skew.ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s exceeds cap " + MaxSampleGapSeconds +
                              "s (untrusted producer clock domain)";
                return false;
            }
            // r3: a gap beyond the cap means the finger state in between
            // was never observed — the contiguous dwell cannot jump it
            if (_lastAuthorizedTime > 0 &&
                authorizedTime - _lastAuthorizedTime > MaxSampleGapSeconds)
            {
                var rg = LastReport;
                if (rg.Achieved)
                                {
                                // r9: post-completion samples never flip an
                                // achieved hold into an interruption
                                rg.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                }
                else
                                {
                                rg.Reason = InterruptionReason.ToleranceExceeded;
                                rg.Interrupted = true;
                                rg.Terminal = TerminalOutcome.Interrupted;
                }
                rg.InterruptionCount++;
                RestartDwell(0);
                LastRefusal = "refused: authorized-sample gap " +
                              (authorizedTime -
                               _lastAuthorizedTime).ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s exceeds cap " + MaxSampleGapSeconds +
                              "s (unobserved interval)";
                return false;
            }
            _lastAuthorizedEpoch = snap.Epoch;
            _lastSource = snap.Source.ToString();
            var report = LastReport;
            double dwellNow = authorizedTime;
            double gap = _lastAuthorizedTime > 0
                ? authorizedTime - _lastAuthorizedTime
                : 0.0;

            // read the REAL bones, per channel
            var actual = new float[_channels.Length];
            float drift = 0f;
            for (int i = 0; i < _channels.Length; i++)
            {
                var reading = lab.ReadDrivenJoint(_side, _channels[i]);
                if (!reading.Valid)
                {
                    // r10 (review R9): a post-completion bone-invalid
                    // sample never flips an achieved hold into an
                    // interruption - single terminal outcome
                    if (report.Achieved)
                    {
                        report.Terminal =
                            TerminalOutcome.ReleasedAfterAchieved;
                    }
                    else
                    {
                        report.Reason =
                            InterruptionReason.BoneUnavailable;
                        report.Interrupted = true;
                        report.Terminal = TerminalOutcome.Interrupted;
                    }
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
                    report.FirstSampleTime = dwellNow;
                    report.ValidDwellSeconds = 0f;
                }
                else
                {
                    // r3: elapsed comes from the AUTHORIZED snapshot clock
                    // (capped gap already refused above)
                    report.ValidDwellSeconds += (float)gap;
                }
                report.PeakDriftDeg = Mathf.Max(report.PeakDriftDeg, drift);
                _driftSquareSum += drift * drift;
                _driftSamples++;
                report.RmsDriftDeg = Mathf.Sqrt(
                    _driftSquareSum / _driftSamples);
                report.LastSampleTime = dwellNow;
                // r9: ACHIEVED is a LATCH - once true it stays true for
                // the trial (RestartDwell zeroes the live dwell counter
                // but can never un-achieve a completed hold)
                if (!report.Achieved)
                    report.Achieved = report.ValidDwellSeconds >=
                                      RequiredDwellSeconds;
                if (report.Achieved)
                {
                    // r9: ACHIEVED is TERMINAL - the dwell threshold is
                    // crossed inside tolerance, so the trial ends here
                    // and later samples can never flip the outcome.
                    // An earlier in-trial dropout is superseded: the
                    // recovered hold completed, so the terminal reads
                    // Achieved, never Interrupted
                    report.Terminal = TerminalOutcome.Achieved;
                    report.Interrupted = false;
                    report.Reason = InterruptionReason.None;
                }
                LastRefusal = string.Empty;
            }
            else if (report.Terminal == TerminalOutcome.Achieved)
            {
                // r9: a post-completion release (the operator opened
                // the finger after ACHIEVED) - recorded as a distinct
                // terminal outcome, never as an in-trial interruption:
                // Achieved && Interrupted is impossible for a scored
                // trial
                report.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                LastRefusal = "released-after-achieved";
            }
            else if (report.Achieved)
            {
                // r9 (review R8): a tolerance exit AFTER the dwell
                // threshold was crossed is a POST-COMPLETION RELEASE -
                // the terminal stays Achieved, never Interrupted
                report.Terminal = TerminalOutcome.ReleasedAfterAchieved;
                LastRefusal = "released-after-achieved";
            }
            else
            {
                // dropout: outside tolerance BEFORE achievement -
                // interrupt, restart dwell (recoverable: a later
                // in-tolerance streak re-accrues the dwell; the
                // Interrupted flag marks the trial history)
                report.Reason = InterruptionReason.ToleranceExceeded;
                if (!report.Interrupted)
                {
                    report.Interrupted = true;
                    report.Terminal = TerminalOutcome.Interrupted;
                }
                report.InterruptionCount++;
                RestartDwell(timestampSeconds);
                LastRefusal = "tolerance-exceeded " +
                    drift.ToString("0.###", CultureInfo.InvariantCulture) +
                    " deg";
            }

            _lastSampleTime = timestampSeconds;
            _lastCallerTime = timestampSeconds;
            _lastAuthorizedTime = dwellNow;
            LastTraceSample = new TraceSample
            {
                Timestamp = dwellNow,
                Side = _side,
                Finger = _finger,
                TargetDeg = (float[])_targetDeg.Clone(),
                ActualDeltaDeg = actual,
                DriftDeg = drift,
                InsideTolerance = inside,
                // r2: provenance is the CONSUMED authorized frame identity,
                // never a caller label
                Source = "authorized:" + snap.Source + "@epoch=" +
                         snap.Epoch,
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
            // r3: the authorized dwell clock restarts too — a new
            // contiguous window must OPEN on the next in-tolerance sample
            _lastAuthorizedTime = 0;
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
            if (_trialRoutine != null)
            {
                StopCoroutine(_trialRoutine);
                _trialRoutine = null;
                _trialGeneration++;
            }
            _targetDeg = null;
            _neutralDeg = null;
            _driftSquareSum = 0;
            _driftSamples = 0;
            _lastSampleTime = 0;
            _lastSource = string.Empty;
            _lastAuthorizedEpoch = -1;
            _lastConsumedRevision = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            _sceneRevision = 0;
            LastTraceSample = null;
            LastReport = null;
            LastRefusal = "reset";
        }

        // ---- r2 operator layer: the saved scene's own keyboard route ----
        // Space held = the operator's CONTINUOUS voluntary authorization:
        // each tick admits one fresh authorized MANUAL frame (advancing
        // epoch) and observes. Releasing the key stops fresh frames, so
        // scoring fail-closes on the next tick (stale epoch) — an honest
        // release can never be mistaken for a scored hold.
        long _sceneRevision;

        TextMesh _display;

        /// <summary>r8: the live display text (idle or score state) so
        /// the acceptance test can assert the readout content without
        /// touching internals.</summary>
        public string LastDisplayText => _display != null
            ? _display.text : string.Empty;

        /// <summary>Admits one fresh authorized MANUAL frame on the
        /// operator's behalf (scene keyboard route). Returns false when
        /// the ingress is not wired or the frame is refused.</summary>
        public bool AdmitOperatorFrame()
        {
            return AdmitOperatorFrame(_side);
        }

        /// <summary>r8: the side-explicit variant — the trial coroutine
        /// uses the trial's side, because the stored _side only flips at
        /// ConfigureTarget and the claim frame precedes it.</summary>
        public bool AdmitOperatorFrame(HandSide side)
        {
            if (authorizationHost == null || authorizedRouter == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return false;
            }
            // r6: ONE stable epoch, strictly advancing revisions, and the
            // frame carries the lab's CURRENT stored intent (20-channel
            // frozen contract) — a zero-controls frame would be routed
            // onto the claimed rig and overwrite the hold pose each tick
            _sceneRevision++;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = lab.GetControl(side, c);
            var frame = new AuthorizedHandInputFrame(
                side == HandSide.Left ? SeatedHandSide.Left
                    : SeatedHandSide.Right,
                AuthorizedHandInputSource.Manual,
                "hold-stability.operator", 1L, _sceneRevision,
                Time.realtimeSinceStartupAsDouble, controls);
            return authorizationHost.TrySubmitAuthorizedInput(
                _operatorGrant, in frame, out var _);
        }

        AuthorizedHandInputGrant _operatorGrant;

        // ---- r5/r6 operator layer: the saved scene's documented
        // keyboard scheme. r6 (review 2026-12-08-1645): the operator can
        // pick the side AND the finger (an unseen choice) in-scene:
        //   L / R ......... select LEFT / RIGHT hand
        //   1 2 3 4 5 ..... select thumb/index/middle/ring/little
        //   Return ........ start the measured hold trial
        //   Escape ........ reset everything
        // Update maps Input.GetKeyDown 1:1 onto the public HandleKey —
        // the very method tests drive (batchmode has no native input
        // stack), so the tested path IS the human key path.

        HandSide _selSide = HandSide.Right;
        string _selFinger;
        // r7 (review 2026-12-08-1919): the running operator trial is
        // CANCELABLE — a generation token invalidates the coroutine
        // after every yield, and ESC/point change stops routing,
        // scoring and trace writes immediately
        Coroutine _trialRoutine;
        long _trialGeneration;

        /// <summary>True while an operator trial coroutine is running.
        /// </summary>
        public bool TrialRunning => _trialRoutine != null;

        /// <summary>Operator-specified hold target in bone degrees (null
        /// = measure the half-curl default). Set by SetOperatorPlan.
        /// </summary>
        public float[] OperatorTargetDeg { get; private set; }

        /// <summary>Operator-specified dwell seconds (null = default).
        /// </summary>
        public float? OperatorDwellSeconds { get; private set; }

        /// <summary>Operator-specified tolerance in degrees (null =
        /// default).</summary>
        public float? OperatorToleranceDeg { get; private set; }

        /// <summary>Specifies the operator hold plan (typed-checked at
        /// StartOperatorTrial); null clears back to the defaults.</summary>
        public void SetOperatorPlan(float[] channelTargetDeg,
            float toleranceDeg, float dwellSeconds)
        {
            OperatorTargetDeg = channelTargetDeg;
            OperatorToleranceDeg = toleranceDeg;
            OperatorDwellSeconds = dwellSeconds;
        }

        // ---- r8 (review MSG-CODEX-GLM-H17-138-REWORK-20261208-2015):
        // REAL saved-scene operator controls for the plan parameters —
        // the review flagged that target angles/tolerance/dwell were
        // only reachable through the test-only SetOperatorPlan direct
        // call. Q/W/E cycle them on the keyboard, so a human operator
        // can make the unseen plan choice IN the saved scene.
        //
        /// <summary>r8: the LEGAL per-joint target angles (deg) the Q
        /// key cycles through — applied to the selected finger's
        /// MCP/PIP/DIP alike, the rehab-table fixed-angle convention.
        /// </summary>
        public static readonly float[] LegalTargetAnglesDeg =
            { 15f, 30f, 45f, 60f, 75f };

        /// <summary>r8: the legal tolerance values (deg) the W key
        /// cycles through.</summary>
        public static readonly float[] LegalTolerancesDeg =
            { 4f, 6f, 8f, 10f };

        /// <summary>r8: the legal dwell values (s) the E key cycles
        /// through.</summary>
        public static readonly float[] LegalDwellSeconds =
            { 0.2f, 0.5f, 1.0f, 2.0f };

        int _targetIdx = 1;   // default 30 deg
        int _toleranceIdx = 2; // default 8 deg
        int _dwellIdx = 0;     // default 0.2 s
        bool _planPicked;

        /// <summary>The per-joint target angle (deg) currently picked
        /// with the Q key.</summary>
        public float SelectedTargetDeg =>
            LegalTargetAnglesDeg[_targetIdx];

        /// <summary>The tolerance (deg) currently picked with W.</summary>
        public float SelectedToleranceDeg =>
            LegalTolerancesDeg[_toleranceIdx];

        /// <summary>The dwell (s) currently picked with E.</summary>
        public float SelectedDwellSeconds => LegalDwellSeconds[_dwellIdx];

        /// <summary>True once the operator has picked the plan on the
        /// keyboard (Q/W/E); the measured half-curl default applies
        /// until then.</summary>
        public bool PlanPicked => _planPicked;

        void CyclePlanKey(int keyIdx)
        {
            CancelTrial();
            switch (keyIdx)
            {
                case 0:
                    _targetIdx = (_targetIdx + 1) %
                        LegalTargetAnglesDeg.Length;
                    break;
                case 1:
                    _toleranceIdx = (_toleranceIdx + 1) %
                        LegalTolerancesDeg.Length;
                    break;
                default:
                    _dwellIdx = (_dwellIdx + 1) % LegalDwellSeconds.Length;
                    break;
            }
            _planPicked = true;
            OperatorTargetDeg = new[]
            {
                LegalTargetAnglesDeg[_targetIdx],
                LegalTargetAnglesDeg[_targetIdx],
                LegalTargetAnglesDeg[_targetIdx],
            };
            OperatorToleranceDeg = LegalTolerancesDeg[_toleranceIdx];
            OperatorDwellSeconds = LegalDwellSeconds[_dwellIdx];
            PushIdleStatus();
        }

        /// <summary>The hand the keyboard controls currently target.
        /// </summary>
        public HandSide SelectedSide => _selSide;

        /// <summary>The finger the keyboard controls currently target.
        /// </summary>
        public string SelectedFinger => _selFinger;

        void Update()
        {
            // (re)issue the operator grant lazily — the ingress may be
            // wired at build time or by a test at any point
            if (_operatorGrant == null && authorizationHost != null)
            {
                authorizationHost.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "hold-stability.operator", out _operatorGrant, out _);
            }

            if (Input.GetKeyDown(KeyCode.L)) HandleKey(KeyCode.L);
            if (Input.GetKeyDown(KeyCode.R)) HandleKey(KeyCode.R);
            foreach (var k in new[]
                     {
                         KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
                         KeyCode.Alpha4, KeyCode.Alpha5,
                     })
                if (Input.GetKeyDown(k)) HandleKey(k);
            if (Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter))
                HandleKey(KeyCode.Return);
            if (Input.GetKeyDown(KeyCode.Escape)) HandleKey(KeyCode.Escape);
            if (Input.GetKeyDown(KeyCode.Q)) HandleKey(KeyCode.Q);
            if (Input.GetKeyDown(KeyCode.W)) HandleKey(KeyCode.W);
            if (Input.GetKeyDown(KeyCode.E)) HandleKey(KeyCode.E);
            if (Input.GetKey(KeyCode.Space)) OperatorHoldTick();

            RefreshDisplay();
        }

        /// <summary>Processes one key press through the documented
        /// scheme (the same mapping Update performs).</summary>
        public void HandleKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.L:
                case KeyCode.R:
                    // r7: BOTH L and R select sides (R no longer resets;
                    // reset lives on Escape/Reset key)
                    CancelTrial();
                    _selSide = key == KeyCode.L
                        ? HandSide.Left : HandSide.Right;
                    PushIdleStatus();
                    break;
                case KeyCode.Alpha1: PickFinger("thumb"); break;
                case KeyCode.Alpha2: PickFinger("index"); break;
                case KeyCode.Alpha3: PickFinger("middle"); break;
                case KeyCode.Alpha4: PickFinger("ring"); break;
                case KeyCode.Alpha5: PickFinger("little"); break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (_operatorGrant == null && authorizationHost != null)
                    {
                        authorizationHost.TryAuthorizeSoftwareInput(
                            AuthorizedHandInputSource.Manual,
                            "hold-stability.operator", out _operatorGrant,
                            out _);
                    }
                    if (string.IsNullOrEmpty(_selFinger))
                    {
                        LastStartRefusal =
                            "pick-a-finger-with-1-to-5 first";
                        PushIdleStatus();
                        break;
                    }
                    StartOperatorTrial(_selSide, _selFinger);
                    break;
                case KeyCode.Escape:
                    // r7: ESC cancels the running trial AND resets
                    CancelTrial();
                    Reset();
                    PushIdleStatus();
                    break;
                // r8 (review 2026-12-08-2015): Q/W/E cycle the operator
                // plan — per-joint target angle, tolerance, dwell — on
                // the keyboard, in the saved scene, no test-only API
                case KeyCode.Q: CyclePlanKey(0); break;
                case KeyCode.W: CyclePlanKey(1); break;
                case KeyCode.E: CyclePlanKey(2); break;
            }
        }

        void PickFinger(string name)
        {
            CancelTrial();
            _selFinger = name;
            PushIdleStatus();
        }

        /// <summary>r7: cancels a running operator trial — stops the
        /// coroutine, revokes the operator grant (no further routing),
        /// resets the observer (no further scoring) and marks the trace
        /// cancelled (no success writes after ESC).</summary>
        public void CancelTrial()
        {
            if (_trialRoutine != null)
            {
                StopCoroutine(_trialRoutine);
                _trialRoutine = null;
            }
            _trialGeneration++;
            if (authorizationHost != null && _operatorGrant != null)
            {
                authorizationHost.RevokeAuthorizedInput(_operatorGrant);
                _operatorGrant = null;
            }
            if (HoldConfigured)
                Reset();
            _traceCancelled = true;
        }

        /// <summary>The idle (pre-trial) readout: the control scheme and
        /// the current keyboard pick.</summary>
        void PushIdleStatus()
        {
            if (_display == null) RefreshDisplay();
            if (_display == null) return;
            _display.text = "HOLD STABILITY\n" +
                "keys: L/R hand | 1-5 finger | Q target | W tol | E dwell" +
                " | ENTER start | ESC cancel\n" +
                "side=" + _selSide +
                "  finger=[" + (_selFinger ?? "-") + "]" +
                (_planPicked
                    ? "  plan: tgt=" + SelectedTargetDeg.ToString("0") +
                      "deg tol=" + SelectedToleranceDeg.ToString("0") +
                      "deg dwell=" + SelectedDwellSeconds.ToString("0.0") + "s"
                    : "  plan: measured half-curl default") +
                (TrialRunning ? "  TRIAL RUNNING" : "");
        }

        /// <summary>The keyboard start refusal (typed).</summary>
        public string LastStartRefusal { get; private set; } = string.Empty;
        bool _traceCancelled;

        /// <summary>One operator hold tick: admit a fresh authorized
        /// frame on the operator's behalf and observe. This is the exact
        /// body the Space-held branch of Update runs.</summary>
        public bool OperatorHoldTick()
        {
            if (!HoldConfigured || _operatorGrant == null) return false;
            // r8 ORDERING: observe the PREVIOUSLY admitted frame first
            // (admission resets the lane's routed revision; the frame
            // admitted here routes on a later router tick)
            bool observed = ObserveActual(Time.realtimeSinceStartupAsDouble);
            AdmitOperatorFrame();
            return observed;
        }

        /// <summary>Public pair wiring surface for the saved-scene
        /// operator route (the production ControllerHandPair wiring the
        /// router claims the scored drivers through).</summary>
        public ControllerHandPair pair;

        /// <summary>Full operator trial for an unseen side+finger choice:
        /// claims the scored drivers through the production pair wiring,
        /// measures the real per-channel target through routed intent,
        /// configures on the settled neutral and holds through routed
        /// frames until achieved (or ~400 samples). Coroutine.</summary>
        /// <summary>r7: starts the operator trial as a TRACKED
        /// coroutine (cancelable); typed refusal for a re-entry while
        /// one is running.</summary>
        public bool StartOperatorTrial(HandSide side, string finger)
        {
            if (TrialRunning)
            {
                LastStartRefusal = "trial-already-running";
                return false;
            }
            _traceCancelled = false;
            _trialGeneration++;
            _trialRoutine = StartCoroutine(OperatorTrial(side, finger));
            return true;
        }

        IEnumerator OperatorTrial(HandSide side, string finger)
        {
            long generation = _trialGeneration;
            if (pair == null)
            {
                LastStartRefusal = "operator-pair-wiring-missing";
                _trialRoutine = null;
                yield break;
            }
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;
            if (_operatorGrant == null && authorizationHost != null)
            {
                authorizationHost.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "hold-stability.operator", out _operatorGrant, out _);
            }
            if (_operatorGrant == null)
            {
                LastStartRefusal = "operator-grant-unavailable";
                _trialRoutine = null;
                yield break;
            }

            // neutral claim frame: the router claims the scored drivers.
            // r8: the claim frame carries the TRIAL's side — the stored
            // _side still holds the previous trial's side until
            // ConfigureTarget runs, and a Left frame cannot claim for a
            // Right trial.
            if (!AdmitOperatorFrame(side))
            {
                LastStartRefusal = "claim-frame-refused";
                _trialRoutine = null;
                yield break;
            }
            yield return OperatorSettle(side);
            if (_trialGeneration != generation) yield break;

            // r7: the OPERATOR may specify the plan (legal target in
            // bone degrees, tolerance, dwell); the measured half-curl
            // default applies only without a plan
            float[] planTarget;
            float planTolerance;
            float planDwell;
            if (OperatorTargetDeg != null)
            {
                planTarget = OperatorTargetDeg;
                planTolerance = OperatorToleranceDeg ?? 8f;
                planDwell = OperatorDwellSeconds ?? 0.3f;
            }
            else
            {
                // measure: half-curl intent through the store, converge,
                // read the REAL deltas, restore
                SetHoldIntent(side, 0.5f);
                if (!AdmitOperatorFrame(side))
                {
                    LastStartRefusal = "measure-frame-refused";
                    _trialRoutine = null;
                    yield break;
                }
                yield return OperatorSettle(side);
                if (_trialGeneration != generation) yield break;
                var channels = FingerChannels[finger];
                planTarget = new float[3];
                for (int i = 0; i < 3; i++)
                {
                    var r = lab.ReadDrivenJoint(side, channels[i]);
                    planTarget[i] = r.Valid ? r.DeltaDeg : 0f;
                }
                SetHoldIntent(side, 0f);
                if (!AdmitOperatorFrame(side))
                {
                    LastStartRefusal = "restore-frame-refused";
                    _trialRoutine = null;
                    yield break;
                }
                yield return OperatorSettle(side);
                if (_trialGeneration != generation) yield break;
                planTolerance = 8f;
                planDwell = 0.3f;
            }

            if (!ConfigureTarget(side, finger, planTarget, planTolerance,
                    planDwell))
            {
                LastStartRefusal = "configure-refused " + LastRefusal;
                _trialRoutine = null;
                yield break;
            }

            // r8: the hold intent must actually REACH the operator's
            // target angle — a fixed half-curl undershoots targets
            // above the half-curl angle (and overshoots below it).
            // Calibrate the per-joint deg-per-flexion scale ONCE (full
            // curl through the routed lane), then convert the target
            // angles into per-joint intent flexions.
            var holdChannels = FingerChannels[finger];
            SetHoldIntent(side, 1f);
            if (!AdmitOperatorFrame(side))
            {
                LastStartRefusal = "calibration-frame-refused";
                _trialRoutine = null;
                yield break;
            }
            yield return OperatorSettle(side);
            if (_trialGeneration != generation) yield break;
            var holdFlexions = new float[holdChannels.Length];
            for (int i = 0; i < holdChannels.Length; i++)
            {
                var r = lab.ReadDrivenJoint(side, holdChannels[i]);
                var fullCurl = r.Valid ? r.DeltaDeg : 0f;
                // linear flexion->angle model: target/full-curl fraction
                holdFlexions[i] = fullCurl > 0.01f
                    ? Mathf.Clamp01(planTarget[i] / fullCurl)
                    : 0.5f;
            }
            // restore neutral before the scored hold
            SetHoldIntent(side, 0f);
            if (!AdmitOperatorFrame(side))
            {
                LastStartRefusal = "calibration-restore-refused";
                _trialRoutine = null;
                yield break;
            }
            yield return OperatorSettle(side);
            if (_trialGeneration != generation) yield break;

            // hold loop: fresh routed frames on the stable epoch; the
            // generation check after EVERY yield stops routing/scoring
            // the moment the trial is cancelled (ESC or a new pick).
            // r8 ORDERING: observe FIRST (the frame admitted in the
            // previous iteration has been routed by router.Update
            // during the yield), THEN admit the next frame — admitting
            // resets the lane's routed revision, so an admit-then-
            // observe in the same tick can never score.
            for (int i = 0; i < holdChannels.Length; i++)
                lab.SetFlexionControl(side, holdChannels[i],
                    holdFlexions[i]);
            for (int sample = 0; sample < 400; sample++)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                if (_trialGeneration != generation) yield break;
                if (ObserveActual(Time.realtimeSinceStartupAsDouble))
                {
                    if (EvaluateHold().Achieved) break;
                }
                if (_trialGeneration != generation) yield break;
                AdmitOperatorFrame(side);
            }
            if (_trialGeneration != generation) yield break;
            LastStartRefusal = string.Empty;
            if (!_traceCancelled)
                WriteTraceFile();
            _trialRoutine = null;
        }

        IEnumerator OperatorSettle(HandSide side)
        {
            float last = float.NaN;
            int stable = 0;
            for (int i = 0; i < 40; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                float s = 0f;
                for (int ch = 0; ch < HandJointLab.FlexionChannelCount; ch++)
                {
                    var r = lab.ReadDrivenJoint(side, ch);
                    if (r.Valid) s += Mathf.Abs(r.DeltaDeg);
                }
                if (Mathf.Abs(s - last) < 0.05f)
                {
                    if (++stable >= 3) break;
                }
                else stable = 0;
                last = s;
            }
        }

        /// <summary>Stores the hold intent for the CONFIGURED finger's
        /// three channels (0..1) — the next authorized frame carries it
        /// through the routed composer (claimed drivers refuse the
        /// lab's direct write; the STORE is the intent surface).
        /// Pre-configure trials use the finger's channel triplet.</summary>
        void SetHoldIntent(HandSide side, float flex)
        {
            int[] channels = _channels;
            if (channels == null)
            {
                if (string.IsNullOrEmpty(_selFinger) ||
                    !FingerChannels.TryGetValue(_selFinger,
                        out var sel))
                    return;
                channels = sel;
            }
            for (int i = 0; i < channels.Length; i++)
                lab.SetFlexionControl(side, channels[i], flex);
        }

        /// <summary>Writes the last trace sample to
        /// evidence/GLM-H17-138/trace.json (machine-readable).</summary>
        public string WriteTraceFile()
        {
            if (LastTraceSample == null) return string.Empty;
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-138");
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "trace.json");
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"task\": \"GLM-H17-138\"");
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation, ");
            sb.Append("no patient measurement or clinical claim\"");
            sb.Append(", \"sample\": {\"timestamp\": ")
              .Append(LastTraceSample.Timestamp
                  .ToString("0.###", System.Globalization.CultureInfo
                      .InvariantCulture));
            sb.Append(", \"side\": \"").Append(LastTraceSample.Side)
              .Append('"');
            sb.Append(", \"finger\": \"").Append(LastTraceSample.Finger)
              .Append('"');
            sb.Append(", \"source\": \"")
              .Append(LastTraceSample.Source).Append('"');
            sb.Append(", \"driftDeg\": ")
              .Append(LastTraceSample.DriftDeg
                  .ToString("0.###", System.Globalization.CultureInfo
                      .InvariantCulture));
            sb.Append(", \"insideTolerance\": ")
              .Append(LastTraceSample.InsideTolerance.ToString()
                  .ToLowerInvariant());
            sb.Append("}}");
            System.IO.File.WriteAllText(path, sb.ToString());
            return path;
        }

        void RefreshDisplay()
        {
            if (_display == null)
            {
                var go = transform.Find("HoldDisplay");
                if (go == null)
                {
                    var created = new GameObject("HoldDisplay");
                    created.transform.SetParent(transform, false);
                    created.transform.localPosition =
                        new Vector3(0f, 0.25f, 0f);
                    var mesh = created.AddComponent<TextMesh>();
                    mesh.fontSize = 48;
                    mesh.characterSize = 0.0045f;
                    mesh.anchor = TextAnchor.UpperCenter;
                    mesh.color = Color.white;
                    // identity: readable from the -z evidence camera
                    _display = mesh;
                }
                else
                {
                    _display = go.GetComponent<TextMesh>();
                }
            }
            if (_display == null) return;
            var r = LastReport;
            string state;
            if (!HoldConfigured || r == null)
                state = "hold: not configured";
            else
            {
                // r6: per-channel TARGET vs ACTUAL in bone degrees
                string tgt = "", act = "";
                for (int i = 0; i < _channels.Length; i++)
                {
                    var rd = lab.ReadDrivenJoint(_side, _channels[i]);
                    var actual = rd.Valid
                        ? rd.DeltaDeg - _neutralDeg[i]
                        : float.NaN;
                    tgt += _targetDeg[i].ToString("0.0") +
                           (i < 2 ? "/" : "");
                    act += actual.ToString("0.0") + (i < 2 ? "/" : "");
                }
                state = "hold: " + _side + "/" + _finger +
                        "\ntgt=" + tgt + " act=" + act +
                        "\ndwell " +
                        r.ValidDwellSeconds.ToString("0.00") +
                        "/" + r.RequiredDwellSeconds.ToString("0.0") +
                        "s drift " + r.PeakDriftDeg.ToString("0.0") +
                        " deg" +
                        // r9 (review R8): mutually exclusive terminal
                        // outcomes - Achieved && Interrupted cannot
                        // both show for a scored trial
                        (r.Terminal == TerminalOutcome.Achieved
                            ? " ACHIEVED"
                            : r.Terminal ==
                              TerminalOutcome.ReleasedAfterAchieved
                                ? " ACHIEVED released-after"
                                : r.Interrupted
                                    ? " interrupted:" + r.Reason
                                    : "") +
                        "\nsource=" + _lastSource + " (routed)";
            }
            _display.text = state + "\nprovenance: authorized MANUAL " +
                            "actual-bone (software only, no patient " +
                            "measurement)\n" + LastRefusal +
                            "\nL/R hand 1-5 finger Q/W/E plan ENTER " +
                            "hold ESC reset";
        }
    }
}
