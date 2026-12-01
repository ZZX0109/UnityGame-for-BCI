using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Neuralife.VirtualHand.Retargeting
{
    /// <summary>
    /// GLM-H05-020: deterministic Unity-side evaluator for the accepted H05
    /// golden corpus (research/virtual_hand/fixtures/h05,
    /// corpus H05-GOLDEN-1.0.0, schema neuralife.h05.golden-fixture/1).
    ///
    /// Re-implements the Python reference oracle's parameterized forward
    /// kinematics in double precision:
    /// <code>
    ///   p_j = p_parent + Q_parent * o_j
    ///   Q_j = Q_parent * R_local_j,  R_local = Rz(spread) * Ry(twist) * Rx(flex)
    /// </code>
    /// with the exact parent graph, synthetic rest offsets, DOF layout,
    /// anatomical bounds, 20-control adapter and mirror semantics of
    /// reference_kinematics.py. Mirrored fixtures supply an ALREADY-mirrored
    /// root transform verbatim; only the joint rotations and rest offsets are
    /// mirrored by this adapter ((w, x, -y, -z) and (-x, y, z)).
    ///
    /// The bundled offsets are SYNTHETIC placeholders - no device, patient or
    /// clinical claim is made anywhere in this pipeline.
    /// </summary>
    public static class GoldenFixtureAdapter
    {
        public const int JointCount = 26;
        public const int DofCount = 21;
        public const double PositionTolerance = 1e-06;
        public const double OrientationTolerance = 1e-06;

        public static readonly string[] JointNames =
        {
            "Invalid", "Wrist", "Palm",
            "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
            "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
            "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
            "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
            "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip",
        };

        static readonly Dictionary<string, int> JointIndex = BuildJointIndex();

        static Dictionary<string, int> BuildJointIndex()
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < JointNames.Length; i++) map[JointNames[i]] = i;
            return map;
        }

        /// <summary>Parent index per joint; 0 = none (Wrist is the root).</summary>
        static readonly int[] Parent =
        {
            0, 0, 1,
            2, 3, 4, 5,
            2, 7, 8, 9, 10,
            2, 12, 13, 14, 15,
            2, 17, 18, 19, 20,
            2, 22, 23, 24, 25,
        };

        static readonly int[] Topological =
        {
            1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13,
            14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26,
        };

        // ---- synthetic rest offsets (reference_kinematics.py) ----

        static readonly double[] MetacarpalAnchorX = { 0.0240, 0.0170, 0.0030, -0.0100, -0.0210 };
        static readonly double[] MetacarpalAnchorY = { 0.0090, 0.0630, 0.0660, 0.0620, 0.0540 };
        static readonly double[] MetacarpalAnchorZ = { -0.0060, 0.0000, 0.0000, 0.0000, -0.0020 };
        const double PalmFromWristY = 0.0220;

        /// <summary>
        /// Phalanx lengths indexed [0..2] = thumb M->P, P->D, D->T; then per
        /// finger (index 0, middle 1, ring 2, little 3) at 3+f*4:
        /// [Metacarpal, Proximal, Intermediate, Distal].
        /// </summary>
        static readonly double[] PhalanxLength =
        {
            0.0330, 0.0310, 0.0230,
            0.0080, 0.0390, 0.0230, 0.0180,
            0.0070, 0.0430, 0.0260, 0.0190,
            0.0060, 0.0390, 0.0240, 0.0180,
            0.0050, 0.0310, 0.0190, 0.0160,
        };

        /// <summary>Rest offset of joint 1..26 in its parent's rest frame.</summary>
        public static void RestOffset(int joint, out double ox, out double oy, out double oz)
        {
            switch (joint)
            {
                case 2: ox = 0; oy = PalmFromWristY; oz = 0; return;   // Palm <- Wrist
                case 3: ox = MetacarpalAnchorX[0]; oy = MetacarpalAnchorY[0]; oz = MetacarpalAnchorZ[0]; return;
                case 4: ox = 0; oy = PhalanxLength[0]; oz = 0; return; // ThumbProximal
                case 5: ox = 0; oy = PhalanxLength[1]; oz = 0; return; // ThumbDistal
                case 6: ox = 0; oy = PhalanxLength[2]; oz = 0; return; // ThumbTip
            }
            if (joint >= 7 && joint <= 26)
            {
                int f = (joint - 7) / 5;        // 0 index .. 3 little
                int k = (joint - 7) % 5;        // 0 metacarpal, 1 proximal, 2 intermediate, 3 distal, 4 tip
                if (k == 0)
                {
                    ox = MetacarpalAnchorX[f + 1]; oy = MetacarpalAnchorY[f + 1]; oz = MetacarpalAnchorZ[f + 1];
                    return;
                }
                ox = 0; oy = PhalanxLength[3 + f * 4 + (k - 1)]; oz = 0;
                return;
            }
            throw new ArgumentException("no rest offset for joint " + joint);
        }

        // ---- DOF layout (reference_kinematics.default_dof_specs order) ----

        /// <summary>(joint, axis) per parameter slot; axis 0=x flex, 1=y twist, 2=z spread.</summary>
        static readonly int[] DofJoint =
        {
            3, 3, 3, 4, 5,
            8, 9, 10, 9,
            13, 14, 15, 14,
            18, 19, 20, 19,
            23, 24, 25, 24,
        };
        static readonly int[] DofAxis =
        {
            0, 1, 2, 0, 0,
            0, 0, 0, 2,
            0, 0, 0, 2,
            0, 0, 0, 2,
            0, 0, 0, 2,
        };

        /// <summary>Anatomical bounds in degrees, transcribed from PROVISIONAL_ANATOMICAL_BOUNDS_DEG.</summary>
        static readonly double[] DofMinDeg =
        {
            0, -80, -45, 0, 0,
            0, 0, 0, -40,
            0, 0, 0, -40,
            0, 0, 0, -40,
            0, 0, 0, -64,
        };
        static readonly double[] DofMaxDeg =
        {
            90, 80, 45, 90, 114,
            75, 85, 109, 40,
            75, 88, 90, 40,
            75, 85, 87, 40,
            110, 117, 119, 64,
        };

        // ---- 20-control adapter tables (UNITY_CONTROL_*, order preserved) ----

        static readonly int[] ControlJoint =
        {
            3, 4, 5, 3,
            8, 9, 10, 9,
            13, 14, 15, 14,
            18, 19, 20, 19,
            23, 24, 25, 24,
        };
        static readonly int[] ControlAxis =
        {
            0, 0, 0, 1,
            0, 0, 0, 2,
            0, 0, 0, 2,
            0, 0, 0, 2,
            0, 0, 0, 2,
        };
        static readonly double[] ControlRest =
        {
            0.0, 0.0, 0.0, 0.5,
            0.0, 0.0, 0.0, 0.5,
            0.0, 0.0, 0.0, 0.5,
            0.0, 0.0, 0.0, 0.5,
            0.0, 0.0, 0.0, 0.5,
        };
        static readonly double[] ControlScaleDeg =
        {
            90.0, 90.0, 114.0, 160.0,
            75.0, 85.0, 109.0, 80.0,
            75.0, 88.0, 90.0, 80.0,
            75.0, 85.0, 87.0, 80.0,
            110.0, 117.0, 119.0, 128.0,
        };

        // ------------------------------------------------------------------
        // Evaluation
        // ------------------------------------------------------------------

        /// <summary>Evaluated joint result (deterministic, double precision).</summary>
        public sealed class EvaluatedJoint
        {
            public int Index;              // 1..26
            public string Name;
            public double Px, Py, Pz;
            public double Qw, Qx, Qy, Qz;
            public bool Valid;
            public string[] InvalidAncestors;
        }

        /// <summary>
        /// Evaluate one parsed fixture document exactly as the Python oracle
        /// does: optional param clamping, controls conversion, explicit
        /// mirroring of rotations/offsets (root transform verbatim), FK and
        /// validity propagation.
        /// </summary>
        public static EvaluatedJoint[] Evaluate(IDictionary<string, object> fixture)
        {
            var inputs = (IDictionary<string, object>)fixture["inputs"];
            var source = (string)inputs["source"];

            // per-joint local angles in radians
            var angleA = new double[27];   // x flex
            var angleB = new double[27];   // y twist
            var angleC = new double[27];   // z spread

            if (source == "unity_controls_20")
            {
                var controls = (List<object>)inputs["unity_controls_20"];
                if (controls.Count != 20) throw new ArgumentException("expected 20 controls");
                for (int d = 0; d < 20; d++)
                {
                    double value = Convert.ToDouble(controls[d], CultureInfo.InvariantCulture);
                    if (double.IsNaN(value) || double.IsInfinity(value))
                        throw new ArgumentException("non-finite control at index " + d);
                    if (value < 0.0) value = 0.0;
                    if (value > 1.0) value = 1.0;
                    double deg = (value - ControlRest[d]) * ControlScaleDeg[d];
                    int joint = ControlJoint[d];
                    switch (ControlAxis[d])
                    {
                        case 0: angleA[joint] = Deg2Rad(deg); break;
                        case 1: angleB[joint] = Deg2Rad(deg); break;
                        default: angleC[joint] = Deg2Rad(deg); break;
                    }
                }
            }
            else
            {
                var raw = (List<object>)inputs["params_rad"];
                if (raw.Count != DofCount) throw new ArgumentException("expected " + DofCount + " parameters");
                var p = new double[DofCount];
                for (int i = 0; i < DofCount; i++) p[i] = Convert.ToDouble(raw[i], CultureInfo.InvariantCulture);
                if (Convert.ToBoolean(inputs["clamp_applied"], CultureInfo.InvariantCulture))
                {
                    for (int d = 0; d < DofCount; d++)
                    {
                        double lo = Deg2Rad(DofMinDeg[d]), hi = Deg2Rad(DofMaxDeg[d]);
                        if (p[d] < lo) p[d] = lo;
                        if (p[d] > hi) p[d] = hi;
                    }
                }
                for (int d = 0; d < DofCount; d++)
                {
                    switch (DofAxis[d])
                    {
                        case 0: angleA[DofJoint[d]] = p[d]; break;
                        case 1: angleB[DofJoint[d]] = p[d]; break;
                        default: angleC[DofJoint[d]] = p[d]; break;
                    }
                }
            }

            bool mirrored = Convert.ToBoolean(inputs["mirrored"], CultureInfo.InvariantCulture);

            // root transform: verbatim (already mirrored in the fixture)
            var rp = (List<object>)inputs["root_position_m"];
            var rr = (List<object>)inputs["root_rotation_wxyz"];
            double rootPx = Convert.ToDouble(rp[0], CultureInfo.InvariantCulture);
            double rootPy = Convert.ToDouble(rp[1], CultureInfo.InvariantCulture);
            double rootPz = Convert.ToDouble(rp[2], CultureInfo.InvariantCulture);
            double rootQw = Convert.ToDouble(rr[0], CultureInfo.InvariantCulture);
            double rootQx = Convert.ToDouble(rr[1], CultureInfo.InvariantCulture);
            double rootQy = Convert.ToDouble(rr[2], CultureInfo.InvariantCulture);
            double rootQz = Convert.ToDouble(rr[3], CultureInfo.InvariantCulture);

            // validity input (names -> bool); missing = true
            var validityIn = new bool[27];
            for (int j = 1; j <= 26; j++) validityIn[j] = true;
            if (inputs["validity_in"] is IDictionary<string, object> vin)
            {
                foreach (var kv in vin)
                    validityIn[JointIndex[kv.Key]] = Convert.ToBoolean(kv.Value, CultureInfo.InvariantCulture);
            }

            // ---- forward kinematics ----
            var positions = new double[27, 3];
            var orientations = new double[27, 4];

            orientations[1, 0] = rootQw; orientations[1, 1] = rootQx;
            orientations[1, 2] = rootQy; orientations[1, 3] = rootQz;
            positions[1, 0] = rootPx; positions[1, 1] = rootPy; positions[1, 2] = rootPz;

            var validityOut = new bool[27];
            var invalidAncestors = new string[27][];
            validityOut[1] = validityIn[1];
            invalidAncestors[1] = Array.Empty<string>();

            for (int t = 1; t < Topological.Length; t++)
            {
                int joint = Topological[t];
                int parent = Parent[joint];

                RestOffset(joint, out var ox, out var oy, out var oz);
                if (mirrored) ox = -ox;

                double pw = orientations[parent, 0];
                double ux = orientations[parent, 1], uy = orientations[parent, 2], uz = orientations[parent, 3];

                // rotated = qParent * offset (cross-product form)
                double uvx = uy * oz - uz * oy;
                double uvy = uz * ox - ux * oz;
                double uvz = ux * oy - uy * ox;
                double uuvx = uy * uvz - uz * uvy;
                double uuvy = uz * uvx - ux * uvz;
                double uuvz = ux * uvy - uy * uvx;
                double rx = ox + 2.0 * pw * uvx + 2.0 * uuvx;
                double ry = oy + 2.0 * pw * uvy + 2.0 * uuvy;
                double rz = oz + 2.0 * pw * uvz + 2.0 * uuvz;

                positions[joint, 0] = positions[parent, 0] + rx;
                positions[joint, 1] = positions[parent, 1] + ry;
                positions[joint, 2] = positions[parent, 2] + rz;

                // local rotation Rz(c) * Ry(b) * Rx(a)
                QuaternionD local = EulerXyz(angleA[joint], angleB[joint], angleC[joint]);
                if (mirrored) local = MirrorQuaternion(local);

                // Q_j = qParent * local
                var q = Mul(orientations[parent, 0], orientations[parent, 1], orientations[parent, 2], orientations[parent, 3],
                            local.W, local.X, local.Y, local.Z);
                orientations[joint, 0] = q.W; orientations[joint, 1] = q.X;
                orientations[joint, 2] = q.Y; orientations[joint, 3] = q.Z;

                // validity propagation: self AND every ancestor (nearest first)
                var bad = new List<string>();
                for (int anc = Parent[joint]; anc != 0; anc = Parent[anc])
                    if (!validityIn[anc]) bad.Add(JointNames[anc]);
                bad.Reverse();
                invalidAncestors[joint] = bad.ToArray();
                validityOut[joint] = validityIn[joint] && bad.Count == 0;
            }

            var result = new EvaluatedJoint[JointCount];
            for (int j = 1; j <= 26; j++)
            {
                result[j - 1] = new EvaluatedJoint
                {
                    Index = j,
                    Name = JointNames[j],
                    Px = positions[j, 0], Py = positions[j, 1], Pz = positions[j, 2],
                    Qw = orientations[j, 0], Qx = orientations[j, 1],
                    Qy = orientations[j, 2], Qz = orientations[j, 3],
                    Valid = validityOut[j],
                    InvalidAncestors = invalidAncestors[j],
                };
            }
            return result;
        }

        static double Deg2Rad(double deg) => deg * Math.PI / 180.0;

        struct QuaternionD
        {
            public double W, X, Y, Z;
        }

        static QuaternionD Mul(double aw, double ax, double ay, double az, double bw, double bx, double by, double bz)
        {
            return new QuaternionD
            {
                W = aw * bw - ax * bx - ay * by - az * bz,
                X = aw * bx + ax * bw + ay * bz - az * by,
                Y = aw * by - ax * bz + ay * bw + az * bx,
                Z = aw * bz + ax * by - ay * bx + az * bw,
            };
        }

        static QuaternionD AxisAngle(double ax, double ay, double az, double angleRad)
        {
            double n = Math.Sqrt(ax * ax + ay * ay + az * az);
            double h = 0.5 * angleRad, s = Math.Sin(h);
            return new QuaternionD { W = Math.Cos(h), X = ax / n * s, Y = ay / n * s, Z = az / n * s };
        }

        static QuaternionD EulerXyz(double a, double b, double c)
        {
            var qx = AxisAngle(1, 0, 0, a);
            var qy = AxisAngle(0, 1, 0, b);
            var qz = AxisAngle(0, 0, 1, c);
            var t = Mul(qz.W, qz.X, qz.Y, qz.Z, qy.W, qy.X, qy.Y, qy.Z);
            return Mul(t.W, t.X, t.Y, t.Z, qx.W, qx.X, qx.Y, qx.Z);
        }

        static QuaternionD MirrorQuaternion(QuaternionD q)
        {
            // S q S with S = diag(-1, 1, 1): (w, x, -y, -z)
            return new QuaternionD { W = q.W, X = q.X, Y = -q.Y, Z = -q.Z };
        }

        // ------------------------------------------------------------------
        // Comparison (tolerant, sign-insensitive)
        // ------------------------------------------------------------------

        /// <summary>
        /// Compare one evaluated joint against the fixture's expected record:
        /// positions within 1e-06, orientation sign-insensitively within
        /// 1e-06 per component, validity exact, invalid_ancestors as an
        /// exact (order-insensitive) set of names. Returns null when equal.
        /// </summary>
        public static string CompareAgainstExpected(EvaluatedJoint actual, IDictionary<string, object> expected)
        {
            var pos = (List<object>)expected["position_m"];
            var ori = (List<object>)expected["orientation_wxyz"];

            double maxPos = 0.0;
            for (int i = 0; i < 3; i++)
            {
                double e = Convert.ToDouble(pos[i], CultureInfo.InvariantCulture);
                double a = i == 0 ? actual.Px : i == 1 ? actual.Py : actual.Pz;
                if (Math.Abs(a - e) > maxPos) maxPos = Math.Abs(a - e);
            }
            if (maxPos > PositionTolerance)
                return actual.Name + ": position delta " + maxPos.ToString("0.0E+00", CultureInfo.InvariantCulture)
                     + " exceeds " + PositionTolerance.ToString("0.0E+00", CultureInfo.InvariantCulture);

            // sign-insensitive per-component: min(|a-b|, |a+b|), matching the
            // corpus tolerance declaration (q and -q are the same rotation)
            double[] oriArr = { actual.Qw, actual.Qx, actual.Qy, actual.Qz };
            double maxOri = 0.0;
            for (int i = 0; i < 4; i++)
            {
                double e = Convert.ToDouble(ori[i], CultureInfo.InvariantCulture);
                double d = Math.Min(Math.Abs(oriArr[i] - e), Math.Abs(oriArr[i] + e));
                if (d > maxOri) maxOri = d;
            }
            if (maxOri > OrientationTolerance)
                return actual.Name + ": orientation delta " + maxOri.ToString("0.0E+00", CultureInfo.InvariantCulture)
                     + " exceeds " + OrientationTolerance.ToString("0.0E+00", CultureInfo.InvariantCulture);

            bool expValid = Convert.ToBoolean(expected["valid"], CultureInfo.InvariantCulture);
            if (expValid != actual.Valid)
                return actual.Name + ": validity " + actual.Valid + " != expected " + expValid;

            var expAnc = (List<object>)expected["invalid_ancestors"];
            var expSet = new SortedSet<string>();
            foreach (var n in expAnc) expSet.Add((string)n);
            var actSet = new SortedSet<string>(actual.InvalidAncestors);
            if (!expSet.SetEquals(actSet))
                return actual.Name + ": invalid_ancestors [" + string.Join(",", actSet) + "] != expected [" + string.Join(",", expSet) + "]";

            return null;
        }

        // ------------------------------------------------------------------
        // Export
        // ------------------------------------------------------------------

        /// <summary>Deterministic joint record (fixed order, invariant culture).</summary>
        public static string ExportJointJson(EvaluatedJoint j)
        {
            var sb = new StringBuilder(256);
            sb.Append("    {\n");
            sb.Append("      \"index\": ").Append(j.Index).Append(",\n");
            sb.Append("      \"name\": \"").Append(j.Name).Append("\",\n");
            sb.Append("      \"position_m\": [")
              .Append(Num(j.Px)).Append(", ").Append(Num(j.Py)).Append(", ").Append(Num(j.Pz)).Append("],\n");
            sb.Append("      \"orientation_wxyz\": [")
              .Append(Num(j.Qw)).Append(", ").Append(Num(j.Qx)).Append(", ")
              .Append(Num(j.Qy)).Append(", ").Append(Num(j.Qz)).Append("],\n");
            sb.Append("      \"valid\": ").Append(j.Valid ? "true" : "false").Append(",\n");
            sb.Append("      \"invalid_ancestors\": [");
            for (int i = 0; i < j.InvalidAncestors.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(j.InvalidAncestors[i]).Append('"');
            }
            sb.Append("]\n");
            sb.Append("    }");
            return sb.ToString();
        }

        /// <summary>
        /// Full export document for one fixture: stable field order and 17
        /// significant digits (double round-trip exact), so identical inputs
        /// give byte-identical documents in the same run.
        /// </summary>
        public static string ExportFixture(IDictionary<string, object> fixture, EvaluatedJoint[] joints)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"exporter\": \"unity://GoldenFixtureAdapter\",\n");
            sb.Append("  \"corpus_version\": \"").Append(fixture["corpus_version"]).Append("\",\n");
            sb.Append("  \"fixture\": \"").Append(fixture["id"]).Append("\",\n");
            sb.Append("  \"family\": \"").Append(fixture["family"]).Append("\",\n");
            sb.Append("  \"mirrored\": ").Append(Convert.ToBoolean(((IDictionary<string, object>)fixture["inputs"])["mirrored"], CultureInfo.InvariantCulture) ? "true" : "false").Append(",\n");
            sb.Append("  \"joint_count\": ").Append(joints.Length).Append(",\n");
            sb.Append("  \"joints\": [\n");
            for (int i = 0; i < joints.Length; i++)
            {
                sb.Append(ExportJointJson(joints[i]));
                if (i < joints.Length - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("  ]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        static string Num(double v)
        {
            if (v == 0.0) v = 0.0;   // normalize -0 to +0 for byte stability
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        // Minimal JSON parser (deterministic, no dependencies)
        // ------------------------------------------------------------------

        /// <summary>
        /// Parse a fixture document into Dictionary/List/string/double/bool/null.
        /// Numbers parse as double with invariant culture.
        /// </summary>
        public static IDictionary<string, object> ParseJson(string text)
        {
            var p = new Parser(text);
            p.SkipWs();
            var result = p.ParseValue() as IDictionary<string, object>;
            if (result == null) throw new ArgumentException("fixture root must be an object");
            return result;
        }

        sealed class Parser
        {
            readonly string _s;
            int _i;

            public Parser(string s) { _s = s; }

            public void SkipWs()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
            }

            char Next()
            {
                if (_i >= _s.Length) throw new ArgumentException("unexpected end of JSON");
                return _s[_i++];
            }

            void Expect(char c)
            {
                if (Next() != c) throw new ArgumentException("expected '" + c + "' at " + _i);
            }

            public object ParseValue()
            {
                SkipWs();
                char c = Next();
                switch (c)
                {
                    case '{':
                        var obj = new Dictionary<string, object>();
                        SkipWs();
                        if (Peek() == '}') { _i++; return obj; }
                        while (true)
                        {
                            SkipWs();
                            string key = ParseString();
                            SkipWs(); Expect(':');
                            SkipWs();
                            obj[key] = ParseValue();
                            SkipWs();
                            char d = Next();
                            if (d == '}') return obj;
                            if (d != ',') throw new ArgumentException("expected ',' at " + _i);
                        }
                    case '[':
                        var arr = new List<object>();
                        SkipWs();
                        if (Peek() == ']') { _i++; return arr; }
                        while (true)
                        {
                            SkipWs();
                            arr.Add(ParseValue());
                            SkipWs();
                            char d = Next();
                            if (d == ']') return arr;
                            if (d != ',') throw new ArgumentException("expected ',' at " + _i);
                        }
                    case '"': return ParseString(c);
                    case 't': _i += 3; return true;
                    case 'f': _i += 4; return false;
                    case 'n': _i += 3; return null;
                    default:
                        if (c == '-' || char.IsDigit(c))
                        {
                            int start = _i - 1;
                            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E' || _s[_i] == '+' || _s[_i] == '-')) _i++;
                            return double.Parse(_s.Substring(start, _i - start), CultureInfo.InvariantCulture);
                        }
                        throw new ArgumentException("unexpected char '" + c + "' at " + _i);
                }
            }

            char Peek()
            {
                if (_i >= _s.Length) throw new ArgumentException("unexpected end of JSON");
                return _s[_i];
            }

            string ParseString()
            {
                return ParseString(Next());
            }

            string ParseString(char opening)
            {
                if (opening != '"') throw new ArgumentException("expected string at " + _i);
                var sb = new StringBuilder();
                while (true)
                {
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        char e = _s[_i++];
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                sb.Append((char)Convert.ToInt32(_s.Substring(_i, 4), 16));
                                _i += 4;
                                break;
                            default: throw new ArgumentException("bad escape \\" + e);
                        }
                    }
                    else sb.Append(c);
                }
            }
        }

        /// <summary>Load a fixture from the corpus directory (EditMode cwd = project root).</summary>
        public static IDictionary<string, object> Load(string fixtureId)
        {
            string path = "Assets/VirtualHand/Tests/GoldenFixtures/" + fixtureId + ".json";
            return ParseJson(File.ReadAllText(path));
        }
    }
}
