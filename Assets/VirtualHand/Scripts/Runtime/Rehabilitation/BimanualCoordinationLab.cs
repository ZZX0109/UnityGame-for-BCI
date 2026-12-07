// GLM-H17-126: the bimanual finger coordination lab. Each side observes
// ONE chosen actual control channel (read from the accepted HandJointLab
// control state - what the rig is actually driven with) and timestamps
// upward/downward transitions; the pair is scored inside configurable
// windows:
//   synchronous - both sides' onsets within the lag window
//   alternating - the two onsets arrive as distinct events in EITHER
//                 order, separated by at least the minimum separation
//
// Honesty contract (spec v1):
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
        [Tooltip("The accepted joint lab whose control state is observed " +
                 "(the same state the rig is driven with).")]
        public Diagnostics.HandJointLab jointLab;

        [Tooltip("Control channel observed on the LEFT hand.")]
        public int leftChannel = 4; // index flexion

        [Tooltip("Control channel observed on the RIGHT hand.")]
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

        /// <summary>Which source feeds a side. MIRROR_DERIVED sides are
        /// display-only and can never complete a bilateral pair.</summary>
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
            public double LastValue;        // last sampled control value
            public bool HasLastValue;
        }

        SideOnset _left = new SideOnset();
        SideOnset _right = new SideOnset();
        readonly List<string> _trace = new List<string>();

        string _mode;
        double _clockS = -1.0;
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

        // ---- sampling ----

        /// <summary>(Spec function: SampleSide.) Reads one side's actual
        /// control value from the accepted joint lab and timestamps an
        /// upward or downward threshold crossing. Returns the crossing
        /// direction ("up", "down") or "none" for this step.</summary>
        public string SampleSide(SeatedSide side, double dt,
            double threshold, out string refusal)
        {
            refusal = "none";
            if (_mode == null)
            {
                refusal = "no-armed-mode";
                _lastRefusal = refusal;
                return "none";
            }
            if (!IsFinite(dt) || dt <= 0)
            {
                refusal = "invalid-dt";
                _lastRefusal = refusal;
                return "none";
            }
            if (jointLab == null)
            {
                refusal = "joint-lab-missing";
                _lastRefusal = refusal;
                return "none";
            }
            if (!IsFinite(threshold))
            {
                refusal = "invalid-threshold";
                _lastRefusal = refusal;
                return "none";
            }
            var s = side == SeatedSide.Left ? _left : _right;
            var channel = side == SeatedSide.Left
                ? leftChannel : rightChannel;
            float value;
            try
            {
                value = jointLab.GetControl(ToHandSide(side), channel);
            }
            catch (ArgumentOutOfRangeException)
            {
                refusal = "channel-out-of-range";
                _lastRefusal = refusal;
                return "none";
            }
            if (!IsFinite(value))
            {
                refusal = "non-finite-control";
                _lastRefusal = refusal;
                return "none";
            }
            _clockS = _clockS < 0 ? dt : _clockS + dt;

            string crossed = "none";
            var prev = s.HasLastValue ? s.LastValue : value;
            if (s.HasLastValue && s.LastValue < threshold &&
                value >= threshold)
            {
                crossed = "up";
                // a new upward onset overrides a stale uncompleted one
                s.Crossed = true;
                s.WasUp = true;
                s.TimeS = _clockS;
            }
            else if (s.HasLastValue && s.LastValue > threshold &&
                     value <= threshold)
            {
                crossed = "down";
                s.Crossed = true;
                s.WasUp = false;
                s.TimeS = _clockS;
            }
            s.LastValue = value;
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

        /// <summary>Readable short centered status: the mode, the pair
        /// score and the last typed refusal. The two observed channels
        /// are labeled as ACTUAL control reads — never rendered or
        /// mirrored motion.</summary>
        public string FunctionalStatus()
        {
            return "bimanual coordination (actual channels; software sim)\n"
                   + "mode=" + (_mode ?? "none")
                   + " completions=" + _completions
                   + " order=" + _lastOrder
                   + " lag=" + _lastLagS.ToString("F2",
                       CultureInfo.InvariantCulture) + "s\n"
                   + "refusal=" + _lastRefusal;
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

        static Diagnostics.HandSide ToHandSide(SeatedSide side) =>
            side == SeatedSide.Left
                ? Diagnostics.HandSide.Left : Diagnostics.HandSide.Right;

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);

        public enum SeatedSide { Left, Right }
    }
}
