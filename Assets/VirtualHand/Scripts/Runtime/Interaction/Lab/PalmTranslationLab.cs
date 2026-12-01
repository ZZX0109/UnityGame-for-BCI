using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H10-151: measures object translation RELATIVE TO THE PALM from
    /// actual Transform readback. A moving wrist must not create fake in-hand
    /// motion, so every sample is expressed in the palm's local frame before
    /// any displacement metric is computed.
    ///
    /// The observation is always derived from the sampled transforms; the
    /// configured movement target is applied afterwards for the live view only
    /// and never feeds the observed result (spec: don't derive observation
    /// from the target).
    ///
    /// Trace contract: inhand-palm-motion/v1 (synthetic fixtures).
    /// Units: meters, radians, seconds. Time is monotonic seconds.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Palm Translation Lab")]
    [DisallowMultipleComponent]
    public sealed class PalmTranslationLab : MonoBehaviour
    {
        public const string Schema = "inhand-palm-motion/v1";

        /// <summary>Position metric tolerance for known synthetic cases (0.1 mm).</summary>
        public const float PositionToleranceM = 0.0001f;

        [Tooltip("Palm frame the object motion is expressed against.")]
        public Transform palm;

        [Tooltip("Observed object held in / near the hand.")]
        public Transform objectTransform;

        [Tooltip("Live-view objective in object world space; observation never uses this.")]
        public Vector3 movementTarget;

        [Tooltip("World-space marker moved to the movement target for the local view.")]
        public Transform targetMarker;

        /// <summary>One raw readback sample, exactly as captured.</summary>
        public sealed class Sample
        {
            public int Index;
            public float TS;
            public Vector3 PalmPositionM;
            public Quaternion PalmRotation;
            public Vector3 ObjectPositionM;
            public Quaternion ObjectRotation;
            public bool Valid;
        }

        /// <summary>Final per-trial result. Scalars are nonnegative meters/radians.</summary>
        public sealed class TrialResult
        {
            public string Status;                    // "completed" | "rejected"
            public float? RelativeDisplacementM;     // |r_end − r_start|
            public float? RelativePathLengthM;       // Σ |r_i − r_(i−1)|
            public float? RelativeNetAngleRad;       // geodesic angle of q_rel
            public string RejectionReason;           // null unless rejected
        }

        private readonly List<Sample> samples = new List<Sample>();
        private string caseId = "";
        private bool trialActive;
        private bool trialCompleted;
        private TrialResult storedResult;

        public IReadOnlyList<Sample> Samples { get { return samples; } }

        public bool TrialActive { get { return trialActive; } }

        public TrialResult Result { get { return storedResult; } }

        /// <summary>Starts a new trial; discards any previous one entirely.</summary>
        public bool BeginTrial(string newCaseId)
        {
            if (string.IsNullOrEmpty(newCaseId))
            {
                return false;
            }
            caseId = newCaseId;
            samples.Clear();
            trialActive = true;
            trialCompleted = false;
            storedResult = null;
            return true;
        }

        /// <summary>
        /// Captures the actual palm/object transforms at monotonic time tS.
        /// Non-finite poses, missing references and duplicate/backwards times
        /// are recorded with valid=false and force a rejected trial; the caller
        /// keeps control (a rejected sample never throws).
        /// </summary>
        public bool RecordPose(float tS)
        {
            if (!trialActive || trialCompleted)
            {
                return false;
            }

            var sample = new Sample
            {
                Index = samples.Count,
                TS = tS,
                Valid = true,
            };

            if (palm == null || objectTransform == null)
            {
                sample.Valid = false;
                samples.Add(sample);
                return false;
            }

            if (!IsFixtureFrameValid(tS, palm.lossyScale, objectTransform.lossyScale))
            {
                // Non-finite sample time or non-unit/reflected fixture scale
                // violates the inhand-palm-motion/v1 frame contract.
                sample.Valid = false;
                samples.Add(sample);
                return false;
            }

            sample.PalmPositionM = palm.position;
            sample.PalmRotation = palm.rotation;
            sample.ObjectPositionM = objectTransform.position;
            sample.ObjectRotation = objectTransform.rotation;

            if (!IsValidSample(sample.PalmPositionM, sample.PalmRotation,
                    sample.ObjectPositionM, sample.ObjectRotation))
            {
                sample.Valid = false;
                samples.Add(sample);
                return false;
            }

            if (samples.Count > 0)
            {
                var last = samples[samples.Count - 1];
                if (tS <= last.TS)
                {
                    // Non-monotonic or duplicate time: keep the raw readback
                    // but mark it invalid; the trial will be rejected.
                    sample.Valid = false;
                    samples.Add(sample);
                    return false;
                }
            }

            samples.Add(sample);
            return true;
        }

        /// <summary>
        /// Computes the palm-relative metrics once and stores them as the
        /// single result of this trial. Repeated calls return the stored
        /// result without recomputation (exactly one result per trial).
        /// </summary>
        public TrialResult CompleteTrial()
        {
            if (storedResult != null)
            {
                return storedResult;
            }
            if (!trialActive)
            {
                return null;
            }

            trialCompleted = true;
            trialActive = false;

            string rejection = FindRejectionReason();
            if (rejection != null || samples.Count < 2)
            {
                storedResult = new TrialResult
                {
                    Status = "rejected",
                    RelativeDisplacementM = null,
                    RelativePathLengthM = null,
                    RelativeNetAngleRad = null,
                    RejectionReason = rejection ?? ("too_few_samples:" + samples.Count),
                };
                return storedResult;
            }

            // Palm-relative positions r_i = R_palm^-1 * (p_obj − p_palm).
            var relative = new List<Vector3>(samples.Count);
            var relativeRotations = new List<Quaternion>(samples.Count);
            foreach (var s in samples)
            {
                Quaternion inversePalm = Quaternion.Inverse(s.PalmRotation);
                relative.Add(inversePalm * (s.ObjectPositionM - s.PalmPositionM));
                relativeRotations.Add(inversePalm * s.ObjectRotation);
            }

            float pathLength = 0f;
            for (int i = 1; i < relative.Count; i++)
            {
                pathLength += Vector3.Distance(relative[i - 1], relative[i]);
            }

            float displacement = Vector3.Distance(relative[relative.Count - 1], relative[0]);
            float netAngle = GeodesicAngleRad(relativeRotations[0], relativeRotations[relativeRotations.Count - 1]);

            storedResult = new TrialResult
            {
                Status = "completed",
                RelativeDisplacementM = Mathf.Max(0f, displacement),
                RelativePathLengthM = Mathf.Max(0f, pathLength),
                RelativeNetAngleRad = Mathf.Max(0f, netAngle),
                RejectionReason = null,
            };
            return storedResult;
        }

        /// <summary>Discards the current trial (mid-trial or after completion).</summary>
        public void ResetTrial()
        {
            samples.Clear();
            caseId = "";
            trialActive = false;
            trialCompleted = false;
            storedResult = null;
        }

        /// <summary>Moves the visible target marker; pure view, never sampled.</summary>
        public void ApplyMovementTargetForView()
        {
            if (targetMarker != null)
            {
                targetMarker.position = movementTarget;
            }
        }

        /// <summary>Serializes the trace in the inhand-palm-motion/v1 contract.</summary>
        public string ExportTraceJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"").Append(Schema).Append("\",\n");
            sb.Append("  \"case_id\": \"").Append(Escape(caseId)).Append("\",\n");
            sb.Append("  \"fixture_kind\": \"synthetic\",\n");
            sb.Append("  \"samples\": [\n");
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i];
                sb.Append("    {\"index\": ").Append(s.Index)
                    .Append(", \"t_s\": ").Append(F(s.TS))
                    .Append(", \"palm_position_m\": ").Append(Vec(s.PalmPositionM))
                    .Append(", \"palm_rotation_xyzw\": ").Append(Quat(s.PalmRotation))
                    .Append(", \"object_position_m\": ").Append(Vec(s.ObjectPositionM))
                    .Append(", \"object_rotation_xyzw\": ").Append(Quat(s.ObjectRotation))
                    .Append(", \"valid\": ").Append(s.Valid ? "true" : "false").Append("}");
                sb.Append(i + 1 < samples.Count ? ",\n" : "\n");
            }
            sb.Append("  ],\n");
            sb.Append("  \"result\": {\"status\": ");
            if (storedResult == null)
            {
                sb.Append("null}");
            }
            else
            {
                sb.Append("\"").Append(storedResult.Status).Append("\", \"relative_displacement_m\": ")
                    .Append(Scalar(storedResult.RelativeDisplacementM))
                    .Append(", \"relative_path_length_m\": ").Append(Scalar(storedResult.RelativePathLengthM))
                    .Append(", \"relative_net_angle_rad\": ").Append(Scalar(storedResult.RelativeNetAngleRad)).Append("}");
            }
            if (storedResult != null && storedResult.RejectionReason != null)
            {
                sb.Append(",\n  \"rejection_reason\": \"").Append(Escape(storedResult.RejectionReason)).Append("\"");
            }
            sb.Append("\n}\n");
            return sb.ToString();
        }

        /// <summary>Writes the trace JSON; returns the written path.</summary>
        public string ExportTrace(string path)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(path, ExportTraceJson(), new UTF8Encoding(false));
            return path;
        }

        private string FindRejectionReason()
        {
            for (int i = 0; i < samples.Count; i++)
            {
                if (!samples[i].Valid)
                {
                    return "invalid_sample:" + i;
                }
            }
            return null;
        }

        /// <summary>
        /// Pure sample gate: finite poses and usable (non-degenerate) rotations.
        /// Public so the non-finite branch stays verifiable — Unity's
        /// Transform.position setter rejects NaN, so that path cannot be
        /// reached through a real Transform readback.
        /// </summary>
        public static bool IsValidSample(Vector3 palmPosition, Quaternion palmRotation,
            Vector3 objectPosition, Quaternion objectRotation)
        {
            return IsFinite(palmPosition) && IsFinite(objectPosition)
                && IsFiniteRotation(palmRotation) && IsFiniteRotation(objectRotation);
        }

        /// <summary>
        /// Pure fixture gate (ASTRA-DEV-GLM-H10-151-V1): sample time must be
        /// finite and both fixture transforms must carry unit positive scale
        /// (no reflected basis), per the inhand-palm-motion/v1 contract.
        /// </summary>
        public static bool IsFixtureFrameValid(float tS, Vector3 palmScale, Vector3 objectScale)
        {
            return IsFiniteTime(tS) && IsUnitPositiveScale(palmScale) && IsUnitPositiveScale(objectScale);
        }

        private static bool IsFiniteTime(float tS)
        {
            return !float.IsNaN(tS) && !float.IsInfinity(tS);
        }

        private static bool IsUnitPositiveScale(Vector3 scale)
        {
            const float tolerance = 1e-3f;
            return IsFinite(scale) && scale.x > 0f && scale.y > 0f && scale.z > 0f
                && Mathf.Abs(scale.x - 1f) <= tolerance
                && Mathf.Abs(scale.y - 1f) <= tolerance
                && Mathf.Abs(scale.z - 1f) <= tolerance;
        }

        private static float GeodesicAngleRad(Quaternion a, Quaternion b)
        {
            float dot = Mathf.Clamp(Quaternion.Dot(a, b), -1f, 1f);
            return 2f * Mathf.Acos(Mathf.Abs(dot));
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        private static bool IsFiniteRotation(Quaternion q)
        {
            return !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) && !float.IsNaN(q.w)
                && !float.IsInfinity(q.x) && !float.IsInfinity(q.y) && !float.IsInfinity(q.z)
                && !float.IsInfinity(q.w) && Mathf.Abs(q.x) + Mathf.Abs(q.y) + Mathf.Abs(q.z) + Mathf.Abs(q.w) > 1e-8f;
        }

        private static string Scalar(float? value)
        {
            return value.HasValue ? F(value.Value) : "null";
        }

        private static string Vec(Vector3 v)
        {
            return "[" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + "]";
        }

        private static string Quat(Quaternion q)
        {
            return "[" + F(q.x) + ", " + F(q.y) + ", " + F(q.z) + ", " + F(q.w) + "]";
        }

        private static string F(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Escape(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
