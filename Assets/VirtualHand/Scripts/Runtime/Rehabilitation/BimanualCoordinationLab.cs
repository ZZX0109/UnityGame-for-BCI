// GLM-H17-126 r2: the bimanual finger coordination lab. Each side observes
// ONE chosen channel's ACTUAL driven Elena bone (read via the accepted
// HandJointLab.ReadDrivenJoint seam — the real native-bone response, not
// the stored input command) and timestamps up/down threshold crossings
// against a SHARED monotonic clock (Time.unscaledTimeAsDouble, so two
// same-frame samples carry identical timestamps and no artificial side
// lag). The pair is scored inside configurable windows:
//   synchronous - both sides' onsets within the lag window
//   alternating - the two onsets arrive as distinct events in EITHER
//                 order, separated by at least the minimum separation
//
// Honesty contract (spec v1 + hour2115 review):
//   - scoring reads the actual bone delta; input echo alone (controls
//     changed, bones frozen) can never score;
//   - a MIRROR_DERIVED side is display-only and cannot satisfy an
//     independent bilateral pair (mirror-only movement never completes);
//   - one-sided sequences never complete; side/time identity, missed and
//     duplicate events stay explicit in the trace;
//   - pause/reset/replay do not double-credit (onsets are consumed once
//     and the mode switch clears them);
//   - NaN/infinity and missing bindings refuse with typed reasons;
//   - no clinical or device provenance claims; software only.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public sealed class BimanualCoordinationLab : MonoBehaviour
    {
        [Tooltip("The accepted joint lab whose ACTUAL driven bones are " +
                 "observed (the rig response, not the stored command).")]
        public Diagnostics.HandJointLab jointLab;

        [Tooltip("Flexion channel observed on the LEFT hand.")]
        public int leftChannel = 4; // index flexion

        [Tooltip("Flexion channel observed on the RIGHT hand.")]
        public int rightChannel = 4; // index flexion

        [Tooltip("Synchronous completion window (seconds between the " +
                 "two onsets).")]
        public double synchronousWindowS = 1.5;

        [Tooltip("Alternating minimum separation (seconds) - two onsets " +
                 "closer than this are one event, not an alternation.")]
        public double alternatingMinSeparationS = 0.3;

        public const string ModeSynchronous = "synchronous";
        public const string ModeAlternating = "alternating";

        public const string SourceManual = "MANUAL";
        public const string SourceMirrorDerived = "MIRROR_DERIVED";

        /// <summary>Which display source feeds a side. MIRROR_DERIVED
        /// sides are display-only and can never complete a bilateral
        /// pair. Scoring itself always reads the actual bone.</summary>
        public string leftSource = SourceManual;
        public string rightSource = SourceManual;

        public static readonly string[] Modes =
        {
            ModeSynchronous, ModeAlternating
        };

        sealed class SideOnset
        {
            public bool Crossed;
            public bool WasUp;              // direction of the crossing
            public double TimeS = -1.0;
            public double LastDeltaDeg;     // last ACTUAL bone delta (deg)
            public bool HasLastValue;
        }

        SideOnset _left = new SideOnset();
        SideOnset _right = new SideOnset();
        readonly List<string> _trace = new List<string>();

        string _mode;
        string _lastRefusal = "none";
        int _completions;
        string _lastOrder = "none";
        double _lastLagS = -1.0;
        bool _lastMirrorRejected;

        // ---- mode / reset ----

        /// <summary>(Spec function: SelectMode.) Arms a named movement
        /// mode; switching clears stale onsets so nothing carries
        /// over.</summary>
        public bool SelectMode(string mode)
        {
            if (mode == null)
            {
                _lastRefusal = "null-mode-name";
                return false;
            }
            if (Array.IndexOf(Modes, mode) < 0)
            {
                _lastRefusal = "unknown-mode-" + mode;
                return false;
            }
            _mode = mode;
            _left = new SideOnset();
            _right = new SideOnset();
            _trace.Clear();
            _lastRefusal = "none";
            _lastOrder = "none";
            _lastLagS = -1.0;
            _lastMirrorRejected = false;
            return true;
        }

        /// <summary>Clears the armed mode, onsets and trace.</summary>
        public void Reset()
        {
            _mode = null;
            _left = new SideOnset();
            _right = new SideOnset();
            _trace.Clear();
            _lastRefusal = "none";
            _completions = 0;
            _lastOrder = "none";
            _lastLagS = -1.0;
            _lastMirrorRejected = false;
        }

        public string ArmedMode => _mode;
        public string LastRefusal => _lastRefusal;
        public int Completions => _completions;
        public string LastOrder => _lastOrder;
        public double LastLagSeconds => _lastLagS;
        public bool LastMirrorRejected => _lastMirrorRejected;
        public IReadOnlyList<string> Trace => _trace;

        public bool LeftCrossed => _left.Crossed;
        public bool RightCrossed => _right.Crossed;

        /// <summary>Last ACTUAL bone delta (deg) observed per side (the
        /// real rig response the scoring is based on).</summary>
        public double LeftActualDeltaDeg => _left.LastDeltaDeg;
        public double RightActualDeltaDeg => _right.LastDeltaDeg;

        // ---- sampling ----

        /// <summary>(Spec function: SampleSide.) Reads one side's ACTUAL
        /// driven bone delta (degrees from rest, via the accepted
        /// ReadDrivenJoint seam) and timestamps an up/down threshold
        /// crossing against the SHARED monotonic clock. Returns the
        /// crossing direction ("up", "down") or "none" for this
        /// step.</summary>
        public string SampleSide(SeatedSide side, double thresholdDeg,
            out string refusal)
        {
            refusal = "none";
            if (_mode == null)
            {
                refusal = "no-armed-mode";
                _lastRefusal = refusal;
                return "none";
            }
            if (!IsFinite(thresholdDeg) || thresholdDeg < 0)
            {
                refusal = "invalid-threshold";
                _lastRefusal = refusal;
                return "none";
            }
            if (jointLab == null)
            {
                refusal = "joint-lab-missing";
                _lastRefusal = refusal;
                return "none";
            }
            var s = side == SeatedSide.Left ? _left : _right;
            var controlIndex = side == SeatedSide.Left
                ? leftChannel : rightChannel;
            // the observed CONTROL index maps into the flexion-channel
            // space ReadDrivenJoint is indexed by — passing the raw
            // control index would silently read a different joint's bone
            if (!Diagnostics.HandJointLab.TryGetFlexionChannel(
                    controlIndex, out var flexionChannel))
            {
                refusal = "not-a-flexion-control";
                _lastRefusal = refusal;
                return "none";
            }
            Diagnostics.DrivenJointReading reading;
            try
            {
                reading = jointLab.ReadDrivenJoint(ToHandSide(side),
                    flexionChannel);
            }
            catch (ArgumentOutOfRangeException)
            {
                refusal = "channel-out-of-range";
                _lastRefusal = refusal;
                return "none";
            }
            if (!reading.Valid)
            {
                // no bound actual bone for this side/channel: never
                // substitute the stored command here
                refusal = "actual-bone-unavailable";
                _lastRefusal = refusal;
                return "none";
            }
            var deltaDeg = (double)reading.DeltaDeg;
            if (!IsFinite(deltaDeg))
            {
                refusal = "non-finite-actual";
                _lastRefusal = refusal;
                return "none";
            }

            // SHARED monotonic clock: same-frame bilateral samples get
            // identical timestamps (no per-call dt accumulation)
            var now = Time.unscaledTimeAsDouble;
            _clockS = now;

            string crossed = "none";
            var prev = s.HasLastValue ? s.LastDeltaDeg : deltaDeg;
            if (s.HasLastValue && s.LastDeltaDeg < thresholdDeg &&
                deltaDeg >= thresholdDeg)
            {
                crossed = "up";
                // a new onset overrides a stale uncompleted one
                s.Crossed = true;
                s.WasUp = true;
                s.TimeS = now;
            }
            else if (s.HasLastValue && s.LastDeltaDeg > thresholdDeg &&
                     deltaDeg <= thresholdDeg)
            {
                crossed = "down";
                s.Crossed = true;
                s.WasUp = false;
                s.TimeS = now;
            }
            s.LastDeltaDeg = deltaDeg;
            s.HasLastValue = true;
            return crossed;
        }

        /// <summary>(Spec function: EvaluateWindow.) Scores the pair's
        /// onsets inside the configured window. A MIRROR_DERIVED side
        /// makes the pair display-only: it can never complete. Returns
        /// true exactly once per completed pair.</summary>
        public bool EvaluateWindow(out string completion,
            out string refusal)
        {
            completion = null;
            if (_mode == null)
            {
                refusal = "no-armed-mode";
                _lastRefusal = refusal;
                return false;
            }
            if (!_left.Crossed || !_right.Crossed)
            {
                refusal = "waiting-for-both-sides";
                _lastRefusal = refusal;
                return false;
            }

            // MIRROR_DERIVED: display-only sides cannot satisfy an
            // independent bilateral pair (spec algorithm line 4)
            var mirrorOnly =
                leftSource == SourceMirrorDerived ||
                rightSource == SourceMirrorDerived;
            if (mirrorOnly)
            {
                _lastMirrorRejected = true;
                refusal = "mirror-derived-display-only";
                _lastRefusal = refusal;
                _trace.Add("rejected:mirror-derived@" +
                           _clockS.ToString("F3",
                               CultureInfo.InvariantCulture));
                // consume the onsets: a rejected pair cannot be re-scored
                _left = new SideOnset();
                _right = new SideOnset();
                return false;
            }
            _lastMirrorRejected = false;

            var lag = Math.Abs(_left.TimeS - _right.TimeS);
            _lastLagS = lag;
            var first = _left.TimeS <= _right.TimeS ? "left" : "right";
            _lastOrder = first + "-first";

            if (_mode == ModeSynchronous)
            {
                if (lag > synchronousWindowS)
                {
                    refusal = "lag-out-of-window";
                    _lastRefusal = refusal;
                    _trace.Add("rejected:lag" + lag.ToString("F3",
                        CultureInfo.InvariantCulture));
                    _left = new SideOnset();
                    _right = new SideOnset();
                    return false;
                }
                _completions++;
                completion = ModeSynchronous;
                _trace.Add("complete:" + completion + "@lag" +
                           lag.ToString("F3",
                               CultureInfo.InvariantCulture));
                _left = new SideOnset();
                _right = new SideOnset();
                refusal = "none";
                _lastRefusal = "none";
                return true;
            }
            // alternating: the two onsets must be distinct events
            if (lag < alternatingMinSeparationS)
            {
                refusal = "onsets-too-close";
                _lastRefusal = refusal;
                _trace.Add("rejected:too-close@" + lag.ToString("F3",
                    CultureInfo.InvariantCulture));
                _left = new SideOnset();
                _right = new SideOnset();
                return false;
            }
            _completions++;
            completion = ModeAlternating;
            _trace.Add("complete:" + completion + "@lag" +
                       lag.ToString("F3", CultureInfo.InvariantCulture));
            _left = new SideOnset();
            _right = new SideOnset();
            refusal = "none";
            _lastRefusal = "none";
            return true;
        }

        // ---- status display ----

        /// <summary>Readable short centered status: the mode, the real
        /// scoring source (actual Elena bone deltas), the pair score and
        /// the last typed refusal.</summary>
        public string FunctionalStatus()
        {
            return "bimanual coordination (actual Elena bone reads; sim)\n"
                   + "mode=" + (_mode ?? "none")
                   + " src-l=" + leftSource + " src-r=" + rightSource
                   + " scoring=actual-bone-delta\n"
                   + "completions=" + _completions
                   + " order=" + _lastOrder
                   + " lag=" + _lastLagS.ToString("F2",
                       CultureInfo.InvariantCulture) + "s"
                   + " refusal=" + _lastRefusal;
        }

        TextMesh _display;

        /// <summary>The display is a pure output that refreshes every
        /// frame (accepted H06-123 pattern); a missing display is not an
        /// error — scoring never depends on it.</summary>
        void Update()
        {
            if (_display == null)
            {
                var t = transform.Find("BimanualDisplay");
                _display = t != null ? t.GetComponent<TextMesh>() : null;
            }
            if (_display != null)
                _display.text = FunctionalStatus();
        }

        // ---- helpers ----

        double _clockS = -1.0;

        static Diagnostics.HandSide ToHandSide(SeatedSide side) =>
            side == SeatedSide.Left
                ? Diagnostics.HandSide.Left : Diagnostics.HandSide.Right;

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);

        public enum SeatedSide { Left, Right }
    }
}
