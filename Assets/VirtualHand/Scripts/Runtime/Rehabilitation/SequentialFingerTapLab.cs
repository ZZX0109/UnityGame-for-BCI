// GLM-H17-129: sequential five-finger tap exercise. The lab scores an
// operator-entered tap ORDER against the ACTUAL Elena finger bones driven
// through the accepted HandJointLab read path (ReadDrivenJoint) — rise/fall
// hysteresis with a refractory interval emits one tap per flexion cycle.
// Explicit per-tap outcomes: correct, repeated, wrong, late and missing.
// Manual software geometry only: a software tap is never a measured patient
// movement and a mirrored/assisted hand is display-only.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class SequentialFingerTapLab : MonoBehaviour
    {
        public enum Finger { Thumb = 0, Index = 1, Middle = 2, Ring = 3, Little = 4 }

        /// <summary>The drive/eval control channel of each finger on the
        /// frozen 20-control contract. The thumb uses its PIP control (1):
        /// this Elena rig's thumb MCP control (0) has no bone travel
        /// (H17-127 measured span 0), while the PIP bone genuinely moves.
        /// Index=4, middle=8, ring=12, little=16 are the MCP controls.</summary>
        public static readonly int[] FlexionChannel =
            { 1, 4, 8, 12, 16 };

        public const float DefaultTapThresholdDeg = 20f;
        public const float DefaultReleaseThresholdDeg = 10f;
        public const float DefaultRefractorySeconds = 0.15f;

        [SerializeField]
        HandJointLab jointLab;

        /// <summary>Wiring point for the builder and tests: the accepted
        /// HandJointLab whose ReadDrivenJoint is the actual bone read.</summary>
        public HandJointLab JointLab
        {
            get => jointLab;
            set => jointLab = value;
        }

        [SerializeField]
        public float tapThresholdDeg = DefaultTapThresholdDeg;

        [SerializeField]
        public float releaseThresholdDeg = DefaultReleaseThresholdDeg;

        [SerializeField]
        public float refractorySeconds = DefaultRefractorySeconds;

        /// <summary>Optional per-step time limit in seconds; 0 disables the
        /// late outcome. When armed and exceeded, the pending step is marked
        /// late exactly once (it stays pending until the right finger taps).</summary>
        [SerializeField]
        public float stepTimeoutSeconds;

        [SerializeField]
        HandSide activeSide = HandSide.Right;

        // the operator-entered order; empty until SetOrder
        Finger[] _order;
        int _orderPosition;
        readonly bool[] _aboveThreshold = new bool[5];
        readonly float[] _lastTapTime =
            { float.NegativeInfinity, float.NegativeInfinity,
              float.NegativeInfinity, float.NegativeInfinity,
              float.NegativeInfinity };
        readonly int[] _tapCount = new int[5];
        int _wrongCount;
        int _repeatCount;
        int _lateCount;
        float _stepStartTime;
        bool _lateMarkedForStep;
        float _lastCorrectTapTime = float.NegativeInfinity;
        readonly List<float> _interTapIntervals = new List<float>();

        int _missCountSession;

        /// <summary>Events recorded since SetOrder, in order: "tap:<finger>",
        /// "repeated:<finger>", "wrong:<finger>", "late:<finger>" or "miss".</summary>
        readonly List<string> _trace = new List<string>();

        TextMesh _statusMesh;

        public HandSide ActiveSide => activeSide;

        /// <summary>True once SetOrder armed a (possibly unseen) order.</summary>
        public bool OrderArmed => _order != null;

        public int OrderPosition => _orderPosition;

        public int OrderLength => _order == null ? 0 : _order.Length;

        /// <summary>True when every step of the armed order matched.</summary>
        public bool OrderCompleted => _order != null && _orderPosition >= _order.Length;

        /// <summary>The armed order as finger names, or an empty array.</summary>
        public string[] Order
        {
            get
            {
                if (_order == null) return Array.Empty<string>();
                var names = new string[_order.Length];
                for (int i = 0; i < _order.Length; i++)
                    names[i] = _order[i].ToString();
                return names;
            }
        }

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>(Spec function: SetOrder.) Arms an arbitrary (unseen)
        /// finger order. Invalid input is refused with a typed reason
        /// and leaves any previously armed order untouched.</summary>
        public bool SetOrder(IReadOnlyList<Finger> order)
        {
            if (order == null || order.Count == 0)
            {
                LastRefusal = "null-or-empty-order";
                return false;
            }
            var copy = new Finger[order.Count];
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i] < Finger.Thumb || order[i] > Finger.Little)
                {
                    LastRefusal = "invalid-finger-" + (int)order[i];
                    return false;
                }
                copy[i] = order[i];
            }
            _order = copy;
            _orderPosition = 0;
            _wrongCount = 0;
            _repeatCount = 0;
            _lateCount = 0;
            _trace.Clear();
            _interTapIntervals.Clear();
            _stepStartTime = Time.time;
            _lateMarkedForStep = false;
            _lastCorrectTapTime = float.NegativeInfinity;
            for (int f = 0; f < 5; f++)
            {
                _aboveThreshold[f] = false;
                _tapCount[f] = 0;
                _lastTapTime[f] = float.NegativeInfinity;
            }
            LastRefusal = "none";
            return true;
        }

        /// <summary>Sets which hand the order is performed with; the other
        /// hand is display-only. Wrong-side taps never silently pass.</summary>
        public bool SetActiveSide(HandSide side)
        {
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side";
                return false;
            }
            if (side != activeSide)
                ResetTrialState();
            activeSide = side;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: SampleActualFinger.) The ACTUAL driven
        /// flexion angle in degrees of one finger, from the accepted
        /// HandJointLab bone read. -1 with a typed refusal when the bone
        /// read is unavailable or nonfinite.</summary>
        public float SampleActualFinger(Finger finger)
        {
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return -1f;
            }
            int controlIndex = FlexionChannel[(int)finger];
            if (!HandJointLab.TryGetFlexionChannel(controlIndex, out int channel))
            {
                LastRefusal = "unmapped-finger-channel-" + finger;
                return -1f;
            }
            var reading = jointLab.ReadDrivenJoint(activeSide, channel);
            if (!reading.Valid)
            {
                LastRefusal = "bone-read-unavailable-" + finger;
                return -1f;
            }
            if (float.IsNaN(reading.DeltaDeg) || float.IsInfinity(reading.DeltaDeg))
            {
                LastRefusal = "nonfinite-bone-read-" + finger;
                return -1f;
            }
            LastRefusal = "none";
            return reading.DeltaDeg;
        }

        /// <summary>(Spec function: EvaluateTap.) One evaluation step:
        /// samples EVERY finger's actual angle, applies rise/fall
        /// hysteresis + refractory interval, and matches taps against the
        /// armed order (wrong / repeated / late / missing are explicit).
        /// Returns true when the whole order has been completed.</summary>
        public bool EvaluateTap()
        {
            if (_order == null)
            {
                LastRefusal = "no-armed-order";
                return false;
            }
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }

            MarkLateIfTimedOut();

            bool orderCompleted = false;
            for (int f = 0; f < 5; f++)
            {
                var finger = (Finger)f;
                float angle = SampleActualFinger(finger);
                if (angle < 0f) continue; // unavailable read: honest skip

                if (!_aboveThreshold[f] && angle >= tapThresholdDeg)
                {
                    // rising edge: a tap CANDIDATE
                    float now = Time.time;
                    if (now - _lastTapTime[f] < refractorySeconds)
                        continue; // refractory: at most one tap per cycle
                    _aboveThreshold[f] = true;
                    _lastTapTime[f] = now;
                    _tapCount[f]++;
                    RegisterTap(finger, now);
                    if (OrderCompleted)
                        orderCompleted = true;
                }
                else if (_aboveThreshold[f] && angle <= releaseThresholdDeg)
                {
                    _aboveThreshold[f] = false; // released: re-armable
                }
            }
            return orderCompleted;
        }

        void MarkLateIfTimedOut()
        {
            if (stepTimeoutSeconds <= 0f || _lateMarkedForStep) return;
            if (_orderPosition >= _order.Length) return;
            if (Time.time - _stepStartTime > stepTimeoutSeconds)
            {
                _lateCount++;
                _lateMarkedForStep = true;
                _trace.Add("late:" + _order[_orderPosition]);
            }
        }

        void RegisterTap(Finger finger, float now)
        {
            if (_orderPosition < _order.Length && finger == _order[_orderPosition])
            {
                if (_orderPosition > 0 && _lastCorrectTapTime > float.NegativeInfinity)
                    _interTapIntervals.Add(now - _lastCorrectTapTime);
                _lastCorrectTapTime = now;
                _orderPosition++;
                _stepStartTime = now;
                _lateMarkedForStep = false;
                _trace.Add("tap:" + finger);
            }
            else if (_orderPosition > 0 && finger == _order[_orderPosition - 1])
            {
                _repeatCount++;
                _trace.Add("repeated:" + finger);
            }
            else
            {
                _wrongCount++;
                _trace.Add("wrong:" + finger);
            }
        }

        /// <summary>(Spec function: ExportTrace.) A machine-readable trace:
        /// order, per-finger tap counts, wrong/repeat/late/missing counts,
        /// inter-tap intervals, and the manual-provenance banner.</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"order\": [");
            if (_order != null)
            {
                for (int i = 0; i < _order.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append('"').Append(_order[i].ToString()).Append('"');
                }
            }
            sb.Append("], \"orderPosition\": ").Append(_orderPosition);
            sb.Append(", \"tapCount\": {");
            for (int f = 0; f < 5; f++)
            {
                if (f > 0) sb.Append(", ");
                sb.Append('"').Append(((Finger)f).ToString()).Append("\": ")
                    .Append(_tapCount[f]);
            }
            sb.Append("}, \"wrongCount\": ").Append(_wrongCount);
            sb.Append(", \"repeatCount\": ").Append(_repeatCount);
            sb.Append(", \"lateCount\": ").Append(_lateCount);
            sb.Append(", \"missingCount\": ").Append(MissingCount);
            sb.Append(", \"interTapIntervalsSeconds\": [");
            for (int i = 0; i < _interTapIntervals.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(_interTapIntervals[i].ToString("0.####"));
            }
            sb.Append("], \"trace\": [");
            for (int i = 0; i < _trace.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(_trace[i]).Append('"');
            }
            sb.Append("], \"activeSide\": \"").Append(activeSide).Append('"');
            sb.Append(", \"provenance\": \"MANUAL software geometry; " +
                      "not a measured patient movement\"}");
            return sb.ToString();
        }

        /// <summary>Counting a miss: the operator reports an expected-but-
        /// untapped finger (e.g. at a step boundary or trial end).</summary>
        public void CountMiss()
        {
            _missCountSession++;
            _trace.Add("miss");
        }

        /// <summary>Steps of the armed order still pending — an untapped
        /// expected finger at trial end is a missing tap.</summary>
        public int MissingCount => _order == null ? 0 : _order.Length - _orderPosition;

        public int TapCount(Finger finger) => _tapCount[(int)finger];
        public int WrongCount => _wrongCount;
        public int RepeatCount => _repeatCount;
        public int LateCount => _lateCount;
        public int MissCount => _missCountSession;
        public IReadOnlyList<string> Trace => _trace;
        public IReadOnlyList<float> InterTapIntervals => _interTapIntervals;

        /// <summary>Disarms the order and clears per-trial counters
        /// (session-wide miss counter included).</summary>
        public void Reset()
        {
            ResetTrialState();
            _order = null;
            _missCountSession = 0;
            LastRefusal = "none";
        }

        void ResetTrialState()
        {
            _orderPosition = 0;
            _wrongCount = 0;
            _repeatCount = 0;
            _lateCount = 0;
            _trace.Clear();
            _interTapIntervals.Clear();
            _stepStartTime = Time.time;
            _lateMarkedForStep = false;
            _lastCorrectTapTime = float.NegativeInfinity;
            for (int f = 0; f < 5; f++)
            {
                _aboveThreshold[f] = false;
                _tapCount[f] = 0;
                _lastTapTime[f] = float.NegativeInfinity;
            }
        }

        /// <summary>Scene operability: operator keys (editable order +
        /// hold-to-curl drive through the accepted SetControl route), the
        /// status board refreshes every frame and an armed order is
        /// evaluated every frame, so an operator driving the accepted rig
        /// controls sees taps score live.</summary>
        void Update()
        {
            HandleOperatorKeys();
            if (OrderArmed)
                EvaluateTap();
            RefreshStatus();
        }

        /// <summary>Pending order-entry digits; editable before arming.</summary>
        readonly List<Finger> _pendingEntry = new List<Finger>();
        readonly bool[] _driveHeld = new bool[5];

        static readonly KeyCode[] DriveKeys =
            { KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.R, KeyCode.T };
        static readonly KeyCode[] OrderKeys =
            { KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
              KeyCode.Alpha4, KeyCode.Alpha5 };

        public IReadOnlyList<Finger> PendingEntry => _pendingEntry;

        void HandleOperatorKeys()
        {
            for (int f = 0; f < 5; f++)
                if (Input.GetKeyDown(OrderKeys[f]))
                    _pendingEntry.Add((Finger)f);

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                if (SetOrder(_pendingEntry))
                    _pendingEntry.Clear();
            }
            if (Input.GetKeyDown(KeyCode.Backspace))
                _pendingEntry.Clear();
            if (Input.GetKeyDown(KeyCode.X))
                Reset();
            if (Input.GetKeyDown(KeyCode.Tab))
                SetActiveSide(ActiveSide == HandSide.Left
                    ? HandSide.Right : HandSide.Left);

            // hold-to-curl drive on the ACTIVE side through the accepted
            // manual SetControl route; releasing returns the finger to rest
            if (jointLab == null) return;
            for (int f = 0; f < 5; f++)
            {
                bool held = Input.GetKey(DriveKeys[f]);
                if (held != _driveHeld[f])
                {
                    _driveHeld[f] = held;
                    jointLab.SetControl(activeSide, FlexionChannel[f], held ? 1f : 0f);
                }
            }
        }

        void RefreshStatus()
        {
            if (_statusMesh == null)
            {
                var t = transform.Find("StatusScreen");
                if (t == null) return;
                _statusMesh = t.GetComponent<TextMesh>();
            }
            _statusMesh.text = LiveStatus();
        }

        /// <summary>The operator-facing board: target order, live actual
        /// output, source banner and refusal status on separate lines.</summary>
        public string LiveStatus()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("SequentialFingerTapLab");
            sb.Append("side: ").Append(activeSide).Append("  (other hand display-only)");
            sb.Append("  provenance: MANUAL software");
            sb.AppendLine();
            if (_order == null)
            {
                sb.AppendLine("order: not armed — keys 1..5 append fingers, ENTER arms");
            }
            else
            {
                sb.Append("order: ");
                for (int i = 0; i < _order.Length; i++)
                {
                    sb.Append(i > 0 ? " -> " : "");
                    sb.Append(_order[i]);
                    if (i == _orderPosition) sb.Append(" ^(next)");
                }
                if (_orderPosition >= _order.Length) sb.Append("  COMPLETED");
                sb.AppendLine();
                sb.Append("taps=").Append(_tapCount[0] + _tapCount[1] + _tapCount[2]
                    + _tapCount[3] + _tapCount[4])
                    .Append(" wrong=").Append(_wrongCount)
                    .Append(" repeated=").Append(_repeatCount)
                    .Append(" late=").Append(_lateCount)
                    .Append(" missing=").Append(MissingCount)
                    .Append(" refusal=").Append(LastRefusal)
                    .AppendLine();
                // live ACTUAL output for the pending finger
                if (_orderPosition < _order.Length)
                {
                    var pending = _order[_orderPosition];
                    float angle = SampleActualFinger(pending);
                    if (angle >= 0f)
                        sb.Append("ACTUAL ").Append(pending).Append(": ")
                          .Append(angle.ToString("0.#")).Append(" deg from rest");
                    else
                        sb.Append("ACTUAL ").Append(pending).Append(": unavailable (")
                          .Append(LastRefusal).Append(')');
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }
    }
}
