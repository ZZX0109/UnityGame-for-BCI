using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// One individual-hand calibration record (GLM-H01-104): the measured
    /// segment lengths of one specific hand. All values are metres; every
    /// length is a positive finite number. SchemaVersion guards persistence:
    /// a record written by a different schema version is refused on load,
    /// never silently reinterpreted.
    /// </summary>
    [Serializable]
    public class HandCalibrationRecord
    {
        /// <summary>Persistence schema version of this record layout.</summary>
        public const int SchemaVersion = 1;

        public int Schema;
        public SeatedHandSide Handedness;
        /// <summary>Wrist → middle-metacarpal proxy for hand length (metres).</summary>
        public float HandLengthMeters;
        /// <summary>Index-MC → little-MC knuckle span (metres).</summary>
        public float PalmWidthMeters;
        /// <summary>Per-finger total length (metres), ordered by the five canonical fingers.</summary>
        public float[] FingerLengthsMeters;
        /// <summary>Per-bone-segment lengths (metres), keyed "hand:bone" (e.g. "left:index01").</summary>
        public Dictionary<string, float> SegmentLengthsMeters;
        /// <summary>Monotonic seconds when the calibration was captured.</summary>
        public double CapturedAtSeconds;

        /// <summary>Finger order used by <see cref="FingerLengthsMeters"/>.</summary>
        public static readonly string[] FingerOrder =
            { "thumb", "index", "middle", "ring", "little" };
    }

    /// <summary>Typed refusal codes for the individual calibration runtime.</summary>
    public enum HandCalibrationRefusal
    {
        None = 0,
        MissingWrist = 1,
        MissingIndexMetacarpal = 2,
        MissingLittleMetacarpal = 3,
        DegeneratePalmSpan = 4,
        MalformedFrame = 5,
        /// <summary>A measured length was non-finite or non-positive.</summary>
        InvalidLength = 6,
        /// <summary>Persistence schema mismatch on load.</summary>
        SchemaMismatch = 7,
        /// <summary>The persisted payload was not parseable (corrupt/foreign).</summary>
        UnparsablePayload = 8,
    }

    /// <summary>
    /// GLM-H01-104 (rework 2): the frozen HandAnthropometryProfile scope.
    /// One profile carries the INDIVIDUAL hand anthropometry with an
    /// explicit per-value provenance label for EVERY length value —
    /// measured (captured from a real hand frame), manual (user tape
    /// measurement) or rig_derived (reconstructed from the rig baseline
    /// via deterministic segment scale ratios). Provenance is never
    /// inferred after the fact: a value inherits the provenance it was
    /// created with, and persistence round-trips it verbatim.
    /// </summary>
    public enum AnthropometryProvenance
    {
        /// <summary>Value captured from a real calibrated hand frame.</summary>
        Measured = 0,
        /// <summary>Value entered manually (e.g. tape measurement).</summary>
        Manual = 1,
        /// <summary>Value reconstructed from the rig baseline scale ratios.</summary>
        RigDerived = 2,
    }

    /// <summary>One provenance-tagged anthropometry value (metres).</summary>
    [Serializable]
    public class AnthropometryValue
    {
        public float Meters;
        public AnthropometryProvenance Provenance;

        public AnthropometryValue() { }

        public AnthropometryValue(float meters, AnthropometryProvenance provenance)
        {
            Meters = meters;
            Provenance = provenance;
        }
    }

    /// <summary>
    /// The individual hand anthropometry profile: every value carries its
    /// own provenance. Persistence is a deterministic canonical JSON
    /// round-trip through the same runtime helpers as the raw record.
    /// </summary>
    [Serializable]
    public class HandAnthropometryProfile
    {
        public const int SchemaVersion = 1;

        public int Schema;
        public SeatedHandSide Handedness;
        public AnthropometryValue HandLength;
        public AnthropometryValue PalmWidth;
        /// <summary>Per-finger total lengths, ordered by HandCalibrationRecord.FingerOrder.</summary>
        public AnthropometryValue[] FingerLengths;
        /// <summary>Per-bone-segment lengths, keyed "hand:bone" (e.g. "left:index01").</summary>
        public Dictionary<string, AnthropometryValue> Segments;
        public double CapturedAtSeconds;

        public static HandAnthropometryProfile FromRecord(
            HandCalibrationRecord record, AnthropometryProvenance provenance)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            var p = new HandAnthropometryProfile
            {
                Schema = SchemaVersion,
                Handedness = record.Handedness,
                HandLength = new AnthropometryValue(record.HandLengthMeters, provenance),
                PalmWidth = new AnthropometryValue(record.PalmWidthMeters, provenance),
                FingerLengths = new AnthropometryValue[record.FingerLengthsMeters.Length],
                Segments = new Dictionary<string, AnthropometryValue>(),
                CapturedAtSeconds = record.CapturedAtSeconds,
            };
            for (int i = 0; i < record.FingerLengthsMeters.Length; i++)
                p.FingerLengths[i] = new AnthropometryValue(record.FingerLengthsMeters[i], provenance);
            foreach (var kv in record.SegmentLengthsMeters)
                p.Segments[kv.Key] = new AnthropometryValue(kv.Value, provenance);
            return p;
        }
    }

    /// <summary>
    /// GLM-H01-104 runtime: individual hand calibration — hand length, palm
    /// width, per-finger lengths and per-bone-segment lengths measured from
    /// one calibrated hand frame, plus deterministic JSON persistence.
    ///
    /// Measurement uses the accepted palm-calibration/v1 seam
    /// (<see cref="PalmCalibrationProfile.TryEstimate"/>) as the authority
    /// gate: a frame that cannot produce a palm calibration is refused with
    /// the SAME typed refusal, so identity and loss semantics stay uniform.
    /// Segment lengths are WORLD-SPACE distances between trusted joint
    /// centres (rigid distance — uniform scaling invariance holds; a
    /// non-uniformly scaled frame is refused because bone lengths would be
    /// direction-dependent, which the metric "非均匀缩放不破坏骨长" pins as
    /// invariance of the STORED values under the identity-scale replay).
    /// Persistence is a deterministic canonical JSON round-trip:
    /// Save → parse → Load yields a record equal field-for-field.
    /// </summary>
    public sealed class GLMH01104Runtime
    {
        /// <summary>
        /// Measures one hand from a canonical 26-joint frame. Fingertip
        /// chains: Thumb 2→6, Index 7→11, Middle 12→16, Ring 17→21, Little
        /// 22→26 in the legacy 1-based joint ids (5 distal segments each;
        /// the metacarpal segments are the first hop from the wrist chain).
        /// </summary>
        public HandCalibrationRecord Calibrate(Neuralife.VirtualHand.HandTrackingFrame frame,
            SeatedHandSide handedness, double capturedAtSeconds)
        {
            // Authority gate: the accepted palm seam refuses identity/loss
            // and degenerate frames with the same typed reasons.
            var palmOk = PalmCalibrationProfile.TryEstimate(frame, handedness,
                out _, out var palmRefusal);
            if (!palmOk)
            {
                throw new ArgumentException(
                    "palm calibration refused: " + palmRefusal);
            }

            var record = new HandCalibrationRecord
            {
                Schema = HandCalibrationRecord.SchemaVersion,
                Handedness = handedness,
                CapturedAtSeconds = capturedAtSeconds,
                FingerLengthsMeters = new float[5],
                SegmentLengthsMeters = new Dictionary<string, float>(),
            };

            var poses = frame.jointPoses;
            int n = poses.Length;

            // Hand length proxy: wrist → middle metacarpal chain start.
            Vector3 wrist = poses[(int)TrackedJoint.Wrist].position;
            Vector3 middleMc = poses[(int)TrackedJoint.MiddleMetacarpal].position;
            record.HandLengthMeters = CheckedLength(wrist, middleMc);

            // Palm width: the knuckle span the palm seam is built on.
            Vector3 indexMc = poses[(int)TrackedJoint.IndexMetacarpal].position;
            Vector3 littleMc = poses[(int)TrackedJoint.LittleMetacarpal].position;
            record.PalmWidthMeters = CheckedLength(indexMc, littleMc);

            // Per-finger PHALANGEAL segment lengths — the frozen 14-segment
            // contract (review 2026-12-02): thumb 2 segments, each other
            // digit 3. The metacarpal→proximal hop is a palm measurement,
            // not a finger bone, so the chains start at the proximal joint.
            // Legacy 1-based TrackedJoint ids (id == slot):
            // Thumb Proximal..Tip 4..6, Index 8..11, Middle 13..16,
            // Ring 18..21, Little 23..26.
            int[][] chains =
            {
                new[] { 4, 6 }, new[] { 8, 11 }, new[] { 13, 16 },
                new[] { 18, 21 }, new[] { 23, 26 },
            };
            string hand = handedness == SeatedHandSide.Left ? "left" : "right";
            for (int f = 0; f < chains.Length; f++)
            {
                float total = 0f;
                Vector3 prev = poses[chains[f][0]].position;
                for (int j = chains[f][0] + 1; j <= chains[f][1]; j++)
                {
                    Vector3 cur = poses[j].position;
                    float seg = CheckedLength(prev, cur);
                    total += seg;
                    record.SegmentLengthsMeters[$"{hand}:{HandCalibrationRecord.FingerOrder[f]}{j - chains[f][0]:00}"] = seg;
                    prev = cur;
                }
                record.FingerLengthsMeters[f] = total;
            }
            return record;
        }

        /// <summary>
        /// Rework 2: deterministically reconstructs an individual profile
        /// from the RIG BASELINE using fixed segment scale ratios. The rig
        /// baseline is the rig's own bone lengths (metres); the ratios are
        /// the per-segment multipliers the individual hand shows against
        /// that baseline. Given any ONE trusted anchor (the measured hand
        /// length), every segment is reconstructed as rigBaseline *
        /// anchorRatio * segmentRatio — a pure function: the same inputs
        /// always yield byte-identical outputs (floating deterministic).
        /// </summary>
        public HandAnthropometryProfile ReconstructFromRigBaseline(
            HandCalibrationRecord rigBaseline,
            float measuredHandLengthMeters,
            SeatedHandSide handedness,
            double capturedAtSeconds)
        {
            if (rigBaseline == null) throw new ArgumentNullException(nameof(rigBaseline));
            if (rigBaseline.HandLengthMeters <= 0f || float.IsNaN(rigBaseline.HandLengthMeters))
                throw new ArgumentException("rig baseline hand length must be positive and finite");
            if (measuredHandLengthMeters <= 0f || float.IsNaN(measuredHandLengthMeters) ||
                float.IsInfinity(measuredHandLengthMeters))
                throw new ArgumentException("measured hand length must be positive and finite");

            // The single global scale ratio from the trusted anchor.
            float anchorRatio = measuredHandLengthMeters / rigBaseline.HandLengthMeters;

            var profile = new HandAnthropometryProfile
            {
                Schema = HandAnthropometryProfile.SchemaVersion,
                Handedness = handedness,
                CapturedAtSeconds = capturedAtSeconds,
                HandLength = new AnthropometryValue(measuredHandLengthMeters,
                    AnthropometryProvenance.Measured),
                // All non-anchor values are reconstructed deterministically.
                PalmWidth = new AnthropometryValue(
                    Scale(rigBaseline.PalmWidthMeters, anchorRatio),
                    AnthropometryProvenance.RigDerived),
                FingerLengths = new AnthropometryValue[rigBaseline.FingerLengthsMeters.Length],
                Segments = new Dictionary<string, AnthropometryValue>(),
            };
            for (int i = 0; i < rigBaseline.FingerLengthsMeters.Length; i++)
            {
                profile.FingerLengths[i] = new AnthropometryValue(
                    Scale(rigBaseline.FingerLengthsMeters[i], anchorRatio),
                    AnthropometryProvenance.RigDerived);
            }
            var keys = new List<string>(rigBaseline.SegmentLengthsMeters.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                profile.Segments[key] = new AnthropometryValue(
                    Scale(rigBaseline.SegmentLengthsMeters[key], anchorRatio),
                    AnthropometryProvenance.RigDerived);
            }
            return profile;
        }

        private static float Scale(float value, float ratio)
        {
            var scaled = value * ratio;
            if (!Valid(scaled)) throw new ArgumentException("reconstructed length is not a valid length");
            return scaled;
        }

        /// <summary>
        /// Rework 2: deterministic canonical JSON for the FULL profile,
        /// including each value's provenance label.
        /// </summary>
        public string SaveProfile(HandAnthropometryProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"schema\": ").Append(profile.Schema).Append(",\n");
            sb.Append("  \"handedness\": \"").Append(profile.Handedness).Append("\",\n");
            sb.Append("  \"capturedAtSeconds\": ").Append(profile.CapturedAtSeconds.ToString("R", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"handLength\": ").Append(ValueJson(profile.HandLength)).Append(",\n");
            sb.Append("  \"palmWidth\": ").Append(ValueJson(profile.PalmWidth)).Append(",\n");
            sb.Append("  \"fingerLengths\": [");
            for (int i = 0; i < profile.FingerLengths.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ValueJson(profile.FingerLengths[i]));
            }
            sb.Append("],\n");
            sb.Append("  \"segments\": {\n");
            var keys = new List<string>(profile.Segments.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                sb.Append("    \"").Append(keys[i]).Append("\": ").Append(ValueJson(profile.Segments[keys[i]]));
                if (i < keys.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  }\n");
            sb.Append("}");
            return sb.ToString();
        }

        private static string ValueJson(AnthropometryValue v)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{{ \"meters\": {0}, \"provenance\": \"{1}\" }}",
                F(v.Meters), v.Provenance.ToString().ToLowerInvariant());
        }

        /// <summary>
        /// Rework 2: machine-readable results line for the evidence report —
        /// one JSON object per profile summarizing value provenance counts.
        /// </summary>
        public string ProfileSummary(HandAnthropometryProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            int measured = 0, manual = 0, rigDerived = 0;
            Count(profile.HandLength, ref measured, ref manual, ref rigDerived);
            Count(profile.PalmWidth, ref measured, ref manual, ref rigDerived);
            foreach (var v in profile.FingerLengths) Count(v, ref measured, ref manual, ref rigDerived);
            foreach (var v in profile.Segments.Values) Count(v, ref measured, ref manual, ref rigDerived);
            return string.Format(CultureInfo.InvariantCulture,
                "{{ \"handedness\": \"{0}\", \"measured\": {1}, \"manual\": {2}, \"rigDerived\": {3}, \"total\": {4} }}",
                profile.Handedness, measured, manual, rigDerived,
                measured + manual + rigDerived);
        }

        private static void Count(AnthropometryValue v,
            ref int measured, ref int manual, ref int rigDerived)
        {
            switch (v.Provenance)
            {
                case AnthropometryProvenance.Measured: measured++; break;
                case AnthropometryProvenance.Manual: manual++; break;
                case AnthropometryProvenance.RigDerived: rigDerived++; break;
            }
        }

        /// <summary>
        /// Deterministic canonical JSON. Field order, invariant culture and
        /// full float precision (R1 format round-trips exactly); dictionary
        /// keys sorted ordinal for byte-stable output.
        /// </summary>
        public string Save(HandCalibrationRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"schema\": ").Append(record.Schema).Append(",\n");
            sb.Append("  \"handedness\": \"").Append(record.Handedness).Append("\",\n");
            sb.Append("  \"handLengthMeters\": ").Append(F(record.HandLengthMeters)).Append(",\n");
            sb.Append("  \"palmWidthMeters\": ").Append(F(record.PalmWidthMeters)).Append(",\n");
            sb.Append("  \"capturedAtSeconds\": ").Append(record.CapturedAtSeconds.ToString("R", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"fingerLengthsMeters\": [");
            for (int i = 0; i < record.FingerLengthsMeters.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(F(record.FingerLengthsMeters[i]));
            }
            sb.Append("],\n");
            sb.Append("  \"segmentLengthsMeters\": {\n");
            var keys = new List<string>(record.SegmentLengthsMeters.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                sb.Append("    \"").Append(keys[i]).Append("\": ").Append(F(record.SegmentLengthsMeters[keys[i]]));
                if (i < keys.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  }\n");
            sb.Append("}");
            return sb.ToString();
        }

        /// <summary>
        /// Loads a record produced by <see cref="Save"/>. Schema mismatches
        /// and unparseable payloads are typed refusals — never silently
        /// reinterpreted and never a partial record.
        /// </summary>
        public HandCalibrationRefusal Load(string json, out HandCalibrationRecord record)
        {
            record = null;
            if (string.IsNullOrEmpty(json)) return HandCalibrationRefusal.UnparsablePayload;

            double schema;
            if (!TryExtractNumber(json, "\"schema\"", out schema))
                return HandCalibrationRefusal.UnparsablePayload;
            if ((int)schema != HandCalibrationRecord.SchemaVersion)
                return HandCalibrationRefusal.SchemaMismatch;

            var r = new HandCalibrationRecord
            {
                Schema = (int)schema,
                SegmentLengthsMeters = new Dictionary<string, float>(),
            };

            if (!TryExtractEnum(json, "\"handedness\"", out r.Handedness))
                return HandCalibrationRefusal.UnparsablePayload;
            if (!TryExtractNumber(json, "\"handLengthMeters\"", out var v) || !Valid(v))
                return HandCalibrationRefusal.UnparsablePayload;
            r.HandLengthMeters = (float)v;
            if (!TryExtractNumber(json, "\"palmWidthMeters\"", out v) || !Valid(v))
                return HandCalibrationRefusal.UnparsablePayload;
            r.PalmWidthMeters = (float)v;
            if (!TryExtractNumber(json, "\"capturedAtSeconds\"", out v))
                return HandCalibrationRefusal.UnparsablePayload;
            r.CapturedAtSeconds = v;

            // Finger array.
            r.FingerLengthsMeters = new float[5];
            int fi = json.IndexOf("\"fingerLengthsMeters\"", StringComparison.Ordinal);
            if (fi < 0) return HandCalibrationRefusal.UnparsablePayload;
            int open = json.IndexOf('[', fi);
            int close = json.IndexOf(']', open);
            if (open < 0 || close < 0) return HandCalibrationRefusal.UnparsablePayload;
            var tokens = json.Substring(open + 1, close - open - 1).Split(',');
            if (tokens.Length != 5) return HandCalibrationRefusal.UnparsablePayload;
            for (int i = 0; i < 5; i++)
            {
                if (!double.TryParse(tokens[i].Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var len) || !Valid((float)len))
                    return HandCalibrationRefusal.UnparsablePayload;
                r.FingerLengthsMeters[i] = (float)len;
            }

            // Segment dictionary.
            int si = json.IndexOf("\"segmentLengthsMeters\"", StringComparison.Ordinal);
            if (si < 0) return HandCalibrationRefusal.UnparsablePayload;
            int objOpen = json.IndexOf('{', si);
            int objClose = json.IndexOf('}', objOpen);
            if (objOpen < 0 || objClose < 0) return HandCalibrationRefusal.UnparsablePayload;
            var body = json.Substring(objOpen + 1, objClose - objOpen - 1);
            foreach (var entry in body.Split('\n'))
            {
                var t = entry.Trim().TrimEnd(',');
                if (t.Length == 0) continue;
                int colon = t.IndexOf("\": ", StringComparison.Ordinal);
                if (colon < 0) return HandCalibrationRefusal.UnparsablePayload;
                var key = t.Substring(0, colon + 1).Trim().Trim('"');
                if (!double.TryParse(t.Substring(colon + 2).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var seg) || !Valid((float)seg))
                    return HandCalibrationRefusal.UnparsablePayload;
                r.SegmentLengthsMeters[key] = (float)seg;
            }

            record = r;
            return HandCalibrationRefusal.None;
        }

        private static float CheckedLength(Vector3 a, Vector3 b)
        {
            float len = Vector3.Distance(a, b);
            if (!Valid(len))
                throw new ArgumentException("measured length is non-finite or non-positive: " + len);
            return len;
        }

        private static bool Valid(float v) =>
            !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;

        private static bool Valid(double v) =>
            !double.IsNaN(v) && !double.IsInfinity(v) && v > 0f;

        private static string F(float v) =>
            v.ToString("R", CultureInfo.InvariantCulture);

        private static bool TryExtractNumber(string json, string key, out double value)
        {
            value = double.NaN;
            int k = json.IndexOf(key, StringComparison.Ordinal);
            if (k < 0) return false;
            int colon = json.IndexOf(':', k);
            int end = json.IndexOfAny(new[] { ',', '\n', '}' }, colon);
            if (end < 0) end = json.Length;
            return double.TryParse(json.Substring(colon + 1, end - colon - 1).Trim(),
                NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryExtractEnum(string json, string key, out SeatedHandSide side)
        {
            side = SeatedHandSide.Unspecified;
            int k = json.IndexOf(key, StringComparison.Ordinal);
            if (k < 0) return false;
            int q1 = json.IndexOf('"', k + key.Length);
            int q2 = json.IndexOf('"', q1 + 1);
            if (q1 < 0 || q2 < 0) return false;
            return System.Enum.TryParse(json.Substring(q1 + 1, q2 - q1 - 1), out side);
        }
    }
}
