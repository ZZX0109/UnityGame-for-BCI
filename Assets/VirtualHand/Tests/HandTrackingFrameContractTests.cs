using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H18-012: tests for the Codex-frozen public joint-frame contract
    /// v1 in C#. Golden vectors and fixtures come from the frozen commit
    /// CODEX-H18-001@5b2b105; the valid-fixture canonical checksum is
    /// cross-language anchored against the authoritative Python validator.
    /// </summary>
    public class HandTrackingFrameContractTests
    {
        private const string ValidFixtureChecksum =
            "1938019732b357b42d2f006b92d68a72b9439ba7aca34451c5b6e3cadfd875c2";

        private static string FixturePath(string name)
        {
            // Tests are an assembly loaded from Assets/VirtualHand/Tests;
            // fixtures live next to them in Tests/Fixtures.
            var probe = new GameObjectProbe();
            return probe.CombineFixturePath(name);
        }

        private object LoadFixture(string name)
        {
            return HandTrackingFrameContract.ParseJson(File.ReadAllText(FixturePath(name)));
        }

        // ---------- Golden vectors (frozen in the contract README) ----------

        [Test]
        public void GoldenVector_EmptyObject()
        {
            var doc = HandTrackingFrameContract.ParseJson("{}");
            var bytes = HandTrackingFrameContract.CanonicalBytes(doc);
            Assert.AreEqual("6f0000000000000000", ToHex(bytes));
            Assert.AreEqual("cf12b9aa38445e4bbff7e768dd4c1513951792683a39fde4bcbdb20ce9d7c1f9",
                HandTrackingFrameContract.CanonicalChecksum(doc));
        }

        [Test]
        public void GoldenVector_MixedNumbers()
        {
            var doc = HandTrackingFrameContract.ParseJson("{\"a\":1,\"b\":1.0,\"z\":-0.0}");
            Assert.AreEqual(
                "6f000000000000000373000000000000000161643ff000000000000073000000000000000162643ff00000000000007300000000000000017a640000000000000000",
                ToHex(HandTrackingFrameContract.CanonicalBytes(doc)));
            Assert.AreEqual("b15c662311a654452c0e3d47ba4481d0add39e40854ec6686bb12e6c3a36ad52",
                HandTrackingFrameContract.CanonicalChecksum(doc));
        }

        [Test]
        public void GoldenVector_UnicodeAndExponent()
        {
            var doc = HandTrackingFrameContract.ParseJson("{\"手\":[true,null,\"é\",1e-7]}");
            Assert.AreEqual(
                "6f0000000000000001730000000000000003e6898b610000000000000004746e730000000000000002c3a9643e7ad7f29abcaf48",
                ToHex(HandTrackingFrameContract.CanonicalBytes(doc)));
            Assert.AreEqual("535b8e50d145d130ef716005c8d20beaef5da62b6b65cf9bd8fe5027a4397ef2",
                HandTrackingFrameContract.CanonicalChecksum(doc));
        }

        [Test]
        public void IntAndFloat_SemanticallyEqual_SameChecksum()
        {
            var a = HandTrackingFrameContract.ParseJson("{\"v\":10}");
            var b = HandTrackingFrameContract.ParseJson("{\"v\":10.0}");
            Assert.AreEqual(HandTrackingFrameContract.CanonicalChecksum(a),
                HandTrackingFrameContract.CanonicalChecksum(b));
        }

        // ---------- Frozen fixtures ----------

        [Test]
        public void ValidFixture_PassesValidation_MatchesPythonChecksum()
        {
            var doc = LoadFixture("valid_bimanual_frame");
            var issues = HandTrackingFrameContract.Validate(doc);
            Assert.IsEmpty(issues, "frozen valid fixture must validate cleanly: " + string.Join("; ", issues));
            Assert.AreEqual(ValidFixtureChecksum, HandTrackingFrameContract.CanonicalChecksum(doc),
                "C# canonical checksum must reproduce the Python-computed digest");
        }

        [Test]
        public void InvalidFixture_Joint27_Rejected()
        {
            var doc = LoadFixture("invalid_joint_27");
            var issues = HandTrackingFrameContract.Validate(doc);
            Assert.IsNotEmpty(issues);
            Assert.IsTrue(HasCode(issues, "joint.id_range"), "must reject id 27");
            Assert.IsTrue(HasCode(issues, "joints.length"), "27 joints is the wrong payload length");
        }

        [Test]
        public void InvalidFixture_NonUnitQuaternion_Rejected()
        {
            var doc = LoadFixture("invalid_non_unit_quaternion");
            var issues = HandTrackingFrameContract.Validate(doc);
            Assert.IsTrue(HasCode(issues, "joint.quaternion_norm"));
        }

        [Test]
        public void InvalidFixture_ProvenanceConflation_Rejected()
        {
            var doc = LoadFixture("invalid_provenance_conflation");
            var issues = HandTrackingFrameContract.Validate(doc);
            Assert.IsTrue(HasCode(issues, "joint.provenance_conflation"));
        }

        [Test]
        public void InvalidFixture_ChannelTimestampAfterFrame_Rejected()
        {
            var doc = LoadFixture("invalid_timestamp_after_frame");
            var issues = HandTrackingFrameContract.Validate(doc);
            Assert.IsTrue(HasCode(issues, "channel.timestamp_after_frame"));
        }

        // ---------- Semantic rejection paths (built by mutation) ----------

        [Test]
        public void RejectionPaths_AllFire()
        {
            var frame = BuildMinimalFrame();
            var minimalIssues = HandTrackingFrameContract.Validate(frame);
            Assert.IsEmpty(minimalIssues, "minimal frame must be valid: " + string.Join("; ", minimalIssues));

            Rejects(Mutate(frame, f => ((Dictionary<string, object>)f)["schema_version"] = "other/2.0"), "schema.version");
            Rejects(Mutate(frame, f => ((Dictionary<string, object>)f)["sequence"] = -1L), "sequence.type");
            Rejects(Mutate(frame, f => ((Dictionary<string, object>)f)["timestamp_s"] = -0.5), "timestamp.value");
            Rejects(Mutate(frame, f => ((Dictionary<string, object>)f)["session_id"] = "bad id!"), "session.id");
            Rejects(Mutate(frame, f => ((Dictionary<string, object>)f)["extra"] = 1), "root.unknown");
            Rejects(Mutate(frame, f => ((Dictionary<string, object>)f).Remove("clock_domain")), "root.missing");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => j["orientation_xyzw"] = new List<object> { 0.0, 0.0, 0.0, 2.0 })), "joint.quaternion_norm");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => j["orientation_xyzw"] = new List<object> { 0.0, 0.0, 0.0, -1.0 })), "joint.quaternion_sign");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => j["position_m"] = new List<object> { double.NaN, 0.0, 0.0 })), "joint.position_finite");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => { j["has_pose"] = false; j["position_m"] = null; j["orientation_xyzw"] = null; j["provenance"] = "RAW_SENSOR"; j["valid"] = false; j["confidence"] = null; })), "joint.provenance_without_pose");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => { j["measured"] = true; })), "joint.measured_provenance");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => { j["provenance"] = "NO_POSE"; })), "joint.pose_without_provenance");
            Rejects(Mutate(frame, f => SetJoint(f, 0, j => j["confidence"] = 1.5)), "joint.confidence");
            Rejects(Mutate(frame, f => ((Dictionary<string, object>)Nested(f, "hands", "left", "channels", "final"))["timestamp_s"] = 11.0), "channel.timestamp_after_frame");
        }

        [Test]
        public void TimeReversal_AcrossFrames_Rejected()
        {
            var first = BuildMinimalFrame(timestamp: 10.0, sequence: 1);
            var second = BuildMinimalFrame(timestamp: 9.0, sequence: 2);
            var issues = HandTrackingFrameContract.Validate(second, first);
            Assert.IsTrue(HasCode(issues, "timestamp.nonmonotonic"));
        }

        [Test]
        public void SessionChange_InPreviousChain_Rejected()
        {
            var first = BuildMinimalFrame();
            var second = BuildMinimalFrame();
            ((Dictionary<string, object>)second)["session_id"] = "other-session";
            var issues = HandTrackingFrameContract.Validate(second, first);
            Assert.IsTrue(HasCode(issues, "sequence.session"));
        }

        [Test]
        public void LayoutChange_InsideSession_Rejected()
        {
            var first = BuildMinimalFrame();
            var second = BuildMinimalFrame();
            ((Dictionary<string, object>)((Dictionary<string, object>)second)["layout"])["version"] = "9.9.9";
            var issues = HandTrackingFrameContract.Validate(second, first);
            Assert.IsTrue(HasCode(issues, "sequence.layout_changed"));
        }

        // ---------- Immutable copy ----------

        [Test]
        public void DeepCopy_ZeroAliasing_MutationProof()
        {
            var frame = BuildMinimalFrame();
            var copy = (Dictionary<string, object>)HandTrackingFrameContract.DeepCopy(frame);

            // mutate the original nested arrays
            var left = (Dictionary<string, object>)Nested(frame, "hands", "left", "channels", "final");
            var joints = (List<object>)left["joints"];
            var wrist = (Dictionary<string, object>)joints[0];
            ((List<object>)wrist["position_m"])[0] = 999.0;
            wrist["provenance"] = "RAW_SENSOR";

            var copyLeft = (Dictionary<string, object>)Nested(copy, "hands", "left", "channels", "final");
            var copyJoints = (List<object>)copyLeft["joints"];
            var copyWrist = (Dictionary<string, object>)copyJoints[0];
            var copyPosition = (List<object>)copyWrist["position_m"];

            Assert.AreEqual(0.01, copyPosition[0], "copy must not see later source mutation");
            Assert.AreEqual("FINAL_OUTPUT", copyWrist["provenance"], "copy must not see later source mutation");
            Assert.AreNotSame(wrist, copyWrist);
        }

        [Test]
        public void DeepCopy_Roundtrip_PreservesChecksum()
        {
            var frame = LoadFixture("valid_bimanual_frame");
            var copy = HandTrackingFrameContract.DeepCopy(frame);
            Assert.AreEqual(HandTrackingFrameContract.CanonicalChecksum(frame),
                HandTrackingFrameContract.CanonicalChecksum(copy));
        }

        // ---------- 26↔27 bridge ----------

        [Test]
        public void PublicToLegacySlots_AndBack_Roundtrip()
        {
            var frame = LoadFixture("valid_bimanual_frame");
            var joints = (List<object>)Nested(frame, "hands", "left", "channels", "final", "joints");

            var slots = HandTrackingFrameContract.PublicToLegacySlots(joints);
            Assert.AreEqual(27, slots.Count, "legacy table has 27 slots");
            Assert.IsNull(slots[0], "slot 0 is the explicit Invalid sentinel");
            Assert.AreEqual("Wrist", (string)((Dictionary<string, object>)slots[1])["name"]);
            Assert.AreEqual("LittleTip", (string)((Dictionary<string, object>)slots[26])["name"]);

            var back = HandTrackingFrameContract.LegacySlotsToPublic(slots);
            Assert.AreEqual(26, back.Count);
            Assert.AreEqual(HandTrackingFrameContract.CanonicalChecksum(joints),
                HandTrackingFrameContract.CanonicalChecksum(back), "roundtrip must be lossless");
        }

        [Test]
        public void Bridge_RejectsSentinelsAndBadShapes()
        {
            Assert.Throws<ArgumentException>(() =>
                HandTrackingFrameContract.PublicToLegacySlots(new List<object>()));
            Assert.Throws<ArgumentException>(() =>
                HandTrackingFrameContract.LegacySlotsToPublic(new List<object>()));

            var badSlot = new List<object>();
            for (int i = 0; i < 27; i++) badSlot.Add(i == 1 ? BuildMinimalFrameJoint(1, null) : null);
            badSlot[0] = new Dictionary<string, object>(); // slot 0 must be null
            Assert.Throws<ArgumentException>(() =>
                HandTrackingFrameContract.LegacySlotsToPublic(badSlot));
        }

        // ---------- Conservative seam mapping ----------

        [Test]
        public void ConservativeMapping_MeasuredNeverGuessed_NoPoseStaysNoPose()
        {
            var poses = new UnityEngine.Pose[26];
            var validity = new bool[26];
            for (int i = 0; i < 26; i++)
            {
                poses[i] = new UnityEngine.Pose(
                    new UnityEngine.Vector3(i * 0.01f, 0, 0),
                    UnityEngine.Quaternion.identity);
                validity[i] = i % 2 == 0; // even ids have pose, odd do not
            }

            var joints = HandTrackingFrameContract.BuildConservativeJointsFromSeam(
                poses, validity, "DEVICE_ESTIMATE");

            Assert.AreEqual(26, joints.Count);
            var even = (Dictionary<string, object>)joints[0];
            var odd = (Dictionary<string, object>)joints[1];
            Assert.AreEqual(true, even["has_pose"]);
            Assert.AreEqual("DEVICE_ESTIMATE", even["provenance"]);
            Assert.AreEqual(false, even["measured"], "measured is never guessed from IsValid");
            Assert.IsNull(even["confidence"]);
            Assert.AreEqual(false, odd["has_pose"]);
            Assert.AreEqual("NO_POSE", odd["provenance"], "IsValid=false maps conservatively to NO_POSE");
            Assert.IsNull(odd["position_m"], "missing pose is never fabricated as zero pose");
            Assert.IsNull(odd["orientation_xyzw"]);
        }

        // ---------- helpers ----------

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private static bool HasCode(IReadOnlyList<HandTrackingFrameContract.Issue> issues, string code)
        {
            foreach (var issue in issues)
                if (issue.Code == code) return true;
            return false;
        }

        private static void Rejects(object frame, string expectedCode)
        {
            var issues = HandTrackingFrameContract.Validate(frame);
            Assert.IsTrue(HasCode(issues, expectedCode),
                "expected issue " + expectedCode + " but got: " + string.Join("; ", issues));
        }

        private static void RejectsIssues(IReadOnlyList<HandTrackingFrameContract.Issue> issues, string expectedCode)
        {
            Assert.IsTrue(HasCode(issues, expectedCode),
                "expected issue " + expectedCode + " but got: " + string.Join("; ", issues));
        }

        private static object Mutate(object frame, Action<object> mutation)
        {
            var copy = (Dictionary<string, object>)HandTrackingFrameContract.DeepCopy(frame);
            mutation(copy);
            return copy;
        }

        private static void SetJoint(object frame, int index, Action<Dictionary<string, object>> mutation)
        {
            var joints = (List<object>)Nested(frame, "hands", "left", "channels", "final", "joints");
            mutation((Dictionary<string, object>)joints[index]);
        }

        private static object Nested(object value, params string[] keys)
        {
            object current = value;
            foreach (var key in keys)
                current = ((Dictionary<string, object>)current)[key];
            return current;
        }

        private static Dictionary<string, object> BuildMinimalFrameJoint(long id, long? parentId)
        {
            return new Dictionary<string, object>
            {
                ["id"] = id,
                ["name"] = id >= 1 && id <= 26
                    ? new[] { "Invalid", "Wrist", "Palm", "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip", "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip", "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip", "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip", "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip" }[id]
                    : "Invalid",
                ["parent_id"] = parentId,
                ["position_m"] = new List<object> { 0.01 * id, 0.0, 0.0 },
                ["orientation_xyzw"] = new List<object> { 0.0, 0.0, 0.0, 1.0 },
                ["has_pose"] = true,
                ["valid"] = true,
                ["measured"] = false,
                ["confidence"] = 0.5,
                ["provenance"] = "KINEMATIC_INFERENCE",
            };
        }

        private static List<object> BuildMinimalJoints()
        {
            var joints = new List<object>();
            for (long id = 1; id <= 26; id++)
            {
                long? actualParent;
                switch (id)
                {
                    case 1: actualParent = null; break;
                    case 2: actualParent = 1; break;
                    case 3: actualParent = 2; break;
                    case 4: actualParent = 3; break;
                    case 5: actualParent = 4; break;
                    case 6: actualParent = 5; break;
                    case 7: actualParent = 2; break;
                    case 8: actualParent = 7; break;
                    case 9: actualParent = 8; break;
                    case 10: actualParent = 9; break;
                    case 11: actualParent = 10; break;
                    case 12: actualParent = 2; break;
                    case 13: actualParent = 12; break;
                    case 14: actualParent = 13; break;
                    case 15: actualParent = 14; break;
                    case 16: actualParent = 15; break;
                    case 17: actualParent = 2; break;
                    case 18: actualParent = 17; break;
                    case 19: actualParent = 18; break;
                    case 20: actualParent = 19; break;
                    case 21: actualParent = 20; break;
                    case 22: actualParent = 2; break;
                    case 23: actualParent = 22; break;
                    case 24: actualParent = 23; break;
                    case 25: actualParent = 24; break;
                    default: actualParent = 25; break;
                }
                joints.Add(BuildMinimalFrameJoint(id, actualParent));
            }
            return joints;
        }

        private static Dictionary<string, object> BuildMinimalFrame(double timestamp = 10.0, long sequence = 1)
        {
            var joints = BuildMinimalJoints();
            var measurement = BuildChannel(timestamp, DeepCloneJoints(joints));
            var activeUser = BuildChannel(timestamp, DeepCloneJoints(joints));
            var assistance = BuildChannel(timestamp, DeepCloneJoints(joints));
            var final = BuildChannel(timestamp, DeepCloneJoints(joints));
            FixChannelProvenance(assistance, "ASSISTANCE_COMMAND");
            FixChannelProvenance(final, "FINAL_OUTPUT");
            var frame = new Dictionary<string, object>
            {
                ["schema_version"] = HandTrackingFrameContract.SchemaVersion,
                ["session_id"] = "test-session",
                ["frame_id"] = "frame-" + sequence.ToString("D6"),
                ["sequence"] = sequence,
                ["timestamp_s"] = timestamp,
                ["clock_domain"] = "host-monotonic-clock",
                ["canonical_origin_id"] = "test-origin",
                ["layout"] = new Dictionary<string, object>
                {
                    ["id"] = HandTrackingFrameContract.LayoutId,
                    ["version"] = HandTrackingFrameContract.LayoutVersion,
                    ["real_joint_count"] = (long)HandTrackingFrameContract.RealJointCount,
                    ["legacy_slot_count"] = (long)HandTrackingFrameContract.LegacySlotCount,
                    ["payload_joint_count"] = (long)HandTrackingFrameContract.RealJointCount,
                    ["invalid_id"] = (long)HandTrackingFrameContract.InvalidJointId,
                    ["begin_marker_id"] = (long)HandTrackingFrameContract.BeginMarkerId,
                    ["end_marker_id"] = (long)HandTrackingFrameContract.EndMarkerId,
                    ["wrist_id"] = (long)HandTrackingFrameContract.BeginMarkerId,
                    ["palm_id"] = (long)2,
                    ["index_rule"] = "array_index=joint_id-1",
                },
                ["coordinate_frame"] = new Dictionary<string, object>
                {
                    ["id"] = "tracking-origin-local",
                    ["handedness"] = "right",
                    ["x_axis"] = "right",
                    ["y_axis"] = "up",
                    ["z_axis"] = "backward",
                    ["length_unit"] = "m",
                    ["orientation"] = "quaternion_xyzw",
                    ["pose_space"] = "canonical-origin-absolute",
                },
                ["hands"] = HandsDictionary(measurement, activeUser, assistance, final),
            };
            return frame;
        }


        private static Dictionary<string, object> HandsDictionary(
            object measurement, object activeUser, object assistance, object final)
        {
            return new Dictionary<string, object>
            {
                ["left"] = HandDictionary("left", measurement, activeUser, assistance, final),
                ["right"] = HandDictionary("right", measurement, activeUser, assistance, final),
            };
        }

        private static Dictionary<string, object> HandDictionary(
            string handedness, object measurement, object activeUser, object assistance, object final)
        {
            var m = (Dictionary<string, object>)HandTrackingFrameContract.DeepCopy(measurement);
            var a = (Dictionary<string, object>)HandTrackingFrameContract.DeepCopy(activeUser);
            var s = (Dictionary<string, object>)HandTrackingFrameContract.DeepCopy(assistance);
            var f = (Dictionary<string, object>)HandTrackingFrameContract.DeepCopy(final);
            FixChannelProvenance(s, "ASSISTANCE_COMMAND");
            FixChannelProvenance(f, "FINAL_OUTPUT");
            return new Dictionary<string, object>
            {
                ["handedness"] = handedness,
                ["active_contribution"] = 0.5,
                ["assistance_authority"] = 0.5,
                ["channels"] = new Dictionary<string, object>
                {
                    ["measurement"] = m,
                    ["active_user"] = a,
                    ["assistance"] = s,
                    ["final"] = f,
                },
            };
        }

        private static List<object> DeepCloneJoints(List<object> joints)
        {
            return (List<object>)HandTrackingFrameContract.DeepCopy(joints);
        }

        private static Dictionary<string, object> BuildChannel(double timestamp, List<object> joints)
        {
            return new Dictionary<string, object>
            {
                ["timestamp_s"] = timestamp,
                ["source_timestamp_s"] = timestamp,
                ["source_id"] = "synthetic-source",
                ["source_origin_id"] = "synthetic-origin",
                ["source_clock_domain"] = "synthetic-clock",
                ["source_to_canonical"] = new Dictionary<string, object>
                {
                    ["origin_translation_m"] = new List<object> { 0.0, 0.0, 0.0 },
                    ["origin_orientation_xyzw"] = new List<object> { 0.0, 0.0, 0.0, 1.0 },
                    ["basis_row_major"] = new List<object> { 1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0 },
                },
                ["joints"] = joints,
            };
        }

        private static void FixChannelProvenance(object channel, string provenance)
        {
            var joints = (List<object>)((Dictionary<string, object>)channel)["joints"];
            foreach (var j in joints)
                if (j is Dictionary<string, object> joint)
                    joint["provenance"] = provenance;
        }

        /// <summary>Resolves fixture paths for the tests assembly in editor context.</summary>
        private sealed class GameObjectProbe
        {
            public string CombineFixturePath(string name)
            {
                // Walk up from the current directory to find Assets/VirtualHand/Tests/Fixtures.
                var dir = new DirectoryInfo(".");
                while (dir != null)
                {
                    var candidate = Path.Combine(dir.FullName, "Assets", "VirtualHand", "Tests", "Fixtures", name + ".json");
                    if (File.Exists(candidate)) return candidate;
                    dir = dir.Parent;
                }
                throw new FileNotFoundException("fixture not found: " + name);
            }
        }
    }
}
