using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H18-012: C# implementation of the Codex-frozen public bimanual
    /// joint-frame contract <c>neuralife.virtual-hand.joint-frame/1.0.0</c>
    /// (CODEX-H18-001@5b2b105, CURRENT_SPEC S0.4.0).
    ///
    /// Faithful C# mirror of the authoritative Python validator
    /// <c>tools/virtual_hand/validate_joint_frame.py</c>: semantic
    /// validation, immutable deep copy, the explicit 26↔27 legacy bridge and
    /// the Neuralife Semantic Canonical Encoding v1 checksum (cross-language
    /// golden vectors pinned by tests). Documents are represented with plain
    /// JSON types: Dictionary&lt;string,object&gt;, List&lt;object&gt;, string, bool,
    /// long (JSON integers), double (JSON numbers) and null.
    ///
    /// This type never invents fields on <see cref="HandTrackingFrame"/> and
    /// never guesses <c>measured</c> from validity flags.
    /// </summary>
    public static class HandTrackingFrameContract
    {
        public const string SchemaVersion = "neuralife.virtual-hand.joint-frame/1.0.0";
        public const string LayoutId = "unity.xr.hands";
        public const string LayoutVersion = "1.4.3";
        public const int RealJointCount = 26;
        public const int LegacySlotCount = 27;
        public const int InvalidJointId = 0;
        public const int BeginMarkerId = 1;
        public const int EndMarkerId = 27;
        public const long MaxSafeInteger = (1L << 53) - 1;

        private static readonly string[] JointNames =
        {
            "Invalid", "Wrist", "Palm",
            "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
            "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
            "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
            "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
            "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip",
        };

        private static readonly int?[] ParentById =
        {
            null, null, 1, 2, 3, 4, 5, 2, 7, 8, 9, 10, 2, 12, 13, 14, 15,
            2, 17, 18, 19, 20, 2, 22, 23, 24, 25,
        };

        private static readonly string[] PoseProvenance =
        {
            "RAW_SENSOR", "DEVICE_ESTIMATE", "FILTERED", "MODEL_PREDICTION",
            "MIRRORED", "PRESET", "KINEMATIC_INFERENCE",
        };

        private static readonly string[] ObservedProvenance =
        {
            "RAW_SENSOR", "DEVICE_ESTIMATE", "FILTERED",
        };

        private static readonly string[] AllProvenance =
        {
            "RAW_SENSOR", "DEVICE_ESTIMATE", "FILTERED", "MODEL_PREDICTION",
            "MIRRORED", "PRESET", "KINEMATIC_INFERENCE",
            "ASSISTANCE_COMMAND", "FINAL_OUTPUT", "NO_POSE",
        };

        private static readonly string[] ChannelNames =
        {
            "measurement", "active_user", "assistance", "final",
        };

        private static readonly Regex IdentifierRegex =
            new Regex("^[A-Za-z0-9._-]{1,128}$", RegexOptions.Compiled);

        private const double QuaternionTolerance = 1e-3;

        /// <summary>One semantic validation failure (code/path/message).</summary>
        public sealed class Issue
        {
            public string Code { get; }
            public string Path { get; }
            public string Message { get; }

            public Issue(string code, string path, string message)
            {
                Code = code;
                Path = path;
                Message = message;
            }

            public override string ToString() => $"{Code} {Path}: {Message}";
        }

        // ------------------------------------------------------------------
        // Validation
        // ------------------------------------------------------------------

        public static IReadOnlyList<Issue> Validate(object frame)
            => Validate(frame, previousFrame: null);

        /// <summary>Validate one frame document against the frozen v1 semantics.</summary>
        public static IReadOnlyList<Issue> Validate(object frame, object previousFrame)
        {
            var issues = new List<Issue>();
            var root = frame as Dictionary<string, object>;
            if (root == null)
            {
                issues.Add(new Issue("root.type", "$", "must be an object"));
                return issues;
            }

            CheckKeys(root, RootKeys, "$", "root", issues);
            CheckConstant(Get(root, "schema_version"), SchemaVersion, "$.schema_version", "schema.version", issues);
            CheckIdentifier(Get(root, "session_id"), "$.session_id", "session.id", issues);
            CheckIdentifier(Get(root, "frame_id"), "$.frame_id", "frame.id", issues);
            CheckNonNegativeInteger(Get(root, "sequence"), "$.sequence", "sequence.type", issues);
            CheckNonNegativeNumber(Get(root, "timestamp_s"), "$.timestamp_s", "timestamp.value", issues);
            CheckIdentifier(Get(root, "clock_domain"), "$.clock_domain", "clock_domain.id", issues);
            CheckIdentifier(Get(root, "canonical_origin_id"), "$.canonical_origin_id", "canonical_origin.id", issues);

            ValidateLayout(Get(root, "layout"), issues);
            ValidateCoordinateFrame(Get(root, "coordinate_frame"), issues);
            ValidateHands(Get(root, "hands"), AsDouble(Get(root, "timestamp_s")), issues);

            if (previousFrame != null)
            {
                var previousIssues = Validate(previousFrame);
                if (previousIssues.Count > 0)
                {
                    foreach (var issue in previousIssues)
                        issues.Add(new Issue("previous." + issue.Code,
                            "$previous" + issue.Path.Substring(1), issue.Message));
                }
                else
                {
                    ValidateMonotonic(root, (Dictionary<string, object>)previousFrame, issues);
                }
            }

            return issues;
        }

        private static readonly string[] RootKeys =
        {
            "schema_version", "session_id", "frame_id", "sequence", "timestamp_s",
            "clock_domain", "canonical_origin_id", "layout", "coordinate_frame", "hands",
        };

        private static readonly string[] LayoutKeys =
        {
            "id", "version", "real_joint_count", "legacy_slot_count",
            "payload_joint_count", "invalid_id", "begin_marker_id", "end_marker_id",
            "wrist_id", "palm_id", "index_rule",
        };

        private static readonly string[] CoordinateKeys =
        {
            "id", "handedness", "x_axis", "y_axis", "z_axis", "length_unit",
            "orientation", "pose_space",
        };

        private static readonly string[] HandKeys =
        {
            "handedness", "active_contribution", "assistance_authority", "channels",
        };

        private static readonly string[] ChannelKeys =
        {
            "timestamp_s", "source_timestamp_s", "source_id", "source_origin_id",
            "source_clock_domain", "source_to_canonical", "joints",
        };

        private static readonly string[] JointKeys =
        {
            "id", "name", "parent_id", "position_m", "orientation_xyzw",
            "has_pose", "valid", "measured", "confidence", "provenance",
        };

        private static void ValidateLayout(object value, List<Issue> issues)
        {
            const string path = "$.layout";
            var layout = AsObject(value, path, "layout.type", issues);
            if (layout == null) return;
            CheckKeys(layout, LayoutKeys, path, "layout", issues);
            CheckConstant(Get(layout, "id"), LayoutId, path + ".id", "layout.id", issues);
            CheckConstant(Get(layout, "version"), LayoutVersion, path + ".version", "layout.version", issues);
            CheckConstant(Get(layout, "real_joint_count"), (long)RealJointCount, path + ".real_joint_count", "layout.real_joint_count", issues);
            CheckConstant(Get(layout, "legacy_slot_count"), (long)LegacySlotCount, path + ".legacy_slot_count", "layout.legacy_slot_count", issues);
            CheckConstant(Get(layout, "payload_joint_count"), (long)RealJointCount, path + ".payload_joint_count", "layout.payload_joint_count", issues);
            CheckConstant(Get(layout, "invalid_id"), (long)InvalidJointId, path + ".invalid_id", "layout.invalid_id", issues);
            CheckConstant(Get(layout, "begin_marker_id"), (long)BeginMarkerId, path + ".begin_marker_id", "layout.begin_marker_id", issues);
            CheckConstant(Get(layout, "end_marker_id"), (long)EndMarkerId, path + ".end_marker_id", "layout.end_marker_id", issues);
            CheckConstant(Get(layout, "wrist_id"), (long)BeginMarkerId, path + ".wrist_id", "layout.wrist_id", issues);
            CheckConstant(Get(layout, "palm_id"), (long)2, path + ".palm_id", "layout.palm_id", issues);
            CheckConstant(Get(layout, "index_rule"), "array_index=joint_id-1", path + ".index_rule", "layout.index_rule", issues);
        }

        private static void ValidateCoordinateFrame(object value, List<Issue> issues)
        {
            const string path = "$.coordinate_frame";
            var coordinate = AsObject(value, path, "coordinate.type", issues);
            if (coordinate == null) return;
            CheckKeys(coordinate, CoordinateKeys, path, "coordinate", issues);
            CheckConstant(Get(coordinate, "id"), "tracking-origin-local", path + ".id", "coordinate.id", issues);
            CheckConstant(Get(coordinate, "handedness"), "right", path + ".handedness", "coordinate.handedness", issues);
            CheckConstant(Get(coordinate, "x_axis"), "right", path + ".x_axis", "coordinate.x_axis", issues);
            CheckConstant(Get(coordinate, "y_axis"), "up", path + ".y_axis", "coordinate.y_axis", issues);
            CheckConstant(Get(coordinate, "z_axis"), "backward", path + ".z_axis", "coordinate.z_axis", issues);
            CheckConstant(Get(coordinate, "length_unit"), "m", path + ".length_unit", "coordinate.length_unit", issues);
            CheckConstant(Get(coordinate, "orientation"), "quaternion_xyzw", path + ".orientation", "coordinate.orientation", issues);
            CheckConstant(Get(coordinate, "pose_space"), "canonical-origin-absolute", path + ".pose_space", "coordinate.pose_space", issues);
        }

        private static void ValidateHands(object value, double? frameTimestamp, List<Issue> issues)
        {
            const string path = "$.hands";
            var hands = AsObject(value, path, "hands.type", issues);
            if (hands == null) return;
            CheckKeys(hands, new[] { "left", "right" }, path, "hands", issues);
            var seenJointArrays = new List<object>();
            foreach (var handedness in new[] { "left", "right" })
                if (ContainsKey(hands, handedness))
                    ValidateHand(Get(hands, handedness), handedness, frameTimestamp, seenJointArrays, issues);
        }

        private static void ValidateHand(object value, string handedness, double? frameTimestamp,
            List<object> seenJointArrays, List<Issue> issues)
        {
            var path = "$.hands." + handedness;
            var hand = AsObject(value, path, "hand.type", issues);
            if (hand == null) return;
            CheckKeys(hand, HandKeys, path, "hand", issues);
            CheckConstant(Get(hand, "handedness"), handedness, path + ".handedness", "hand.handedness", issues);
            CheckUnitInterval(Get(hand, "active_contribution"), path + ".active_contribution", "active_contribution.range", issues);
            CheckUnitInterval(Get(hand, "assistance_authority"), path + ".assistance_authority", "assistance_authority.range", issues);

            var channelsPath = path + ".channels";
            var channels = AsObject(Get(hand, "channels"), channelsPath, "channels.type", issues);
            if (channels == null) return;
            CheckKeys(channels, ChannelNames, channelsPath, "channels", issues);
            foreach (var channelName in ChannelNames)
                if (ContainsKey(channels, channelName))
                    ValidateChannel(Get(channels, channelName), channelName,
                        channelsPath + "." + channelName, frameTimestamp, seenJointArrays, issues);
        }

        private static void ValidateChannel(object value, string channelName, string path,
            double? frameTimestamp, List<object> seenJointArrays, List<Issue> issues)
        {
            var channel = AsObject(value, path, "channel.type", issues);
            if (channel == null) return;
            CheckKeys(channel, ChannelKeys, path, "channel", issues);
            var timestamp = AsDouble(Get(channel, "timestamp_s"));
            CheckNonNegativeNumber(Get(channel, "timestamp_s"), path + ".timestamp_s", "channel.timestamp", issues);
            if (timestamp.HasValue && frameTimestamp.HasValue && timestamp.Value > frameTimestamp.Value)
                issues.Add(new Issue("channel.timestamp_after_frame", path + ".timestamp_s",
                    "canonical channel timestamp cannot be later than frame timestamp"));
            CheckNonNegativeNumber(Get(channel, "source_timestamp_s"), path + ".source_timestamp_s", "channel.source_timestamp", issues);
            CheckIdentifier(Get(channel, "source_id"), path + ".source_id", "channel.source_id", issues);
            CheckIdentifier(Get(channel, "source_origin_id"), path + ".source_origin_id", "channel.source_origin_id", issues);
            CheckIdentifier(Get(channel, "source_clock_domain"), path + ".source_clock_domain", "channel.source_clock_domain", issues);
            ValidateTransform(Get(channel, "source_to_canonical"), path + ".source_to_canonical", issues);

            if (Get(channel, "joints") is List<object> joints)
            {
                var identity = joints;
                var aliasFound = false;
                foreach (var seen in seenJointArrays)
                    if (ReferenceEquals(seen, identity)) { aliasFound = true; break; }
                if (aliasFound)
                    issues.Add(new Issue("joints.alias", path + ".joints",
                        "joint arrays must not alias another channel's array"));
                else
                    seenJointArrays.Add(identity);
            }
            ValidateJoints(Get(channel, "joints"), path + ".joints", channelName, issues);
        }

        private static void ValidateJoints(object value, string path, string channelName, List<Issue> issues)
        {
            if (!(value is List<object> joints))
            {
                issues.Add(new Issue("joints.type", path, "must be an array"));
                return;
            }
            if (joints.Count != RealJointCount)
                issues.Add(new Issue("joints.length", path, "must contain exactly 26 real joints"));

            var actualIds = new List<long>();
            var parentMap = new Dictionary<long, long?>();
            for (int index = 0; index < joints.Count; index++)
            {
                var jointPath = path + "[" + index + "]";
                var joint = AsObject(joints[index], jointPath, "joint.type", issues);
                if (joint == null) continue;
                CheckKeys(joint, JointKeys, jointPath, "joint", issues);

                var idValue = Get(joint, "id");
                if (!(idValue is long jointId))
                {
                    issues.Add(new Issue("joint.id_type", jointPath + ".id", "must be an integer in 1..26"));
                    continue;
                }
                actualIds.Add(jointId);

                object parentValue = Get(joint, "parent_id");
                if (parentValue == null || parentValue is long)
                {
                    long? parent = parentValue == null ? (long?)null : (long)parentValue;
                    parentMap[jointId] = parent;
                }
                else
                {
                    issues.Add(new Issue("joint.parent_type", jointPath + ".parent_id", "must be null or an integer"));
                }

                if (jointId < 1 || jointId > RealJointCount)
                {
                    issues.Add(new Issue("joint.id_range", jointPath + ".id",
                        "sentinels 0 and 27 are forbidden; real joint IDs are 1..26"));
                }
                else
                {
                    CheckConstant(Get(joint, "name"), JointNames[jointId], jointPath + ".name", "joint.name", issues);
                    var expectedParent = ParentById[jointId];
                    object parentObj = Get(joint, "parent_id");
                    bool parentOk = expectedParent == null
                        ? parentObj == null
                        : parentObj is long p && p == expectedParent.Value;
                    if (!parentOk)
                        issues.Add(new Issue("joint.parent", jointPath + ".parent_id",
                            "must equal " + (expectedParent?.ToString() ?? "None")));
                }

                object hasPoseObj = Get(joint, "has_pose");
                bool? hasPose = hasPoseObj is bool b ? (bool?)b : null;
                if (hasPose == null)
                    issues.Add(new Issue("joint.has_pose_type", jointPath + ".has_pose", "must be a boolean"));

                if (hasPose == true)
                {
                    CheckVector(Get(joint, "position_m"), 3, jointPath + ".position_m", "joint.position", issues);
                    var quaternion = CheckVector(Get(joint, "orientation_xyzw"), 4,
                        jointPath + ".orientation_xyzw", "joint.orientation", issues);
                    if (quaternion != null)
                    {
                        double norm = 0.0;
                        foreach (var c in quaternion) norm += c * c;
                        norm = Math.Sqrt(norm);
                        if (Math.Abs(norm - 1.0) > QuaternionTolerance)
                            issues.Add(new Issue("joint.quaternion_norm", jointPath + ".orientation_xyzw",
                                "quaternion norm must be within " + QuaternionTolerance + " of 1"));
                        else if (!HasCanonicalQuaternionSign(quaternion))
                            issues.Add(new Issue("joint.quaternion_sign", jointPath + ".orientation_xyzw",
                                "equivalent quaternions must use the canonical sign"));
                    }
                }
                else
                {
                    if (Get(joint, "position_m") != null)
                        issues.Add(new Issue("joint.pose_without_flag", jointPath + ".position_m",
                            "position must be null when has_pose is false"));
                    if (Get(joint, "orientation_xyzw") != null)
                        issues.Add(new Issue("joint.pose_without_flag", jointPath + ".orientation_xyzw",
                            "orientation must be null when has_pose is false"));
                }

                object validObj = Get(joint, "valid");
                bool? valid = validObj is bool v ? (bool?)v : null;
                if (valid == null)
                    issues.Add(new Issue("joint.valid_type", jointPath + ".valid", "must be a boolean"));
                else if (valid == true && hasPose != true)
                    issues.Add(new Issue("joint.valid_without_pose", jointPath + ".valid",
                        "valid=true requires has_pose=true"));

                object provenanceObj = Get(joint, "provenance");
                string provenance = provenanceObj as string;
                if (provenance == null || Array.IndexOf(AllProvenance, provenance) < 0)
                {
                    issues.Add(new Issue("joint.provenance", jointPath + ".provenance", "unknown provenance"));
                }
                else if (hasPose == false && provenance != "NO_POSE")
                {
                    issues.Add(new Issue("joint.provenance_without_pose", jointPath + ".provenance",
                        "has_pose=false requires NO_POSE provenance"));
                }
                else if (hasPose == true && provenance == "NO_POSE")
                {
                    issues.Add(new Issue("joint.pose_without_provenance", jointPath + ".provenance",
                        "a present pose requires its actual provenance"));
                }
                else if (channelName == "measurement" || channelName == "active_user")
                {
                    bool allowed;
                    if (channelName == "active_user")
                        allowed = Array.IndexOf(ObservedProvenance, provenance) >= 0
                                  || provenance == "MODEL_PREDICTION" || provenance == "KINEMATIC_INFERENCE";
                    else
                        allowed = Array.IndexOf(PoseProvenance, provenance) >= 0;
                    if (!allowed)
                        issues.Add(new Issue("joint.provenance_conflation", jointPath + ".provenance",
                            "source channels cannot claim assistance or final output"));
                }
                else if (channelName == "assistance" && provenance != "ASSISTANCE_COMMAND")
                {
                    issues.Add(new Issue("joint.provenance_conflation", jointPath + ".provenance",
                        "assistance joints must use ASSISTANCE_COMMAND"));
                }
                else if (channelName == "final" && provenance != "FINAL_OUTPUT")
                {
                    issues.Add(new Issue("joint.provenance_conflation", jointPath + ".provenance",
                        "final joints must use FINAL_OUTPUT"));
                }

                object measuredObj = Get(joint, "measured");
                bool? measured = measuredObj is bool m ? (bool?)m : null;
                if (measured == null)
                    issues.Add(new Issue("joint.measured_type", jointPath + ".measured", "must be a boolean"));
                else if (measured == true)
                {
                    if (valid != true || hasPose != true)
                        issues.Add(new Issue("joint.measured_invalid", jointPath + ".measured",
                            "a measured joint must have a current valid pose"));
                    if (channelName != "measurement" && channelName != "active_user")
                        issues.Add(new Issue("joint.measured_channel", jointPath + ".measured",
                            "assistance and final-output channels are never measurements"));
                    if (provenance == null || Array.IndexOf(ObservedProvenance, provenance) < 0)
                        issues.Add(new Issue("joint.measured_provenance", jointPath + ".measured",
                            "measured=true requires RAW_SENSOR, DEVICE_ESTIMATE or FILTERED"));
                }

                object confidenceObj = Get(joint, "confidence");
                if (confidenceObj != null)
                {
                    CheckUnitInterval(confidenceObj, jointPath + ".confidence", "joint.confidence", issues);
                    if (hasPose == false)
                        issues.Add(new Issue("joint.confidence_without_pose", jointPath + ".confidence",
                            "confidence must be null when no pose exists"));
                }
            }

            var expectedIds = new List<long>();
            for (long id = 1; id <= RealJointCount; id++) expectedIds.Add(id);
            if (new HashSet<long>(actualIds).Count != actualIds.Count)
                issues.Add(new Issue("joints.duplicate_id", path, "joint IDs must be unique"));
            bool orderOk = actualIds.Count == expectedIds.Count;
            if (orderOk)
                for (int i = 0; i < actualIds.Count; i++)
                    if (actualIds[i] != expectedIds[i]) { orderOk = false; break; }
            if (!orderOk)
                issues.Add(new Issue("joints.order", path,
                    "joint IDs must appear exactly once in ascending order 1..26"));
            if (HasParentCycle(parentMap))
                issues.Add(new Issue("joints.parent_cycle", path,
                    "parent graph must be acyclic and rooted at Wrist"));
        }

        private static bool HasParentCycle(Dictionary<long, long?> parentMap)
        {
            foreach (var start in parentMap.Keys)
            {
                var seen = new HashSet<long>();
                long? current = start;
                while (current != null && parentMap.ContainsKey(current.Value))
                {
                    if (!seen.Add(current.Value)) return true;
                    current = parentMap[current.Value];
                }
            }
            return false;
        }

        private static void ValidateTransform(object value, string path, List<Issue> issues)
        {
            var transform = AsObject(value, path, "transform.type", issues);
            if (transform == null) return;
            CheckKeys(transform, new[] { "origin_translation_m", "origin_orientation_xyzw", "basis_row_major" },
                path, "transform", issues);
            CheckVector(Get(transform, "origin_translation_m"), 3, path + ".origin_translation_m", "transform.translation", issues);
            var originOrientation = CheckVector(Get(transform, "origin_orientation_xyzw"), 4,
                path + ".origin_orientation_xyzw", "transform.orientation", issues);
            if (originOrientation != null)
            {
                double norm = 0.0;
                foreach (var c in originOrientation) norm += c * c;
                norm = Math.Sqrt(norm);
                if (Math.Abs(norm - 1.0) > QuaternionTolerance)
                    issues.Add(new Issue("transform.quaternion_norm", path + ".origin_orientation_xyzw",
                        "origin orientation must be unit length"));
                else if (!HasCanonicalQuaternionSign(originOrientation))
                    issues.Add(new Issue("transform.quaternion_sign", path + ".origin_orientation_xyzw",
                        "origin orientation must use the canonical sign"));
            }
            var basis = CheckVector(Get(transform, "basis_row_major"), 9, path + ".basis_row_major", "transform.basis", issues);
            if (basis != null)
            {
                var rows = new double[3][];
                for (int r = 0; r < 3; r++)
                    rows[r] = new[] { basis[r * 3], basis[r * 3 + 1], basis[r * 3 + 2] };
                for (int r = 0; r < 3; r++)
                {
                    double norm = Math.Sqrt(rows[r][0] * rows[r][0] + rows[r][1] * rows[r][1] + rows[r][2] * rows[r][2]);
                    if (Math.Abs(norm - 1.0) > QuaternionTolerance)
                        issues.Add(new Issue("transform.basis_norm", path + ".basis_row_major",
                            "basis row " + r + " must be unit length"));
                }
                for (int fi = 0; fi < 2 && fi + 1 < 3; fi++)
                {
                    for (int si = fi + 1; si < 3; si++)
                    {
                        double dot = rows[fi][0] * rows[si][0] + rows[fi][1] * rows[si][1] + rows[fi][2] * rows[si][2];
                        if (Math.Abs(dot) > QuaternionTolerance)
                        {
                            issues.Add(new Issue("transform.basis_orthogonal", path + ".basis_row_major",
                                "basis rows must be orthogonal"));
                            fi = 2; // break outer
                            break;
                        }
                    }
                }
                double determinant =
                    rows[0][0] * (rows[1][1] * rows[2][2] - rows[1][2] * rows[2][1])
                    - rows[0][1] * (rows[1][0] * rows[2][2] - rows[1][2] * rows[2][0])
                    + rows[0][2] * (rows[1][0] * rows[2][1] - rows[1][1] * rows[2][0]);
                if (Math.Abs(Math.Abs(determinant) - 1.0) > QuaternionTolerance)
                    issues.Add(new Issue("transform.basis_determinant", path + ".basis_row_major",
                        "basis determinant must be +1 or -1"));
            }
        }

        private static void ValidateMonotonic(Dictionary<string, object> frame,
            Dictionary<string, object> previous, List<Issue> issues)
        {
            const string path = "$";
            if (AsString(Get(frame, "session_id")) != AsString(Get(previous, "session_id")))
            {
                issues.Add(new Issue("sequence.session", "$.session_id",
                    "previous frame must belong to the same anonymous session"));
                return;
            }
            if (Equals(Get(frame, "frame_id"), Get(previous, "frame_id")))
                issues.Add(new Issue("frame_id.duplicate", "$.frame_id", "frame_id must be unique inside a session"));

            object sequence = Get(frame, "sequence");
            object previousSequence = Get(previous, "sequence");
            if (sequence is long seq && previousSequence is long pseq && seq <= pseq)
                issues.Add(new Issue("sequence.nonmonotonic", "$.sequence", "sequence must strictly increase"));

            double? timestamp = AsDouble(Get(frame, "timestamp_s"));
            double? previousTimestamp = AsDouble(Get(previous, "timestamp_s"));
            if (timestamp.HasValue && previousTimestamp.HasValue && timestamp.Value <= previousTimestamp.Value)
                issues.Add(new Issue("timestamp.nonmonotonic", "$.timestamp_s", "timestamp must strictly increase"));

            if (!Equals(Get(frame, "layout"), Get(previous, "layout")))
                issues.Add(new Issue("sequence.layout_changed", "$.layout", "layout cannot change inside one session"));
            if (!Equals(Get(frame, "coordinate_frame"), Get(previous, "coordinate_frame")))
                issues.Add(new Issue("sequence.coordinate_frame_changed", "$.coordinate_frame",
                    "coordinate frame cannot change inside one session"));
            foreach (var stableRoot in new[] { "clock_domain", "canonical_origin_id" })
            {
                if (!Equals(Get(frame, stableRoot), Get(previous, stableRoot)))
                    issues.Add(new Issue("sequence." + stableRoot + "_changed", "$." + stableRoot,
                        stableRoot + " cannot change inside one session"));
            }

            foreach (var hand in new[] { "left", "right" })
            foreach (var channel in ChannelNames)
            {
                double? current = AsDouble(Nested(frame, "hands", hand, "channels", channel, "timestamp_s"));
                double? previousValue = AsDouble(Nested(previous, "hands", hand, "channels", channel, "timestamp_s"));
                if (current.HasValue && previousValue.HasValue && current.Value < previousValue.Value)
                    issues.Add(new Issue("channel.timestamp_nonmonotonic",
                        "$.hands." + hand + ".channels." + channel + ".timestamp_s",
                        "channel timestamp cannot move backwards"));

                double? currentSource = AsDouble(Nested(frame, "hands", hand, "channels", channel, "source_timestamp_s"));
                double? previousSource = AsDouble(Nested(previous, "hands", hand, "channels", channel, "source_timestamp_s"));
                if (currentSource.HasValue && previousSource.HasValue && currentSource.Value < previousSource.Value)
                    issues.Add(new Issue("channel.source_timestamp_nonmonotonic",
                        "$.hands." + hand + ".channels." + channel + ".source_timestamp_s",
                        "source timestamp cannot move backwards in one source clock"));

                foreach (var stableField in new[] { "source_id", "source_origin_id", "source_clock_domain", "source_to_canonical" })
                {
                    object currentField = Nested(frame, "hands", hand, "channels", channel, stableField);
                    object previousField = Nested(previous, "hands", hand, "channels", channel, stableField);
                    if (currentField != null && previousField != null && !Equals(currentField, previousField))
                        issues.Add(new Issue("sequence." + stableField + "_changed",
                            "$.hands." + hand + ".channels." + channel + "." + stableField,
                            stableField + " cannot change inside one session"));
                }
            }
        }

        private static bool HasCanonicalQuaternionSign(double[] value)
        {
            for (int i = 3; i >= 0; i--) // w, then z/y/x for the 180-degree tie case
            {
                if (value[i] > 0.0) return true;
                if (value[i] < 0.0) return false;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // Primitive checks
        // ------------------------------------------------------------------

        private static readonly string[] EmptyKeys = new string[0];

        private static Dictionary<string, object> AsObject(object value, string path, string code, List<Issue> issues)
        {
            var dict = value as Dictionary<string, object>;
            if (dict == null)
            {
                issues.Add(new Issue(code, path, "must be an object"));
                return null;
            }
            return dict;
        }

        private static void CheckKeys(Dictionary<string, object> value, string[] expected,
            string path, string prefix, List<Issue> issues)
        {
            foreach (var key in expected)
                if (!ContainsKey(value, key))
                    issues.Add(new Issue(prefix + ".missing", path + "." + key, "required field is missing"));
            foreach (var key in value.Keys)
                if (Array.IndexOf(expected, key) < 0)
                    issues.Add(new Issue(prefix + ".unknown", path + "." + key, "unknown field is forbidden"));
        }

        private static void CheckConstant(object value, object expected, string path, string code, List<Issue> issues)
        {
            bool equal = Equals(NormalizeNumber(value), NormalizeNumber(expected));
            bool sameType;
            if (expected is long)
                sameType = value is long; // JSON integers stay long, never silently double
            else
                sameType = value != null && expected != null
                           && value.GetType() == expected.GetType();
            if (!equal || !sameType)
                issues.Add(new Issue(code, path, "must equal " + FormatExpected(expected)));
        }

        private static string FormatExpected(object expected)
        {
            if (expected == null) return "None";
            if (expected is long || expected is double || expected is bool) return expected.ToString().ToLowerInvariant();
            return "'" + expected + "'";
        }

        private static object NormalizeNumber(object value)
        {
            if (value is long l) return l;
            if (value is double d)
            {
                if (d == 0.0) return 0.0;
                return d;
            }
            return value;
        }

        private static void CheckIdentifier(object value, string path, string code, List<Issue> issues)
        {
            var s = value as string;
            if (s == null || !IdentifierRegex.IsMatch(s))
                issues.Add(new Issue(code, path,
                    "must contain 1-128 ASCII letters, digits, dot, underscore or hyphen"));
        }

        private static void CheckNonNegativeInteger(object value, string path, string code, List<Issue> issues)
        {
            if (!(value is long l) || l < 0 || l > MaxSafeInteger)
                issues.Add(new Issue(code, path, "must be an integer in 0.." + MaxSafeInteger));
        }

        private static void CheckNonNegativeNumber(object value, string path, string code, List<Issue> issues)
        {
            double? d = AsDouble(value);
            if (d == null)
            {
                issues.Add(new Issue(code, path, "must be a finite non-negative number"));
                return;
            }
            if (d.Value < 0)
                issues.Add(new Issue(code, path, "must be a finite non-negative number"));
        }

        private static void CheckUnitInterval(object value, string path, string code, List<Issue> issues)
        {
            double? d = AsDouble(value);
            if (d == null || d.Value < 0.0 || d.Value > 1.0)
                issues.Add(new Issue(code, path, "must be a finite number in [0, 1]"));
        }

        private static double[] CheckVector(object value, int length, string path, string code, List<Issue> issues)
        {
            if (!(value is List<object> list) || list.Count != length)
            {
                issues.Add(new Issue(code, path, "must be an array of " + length + " finite numbers"));
                return null;
            }
            var result = new double[length];
            for (int i = 0; i < length; i++)
            {
                double? d = AsDouble(list[i]);
                if (d == null)
                {
                    issues.Add(new Issue(code + "_finite", path, "all components must be finite numbers"));
                    return null;
                }
                result[i] = d.Value;
            }
            return result;
        }

        private static bool IsFiniteNumber(object value)
        {
            if (value is long) return true;
            if (value is double d) return !double.IsNaN(d) && !double.IsInfinity(d);
            return false;
        }

        private static double? AsDouble(object value)
        {
            if (value is long l) return l;
            if (value is double d && !double.IsNaN(d) && !double.IsInfinity(d)) return d;
            return null;
        }

        private static string AsString(object value) => value as string;

        private static object Get(Dictionary<string, object> dict, string key)
        {
            object result;
            dict.TryGetValue(key, out result);
            return result;
        }

        private static bool ContainsKey(Dictionary<string, object> dict, string key) => dict.ContainsKey(key);

        private static object Nested(object value, params string[] keys)
        {
            object current = value;
            foreach (var key in keys)
            {
                var dict = current as Dictionary<string, object>;
                if (dict == null || !dict.TryGetValue(key, out current)) return null;
            }
            return current;
        }

        // ------------------------------------------------------------------
        // Immutable deep copy
        // ------------------------------------------------------------------

        /// <summary>
        /// Produce an immutable deep copy: no array or object aliasing survives,
        /// so mutating the source can never change the copy (and vice versa).
        /// </summary>
        public static object DeepCopy(object value)
        {
            if (value is Dictionary<string, object> dict)
            {
                var copy = new Dictionary<string, object>();
                foreach (var kvp in dict) copy[kvp.Key] = DeepCopy(kvp.Value);
                return copy;
            }
            if (value is List<object> list)
            {
                var copy = new List<object>(list.Count);
                foreach (var item in list) copy.Add(DeepCopy(item));
                return copy;
            }
            return value; // string/bool/long/double/null are immutable
        }

        // ------------------------------------------------------------------
        // Explicit 26↔27 legacy bridge
        // ------------------------------------------------------------------

        /// <summary>
        /// Convert 26 public id-1 entries to an enum-indexed 27-slot legacy
        /// table (slot 0 is the explicit Invalid sentinel). The bridge is the
        /// only sanctioned path between the public payload and consumers that
        /// still index by enum value; sentinels 0 and 27 never appear in the
        /// public payload.
        /// </summary>
        public static List<object> PublicToLegacySlots(object publicJoints)
        {
            var joints = publicJoints as List<object>;
            if (joints == null || joints.Count != RealJointCount)
                throw new ArgumentException("public joint array must contain 26 entries");
            for (int index = 0; index < joints.Count; index++)
            {
                if (!(joints[index] is Dictionary<string, object> joint)
                    || !(Get(joint, "id") is long id) || id != index + 1)
                    throw new ArgumentException("public joints must be ordered by IDs 1..26");
            }
            var slots = new List<object>(LegacySlotCount) { null };
            foreach (var joint in joints) slots.Add(DeepCopy(joint));
            return slots;
        }

        /// <summary>
        /// Remove the legacy Invalid slot 0 and return the 26 public entries.
        /// EndMarker 27 is never a payload entry; slot 0 must be the explicit
        /// sentinel null.
        /// </summary>
        public static List<object> LegacySlotsToPublic(object legacySlots)
        {
            var slots = legacySlots as List<object>;
            if (slots == null || slots.Count != LegacySlotCount)
                throw new ArgumentException("legacy joint table must contain slots 0..26");
            if (slots[0] != null)
                throw new ArgumentException("legacy slot 0 must be the explicit Invalid sentinel None");
            var result = new List<object>(RealJointCount);
            for (int index = 1; index < LegacySlotCount; index++)
            {
                if (!(slots[index] is Dictionary<string, object> joint)
                    || !(Get(joint, "id") is long id) || id != index)
                    throw new ArgumentException("legacy slots 1..26 must contain matching joint IDs");
                result.Add(DeepCopy(joint));
            }
            return result;
        }

        // ------------------------------------------------------------------
        // Conservative provenance mapping from the H03 seam
        // ------------------------------------------------------------------

        /// <summary>
        /// Conservatively map one hand of the existing tracking seam
        /// (<c>HandTrackingFrame</c>-shaped jointPoses/jointValidity arrays) to
        /// public v1 joint documents. <c>measured</c> is always false — it is
        /// never guessed from validity; <c>confidence</c> stays null;
        /// <c>provenance</c> is NO_POSE without pose and otherwise must be
        /// explicitly declared by the caller (never invented here).
        /// </summary>
        public static List<object> BuildConservativeJointsFromSeam(
            UnityEngine.Pose[] jointPoses, bool[] jointValidity, string provenanceForPoses)
        {
            if (jointPoses == null || jointValidity == null)
                throw new ArgumentNullException(nameof(jointPoses), "joint arrays are required");
            if (jointPoses.Length != RealJointCount || jointValidity.Length != RealJointCount)
                throw new ArgumentException("exactly 26 joints (official ids 1..26) are required");
            if (string.IsNullOrEmpty(provenanceForPoses))
                throw new ArgumentException("an explicit provenance for present poses is required");

            var result = new List<object>(RealJointCount);
            for (int id = 1; id <= RealJointCount; id++)
            {
                var joint = new Dictionary<string, object>
                {
                    ["id"] = (long)id,
                    ["name"] = JointNames[id],
                    ["parent_id"] = ParentById[id] == null ? (object)null : (long)ParentById[id].Value,
                };
                bool hasPose = jointValidity[id - 1];
                joint["has_pose"] = hasPose;
                joint["valid"] = hasPose;
                joint["measured"] = false; // never guessed from IsValid
                joint["confidence"] = null;
                if (hasPose)
                {
                    if (provenanceForPoses == "NO_POSE")
                        throw new ArgumentException("present poses require a real provenance, not NO_POSE");
                    var pose = jointPoses[id - 1];
                    joint["position_m"] = new List<object>
                        { pose.position.x, pose.position.y, pose.position.z };
                    joint["orientation_xyzw"] = new List<object>
                        { pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w };
                    joint["provenance"] = provenanceForPoses;
                }
                else
                {
                    joint["position_m"] = null;
                    joint["orientation_xyzw"] = null;
                    joint["provenance"] = "NO_POSE";
                }
                result.Add(joint);
            }
            return result;
        }

        // ------------------------------------------------------------------
        // Neuralife Semantic Canonical Encoding v1
        // ------------------------------------------------------------------

        /// <summary>
        /// Semantic canonical bytes: type-tagged, big-endian binary64 numbers,
        /// object keys ordered by UTF-8 bytes. Semantically equal 10 and 10.0
        /// hash identically; -0 and +0 are normalized.
        /// </summary>
        public static byte[] CanonicalBytes(object value)
        {
            if (value == null) return new[] { (byte)'n' };
            if (value is bool b) return new[] { (byte)(b ? 't' : 'f') };
            if (value is long l)
            {
                if (Math.Abs(l) > MaxSafeInteger)
                    throw new ArgumentException("integer exceeds exact binary64 interoperability range");
                return EncodeNumber(l);
            }
            if (value is double d)
            {
                if (double.IsNaN(d) || double.IsInfinity(d))
                    throw new ArgumentException("canonical encoding forbids non-finite numbers");
                return EncodeNumber(d);
            }
            if (value is string s)
            {
                var payload = Encoding.UTF8.GetBytes(s);
                var output = new byte[1 + 8 + payload.Length];
                output[0] = (byte)'s';
                WriteBigEndianUInt64(output, 1, (ulong)payload.Length);
                Buffer.BlockCopy(payload, 0, output, 9, payload.Length);
                return output;
            }
            if (value is List<object> list)
            {
                var parts = new List<byte[]> { new[] { (byte)'a' }, UInt64Bytes((ulong)list.Count) };
                foreach (var item in list) parts.Add(CanonicalBytes(item));
                return Concat(parts);
            }
            if (value is Dictionary<string, object> dict)
            {
                var keys = new List<string>(dict.Keys);
                keys.Sort(CompareKeysByUtf8Bytes);
                var parts = new List<byte[]> { new[] { (byte)'o' }, UInt64Bytes((ulong)keys.Count) };
                foreach (var key in keys)
                {
                    parts.Add(CanonicalBytes(key));
                    parts.Add(CanonicalBytes(dict[key]));
                }
                return Concat(parts);
            }
            throw new ArgumentException("unsupported canonical value type: " + value.GetType().Name);
        }

        private static byte[] EncodeNumber(double number)
        {
            if (number == 0.0) number = 0.0; // normalize signed zero
            var output = new byte[9];
            output[0] = (byte)'d';
            var bytes = BitConverter.GetBytes(number);
            if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
            Buffer.BlockCopy(bytes, 0, output, 1, 8);
            return output;
        }

        private static byte[] UInt64Bytes(ulong value)
        {
            var bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
            return bytes;
        }

        private static void WriteBigEndianUInt64(byte[] buffer, int offset, ulong value)
        {
            var bytes = UInt64Bytes(value);
            Buffer.BlockCopy(bytes, 0, buffer, offset, 8);
        }

        private static int CompareKeysByUtf8Bytes(string left, string right)
        {
            var a = Encoding.UTF8.GetBytes(left);
            var b = Encoding.UTF8.GetBytes(right);
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            return a.Length.CompareTo(b.Length);
        }

        private static byte[] Concat(List<byte[]> parts)
        {
            int total = 0;
            foreach (var p in parts) total += p.Length;
            var output = new byte[total];
            int offset = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, output, offset, p.Length); offset += p.Length; }
            return output;
        }

        /// <summary>SHA-256 over the canonical bytes, lowercase hex.</summary>
        public static string CanonicalChecksum(object value)
        {
            using (var sha256 = SHA256.Create())
            {
                var hash = sha256.ComputeHash(CanonicalBytes(value));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // ------------------------------------------------------------------
        // Minimal strict JSON parser (fixtures and adapters)
        // ------------------------------------------------------------------

        /// <summary>
        /// Strict JSON parser producing the DOM model above. Integers become
        /// long, all other numbers double, NaN/Infinity literals are rejected.
        /// </summary>
        public static object ParseJson(string json)
        {
            var parser = new JsonParser(json ?? throw new ArgumentNullException(nameof(json)));
            var result = parser.ParseValue();
            parser.SkipWhitespace();
            if (!parser.AtEnd) throw new ArgumentException("trailing content after JSON document");
            return result;
        }

        private sealed class JsonParser
        {
            private readonly string _text;
            private int _index;

            internal JsonParser(string text) { _text = text; }

            internal bool AtEnd => _index >= _text.Length;

            internal void SkipWhitespace()
            {
                while (_index < _text.Length && char.IsWhiteSpace(_text[_index])) _index++;
            }

            internal object ParseValue()
            {
                SkipWhitespace();
                if (AtEnd) throw new ArgumentException("unexpected end of JSON");
                char c = _text[_index];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': ExpectLiteral("true"); return true;
                    case 'f': ExpectLiteral("false"); return false;
                    case 'n': ExpectLiteral("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw new ArgumentException("unexpected JSON character '" + c + "'");
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                var result = new Dictionary<string, object>();
                _index++; // '{'
                SkipWhitespace();
                if (!AtEnd && _text[_index] == '}') { _index++; return result; }
                while (true)
                {
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != '"')
                        throw new ArgumentException("expected object key");
                    var key = ParseString();
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != ':') throw new ArgumentException("expected ':'");
                    _index++;
                    result[key] = ParseValue();
                    SkipWhitespace();
                    if (AtEnd) throw new ArgumentException("unterminated object");
                    if (_text[_index] == ',') { _index++; continue; }
                    if (_text[_index] == '}') { _index++; return result; }
                    throw new ArgumentException("expected ',' or '}'");
                }
            }

            private List<object> ParseArray()
            {
                var result = new List<object>();
                _index++; // '['
                SkipWhitespace();
                if (!AtEnd && _text[_index] == ']') { _index++; return result; }
                while (true)
                {
                    result.Add(ParseValue());
                    SkipWhitespace();
                    if (AtEnd) throw new ArgumentException("unterminated array");
                    if (_text[_index] == ',') { _index++; continue; }
                    if (_text[_index] == ']') { _index++; return result; }
                    throw new ArgumentException("expected ',' or ']'");
                }
            }

            private string ParseString()
            {
                var sb = new StringBuilder();
                _index++; // '"'
                while (_index < _text.Length && _text[_index] != '"')
                {
                    char c = _text[_index++];
                    if (c == '\\')
                    {
                        if (_index >= _text.Length) throw new ArgumentException("unterminated escape");
                        char escape = _text[_index++];
                        switch (escape)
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
                                if (_index + 4 > _text.Length) throw new ArgumentException("bad \\u escape");
                                sb.Append((char)Convert.ToInt32(_text.Substring(_index, 4), 16));
                                _index += 4;
                                break;
                            default: throw new ArgumentException("bad escape '\\" + escape + "'");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                if (_index >= _text.Length) throw new ArgumentException("unterminated string");
                _index++; // closing '"'
                return sb.ToString();
            }

            private object ParseNumber()
            {
                int start = _index;
                if (_text[_index] == '-') _index++;
                bool isInteger = true;
                while (_index < _text.Length && (char.IsDigit(_text[_index]) || _text[_index] == '.' ||
                                                 _text[_index] == 'e' || _text[_index] == 'E' ||
                                                 _text[_index] == '+' || _text[_index] == '-'))
                {
                    char c = _text[_index];
                    if (c == '.' || c == 'e' || c == 'E') isInteger = false;
                    _index++;
                }
                var token = _text.Substring(start, _index - start);
                if (isInteger && long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                    return l;
                double d;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    throw new ArgumentException("invalid JSON number '" + token + "'");
                return d;
            }

            private void ExpectLiteral(string literal)
            {
                if (_index + literal.Length > _text.Length
                    || string.CompareOrdinal(_text, _index, literal, 0, literal.Length) != 0)
                    throw new ArgumentException("invalid JSON literal");
                _index += literal.Length;
            }
        }
    }
}
