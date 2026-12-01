using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H10-152: measures sphere/cylinder rotation RELATIVE TO THE PALM.
    /// A cylinder axis alone cannot prove roll, so both the full relative
    /// quaternion and the off-axis marker angle are tracked. Completion and
    /// residual orientation error are evaluated with the geodesic angular
    /// distance between normalized quaternions; q and −q are the same
    /// rotation (sign-equivalent endpoints).
    ///
    /// Trace contract: inhand-palm-motion/v1 (synthetic fixtures).
    /// Units: meters, radians, seconds. Time is monotonic seconds.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Palm Rotation Lab")]
    [DisallowMultipleComponent]
    public sealed class PalmRotationLab : MonoBehaviour
    {
        public const string Schema = "inhand-palm-motion/v1";

        /// <summary>Spec metric: known movement/residual angles within 0.001 rad.</summary>
        public const float AngleToleranceRad = 0.001f;

        [Tooltip("Palm frame the object rotation is expressed against.")]
        public Transform palm;

        [Tooltip("Observed object held in / near the hand.")]
        public Transform objectTransform;

        [Tooltip("Target orientation in palm-LOCAL space (what 'aligned' means).")]
        public Quaternion targetLocalRotation = Quaternion.identity;

        [Tooltip("Optional object axis whose change proves roll about the cylinder axis.")]
        public Vector3 markerLocalAxis = Vector3.right;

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

        /// <summary>Final per-trial result. Angles are nonnegative radians.</summary>
        public sealed class TrialResult
        {
            public string Status;               // "completed" | "rejected"
            public float? RelativeNetAngleRad;  // |q_rel_end − q_rel_start| geodesic
            public float? ResidualAngleRad;     // |q_rel_end − target| geodesic
            public string RejectionReason;      // null unless rejected

            // --- ASTRA-DEV-GLM-H10-152-V1 appended fields (trace-only additions;
            // existing contract fields above are unchanged) ---

            /// <summary>Σ of per-segment geodesic angles of q_rel — distinguishes
            /// out-and-back motion (net 0, cumulative &gt; 0) from holds.</summary>
            public float? CumulativeAngleRad;

            /// <summary>Net rotation axis in palm-LOCAL space (unit); null when unobservable.</summary>
            public Vector3? NetAxisPalmUnit;

            /// <summary>Honest observability provenance: "marker-assisted" when a
            /// marker axis is configured (roll provable), else "geometry-only"
            /// (sphere/cylinder twist is not observable from shape alone).</summary>
            public string Observability;
        }

        private readonly List<Sample> samples = new List<Sample>();
        private string caseId = "";
        private bool trialActive;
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
            storedResult = null;
            return true;
        }

        /// <summary>
        /// Captures the actual palm/object transforms at monotonic time tS.
        /// Non-finite or near-zero quaternions, missing references and
        /// non-monotonic times are marked invalid and reject the trial.
        /// </summary>
        public bool RecordPose(float tS)
        {
            if (!trialActive)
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

            if (samples.Count > 0 && tS <= samples[samples.Count - 1].TS)
            {
                sample.Valid = false;
                samples.Add(sample);
                return false;
            }

            samples.Add(sample);
            return true;
        }

        /// <summary>
        /// Scores the fixture once after the final accepted sample. Repeated
        /// calls return the stored result (exactly one result per trial).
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

            string rejection = FindRejectionReason();
            if (rejection != null || samples.Count < 2)
            {
                storedResult = new TrialResult
                {
                    Status = "rejected",
                    RelativeNetAngleRad = null,
                    ResidualAngleRad = null,
                    RejectionReason = rejection ?? ("too_few_samples:" + samples.Count),
                };
                trialActive = false;
                return storedResult;
            }

            Quaternion relativeStart = RelativeRotation(0);
            Quaternion relativeEnd = RelativeRotation(samples.Count - 1);

            // Per-segment cumulative angle of the palm-relative rotation —
            // distinguishes out-and-back motion (net ≈ 0, cumulative > 0)
            // from a hold (both ≈ 0).
            float cumulative = 0f;
            for (int i = 1; i < samples.Count; i++)
            {
                Quaternion previous = RelativeRotation(i - 1);
                Quaternion current = RelativeRotation(i);
                Quaternion delta = Quaternion.Inverse(previous) * current;
                float n = Mathf.Sqrt(delta.x * delta.x + delta.y * delta.y + delta.z * delta.z + delta.w * delta.w);
                if (n > 1e-8f)
                {
                    var normalized = new Quaternion(delta.x / n, delta.y / n, delta.z / n, delta.w / n);
                    float s = Mathf.Sqrt(normalized.x * normalized.x + normalized.y * normalized.y
                        + normalized.z * normalized.z);
                    // 2·atan2(|v|, |w|) — the geodesic angle of this segment,
                    // sign-equivalent under q → −q by construction.
                    cumulative += 2f * Mathf.Atan2(s, Mathf.Abs(normalized.w));
                }
            }
            cumulative = Mathf.Max(0f, cumulative);

            bool axisObservable = TryShortestAxisAngle(
                Quaternion.Inverse(relativeStart) * relativeEnd, out var netAxisVec, out _);
            Vector3? netAxis = axisObservable ? netAxisVec : (Vector3?)null;

            storedResult = new TrialResult
            {
                Status = "completed",
                RelativeNetAngleRad = Mathf.Max(0f, GeodesicAngleRad(relativeStart, relativeEnd)),
                ResidualAngleRad = Mathf.Max(0f, GeodesicAngleRad(relativeEnd, targetLocalRotation)),
                RejectionReason = null,
                CumulativeAngleRad = cumulative,
                NetAxisPalmUnit = axisObservable ? netAxis : null,
                Observability = markerLocalAxis.sqrMagnitude > 1e-8f
                    ? "marker-assisted"
                    : "geometry-only",
            };
            trialActive = false;
            return storedResult;
        }

        /// <summary>Discards the current trial (mid-trial or after completion).</summary>
        public void ResetTrial()
        {
            samples.Clear();
            caseId = "";
            trialActive = false;
            storedResult = null;
        }

        /// <summary>
        /// Object-world direction of the marker axis at a sample — the visible
        /// off-axis marker whose change proves roll around a cylinder axis.
        /// </summary>
        public Vector3 MarkerWorldAxis(int sampleIndex)
        {
            var s = samples[sampleIndex];
            return s.ObjectRotation * markerLocalAxis;
        }

        /// <summary>Geodesic angle between two normalized quaternions (0..π).</summary>
        public static float GeodesicAngleRad(Quaternion a, Quaternion b)
        {
            float dot = Mathf.Clamp(Mathf.Abs(Quaternion.Dot(a, b)), 0f, 1f);
            return 2f * Mathf.Acos(dot);
        }

        /// <summary>
        /// Shortest-arc axis-angle of a rotation (ASTRA-DEV-GLM-H10-152-V1):
        /// atan2 formulation stays stable for small angles; the whole
        /// quaternion is sign-flipped when w &lt; 0 only to pick the shortest
        /// representative — per-component sign fixes are forbidden (q and −q
        /// are the same rotation). Returns false when the axis is not
        /// observable (non-finite/near-zero quaternion, or angle below ~1e-7
        /// rad so no axis exists); angle is still 0 there.
        /// </summary>
        public static bool TryShortestAxisAngle(Quaternion q, out Vector3 axis, out float angleRad)
        {
            float n = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (!float.IsFinite(n) || n < 1e-8f)
            {
                axis = Vector3.zero;
                angleRad = 0f;
                return false;
            }
            var normalized = new Quaternion(q.x / n, q.y / n, q.z / n, q.w / n);
            if (normalized.w < 0f)
            {
                normalized = new Quaternion(-normalized.x, -normalized.y, -normalized.z, -normalized.w);
            }
            float s = Mathf.Sqrt(normalized.x * normalized.x + normalized.y * normalized.y
                + normalized.z * normalized.z);
            angleRad = 2f * Mathf.Atan2(s, Mathf.Clamp(normalized.w, 0f, 1f));
            if (s < 1e-7f)
            {
                axis = Vector3.zero;
                return false;
            }
            axis = new Vector3(normalized.x, normalized.y, normalized.z) / s;
            return true;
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
                sb.Append("\"").Append(storedResult.Status).Append("\", \"relative_net_angle_rad\": ")
                    .Append(Scalar(storedResult.RelativeNetAngleRad))
                    .Append(", \"residual_angle_rad\": ").Append(Scalar(storedResult.ResidualAngleRad))
                    .Append(", \"cumulative_angle_rad\": ").Append(Scalar(storedResult.CumulativeAngleRad))
                    .Append(", \"net_axis_palm_unit\": ").Append(Axis(storedResult.NetAxisPalmUnit))
                    .Append(", \"observability\": \"").Append(Escape(storedResult.Observability ?? "geometry-only"))
                    .Append("\"}");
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

        /// <summary>
        /// Pure sample gate: finite poses and usable (non-degenerate) rotations.
        /// Public so the non-finite/near-zero branch stays verifiable — Unity's
        /// Transform.rotation setter rejects a zero quaternion, so that path
        /// cannot be reached through a real Transform readback.
        /// </summary>
        public static bool IsValidSample(Vector3 palmPosition, Quaternion palmRotation,
            Vector3 objectPosition, Quaternion objectRotation)
        {
            return IsFinite(palmPosition) && IsFinite(objectPosition)
                && IsUsableRotation(palmRotation) && IsUsableRotation(objectRotation);
        }

        private Quaternion RelativeRotation(int index)
        {
            var s = samples[index];
            return Quaternion.Inverse(s.PalmRotation) * s.ObjectRotation;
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

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        private static bool IsUsableRotation(Quaternion q)
        {
            float sum = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return !float.IsNaN(sum) && !float.IsInfinity(sum)
                && sum > 1e-8f && sum < 1e8f
                && !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) && !float.IsNaN(q.w)
                && !float.IsInfinity(q.x) && !float.IsInfinity(q.y) && !float.IsInfinity(q.z)
                && !float.IsInfinity(q.w);
        }

        private static string Scalar(float? value)
        {
            return value.HasValue ? F(value.Value) : "null";
        }

        private static string Axis(Vector3? axis)
        {
            return axis.HasValue ? Vec(axis.Value) : "null";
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
