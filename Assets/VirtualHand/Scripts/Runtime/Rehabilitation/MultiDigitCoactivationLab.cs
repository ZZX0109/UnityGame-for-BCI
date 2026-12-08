// GLM-H17-139: multi-digit COACTIVATION observer on the accepted
// actual-bone readback seam (HandJointLab.ReadDrivenJoint, the same
// single-writer route the accepted diagnostics use). The operator
// selects TWO or THREE target digits and per-digit target offsets (in
// ACTUAL BONE DEGREES from the measured neutral); the lab scores every
// target separately and requires the targets to be simultaneously
// valid within a configurable onset window, while NON-TARGET digits
// stay near neutral (their angular leakage is measured and penalized).
// Provenance: every scored sample consumes the authorized router's own
// snapshot (typed MANUAL source) and the dwell is clocked by the lab's
// own trusted receipt clock — the frame clock is never trusted.
// r3 (review 2026-12-08-1521) the provenance is CAUSAL: production
// lanes keep a STABLE epoch and advance REVISIONS within it, and the
// router only writes the rig it has claimed — so a scored sample must
// (a) stay within one epoch (an epoch change resets temporal state),
// (b) be the frame the router actually routed ONTO the claimed rig
// (RoutedRevision == Revision) and (c) advance the per-epoch revision
// ledger (no replayed or duplicate evidence). ConfigureCoactivation
// additionally refuses when the scored driver is not the router's
// claimed write target. A stuck target digit, a wrong side,
// command-only motion or a whole-hand fist can never pass. Observer
// only — no control write, no second bone writer. Software
// simulation only; no patient measurement.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class MultiDigitCoactivationLab : MonoBehaviour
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

        [Tooltip("r1: the approved authorized input ingress whose " +
                 "read-only snapshot is the ONLY accepted provenance.")]
        public HandInputRouter authorizedRouter;

        [Tooltip("Maximum |target offset| from the measured neutral, in " +
                 "degrees of actual local-bone delta, per channel.")]
        public float maxTargetDeg = 90f;

        [Tooltip("Angular leakage a NON-TARGET digit may show (degrees, " +
                 "summed over its channels) before it is penalized.")]
        public float nonTargetLeakageToleranceDeg = 12f;

        /// <summary>One configured target digit's live score.</summary>
        public sealed class DigitScore
        {
            public string Finger;
            public int[] Channels;
            public float[] TargetDeg;        // neutral-relative
            public float[] NeutralDeg;       // measured at configure
            public bool Reached;             // inside tolerance this trial
            public float LastErrorDeg = -1f; // per-digit angle error
            public double FirstInsideReceipt = -1;
            public bool Stuck;               // never moved this trial
        }

        /// <summary>The configured coactivation trial plus live score.
        /// </summary>
        public sealed class CoactivationReport
        {
            public HandSide Side;
            public List<DigitScore> Targets = new List<DigitScore>();
            public float ToleranceDeg;
            public float RequiredDwellSeconds;
            public float OnsetWindowSeconds;

            public bool Achieved;
            public float ValidDwellSeconds;
            public float OnsetSkewSeconds = -1f; // spread of first-inside
            public float NonTargetLeakageDeg;    // worst non-target digit
            public bool Penalized;               // non-target leakage hit

            public string Source => "actual-bone-deg (target-relative)";
        }

        public string LastRefusal { get; private set; } = string.Empty;
        public CoactivationReport Report { get; private set; }
        public bool Configured { get; private set; }

        HandSide _side;
        List<string> _nonTargets = new List<string>();
        long _lastAuthorizedEpoch = -1;
        long _lastConsumedRevision = -1; // r3: per-epoch routed-revision ledger
        double _lastAuthorizedTime;
        double _lastCallerTime;
        float _driftSquareSum;
        int _driftSamples;

        /// <summary>Maximum authorized-sample gap (seconds) a contiguous
        /// hold may jump; beyond it the interval is unobserved.</summary>
        public float MaxSampleGapSeconds = 2f;

        /// <summary>(Spec: Configure.) Arms an operator-chosen
        /// coactivation trial: any legal TWO or THREE target digits with
        /// per-digit channel target offsets in ACTUAL BONE DEGREES from
        /// the measured neutral (captured now from the real bones), the
        /// shared tolerance, the required simultaneous dwell and the
        /// onset window inside which all targets must first reach. Typed
        /// refusal for any unsupported configuration.</summary>
        public bool ConfigureCoactivation(HandSide side,
            string[] fingers, float[][] channelTargetsDeg,
            float toleranceDeg, float requiredDwellSeconds,
            float onsetWindowSeconds)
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
            if (fingers == null || channelTargetsDeg == null ||
                fingers.Length != channelTargetsDeg.Length ||
                fingers.Length < 2 || fingers.Length > 3)
            {
                LastRefusal = "target-set-must-be-2-or-3-digits";
                return false;
            }
            var scores = new List<DigitScore>();
            var chosen = new List<string>();
            for (int f = 0; f < fingers.Length; f++)
            {
                var name = fingers[f];
                if (string.IsNullOrEmpty(name) ||
                    !FingerChannels.TryGetValue(
                        name.Trim().ToLowerInvariant(), out var channels))
                {
                    LastRefusal = "unknown-finger " + (name ?? "null");
                    return false;
                }
                if (chosen.Contains(name.Trim().ToLowerInvariant()))
                {
                    LastRefusal = "duplicate-target-finger " + name;
                    return false;
                }
                chosen.Add(name.Trim().ToLowerInvariant());
                var targets = channelTargetsDeg[f];
                if (targets == null || targets.Length != channels.Length)
                {
                    LastRefusal = "target-units-must-match-channels";
                    return false;
                }
                foreach (var t in targets)
                {
                    if (float.IsNaN(t) || float.IsInfinity(t) ||
                        Mathf.Abs(t) > maxTargetDeg)
                    {
                        LastRefusal = "target-out-of-range-deg " +
                            t.ToString("0.###",
                                CultureInfo.InvariantCulture);
                        return false;
                    }
                }
                // capture the measured neutral NOW, from the real bones
                var neutral = new float[channels.Length];
                for (int i = 0; i < channels.Length; i++)
                {
                    var reading = lab.ReadDrivenJoint(side, channels[i]);
                    if (!reading.Valid)
                    {
                        LastRefusal = "actual-bone-unavailable " + side +
                                      "/" + channels[i];
                        return false;
                    }
                    neutral[i] = reading.DeltaDeg;
                }
                scores.Add(new DigitScore
                {
                    Finger = name.Trim().ToLowerInvariant(),
                    Channels = (int[])channels.Clone(),
                    TargetDeg = (float[])targets.Clone(),
                    NeutralDeg = neutral,
                });
            }
            if (float.IsNaN(toleranceDeg) ||
                float.IsInfinity(toleranceDeg) || toleranceDeg <= 0f)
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
            if (float.IsNaN(onsetWindowSeconds) ||
                onsetWindowSeconds < 0f)
            {
                LastRefusal = "invalid-onset-window";
                return false;
            }

            _side = side;
            _nonTargets.Clear();
            foreach (var n in FingerNames)
                if (!chosen.Contains(n))
                    _nonTargets.Add(n);
            Report = new CoactivationReport
            {
                Side = side,
                Targets = scores,
                ToleranceDeg = toleranceDeg,
                RequiredDwellSeconds = requiredDwellSeconds,
                OnsetWindowSeconds = onsetWindowSeconds,
            };
            // r3 causal chain (review 2026-12-08-1521): the rig the lab
            // SCORES must be exactly the rig the authorized router
            // writes — otherwise the authorization proves nothing about
            // the scored motion. Checked when a router is wired; the
            // router must already have claimed the scored driver (its
            // first admitted frame does).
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
            Configured = true;
            // r6-pattern (H17-135/136/138 lineage): a fresh trial starts
            // from ZERO observational state
            _lastAuthorizedEpoch = -1;
            _lastConsumedRevision = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            _driftSquareSum = 0f;
            _driftSamples = 0;
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>(Spec: SampleActualOutput.) Observes ONE actual-bone
        /// sample gated on the authorized snapshot (typed MANUAL, stable
        /// epoch, strictly advancing routed revision — the frame scored
        /// is the frame the router wrote onto the claimed rig) and
        /// stamped by the lab's own receipt clock. Every target digit is
        /// scored separately; the onset skew is the spread of the
        /// targets' first-inside receipts (must fit the onset window);
        /// non-target digits' worst angular leakage is measured and
        /// penalized; a duplicate/unrouted sample refuses typed.</summary>
        public bool ObserveActual(double callerTimestamp)
        {
            if (!Configured || Report == null)
            {
                LastRefusal = "coactivation-not-configured";
                return false;
            }
            if (double.IsNaN(callerTimestamp) ||
                double.IsInfinity(callerTimestamp) ||
                (_lastCallerTime > 0 && callerTimestamp < _lastCallerTime))
            {
                LastRefusal = "non-monotonic-timestamp";
                return false;
            }
            if (authorizedRouter == null)
            {
                LastRefusal = "authorized-router-missing";
                return false;
            }
            var seatedSide = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!authorizedRouter.TryGetAuthorizedInputSnapshot(
                    seatedSide, out var snap) || !snap.Active)
            {
                LastRefusal = "refused: no active authorized ingress";
                ResetContiguousState();
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                LastRefusal = "refused: authorized source is " +
                              snap.Source + ", not MANUAL";
                ResetContiguousState();
                return false;
            }
            if (snap.Epoch != _lastAuthorizedEpoch)
            {
                // r3 (review 2026-12-08-1521): production lanes keep a
                // STABLE epoch and advance REVISIONS within it — the r2
                // "epoch must advance per sample" gate contradicted the
                // router's own admission contract. A NEW epoch means the
                // lane was lost and recovered (or the source switched);
                // the router itself enforces the strict epoch advance at
                // admission. The discontinuity resets the temporal state
                // and the new epoch's frames score normally.
                ResetContiguousState();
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
            var receipt = Time.realtimeSinceStartupAsDouble;
            var skew = snap.TimestampS > receipt
                ? snap.TimestampS - receipt
                : receipt - snap.TimestampS;
            if (double.IsNaN(snap.TimestampS) ||
                double.IsInfinity(snap.TimestampS) ||
                skew > MaxSampleGapSeconds)
            {
                LastRefusal = "refused: authorized frame clock skew " +
                              skew.ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s (untrusted producer clock domain)";
                ResetContiguousState();
                return false;
            }
            if (_lastAuthorizedTime > 0 &&
                receipt - _lastAuthorizedTime > MaxSampleGapSeconds)
            {
                LastRefusal = "refused: authorized-sample gap " +
                              (receipt - _lastAuthorizedTime)
                              .ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s exceeds cap";
                ResetContiguousState();
                // r3: re-baseline the receipt ledger so the NEXT sample
                // opens a fresh window instead of deadlocking against an
                // ever-growing gap (the r2 path could never recover)
                _lastAuthorizedTime = receipt;
                return false;
            }
            _lastAuthorizedTime = receipt;
            _lastCallerTime = callerTimestamp;

            // per-target read + score
            bool allInside = true;
            foreach (var t in Report.Targets)
            {
                float err = 0f;
                bool moved = false;
                for (int i = 0; i < t.Channels.Length; i++)
                {
                    var reading = lab.ReadDrivenJoint(_side, t.Channels[i]);
                    if (!reading.Valid)
                    {
                        LastRefusal = "actual-bone-unavailable " + _side +
                                      "/" + t.Channels[i];
                        ResetContiguousState();
                        return false;
                    }
                    var actual = reading.DeltaDeg - t.NeutralDeg[i];
                    err += Mathf.Abs(actual - t.TargetDeg[i]);
                    moved |= Mathf.Abs(actual) > 0.5f;
                }
                t.LastErrorDeg = err;
                if (err <= Report.ToleranceDeg)
                {
                    if (t.FirstInsideReceipt < 0)
                        t.FirstInsideReceipt = receipt;
                    t.Reached = true;
                    // r2: a moving in-band digit is no longer stuck —
                    // the re-arm must live on the REACHED path too (a
                    // recovered digit stays in-band and would otherwise
                    // never pass the else branch again)
                    if (moved)
                        t.Stuck = false;
                }
                else
                {
                    // r2 (review 2026-12-08-1450): a target that LEFT the
                    // tolerance (or has not reached yet) resets its own
                    // onset receipt and Reached state — the simultaneity
                    // window must start over from the re-entry. Stuck is
                    // RE-ARMED when the digit later actually moves (it is
                    // a "never moved" verdict, not a permanent one).
                    if (!moved && t.FirstInsideReceipt < 0)
                        t.Stuck = true;
                    if (moved)
                        t.Stuck = false;
                    t.FirstInsideReceipt = -1;
                    t.Reached = false;
                    allInside = false;
                }
            }

            // simultaneous requirement: every target reached and the
            // spread of first-inside receipts fits the onset window
            foreach (var t in Report.Targets)
                allInside &= t.Reached;
            if (allInside)
            {
                double first = double.MaxValue, last = double.MinValue;
                foreach (var t in Report.Targets)
                {
                    first = Math.Min(first, t.FirstInsideReceipt);
                    last = Math.Max(last, t.FirstInsideReceipt);
                }
                Report.OnsetSkewSeconds = (float)(last - first);
                if (Report.OnsetSkewSeconds <=
                    Report.OnsetWindowSeconds)
                {
                    if (_driftSamples == 0)
                    {
                        Report.ValidDwellSeconds = 0f;
                    }
                    else
                    {
                        Report.ValidDwellSeconds += (float)(
                            receipt - _lastDwellReceipt);
                    }
                    _lastDwellReceipt = receipt;
                    _driftSquareSum += 0f;
                    _driftSamples++;
                    Report.Achieved = Report.ValidDwellSeconds >=
                                      Report.RequiredDwellSeconds;
                    LastRefusal = string.Empty;
                }
                else
                {
                    LastRefusal = "onset-skew " + Report.OnsetSkewSeconds
                        .ToString("0.###", CultureInfo.InvariantCulture) +
                        "s exceeds window " + Report.OnsetWindowSeconds +
                        "s";
                }
            }
            else
            {
                // r2 (review 2026-12-08-1450): ANY out-of-band target
                // clears the ENTIRE contiguous state — dwell value, drift
                // counters AND the last receipt — so the next allInside
                // window OPENS fresh (the r1 bug: receipt-0 was added,
                // instantly satisfying the dwell after an out-of-band
                // sample).
                ResetContiguousState();
                LastRefusal = "targets-not-simultaneously-valid";
            }

            // non-target angular leakage (worst digit, summed channels)
            float worst = 0f;
            foreach (var n in _nonTargets)
            {
                if (!FingerChannels.TryGetValue(n, out var ch))
                    continue;
                float leak = 0f;
                bool anyValid = false;
                foreach (var c in ch)
                {
                    var reading = lab.ReadDrivenJoint(_side, c);
                    if (!reading.Valid) continue;
                    anyValid = true;
                    leak += Mathf.Abs(reading.DeltaDeg);
                }
                if (anyValid) worst = Mathf.Max(worst, leak);
            }
            Report.NonTargetLeakageDeg = worst;
            Report.Penalized = worst > nonTargetLeakageToleranceDeg;
            if (Report.Penalized)
            {
                // whole-hand synergy can never fake a coactivation pass
                Report.Achieved = false;
                LastRefusal = "non-target leakage " + worst
                    .ToString("0.###", CultureInfo.InvariantCulture) +
                    " deg exceeds tolerance " +
                    nonTargetLeakageToleranceDeg + " deg";
            }
            return true;
        }

        double _lastDwellReceipt;

        /// <summary>r2 (review 2026-12-08-1450): clears the ENTIRE
        /// contiguous dwell state — the accumulated dwell value, the
        /// drift counters, the last receipt AND every target's onset
        /// receipt/Reached flag. Called on any target leaving the
        /// tolerance, an authorization loss, a stale/gapped sample or a
        /// source change: the next allInside window OPENS fresh (no
        /// receipt-0 jump, no carried-over dwell).</summary>
        void ResetContiguousState()
        {
            _driftSquareSum = 0f;
            _driftSamples = 0;
            _lastDwellReceipt = 0;
            if (Report != null)
            {
                Report.ValidDwellSeconds = 0f;
                foreach (var t in Report.Targets)
                {
                    t.FirstInsideReceipt = -1;
                    t.Reached = false;
                }
            }
        }

        /// <summary>(Spec: Evaluate.) Read-only score; the caller
        /// inspects the per-target breakdown on the report. A stuck
        /// target always blocks achievement.</summary>
        public CoactivationReport EvaluateCoactivation()
        {
            if (!Configured)
            {
                LastRefusal = "coactivation-not-configured";
                return null;
            }
            foreach (var t in Report.Targets)
                if (t.Stuck)
                {
                    Report.Achieved = false;
                    LastRefusal = "target-stuck " + t.Finger +
                                  " (no movement evidence this trial)";
                    break;
                }
            return Report;
        }

        /// <summary>Clears the trial; the next configure starts fresh.
        /// </summary>
        public void Reset()
        {
            Configured = false;
            Report = null;
            _nonTargets.Clear();
            _lastAuthorizedEpoch = -1;
            _lastConsumedRevision = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            _lastDwellReceipt = 0;
            _driftSquareSum = 0;
            _driftSamples = 0;
            LastRefusal = "reset";
        }
    }
}
