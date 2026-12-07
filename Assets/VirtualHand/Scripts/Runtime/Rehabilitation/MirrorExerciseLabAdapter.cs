// Task-owned GLM-H17-122: the mirror-therapy adapter for the ACCEPTED
// bilateral HandJointLab. The user drives the OPERATING side's existing
// observed-control channels; a versioned calibrated mapping reflects those
// channel values onto the TARGET side through the same lab. Provenance is
// explicit and side-separated: MANUAL on the operating side (the user's own
// input), MIRROR_DERIVED on the target side (software display motion).
//
// Honesty contract (spec v1):
//   - a mirrored virtual pose is NEVER voluntary patient movement: the
//     session controller excludes the target side from voluntary scoring
//     while the mirror is active, so mirror-only animation counts zero
//     voluntary successes;
//   - the mapping is a CALIBRATED identity over the Elena per-side 20-channel
//     order (both sides share one flexion-semantic order — no name-based
//     sign guessing), versioned mirror-mapping/1.0.0;
//   - invalid (nonfinite) operating input refuses WITHOUT partial target
//     motion: nothing is written for that update;
//   - tracking loss or an unbound lab stops new mirror updates;
//   - target-side active patient input is OPTIONAL and separately labelled
//     (ACTIVE_PATIENT); it never gets silently overwritten by the mirror —
//     a channel the user explicitly drove on the target side keeps its value
//     until the next mirror update that explicitly includes it.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public sealed class MirrorExerciseLabAdapter : MonoBehaviour
    {
        /// <summary>Versioned mirror mapping identity (calibrated, not
        /// name-based sign guessing).</summary>
        public const string MappingVersion = "mirror-mapping/1.0.0";

        /// <summary>Elena per-side channel count (the lab's contract).</summary>
        public const int ChannelCount = 20;

        [Tooltip("The ACCEPTED bilateral diagnostic lab (single control " +
                 "writer).")]
        public HandJointLab lab;

        /// <summary>Which side the user operates (drives).</summary>
        public HandSide OperatingSide { get; private set; } = HandSide.Right;

        /// <summary>Which side displays the mirrored pose (derived).</summary>
        public HandSide TargetSide =>
            OperatingSide == HandSide.Left ? HandSide.Right : HandSide.Left;

        /// <summary>
        /// r2 (review hour17): fired after EVERY successful mirror write to
        /// the target side. The session controller subscribes to this and
        /// revokes active-patient eligibility on each write — a mirrored
        /// pose can never ride on a previously registered input event.
        /// </summary>
        public event System.Action TargetSideWritten;

        /// <summary>
        /// r3 (review hour18): the exact 20-channel vector the LAST mirror
        /// write left on the target side. Active-patient registration is
        /// granted ONLY when the live target-side controls differ from
        /// this — real movement, not a bare method call.
        /// </summary>
        readonly float[] _lastWrittenTarget = new float[ChannelCount];

        /// <summary>True once a mirror write has produced a reference
        /// vector (before that, registration cannot verify movement).</summary>
        public bool HasWrittenTarget { get; private set; }

        /// <summary>
        /// r3 (review hour18): true when the live target-side control
        /// vector differs from what the last mirror write left there —
        /// i.e. the target hand actually MOVED after the mirror wrote it.
        /// At least one channel must differ beyond a float-noise floor
        /// so 1e-4 jitter cannot qualify.
        /// </summary>
        public bool TargetSideMovedSinceLastWrite()
        {
            if (!HasWrittenTarget) return false;
            for (int i = 0; i < ChannelCount; i++)
            {
                float live = lab.GetControl(TargetSide, i);
                if (float.IsNaN(live) || float.IsInfinity(live)) continue;
                if (Mathf.Abs(live - _lastWrittenTarget[i]) > 1e-4f)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// r7 (review hour13): the authorized-frame binding check — the
        /// GIVEN vector (the authorized snapshot's own composed 20-channel
        /// content) must differ per-channel from what the mirror wrote.
        /// This binds the credential to ONE frame: a fresh authorized
        /// publication that merely echoes the mirrored pose does not
        /// qualify, and fabricated lab-side motion without a matching
        /// frame does not qualify either.
        /// </summary>
        public bool TargetSideDiffersFromLastWrite(float[] vector)
        {
            if (!HasWrittenTarget || vector == null ||
                vector.Length != ChannelCount)
                return false;
            for (int i = 0; i < ChannelCount; i++)
            {
                float v = vector[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                if (Mathf.Abs(v - _lastWrittenTarget[i]) > 1e-4f)
                    return true;
            }
            return false;
        }

        /// <summary>True after SelectOperatingSide/ResetMirror until the
        /// next mapping update — side swaps clear stale derived state.</summary>
        public bool TargetSideClean { get; private set; }

        /// <summary>How many mirror updates wrote the target side this
        /// session (the derived-motion counter; voluntary successes are
        /// NOT derived from this).</summary>
        public int MirrorUpdatesApplied { get; private set; }

        /// <summary>The last refusal reason, for the scene UI.</summary>
        public string LastRefusal { get; private set; } = "none";

        readonly List<string> _trace = new List<string>();

        /// <summary>
        /// Selects the operating side. A side swap RESETS stale derived
        /// state (edge case: the swap must not leave the previous side's
        /// mirrored pose counted into the new target).
        /// </summary>
        public void SelectOperatingSide(HandSide side)
        {
            OperatingSide = side;
            TargetSideClean = true;
            MirrorUpdatesApplied = 0;
            _trace.Add("SIDE operating=" + side + " target=" + TargetSide +
                " mapping=" + MappingVersion);
        }

        /// <summary>
        /// Reads the operating side's 20 channels and reflects them onto
        /// the target side through the versioned mapping. Returns false
        /// (with LastRefusal) when the lab is unbound (tracking/source
        /// loss) or any operating value is nonfinite — in BOTH cases the
        /// target side is left untouched (no partial target motion).
        /// </summary>
        public bool ApplyMirroredPose()
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-unbound (tracking/source loss)";
                return false;
            }

            // read + validate FIRST: nothing is written unless the whole
            // operating vector is usable (no partial target motion)
            var values = new float[ChannelCount];
            for (int i = 0; i < ChannelCount; i++)
            {
                float v = lab.GetControl(OperatingSide, i);
                if (float.IsNaN(v) || float.IsInfinity(v))
                {
                    LastRefusal = "nonfinite operating channel " + i;
                    return false;
                }
                values[i] = v;
            }

            // calibrated mapping v1.0.0: the Elena per-side channel order
            // IS the calibrated bilateral correspondence (index i ↔ index i
            // with the side identity carried by the lab's HandSide key), so
            // the mirror is the bounded identity — written to the TARGET
            // side only, provenance MIRROR_DERIVED.
            for (int i = 0; i < ChannelCount; i++)
                lab.SetControl(TargetSide, i, values[i]);

            // r3: remember EXACTLY what the mirror left on the target side
            // — registration compares live controls against this reference
            Array.Copy(values, _lastWrittenTarget, ChannelCount);
            HasWrittenTarget = true;

            MirrorUpdatesApplied++;
            TargetSideClean = false;
            LastRefusal = "none";
            TargetSideWritten?.Invoke();
            if (_trace.Count == 0 || MirrorUpdatesApplied % 25 == 1)
                _trace.Add("MIRROR t=" + Time.unscaledTime.ToString("0.000",
                    System.Globalization.CultureInfo.InvariantCulture) +
                    " " + OperatingSide + "->" + TargetSide +
                    " mapping=" + MappingVersion);
            return true;
        }

        /// <summary>
        /// Clears the mirror trace/counters and marks the target side clean
        /// (the scene's Reset button; also the pause/resume re-arm).
        /// </summary>
        public void ResetMirror()
        {
            MirrorUpdatesApplied = 0;
            TargetSideClean = true;
            // r3: a reset wipes the movement reference too — a stale
            // "last written" vector must not qualify future registrations
            HasWrittenTarget = false;
            _trace.Add("RESET");
        }

        /// <summary>
        /// Exports the source-labelled observed-versus-derived trace as a
        /// versioned JSON document (the session evidence artifact).
        /// </summary>
        public string ExportMirrorTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"mapping\": \"").Append(MappingVersion).Append("\", ");
            sb.Append("\"operatingSide\": \"").Append(OperatingSide)
                .Append("\", ");
            sb.Append("\"targetSide\": \"").Append(TargetSide).Append("\", ");
            sb.Append("\"provenance\": {\"operating\": \"MANUAL\", ")
                .Append("\"target\": \"MIRROR_DERIVED\"}, ");
            sb.Append("\"mirrorUpdates\": ").Append(MirrorUpdatesApplied)
                .Append(", ");
            sb.Append("\"voluntaryContributionFromMirror\": 0, ");
            sb.Append("\"trace\": [");
            for (int i = 0; i < _trace.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('\"').Append(_trace[i].Replace("\"", "'"))
                    .Append('\"');
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }
}
