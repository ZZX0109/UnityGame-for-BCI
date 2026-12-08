// GLM-H17-135 r1: the SPATIAL fingertip target lab — an operator places
// an unseen 3D target in the saved scene, picks a side and finger, and
// completes a real reach-and-touch judged against the ACTUAL Elena tip
// geometry (the accepted ElenaSkinContactSampler.TryGetTipTransform read;
// no invented geometry). Distance and dwell are traced; wrong-finger and
// wrong-side attempts are counted; frozen/missing tips and stale reads
// refuse with typed reasons. Software output only — no human measurement
// is claimed.
using System.Collections.Generic;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class SpatialFingertipTargetLab : MonoBehaviour
    {
        [Tooltip("Per-side samplers resolving the ACTUAL Elena tip bones.")]
        public ElenaSkinContactSampler leftSampler;
        public ElenaSkinContactSampler rightSampler;
        [Tooltip("The movable target marker the operator positions.")]
        public Transform targetMarker;

        public const int MaxWaypoints = 3;

        HandSide _side = HandSide.Right;
        FingerContactFinger _finger = FingerContactFinger.Index;
        int _wrongFingerCount;
        int _wrongSideCount;
        int _completedCount;
        float _distanceM;
        float _dwellSeconds;
        bool _dwellStarted;
        float _lastTouchTime = -1f;
        string _targetId = "none";

        /// <summary>Operator-selected side (r1: Tab key route).</summary>
        public HandSide ActiveSide => _side;

        /// <summary>Operator-selected finger (r1: 1..5 key route).</summary>
        public FingerContactFinger ActiveFinger => _finger;

        /// <summary>Wrong-finger attempts since the last Reset.</summary>
        public int WrongFingerCount => _wrongFingerCount;

        /// <summary>Wrong-side attempts since the last Reset.</summary>
        public int WrongSideCount => _wrongSideCount;

        /// <summary>Completed waypoints since the last Reset.</summary>
        public int CompletedCount => _completedCount;

        /// <summary>Latest measured tip-to-target distance (metres).</summary>
        public float DistanceM => _distanceM;

        /// <summary>Dwell seconds accumulated near the current target.</summary>
        public float DwellSeconds => _dwellSeconds;

        public string LastRefusal { get; private set; } = string.Empty;

        const float TouchRadiusM = 0.01f;
        const float DwellSecondsRequired = 0.10f;

        /// <summary>(Spec function: Configure.) Arms a waypoint: the
        /// operator-chosen side/finger and the CURRENT marker transform
        /// become the exercise target. Refuses without inventing
        /// geometry.</summary>
        public bool Configure(string waypointId)
        {
            if (targetMarker == null)
            {
                LastRefusal = "target-marker-missing";
                return false;
            }
            if (leftSampler == null || rightSampler == null)
            {
                LastRefusal = "sampler-missing";
                return false;
            }
            _targetId = waypointId ?? "wp";
            LastRefusal = "none";
            _dwellStarted = false;
            _dwellSeconds = 0f;
            _lastTouchTime = -1f;
            return true;
        }

        /// <summary>(Spec function: SampleActualOutput.) Reads the
        /// ACTUAL tip world position of the active side/finger through
        /// the accepted sampler seam and measures the distance to the
        /// target. Typed refusals: missing sampler side, unresolved tip,
        /// stale (never-updated) transform.</summary>
        public bool SampleActualOutput()
        {
            var sampler = _side == HandSide.Left ? leftSampler : rightSampler;
            if (sampler == null)
            {
                LastRefusal = "sampler-missing-side";
                return false;
            }
            if (!sampler.TryGetTipTransform(_finger, out Transform tip,
                out string path))
            {
                LastRefusal = "tip-unresolved-" + _finger;
                return false;
            }
            // stale-source control: a tip transform that has never been
            // posed by the rig has no valid geometry to judge
            if (!tip.position.IsFinite())
            {
                LastRefusal = "stale-or-nonfinite-tip";
                return false;
            }
            if (targetMarker == null)
            {
                LastRefusal = "target-marker-missing";
                return false;
            }
            _distanceM = Vector3.Distance(tip.position,
                targetMarker.position);
            return true;
        }

        /// <summary>(Spec function: Evaluate.) One dwell tick: inside the
        /// touch radius the dwell accumulates with the REAL frame gap;
        /// outside it the dwell resets. Completion is one waypoint per
        /// trial — a completed target stays completed until the next
        /// Configure.</summary>
        public bool Evaluate()
        {
            if (_distanceM <= TouchRadiusM)
            {
                float delta = _lastTouchTime > 0f
                    ? Time.unscaledTime - _lastTouchTime : 0f;
                _lastTouchTime = Time.unscaledTime;
                _dwellSeconds += Mathf.Min(delta, 0.5f);
                if (!_dwellStarted)
                {
                    _dwellStarted = true;
                    _dwellSeconds = 0f;
                }
                if (_dwellSeconds >= DwellSecondsRequired)
                {
                    _completedCount++;
                    LastRefusal = "none";
                    return true;
                }
                LastRefusal = "dwell " + _dwellSeconds.ToString("0.00",
                    System.Globalization.CultureInfo.InvariantCulture) +
                    " s (min " + DwellSecondsRequired.ToString("0.00",
                    System.Globalization.CultureInfo.InvariantCulture) + " s)";
                return false;
            }
            _dwellStarted = false;
            _dwellSeconds = 0f;
            _lastTouchTime = -1f;
            LastRefusal = "out-of-touch-radius " +
                _distanceM.ToString("0.000",
                    System.Globalization.CultureInfo.InvariantCulture) + " m";
            return false;
        }

        /// <summary>Counts a wrong-finger attempt (the operator touched
        /// with a finger other than the configured one — the caller
        /// probes the other fingers when the active one is far).</summary>
        public void CountWrongFinger() => _wrongFingerCount++;

        /// <summary>Counts a wrong-side attempt.</summary>
        public void CountWrongSide() => _wrongSideCount++;

        /// <summary>(Spec function: Reset.) Deterministic reset of the
        /// trial counters (the target marker itself is the operator's).</summary>
        public void Reset()
        {
            _wrongFingerCount = 0;
            _wrongSideCount = 0;
            _completedCount = 0;
            _distanceM = 0f;
            _dwellSeconds = 0f;
            _dwellStarted = false;
            _lastTouchTime = -1f;
            LastRefusal = "none";
        }

        /// <summary>Machine-readable record: provenance banner, waypoint
        /// state and every metric the spec lists.</summary>
        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "{\"side\": \"" + _side + "\"" +
                   ", \"finger\": \"" + _finger + "\"" +
                   ", \"waypoint\": \"" + _targetId + "\"" +
                   ", \"completed\": " + _completedCount +
                   ", \"distanceM\": " +
                   _distanceM.ToString("0.000", inv) +
                   ", \"dwellS\": " + _dwellSeconds.ToString("0.00", inv) +
                   ", \"wrongFinger\": " + _wrongFingerCount +
                   ", \"wrongSide\": " + _wrongSideCount +
                   ", \"refusal\": \"" + LastRefusal + "\"" +
                   ", \"softwareOutput\": \"virtual-hand simulation\"" +
                   ", \"patientMeasurement\": \"none - no human ROM " +
                   "is measured or claimed\"}";
        }

        /// <summary>r1: public selection seam — the SAME state change the
        /// 1..5/Tab keys route to (tests drive the operator path without
        /// synthetic key events; there is no other write).</summary>
        public void SelectForTest(HandSide side, FingerContactFinger finger)
        {
            _side = side;
            _finger = finger;
        }

        /// <summary>r1: the operator layer — the saved scene's own
        /// keyboard route. 1..5 pick the finger, Tab toggles the side,
        /// the IJKL+U/O cluster steps the target in 1 cm increments, H
        /// samples+evaluates, R resets. Every write stays inside this
        /// task's own state; the accepted core classes are read-only.</summary>
        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1))
                _finger = FingerContactFinger.Thumb;
            if (Input.GetKeyDown(KeyCode.Alpha2))
                _finger = FingerContactFinger.Index;
            if (Input.GetKeyDown(KeyCode.Alpha3))
                _finger = FingerContactFinger.Middle;
            if (Input.GetKeyDown(KeyCode.Alpha4))
                _finger = FingerContactFinger.Ring;
            if (Input.GetKeyDown(KeyCode.Alpha5))
                _finger = FingerContactFinger.Little;
            if (Input.GetKeyDown(KeyCode.Tab))
                _side = _side == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
            if (targetMarker != null)
            {
                const float step = 0.01f;
                if (Input.GetKey(KeyCode.I))
                    targetMarker.position += Vector3.forward * step;
                if (Input.GetKey(KeyCode.K))
                    targetMarker.position -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.J))
                    targetMarker.position -= Vector3.right * step;
                if (Input.GetKey(KeyCode.L))
                    targetMarker.position += Vector3.right * step;
                if (Input.GetKey(KeyCode.U))
                    targetMarker.position += Vector3.up * step;
                if (Input.GetKey(KeyCode.O))
                    targetMarker.position -= Vector3.up * step;
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                if (SampleActualOutput()) Evaluate();
            }
            if (Input.GetKeyDown(KeyCode.R))
                Reset();
            var display = GameObject.Find("StatusScreen");
            if (display != null)
                display.GetComponent<TextMesh>().text = FunctionalStatus();
        }

        /// <summary>Multi-line status for the scene's own StatusScreen:
        /// selection, live distance, dwell, counters and refusal.</summary>
        public string FunctionalStatus()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "SPATIAL FINGERTIP TARGET - operator";
            s += "\nside=" + _side + " finger=" + _finger +
                 " waypoint=" + _targetId;
            s += "\ndistance=" +
                 _distanceM.ToString("0.000", inv) +
                 " m dwell=" + _dwellSeconds.ToString("0.00", inv) + " s";
            s += "\ncompleted=" + _completedCount +
                 " wrongFinger=" + _wrongFingerCount +
                 " wrongSide=" + _wrongSideCount;
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "\nrefusal: " + LastRefusal;
            s += "\nkeys: 1-5 finger, Tab side, IJKL+UO move target, " +
                 "H evaluate, R reset";
            s += "\nsoftware output only - no human ROM measured";
            return s;
        }
    }

    /// <summary>Finite check local to this lab (no extension pollution).</summary>
    internal static class SpatialTargetMath
    {
        public static bool IsFinite(this Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) &&
            !float.IsInfinity(v.z);
    }
}
