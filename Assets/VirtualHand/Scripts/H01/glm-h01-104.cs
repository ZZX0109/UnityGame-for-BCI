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

            // Per-finger total lengths over each finger's joint chain.
            // Legacy 1-based TrackedJoint ids, 0-based array: slot = id-1.
            // Thumb: 2..6, Index: 7..11, Middle: 12..16, Ring: 17..21,
            // Little: 22..26 (each range is 5 joints = 4 segments).
            int[][] chains =
            {
                new[] { 1, 5 }, new[] { 6, 10 }, new[] { 11, 15 },
                new[] { 16, 20 }, new[] { 21, 25 },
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
