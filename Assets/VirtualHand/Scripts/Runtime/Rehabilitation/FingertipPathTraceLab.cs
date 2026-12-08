// GLM-H17-141: operator-defined continuous fingertip PATH tracing on
// the accepted actual-Elena-tip readback seam. The operator defines a
// path of 2-3 waypoints (positioning the movable marker per segment
// with the documented keyboard route), then traces it with the
// selected fingertip. The lab scores per-SEGMENT completion (touch ->
// sustained dwell), the DEVIATION from the segment corridor (endpoint-
// only success hides a wrong route) and SUSTAINED TRACKING (every
// scored sample consumes a fresh routed authorized frame — stable
// epoch, strictly advancing routed revision, the frame the router
// wrote onto the claimed rig). Causal chain identical to the accepted
// H17-138 r7: the scored Elena drivers are claimed by the router
// through the production ControllerHandPair wiring at the first
// admitted frame, and claimed drivers refuse HandJointLab's own
// writes. Observer only — no control write, no second bone writer.
// Software simulation only; no patient measurement.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Rehabilitation
{
    [DefaultExecutionOrder(-20)]
    public class FingertipPathTraceLab : MonoBehaviour
    {
        void Awake()
        {
            // r-acceptance: with the pair wiring SERIALIZED in the
            // scene, the router's Awake (-5) would claim the scored
            // drivers before any explicit Bind — the lab must calibrate
            // first (the CacheBones public gate refuses claimed
            // writers), so the bind runs at -20, ahead of the claim.
            if (lab != null && !lab.IsBound) lab.Bind();
        }

        [Tooltip("Per-side samplers resolving the ACTUAL Elena tip bones.")]
        public ElenaSkinContactSampler leftSampler;
        public ElenaSkinContactSampler rightSampler;

        [Tooltip("The accepted manual joint lab (actual-bone readback).")]
        public HandJointLab lab;

        [Tooltip("The approved authorized input ingress — its read-only " +
                 "snapshot is the ONLY accepted sample provenance.")]
        public HandInputRouter authorizedRouter;

        [Tooltip("The production pair wiring used to hand the scored " +
                 "drivers to the router at the first admitted frame.")]
        public ControllerHandPair pair;

        [Tooltip("The movable waypoint marker the operator positions.")]
        public Transform targetMarker;

        [Tooltip("World-space readout for the live segment results.")]
        public TextMesh statusText;

        [Tooltip("Segment corridor half-width (metres).")]
        public float corridorRadiusM = 0.03f;

        [Tooltip("Dwell seconds required at each waypoint.")]
        public float dwellSecondsRequired = 0.2f;

        [Tooltip("Maximum authorized-sample gap (seconds) a contiguous " +
                 "trace may jump; beyond it the interval is unobserved.")]
        public float maxSampleGapSeconds = 0.5f;

        public const int MaxWaypoints = 3;

        HandSide _side = HandSide.Right;
        FingerContactFinger _finger = FingerContactFinger.Index;
        readonly List<Vector3> _waypoints = new List<Vector3>();
        int _currentSegment;
        bool _segmentInside;
        float _dwellSeconds;
        float _maxDeviationM;
        float _deviationSum;
        int _deviationSamples;
        long _lastConsumedRevision = -1;
        long _lastEpoch = -1;
        double _lastAuthorizedTime;
        double _lastCallerTime;
        string _lastSource = string.Empty;

        public string LastRefusal { get; private set; } = string.Empty;
        public string LastTraceSource { get; private set; } = string.Empty;

        /// <summary>Waypoints of the armed path (world space).</summary>
        public IReadOnlyList<Vector3> Waypoints => _waypoints;

        /// <summary>Zero-based index of the segment being traced.</summary>
        public int CurrentSegment => _currentSegment;

        /// <summary>Segments completed since arm.</summary>
        public int CompletedSegments { get; private set; }

        /// <summary>True when every armed segment completed.</summary>
        public bool PathAchieved { get; private set; }

        /// <summary>Worst lateral deviation from the corridor so far.</summary>
        public float MaxDeviationM => _maxDeviationM;

        /// <summary>Mean lateral deviation over the traced samples.</summary>
        public float MeanDeviationM =>
            _deviationSamples > 0 ? _deviationSum / _deviationSamples : 0f;

        /// <summary>Sustained-tracking dwell accumulated this segment.
        /// </summary>
        public float SegmentDwellSeconds => _dwellSeconds;

        ElenaSkinContactSampler Sampler =>
            _side == HandSide.Left ? leftSampler : rightSampler;

        /// <summary>Arms a path of 2-3 world-space waypoints (typed
        /// refusal for any illegal shape).</summary>
        public bool ConfigurePath(IReadOnlyList<Vector3> waypoints)
        {
            // shape first (the purest typed contract), wiring second
            if (waypoints == null || waypoints.Count < 2 ||
                waypoints.Count > MaxWaypoints)
            {
                LastRefusal = "path-needs-2-or-3-waypoints";
                return false;
            }
            if (leftSampler == null || rightSampler == null)
            {
                LastRefusal = "sampler-missing";
                return false;
            }
            _waypoints.Clear();
            foreach (var wp in waypoints) _waypoints.Add(wp);
            _currentSegment = 0;
            CompletedSegments = 0;
            PathAchieved = false;
            _segmentInside = false;
            _dwellSeconds = 0f;
            _maxDeviationM = 0f;
            _deviationSum = 0f;
            _deviationSamples = 0;
            _lastConsumedRevision = -1;
            _lastEpoch = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            LastTraceSource = string.Empty;
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Selects the tracing hand (typed refusal on a bad
        /// side). Resets the traced progress — a side switch invalidates
        /// the measured path.</summary>
        public bool SelectSide(HandSide side)
        {
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side " + side;
                return false;
            }
            if (_side != side)
            {
                _side = side;
                ResetProgress();
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Selects the tracing finger.</summary>
        public bool SelectFinger(FingerContactFinger finger)
        {
            if (_finger != finger)
            {
                _finger = finger;
                ResetProgress();
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Clears the traced progress (the path itself stays).
        /// </summary>
        public void ResetProgress()
        {
            _currentSegment = 0;
            CompletedSegments = 0;
            PathAchieved = false;
            _segmentInside = false;
            _dwellSeconds = 0f;
            _maxDeviationM = 0f;
            _deviationSum = 0f;
            _deviationSamples = 0;
            _lastConsumedRevision = -1;
            _lastEpoch = -1;
            _lastAuthorizedTime = 0;
            LastRefusal = "reset";
        }

        /// <summary>Observes ONE actual-tip sample gated on the
        /// authorized snapshot (typed MANUAL, stable epoch, strictly
        /// advancing routed revision) and stamped by the lab's own
        /// receipt clock. Scores corridor deviation, per-segment
        /// completion and the sustained-tracking dwell.</summary>
        public bool ObserveActual(double callerTimestamp)
        {
            if (_waypoints.Count < 2)
            {
                LastRefusal = "path-not-armed";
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
                ResetProgress();
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                LastRefusal = "refused: authorized source is " +
                              snap.Source + ", not MANUAL";
                ResetProgress();
                return false;
            }
            if (snap.Epoch != _lastEpoch)
            {
                // an epoch change resets the temporal state (lane
                // recovery); the router enforces strict advance at admit
                ResetProgress();
                _lastEpoch = snap.Epoch;
                _lastConsumedRevision = -1;
            }
            if (snap.RoutedEpoch != snap.Epoch ||
                snap.RoutedRevision != snap.Revision)
            {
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
            if (_lastAuthorizedTime > 0 &&
                receipt - _lastAuthorizedTime > maxSampleGapSeconds)
            {
                LastRefusal = "refused: authorized-sample gap " +
                              (receipt - _lastAuthorizedTime)
                              .ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s exceeds cap";
                ResetProgress();
                _lastAuthorizedTime = receipt;
                return false;
            }
            _lastAuthorizedTime = receipt;
            _lastCallerTime = callerTimestamp;
            _lastSource = snap.Source.ToString();

            // the ACTUAL tip read (the sampler resolves the Elena bone)
            var sampler = Sampler;
            if (sampler == null ||
                !sampler.TryGetTipTransform(_finger, out var tip,
                    out var tipPath))
            {
                LastRefusal = "actual-tip-unavailable " + _finger;
                return false;
            }
            LastTraceSource = "authorized:" + _lastSource + "@epoch=" +
                              snap.Epoch + "/rev=" + snap.Revision +
                              "/" + tipPath;

            // corridor deviation from the CURRENT segment (start -> end)
            var segStart = _waypoints[_currentSegment];
            var segEnd = _waypoints[_currentSegment + 1];
            var pos = tip.position;
            var seg = segEnd - segStart;
            var segLen2 = Vector3.Dot(seg, seg);
            float t = segLen2 > 1e-8f
                ? Mathf.Clamp01(Vector3.Dot(pos - segStart, seg) / segLen2)
                : 0f;
            var projection = segStart + seg * t;
            var deviation = Vector3.Distance(pos, projection);
            _maxDeviationM = Mathf.Max(_maxDeviationM, deviation);
            _deviationSum += deviation;
            _deviationSamples++;

            // waypoint proximity for the segment-endpoint dwell
            var waypoint = _waypoints[_currentSegment + 1];
            var inside = Vector3.Distance(pos, waypoint) <=
                         corridorRadiusM;
            if (inside)
            {
                if (!_segmentInside)
                {
                    _segmentInside = true;
                    _dwellSeconds = 0f;
                }
                _dwellSeconds += Mathf.Min(
                    maxSampleGapSeconds,
                    (float)(receipt - _lastAuthorizedTime + gapCarry));
                gapCarry = receipt - _lastAuthorizedTime;
                if (_dwellSeconds >= dwellSecondsRequired)
                {
                    CompletedSegments++;
                    _currentSegment++;
                    _segmentInside = false;
                    _dwellSeconds = 0f;
                    if (_currentSegment >= _waypoints.Count - 1)
                    {
                        PathAchieved = true;
                    }
                }
                LastRefusal = string.Empty;
            }
            else
            {
                // out of the waypoint radius: the dwell window restarts
                // (continuous tracking, not endpoint-only sampling)
                _segmentInside = false;
                _dwellSeconds = 0f;
                LastRefusal = "outside-waypoint-radius " +
                    deviation.ToString("0.###",
                        CultureInfo.InvariantCulture) + " m";
            }
            return true;
        }

        double gapCarry;

        /// <summary>Admits ONE operator frame carrying the lab's current
        /// intent — the routed composer output is what moves the scored
        /// fingertip (claimed drivers refuse the lab's direct writes).
        /// </summary>
        public bool AdmitOperatorFrame(VirtualHandHost host)
        {
            if (host == null || authorizedRouter == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return false;
            }
            if (_operatorGrant == null &&
                !host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "fingertip-path.operator", out _operatorGrant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return false;
            }
            _operatorRevision++;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = lab.GetControl(_side, c);
            var seat = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                _operatorGrant.SourceId, 1L, _operatorRevision,
                Time.realtimeSinceStartupAsDouble, controls);
            return host.TrySubmitAuthorizedInput(_operatorGrant, in frame,
                out var d) && d.Accepted;
        }

        AuthorizedHandInputGrant _operatorGrant;
        long _operatorRevision;
    }
}
