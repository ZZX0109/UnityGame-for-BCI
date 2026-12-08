// GLM-H13-101: application-level calibrated world-to-canonical adapter for
// the accepted H12-020 desktop Dexterous Input Lab. The lab stores a
// versioned per-user calibration profile — a world rigid board pose
// (origin + unit quaternion) and a finite positive uniform personal size
// factor — and maps a world fingertip probe through the inverse rigid pose
// and the personal factor into the FROZEN H12-151 canonical board-local
// metres before the existing VirtualKeyboardGeometry.TryGetCandidate(u,v,n)
// classifies it. Frames submitted to the accepted H12-022 bridge are built
// in the CALIBRATED board's world space so the accepted ingress's own
// board.InverseTransformPoint path sees exactly the same canonical probe —
// the frozen geometry, the sole text consumer and the H12-020 trial metric
// definitions stay untouched, and no real VR device is claimed anywhere.
using System;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration
{
    public sealed class SpatialKeyboardCalibrationLab : MonoBehaviour
    {
        public const string RootName = "SpatialKeyboardCalibrationLabRoot";
        public const string DisplayRootName = "CalibrationDisplay";
        public const string CaptureCameraName = "CalibrationCaptureCamera";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "SpatialKeyboardCalibrationLab.unity";

        /// <summary>The explicitly supported personal-size interval. The
        /// H12-151 grid is frozen at unit scale; a personal factor outside
        /// this band is refused as unsupported, never clamped.</summary>
        public const double MinPersonalScale = 0.5;
        public const double MaxPersonalScale = 2.0;

        [Tooltip("The accepted H12-022 bridge — the sole event-to-text " +
                 "consumer this lab submits authorized frames to.")]
        public DexterousInputLabBridge bridge;

        [Tooltip("The CALIBRATED board transform the lab owns: its world " +
                 "pose is the calibration profile's rigid pose; its local " +
                 "scale stays unit (the personal factor is applied to the " +
                 "probe mapping in double precision, never as lossy " +
                 "Transform scale the frozen geometry refuses).")]
        public Transform calibratedBoard;

        CalibrationProfile _profile;
        long _revision;
        int _resetEpoch;

        /// <summary>The versioned calibration profile (immutable once
        /// published through SetBoardPose/SetPersonalScale).</summary>
        public struct CalibrationProfile
        {
            public Vector3 BoardOrigin;
            public Quaternion BoardRotation;
            public double PersonalScale;
            public long Revision;
        }

        /// <summary>The active calibration read.</summary>
        public CalibrationProfile Profile => _profile;

        /// <summary>Typed refusal for the last mapping/submit attempt.</summary>
        public string LastRefusal { get; private set; } = "none";

        /// <summary>The last accepted candidate's key label (diagnostic
        /// view; the accepted bridge's own text remains the sole text).</summary>
        public string LastCandidateLabel { get; private set; } = string.Empty;

        /// <summary>Diagnostics view derived from the accepted bridge's
        /// own event trace: whether an open episode exists (Down seen, no
        /// matching Up yet). The bridge trace is the accepted ledger.</summary>
        public bool IsHeldForDiagnostics
        {
            get
            {
                if (bridge == null) return false;
                int downs = 0, ups = 0;
                foreach (var e in bridge.Trace)
                {
                    if (e.Kind == "Down") downs++;
                    else if (e.Kind == "Up") ups++;
                }
                return downs > ups;
            }
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) &&
            !float.IsInfinity(v.z);

        static bool IsFinite(Quaternion q) =>
            !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) &&
            !float.IsNaN(q.w) && !float.IsInfinity(q.x) &&
            !float.IsInfinity(q.y) && !float.IsInfinity(q.z) &&
            !float.IsInfinity(q.w);

        void Awake()
        {
            _profile.BoardOrigin = Vector3.zero;
            _profile.BoardRotation = Quaternion.identity;
            _profile.PersonalScale = 1.0;
            _profile.Revision = 0;
        }

        /// <summary>Applied to the calibrated board transform so the
        /// accepted ingress's InverseTransformPoint sees the calibrated
        /// pose with UNIT local scale (the frozen geometry refuses
        /// lossyScale != 1 by design).</summary>
        void SyncBoardTransform()
        {
            if (calibratedBoard == null) return;
            calibratedBoard.position = _profile.BoardOrigin;
            calibratedBoard.rotation = _profile.BoardRotation;
            calibratedBoard.localScale = Vector3.one;
        }

        /// <summary>(Spec: SetBoardPose.) Publishes a new rigid board
        /// pose. The quaternion must be unit (non-zero, normalizable);
        /// the revision advances monotonically.</summary>
        public bool SetBoardPose(Vector3 origin, Quaternion rotation)
        {
            // r2 (review v6): EVERY component finite — the r1 guard
            // (rotation==identity && NaN) could never fire, and a
            // nonfinite origin slipped through
            if (!IsFinite(origin))
            {
                LastRefusal = "nonfinite-origin";
                return false;
            }
            if (!IsFinite(rotation))
            {
                LastRefusal = "invalid-quaternion";
                return false;
            }
            if (Math.Abs(rotation.x) + Math.Abs(rotation.y) +
                Math.Abs(rotation.z) + Math.Abs(rotation.w) < 1e-6f)
            {
                LastRefusal = "invalid-quaternion";
                return false;
            }
            var normalized = Quaternion.Normalize(rotation);
            _profile.BoardOrigin = origin;
            _profile.BoardRotation = normalized;
            _profile.Revision = ++_revision;
            SyncBoardTransform();
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec: SetPersonalScale.) Publishes a new uniform
        /// personal size factor inside the explicitly supported interval.</summary>
        public bool SetPersonalScale(double scale)
        {
            if (double.IsNaN(scale) || double.IsInfinity(scale) ||
                scale < MinPersonalScale || scale > MaxPersonalScale)
            {
                LastRefusal = "unsupported-scale";
                return false;
            }
            _profile.PersonalScale = scale;
            _profile.Revision = ++_revision;
            SyncBoardTransform();
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec: ResetCalibration.) Restores the default
        /// profile: identity pose, unit personal scale.</summary>
        public bool ResetCalibration()
        {
            // r2 (review v6): a mid-episode reset is a DECLARED source
            // switch on the accepted chain — the ingress's epoch gate
            // cancels every live episode, so a held key can never leak
            // its commit into the next profile
            if (bridge != null)
            {
                var cancel = new HandTrackingFrame
                {
                    timestamp = Time.unscaledTimeAsDouble,
                    side = SeatedHandSide.Left,
                    trackingOriginId = "spatial-calibration-lab",
                    inputSource = "MANUAL",
                    sourceSwitchReason = "calibration-reset-" + (++_resetEpoch),
                    validityWindow = 1.0,
                    jointPoses = new Pose[32],
                    jointValidity = new bool[32],
                };
                var cancel2 = new HandTrackingFrame
                {
                    timestamp = Time.unscaledTimeAsDouble + 1e-6,
                    side = SeatedHandSide.Right,
                    trackingOriginId = "spatial-calibration-lab",
                    inputSource = "MANUAL",
                    sourceSwitchReason = "calibration-reset-" + _resetEpoch,
                    validityWindow = 1.0,
                    jointPoses = new Pose[32],
                    jointValidity = new bool[32],
                };
                bridge.SubmitAuthorizedFrame(cancel);
                bridge.SubmitAuthorizedFrame(cancel2);
            }
            _profile.BoardOrigin = Vector3.zero;
            _profile.BoardRotation = Quaternion.identity;
            _profile.PersonalScale = 1.0;
            _profile.Revision = ++_revision;
            SyncBoardTransform();
            LastRefusal = "none";
            return true;
        }

        /// <summary>The CANONICAL board-local probe a world point maps to
        /// under the active calibration: inverse rigid pose, then divide
        /// by the personal factor in double precision. Returns the frozen
        /// (u, v, n) triple the H12-151 seam classifies.</summary>
        public bool TryMapWorldProbe(Vector3 worldProbe,
            out double u, out double v, out double n)
        {
            u = v = n = double.NaN;
            if (!IsFinite(worldProbe))
            {
                LastRefusal = "nonfinite-probe";
                return false;
            }
            if (_profile.Revision == 0)
            {
                // SetBoardPose/SetPersonalScale/ResetCalibration all
                // advance the revision; a fresh lab has none yet
                _profile.Revision = 1;
                SyncBoardTransform();
            }
            var rigidLocal = InverseRigid(worldProbe);
            u = rigidLocal.x / _profile.PersonalScale;
            v = rigidLocal.z / _profile.PersonalScale;
            n = rigidLocal.y / _profile.PersonalScale;
            return true;
        }

        /// <summary>Inverse of the profile's rigid transform, applied in
        /// float for the transform step then held in double for the scale
        /// division (the frozen seam's own unit is micrometre-grid metres).</summary>
        Vector3 InverseRigid(Vector3 world)
        {
            var delta = world - _profile.BoardOrigin;
            return Quaternion.Inverse(_profile.BoardRotation) * delta;
        }

        /// <summary>Maps a world probe and classifies it through the
        /// FROZEN H12-151 seam without submitting anything. The candidate
        /// label is the acceptance-path diagnostic.</summary>
        public bool TryClassifyWorldProbe(Vector3 worldProbe,
            out VirtualKeyboardGeometry.Candidate candidate)
        {
            candidate = default;
            if (!TryMapWorldProbe(worldProbe, out var u, out var v,
                    out var n))
                return false;
            if (!VirtualKeyboardGeometry.TryGetCandidate(u, v, n,
                    out candidate))
            {
                LastRefusal = "off-board-probe";
                LastCandidateLabel = string.Empty;
                return false;
            }
            LastCandidateLabel = candidate.Key.ToString();
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec: SubmitCalibratedManualFrame.) Builds ONE
        /// authorized MANUAL HandTrackingFrame whose pressed tip sits at
        /// the CALIBRATED world position of a canonical board-local key
        /// point, and submits it once through the accepted H12-022
        /// bridge. The canonical point is expressed in the FROZEN
        /// H12-151 board-local metres (u right, v "rows", y depth with
        /// pressed BELOW the plane = negative y), then mapped through the
        /// personal factor and the calibrated rigid pose into world.</summary>
        public bool SubmitCalibratedManualFrame(
            SeatedHandSide side, FingertipIdentity.Kind tipKind,
            Vector3 canonicalBoardLocalPressed, double nowSeconds)
        {
            if (bridge == null)
            {
                LastRefusal = "bridge-missing";
                return false;
            }
            if (_profile.Revision == 0)
            {
                LastRefusal = "not-calibrated";
                return false;
            }
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
            {
                LastRefusal = "nonfinite-timestamp";
                return false;
            }
            if (!IsFinite(canonicalBoardLocalPressed))
            {
                LastRefusal = "nonfinite-probe";
                return false;
            }

            // canonical -> calibrated world. The RIGID pose alone maps
            // the frame: the accepted ingress re-derives board-local
            // coordinates through its own board.InverseTransformPoint, so
            // a personal factor pre-multiplied here would reach the
            // frozen seam unscaled-back and change the key identity. The
            // personal factor lives in the ADAPTER mapping
            // (TryMapWorldProbe divides it out in double precision), not
            // in the submitted frame's geometry.
            var world = _profile.BoardOrigin +
                        _profile.BoardRotation *
                        canonicalBoardLocalPressed;

            var frame = new HandTrackingFrame
            {
                timestamp = nowSeconds,
                side = side,
                trackingOriginId = "spatial-calibration-lab",
                inputSource = "MANUAL", // explicit provenance, never DEVICE
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
            };
            for (int kind = 0; kind < 5; kind++)
            {
                int slot = DistalJointSlot((FingertipIdentity.Kind)kind);
                bool isPressedTip = (int)tipKind == kind;
                // the pressed tip sits ON the calibrated world point
                // verbatim (the caller bakes the depth sign in: pressed =
                // negative canonical y); the other four tips of the hand
                // rest ABOVE the calibrated board plane at the same
                // canonical (u, v)
                var localRest = canonicalBoardLocalPressed +
                                new Vector3(0f, 0.02f, 0f);
                var restWorld = _profile.BoardOrigin +
                                _profile.BoardRotation * localRest;
                frame.jointPoses[slot] = new Pose(
                    isPressedTip ? world : restWorld,
                    Quaternion.identity);
                frame.jointValidity[slot] = true;
            }
            var ok = bridge.SubmitAuthorizedFrame(frame);
            LastRefusal = ok ? "none" : "bridge-refused";
            return ok;
        }

        // ---- r2 (review v6): task-owned operator layer -----------------
        // The saved scene's INPUT side is operable through this handler:
        // L/R select the side, 1..4 step the draft key along the frozen
        // QWERTY rows, SPACE submits the press+release through the
        // accepted bridge, N resets the calibration (epoch-cancel). The
        // draft keys are the CANONICAL board-local centres, so the
        // visible board (a child of the calibrated board transform) and
        // the classification profile always agree.
        public char OpDraftKey = 'K';

        /// <summary>Poll the operator keyboard once per frame
        /// (batchmode-safe legacy Input).</summary>
        public void PollOperatorKeyboard()
        {
            if (Input.GetKeyDown(KeyCode.L)) _opSide = SeatedHandSide.Left;
            if (Input.GetKeyDown(KeyCode.R)) _opSide = SeatedHandSide.Right;
            if (Input.GetKeyDown(KeyCode.Alpha1)) OpDraftKey = 'Q';
            if (Input.GetKeyDown(KeyCode.Alpha2)) OpDraftKey = 'A';
            if (Input.GetKeyDown(KeyCode.Alpha3)) OpDraftKey = 'B';
            if (Input.GetKeyDown(KeyCode.Alpha4)) OpDraftKey = 'P';
            if (Input.GetKeyDown(KeyCode.N)) ResetCalibration();
            if (Input.GetKeyDown(KeyCode.Space))
                OperatorPressAndRelease(OpDraftKey, _opSide);
        }

        SeatedHandSide _opSide = SeatedHandSide.Right;
        double _opClock;

        /// <summary>One press+release of a canonical key centre through
        /// the accepted bridge (two stamped frames).</summary>
        public bool OperatorPressAndRelease(char key, SeatedHandSide side)
        {
            var kind = side == SeatedHandSide.Left
                ? FingertipIdentity.Kind.Index
                : FingertipIdentity.Kind.Middle;
            var canonical = CanonicalKeyCentre(key);
            var down = canonical + new Vector3(0f, -0.006f, 0f);
            var up = canonical + new Vector3(0f, 0.02f, 0f);
            _opClock += 0.2;
            bool okDown = SubmitCalibratedManualFrame(side, kind, down,
                1000.0 + _opClock);
            _opClock += 0.2;
            bool okUp = SubmitCalibratedManualFrame(side, kind, up,
                1000.0 + _opClock);
            return okDown && okUp;
        }

        /// <summary>The frozen QWERTY grid canonical centre (the same
        /// table VirtualKeyboardGeometry classifies).</summary>
        public static Vector3 CanonicalKeyCentre(char key)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            for (int row = 0; row < 3; row++)
            {
                int col = rows[row].IndexOf(
                    char.ToUpperInvariant(key));
                if (col < 0) continue;
                float u = (offsets[row] + (col + 0.5f) * 19000f) / 1e6f;
                float v = (row * 19000f + 8500f) / 1e6f;
                return new Vector3(u, 0f, v);
            }
            return Vector3.zero;
        }

        void Update()
        {
            PollOperatorKeyboard();
        }

        static int DistalJointSlot(FingertipIdentity.Kind kind)
        {
            switch (kind)
            {
                case FingertipIdentity.Kind.Thumb:
                    return (int)TrackedJoint.ThumbTip - 1;   // 5
                case FingertipIdentity.Kind.Index:
                    return (int)TrackedJoint.IndexTip - 1;   // 10
                case FingertipIdentity.Kind.Middle:
                    return (int)TrackedJoint.MiddleTip - 1;  // 15
                case FingertipIdentity.Kind.Ring:
                    return (int)TrackedJoint.RingTip - 1;    // 20
                case FingertipIdentity.Kind.Pinky:
                    return (int)TrackedJoint.LittleTip - 1;  // 25
                default:
                    return 0;
            }
        }

        /// <summary>(Spec: ExportCalibration.) The machine-readable
        /// calibration record with the provenance banner.</summary>
        public string ExportCalibration()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"source\": \"MANUAL software calibration - ");
            sb.Append("virtual-hand simulation, not patient measurement\"");
            sb.Append(", \"boardOrigin\": [")
              .Append(_profile.BoardOrigin.x.ToString("0.####")).Append(", ")
              .Append(_profile.BoardOrigin.y.ToString("0.####")).Append(", ")
              .Append(_profile.BoardOrigin.z.ToString("0.####")).Append(']');
            sb.Append(", \"boardRotation\": [")
              .Append(_profile.BoardRotation.x.ToString("0.####")).Append(", ")
              .Append(_profile.BoardRotation.y.ToString("0.####")).Append(", ")
              .Append(_profile.BoardRotation.z.ToString("0.####")).Append(", ")
              .Append(_profile.BoardRotation.w.ToString("0.####")).Append(']');
            sb.Append(", \"personalScale\": ")
              .Append(_profile.PersonalScale.ToString("0.####"));
            sb.Append(", \"revision\": ").Append(_profile.Revision);
            sb.Append(", \"lastRefusal\": \"").Append(LastRefusal).Append('"');
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation\"");
            sb.Append(", \"patientMeasurement\": \"none — no human ROM");
            sb.Append(" is measured or claimed\"");
            sb.Append('}');
            return sb.ToString();
        }
    }
}
