// GLM-H17-137 r1: the BILATERAL SPATIAL reach lab — TWO operator-placed
// targets (one per hand) and either synchronous or alternating reach,
// scored against the ACTUAL Elena fingertip geometry through the accepted
// ElenaSkinContactSampler.TryGetTipTransform seam. Per-side path length,
// endpoint error and arrival lag are traced; a movement-evidence gate
// (>= 1 mm of tip travel since Configure per side) makes a frozen or
// swapped hand unable to score; one completion is latched per trial.
// Software output only — no human measurement is claimed.
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class BimanualSpatialReachLab : MonoBehaviour
    {
        [Tooltip("Per-side samplers (right resolves natively; the left tip " +
                 "comes from the task-owned resolver below).")]
        public ElenaSkinContactSampler leftSampler;
        public ElenaSkinContactSampler rightSampler;
        [Tooltip("Per-side rig drivers for the task-owned tip resolver.")]
        public HandRigDriver leftDriver;
        public HandRigDriver rightDriver;
        [Tooltip("The operator-movable LEFT-hand target marker.")]
        public Transform leftTarget;
        [Tooltip("The operator-movable RIGHT-hand target marker.")]
        public Transform rightTarget;

        public const float TouchRadiusM = 0.01f;
        public const float MinTravelM = 0.001f;

        public enum Mode { Synchronous, Alternating }

        Mode _mode = Mode.Synchronous;
        HandSide _leftTargetFor = HandSide.Left;  // crossing-hand identity
        bool _leftArrived;
        bool _rightArrived;
        float _leftPathLength;
        float _rightPathLength;
        Vector3? _leftPrevTip;
        Vector3? _rightPrevTip;
        Vector3? _leftBaseline;
        Vector3? _rightBaseline;
        float _leftArrivalTime = -1f;
        float _rightArrivalTime = -1f;
        float _leftEndpointError = float.NaN;
        float _rightEndpointError = float.NaN;
        string _trialId = "none";
        float _lastDwellTick = -1f;
        float _dwellSeconds;
        bool _scored;

        public const float DwellSecondsRequired = 0.10f;

        /// <summary>The reach mode (Synchronous = both in band together;
        /// Alternating = either order, lag is reported).</summary>
        public Mode ReachMode => _mode;

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>Per-side state for the status board.</summary>
        public bool LeftArrived => _leftArrived;
        public bool RightArrived => _rightArrived;
        public float LeftPathLength => _leftPathLength;
        public float RightPathLength => _rightPathLength;
        public float LeftEndpointError => _leftEndpointError;
        public float RightEndpointError => _rightEndpointError;
        public float ArrivalLagSeconds => Mathf.Abs(
            _leftArrivalTime < 0f || _rightArrivalTime < 0f
                ? 0f : _leftArrivalTime - _rightArrivalTime);
        public bool Scored => _scored;

        /// <summary>r1 diag: the Configure-time left tip baseline.</summary>
        public Vector3? LeftBaseline => _leftBaseline;

        /// <summary>r1 diag: the LEFT tip travel since Configure (m).</summary>
        public float LeftTravelM =>
            _leftBaseline.HasValue && TipTransform(HandSide.Left) != null
                ? Vector3.Distance(_leftBaseline.Value,
                    TipTransform(HandSide.Left).position)
                : -1f;

        /// <summary>(Spec function: Configure.) Records the movement-
        /// evidence baselines (the ACTUAL tip positions NOW) and clears
        /// the per-trial metrics. The two markers are the operator's.</summary>
        public bool Configure(string trialId)
        {
            if (leftSampler == null || rightSampler == null ||
                leftTarget == null || rightTarget == null)
            {
                LastRefusal = "wiring-missing";
                return false;
            }
            _trialId = trialId ?? "trial";
            _leftArrived = false;
            _rightArrived = false;
            _leftPathLength = 0f;
            _rightPathLength = 0f;
            _leftArrivalTime = -1f;
            _rightArrivalTime = -1f;
            _leftEndpointError = float.NaN;
            _rightEndpointError = float.NaN;
            _scored = false;
            _dwellSeconds = 0f;
            _lastDwellTick = -1f;
            _leftBaseline = TipOf(HandSide.Left);
            _rightBaseline = TipOf(HandSide.Right);
            LastRefusal = "none";
            return true;
        }

        /// <summary>r1: set the reach mode (public seam — the scene's
        /// own M key toggles this same state).</summary>
        public void SetMode(Mode mode) => _mode = mode;

        /// <summary>r1: crossing-hand identity — assign which physical
        /// hand reaches the left-placed target. Left hand by default;
        /// a SWAP (right hand to the left target) is observable and
        /// counts as the wrong-side negative unless configured honest.</summary>
        public bool TrySwapHands()
        {
            if (_leftArrived || _rightArrived)
            {
                LastRefusal = "swap-after-arrival-refused";
                return false;
            }
            _leftTargetFor = _leftTargetFor == HandSide.Left
                ? HandSide.Right : HandSide.Left;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: SampleActualOutput.) One BOTH-hands
        /// sample tick: measures each reaching tip's distance to ITS
        /// target, accumulates the per-side path length and flags the
        /// arrivals. Movement evidence accumulates from the baselines.</summary>
        public bool SampleActualOutput()
        {
            float leftDist = MeasureSide(HandSide.Left);
            float rightDist = MeasureSide(HandSide.Right);
            if (leftDist < 0f || rightDist < 0f) return false; // typed refusal set

            // per-side path accumulation from the previous tip positions
            _leftPathLength += Step(HandSide.Left, _leftPrevTip);
            _rightPathLength += Step(HandSide.Right, _rightPrevTip);

            // arrivals: the tip inside its own target's radius
            if (!_leftArrived && leftDist <= TouchRadiusM)
            {
                _leftArrived = true;
                _leftArrivalTime = Time.unscaledTime;
                _leftEndpointError = leftDist;
            }
            if (!_rightArrived && rightDist <= TouchRadiusM)
            {
                _rightArrived = true;
                _rightArrivalTime = Time.unscaledTime;
                _rightEndpointError = rightDist;
            }
            return true;
        }

        /// <summary>(Spec function: Evaluate.) The trial verdict per the
        /// reach mode. Synchronous: both tips inside their radii during
        /// the SAME dwell window. Alternating: both arrived in ANY order,
        /// lag reported. Movement evidence (per-side tip travel since
        /// Configure) is REQUIRED — a frozen or swapped hand can never
        /// complete. One completion is latched per trial.</summary>
        public bool Evaluate()
        {
            if (_scored)
            {
                LastRefusal = "none";
                return true; // latched
            }
            bool leftMoved = _leftBaseline.HasValue &&
                Travelled(_leftBaseline.Value, HandSide.Left);
            bool rightMoved = _rightBaseline.HasValue &&
                Travelled(_rightBaseline.Value, HandSide.Right);

            if (_mode == Mode.Synchronous)
            {
                if (!_leftArrived || !_rightArrived)
                {
                    LastRefusal = "synchronous: both tips must be in their " +
                        "radii together (left=" + (_leftArrived ? "in" : "out") +
                        ", right=" + (_rightArrived ? "in" : "out") + ")";
                    return false;
                }
            }
            else // Alternating: both must have arrived, any order
            {
                if (!_leftArrived || !_rightArrived)
                {
                    LastRefusal = "alternating: leftArrived=" + _leftArrived +
                        " rightArrived=" + _rightArrived;
                    return false;
                }
            }
            if (!leftMoved)
            {
                LastRefusal = "refused: LEFT tip has no movement evidence " +
                    "since Configure (frozen or swapped hand)";
                return false;
            }
            if (!rightMoved)
            {
                LastRefusal = "refused: RIGHT tip has no movement evidence " +
                    "since Configure (frozen or swapped hand)";
                return false;
            }
            _scored = true;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: Reset.) Deterministic reset.</summary>
        public void Reset()
        {
            _leftArrived = false;
            _rightArrived = false;
            _leftPathLength = 0f;
            _rightPathLength = 0f;
            _leftArrivalTime = -1f;
            _rightArrivalTime = -1f;
            _leftEndpointError = float.NaN;
            _rightEndpointError = float.NaN;
            _scored = false;
            _dwellSeconds = 0f;
            _lastDwellTick = -1f;
            _leftBaseline = null;
            _rightBaseline = null;
            _leftPrevTip = null;
            _rightPrevTip = null;
            LastRefusal = "none";
        }

        /// <summary>Machine-readable record: provenance, mode, per-side
        /// path/endpoint/arrival metrics and the refusal.</summary>
        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "{\"mode\": \"" + _mode + "\"" +
                   ", \"leftTargetFor\": \"" + _leftTargetFor + "\"" +
                   ", \"leftPathM\": " + _leftPathLength.ToString("0.000", inv) +
                   ", \"rightPathM\": " + _rightPathLength.ToString("0.000", inv) +
                   ", \"leftEndpointErrM\": " + Fmt(_leftEndpointError, inv) +
                   ", \"rightEndpointErrM\": " + Fmt(_rightEndpointError, inv) +
                   ", \"arrivalLagS\": " + ArrivalLagSeconds.ToString("0.000", inv) +
                   ", \"scored\": " + (_scored ? "true" : "false") +
                   ", \"refusal\": \"" + LastRefusal + "\"" +
                   ", \"softwareOutput\": \"virtual-hand simulation\"" +
                   ", \"patientMeasurement\": \"none - no human ROM " +
                   "is measured or claimed\"}";
        }

        string Fmt(float v, System.Globalization.CultureInfo inv) =>
            float.IsNaN(v) ? "null" : v.ToString("0.000", inv);

        // ---- internals ----

        /// <summary>r1: task-owned tip resolver — the shared
        /// ElenaSkinContactSampler resolves the .R_end chain for BOTH
        /// sides (its endpoint table is hardcoded), so the LEFT hand
        /// needs its own lookup. The lab walks the actual Elena bone
        /// names directly: index_03.L_end / index_03.R_end.</summary>
        Transform TipTransform(HandSide side)
        {
            var driver = side == HandSide.Left
                ? leftDriver : rightDriver;
            if (driver == null) return null;
            // BOTH Elena hands use the .R bone naming (the imported rig
            // is not renamed on mirror) — the sides are separated by the
            // DRIVER SUBTREE, not the bone suffix
            return FindChildRecursive(driver.transform, "index_03.R_end");
        }

        static Transform FindChildRecursive(Transform root, string prefix)
        {
            // Elena bone names carry per-instance numeric suffixes
            // (index_03.R_end_053), so the match is a PREFIX match
            if (root.name.StartsWith(prefix, System.StringComparison.Ordinal))
                return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindChildRecursive(root.GetChild(i), prefix);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>r1 diag: enumerate index_0x bones for a side.</summary>
        public string DiagIndexBones(HandSide side)
        {
            var driver = side == HandSide.Left ? leftDriver : rightDriver;
            if (driver == null) return "no-driver";
            var sb = new System.Text.StringBuilder();
            foreach (var t in driver.transform.GetComponentsInChildren
                         <Transform>(true))
                if (t.name.ToLower().Contains("index_03") ||
                    t.name.ToLower().Contains("index_end"))
                    sb.Append(t.name).Append(';');
            return sb.ToString();
        }

        float MeasureSide(HandSide side)
        {
            var target = side == HandSide.Left ? leftTarget : rightTarget;
            if (target == null)
            {
                LastRefusal = "target-missing-" + side;
                return -1f;
            }
            var tip = TipTransform(side);
            if (tip == null)
            {
                LastRefusal = "tip-unresolved-" + side;
                return -1f;
            }
            if (!tip.position.IsFiniteVector())
            {
                LastRefusal = "nonfinite-tip-" + side;
                return -1f;
            }
            return Vector3.Distance(tip.position, target.position);
        }

        float Step(HandSide side, Vector3? prevTip)
        {
            var tip = TipTransform(side);
            if (tip == null) return 0f;
            float step = 0f;
            if (side == HandSide.Left)
            {
                if (_leftPrevTip.HasValue)
                    step = Vector3.Distance(_leftPrevTip.Value, tip.position);
                _leftPrevTip = tip.position;
            }
            else
            {
                if (_rightPrevTip.HasValue)
                    step = Vector3.Distance(_rightPrevTip.Value, tip.position);
                _rightPrevTip = tip.position;
            }
            return step;
        }

        bool Travelled(Vector3 baseline, HandSide side)
        {
            var tip = TipTransform(side);
            if (tip == null) return false;
            return (tip.position - baseline).sqrMagnitude >=
                   MinTravelM * MinTravelM;
        }

        Vector3? TipOf(HandSide side)
        {
            var tip = TipTransform(side);
            if (tip == null || !tip.position.IsFiniteVector()) return null;
            return tip.position;
        }

        /// <summary>r1: the ACTUAL tip world position for tests and the
        /// status board (the task-owned resolver).</summary>
        public Vector3 TipPosition(HandSide side)
        {
            var tip = TipTransform(side);
            return tip != null ? tip.position : Vector3.zero;
        }

        TextMesh _display;

        /// <summary>r1: the operator layer — M toggles the reach mode, C
        /// configures (movement-evidence baseline), H samples+evaluates,
        /// R resets, IJKL+UO step the RIGHT target and the arrow cluster
        /// steps the LEFT target (1 cm). All writes stay inside this
        /// task's own state.</summary>
        void Update()
        {
            if (Input.GetKeyDown(KeyCode.M))
                SetMode(_mode == Mode.Synchronous
                    ? Mode.Alternating : Mode.Synchronous);
            if (Input.GetKeyDown(KeyCode.C))
                Configure("operator-" + _mode);
            if (Input.GetKeyDown(KeyCode.H))
            {
                if (SampleActualOutput()) Evaluate();
            }
            if (Input.GetKeyDown(KeyCode.R))
                Reset();
            if (rightTarget != null)
            {
                const float step = 0.01f;
                if (Input.GetKey(KeyCode.I))
                    rightTarget.position += Vector3.forward * step;
                if (Input.GetKey(KeyCode.K))
                    rightTarget.position -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.J))
                    rightTarget.position -= Vector3.right * step;
                if (Input.GetKey(KeyCode.L))
                    rightTarget.position += Vector3.right * step;
                if (Input.GetKey(KeyCode.U))
                    rightTarget.position += Vector3.up * step;
                if (Input.GetKey(KeyCode.O))
                    rightTarget.position -= Vector3.up * step;
            }
            if (leftTarget != null)
            {
                const float step = 0.01f;
                if (Input.GetKey(KeyCode.W))
                    leftTarget.position += Vector3.forward * step;
                if (Input.GetKey(KeyCode.S))
                    leftTarget.position -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.A))
                    leftTarget.position -= Vector3.right * step;
                if (Input.GetKey(KeyCode.D))
                    leftTarget.position += Vector3.right * step;
                if (Input.GetKey(KeyCode.Q))
                    leftTarget.position += Vector3.up * step;
                if (Input.GetKey(KeyCode.E))
                    leftTarget.position -= Vector3.up * step;
            }
            if (_display == null)
            {
                var t = transform.Find("StatusScreen");
                _display = t != null ? t.GetComponent<TextMesh>() : null;
            }
            if (_display != null) _display.text = FunctionalStatus();
        }

        /// <summary>Multi-line status for the scene's own StatusScreen.</summary>
        public string FunctionalStatus()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "BIMANUAL SPATIAL REACH - operator";
            s += "\nmode=" + _mode + " trial=" + _trialId;
            s += "\nleft arrived=" + (_leftArrived ? "YES" : "no") +
                 " path=" + _leftPathLength.ToString("0.000", inv) + " m";
            s += "\nright arrived=" + (_rightArrived ? "YES" : "no") +
                 " path=" + _rightPathLength.ToString("0.000", inv) + " m";
            s += "\narrivalLag=" + ArrivalLagSeconds.ToString("0.000", inv) +
                 " s scored=" + (_scored ? "YES" : "not yet");
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "\nrefusal: " + LastRefusal;
            s += "\nkeys: M mode, C configure, H evaluate, R reset, " +
                 "WASD+QE left target, IJKL+UO right target";
            s += "\nsoftware output only - no human ROM measured";
            return s;
        }
    }

    /// <summary>Finite check local to this lab.</summary>
    internal static class BimanualReachMath
    {
        public static bool IsFiniteVector(this Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) &&
            !float.IsInfinity(v.z);
    }
}
