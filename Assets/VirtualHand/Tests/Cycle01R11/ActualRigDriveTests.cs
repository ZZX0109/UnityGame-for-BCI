using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class ActualRigDriveTests
    {
        static readonly string[] Segments = { "pulse", "index_01", "index_02", "middle_01", "thumb_01" };
        static readonly string[] Labels = { "Wrist", "Index MCP", "Index PIP", "Middle MCP", "Thumb MCP" };

        internal static Transform Bone(HandRigDriver rig, string segment)
        {
            var bone = rig.GetComponentsInChildren<Transform>(true)
                .SingleOrDefault(x => ElenaNativeRigProfile.MatchesBone(x.name, segment));
            Assert.That(bone, Is.Not.Null, "Expected imported Elena bone " + segment);
            return bone;
        }

        [Serializable]
        sealed class RigSample
        {
            public string action, side, bone, importedName;
            public Vector3 localPositionM, worldPositionM;
            public Quaternion localRotationXyzw, worldRotationXyzw;
        }

        [Serializable]
        sealed class ControlSample
        {
            public string action, side, source, origin;
            public double sourceTimeSeconds;
            public long accepted;
            public float[] actualRigControls;
        }

        [Serializable]
        sealed class JointRecord
        {
            public int id;
            public bool valid;
            public Vector3 rawPositionM, filteredPositionM;
            public Quaternion rawRotationXyzw, filteredRotationXyzw;
        }

        [Serializable]
        sealed class ReplayFrame
        {
            public string action, side, source, origin;
            public double sourceTimeSeconds;
            public long accepted;
            public JointRecord[] joints;
        }

        [Serializable]
        sealed class RigComparison
        {
            public string scope = "offline-replay-authored-elena-prefabs";
            public float leftIndexMcp, leftIndexPip, leftMiddle, leftThumb, rightIndex;
            public float rightMiddle, rightThumb, leftWrist;
            public int selectedTransformsPerFrame = 10;
        }

        [Test]
        public void ImportedElenaBeforeAndAfterProduceScopedOfflineEvidence()
        {
            using var h = new R11ReplayFixture();
            var before = Capture(h, "before");
            var after = new List<RigSample>();
            var controls = new List<ControlSample>();
            var trace = new List<ReplayFrame>();

            h.Feed(h.Pose(), h.Pose(), 1);
            var neutral = Capture(h, "A-neutral");
            after.AddRange(neutral);
            Record(h, "A-neutral", controls, trace);

            h.Advance(0.15);
            h.Feed(h.Pose(index: 75), h.Pose(), 1.15);
            var index = Capture(h, "B-index");
            after.AddRange(index);
            Record(h, "B-index", controls, trace);
            Assert.That(Angle(neutral, index, "left", "Index MCP"), Is.GreaterThan(2));
            Assert.That(Angle(neutral, index, "left", "Index PIP"), Is.GreaterThan(2));
            Assert.That(Angle(neutral, index, "left", "Middle MCP"), Is.LessThan(0.03f));
            Assert.That(Angle(neutral, index, "left", "Thumb MCP"), Is.LessThan(0.03f));
            Assert.That(Angle(neutral, index, "right", "Index MCP"), Is.LessThan(0.03f));

            h.Advance(0.15);
            h.Feed(h.Pose(index: 75, middle: 70, other: 72), h.Pose(index: 50, middle: 60, other: 55), 1.30);
            var fist = Capture(h, "C-fist");
            after.AddRange(fist);
            Record(h, "C-fist", controls, trace);
            var result = new RigComparison
            {
                leftIndexMcp = Angle(neutral, index, "left", "Index MCP"),
                leftIndexPip = Angle(neutral, index, "left", "Index PIP"),
                leftMiddle = Angle(neutral, index, "left", "Middle MCP"),
                leftThumb = Angle(neutral, index, "left", "Thumb MCP"),
                rightIndex = Angle(neutral, index, "right", "Index MCP"),
                rightMiddle = Angle(index, fist, "right", "Middle MCP"),
                rightThumb = Angle(index, fist, "right", "Thumb MCP"),
                leftWrist = Angle(neutral, fist, "left", "Wrist")
            };
            Assert.That(result.rightMiddle, Is.GreaterThan(2));
            Assert.That(result.rightThumb, Is.GreaterThan(2));
            Assert.That(result.leftWrist, Is.LessThan(0.03f));

            var output = Environment.GetEnvironmentVariable("NEURALIFE_R11_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(output))
                return;
            Directory.CreateDirectory(output);
            Lines(output, "BilateralReplayTrace.ndjson", trace);
            Lines(output, "ProductionControls.ndjson", controls);
            Lines(output, "ActualRigBefore.ndjson", before);
            Lines(output, "ActualRigAfter.ndjson", after);
            File.WriteAllText(Path.Combine(output, "RigDriveComparison.json"), JsonUtility.ToJson(result, true) + "\n");
        }

        [Test]
        public void AControlUnboundToTheIndexDoesNotChangeTheIndex()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(), h.Pose(), 1);
            var before = Bone(h.Left, "index_01").localRotation;
            var last = h.Left.LastControls[16];
            h.Advance(0.15);
            var frame = h.Pose();
            for (int i = 22; i < frame.Length; i++)
                frame[i].Pose = new Pose(frame[i].Pose.position, Quaternion.Euler(65, 0, 0));
            h.Feed(frame, h.Pose(), 1.15);
            Assert.That(h.Left.LastControls[16], Is.GreaterThan(last + 0.1f));
            Assert.That(Quaternion.Angle(before, Bone(h.Left, "index_01").localRotation), Is.LessThan(0.03f));
        }

        static List<RigSample> Capture(R11ReplayFixture h, string action)
        {
            var result = new List<RigSample>();
            CaptureHand(h.Left, "left", action, result);
            CaptureHand(h.Right, "right", action, result);
            return result;
        }

        static void CaptureHand(HandRigDriver rig, string side, string action, List<RigSample> result)
        {
            for (int i = 0; i < Segments.Length; i++)
            {
                var t = Bone(rig, Segments[i]);
                result.Add(new RigSample
                {
                    action = action, side = side, bone = Labels[i], importedName = t.name,
                    localPositionM = t.localPosition, worldPositionM = t.position,
                    localRotationXyzw = t.localRotation, worldRotationXyzw = t.rotation
                });
            }
        }

        static float Angle(List<RigSample> a, List<RigSample> b, string side, string bone)
        {
            var p = a.Single(x => x.side == side && x.bone == bone);
            var q = b.Single(x => x.side == side && x.bone == bone);
            return Quaternion.Angle(p.localRotationXyzw, q.localRotationXyzw);
        }

        static void Record(R11ReplayFixture h, string action, List<ControlSample> controls, List<ReplayFrame> trace)
        {
            AddHand(h, h.Left, SeatedHandSide.Left, action, controls, trace);
            AddHand(h, h.Right, SeatedHandSide.Right, action, controls, trace);
        }

        static void AddHand(R11ReplayFixture h, HandRigDriver rig, SeatedHandSide side, string action,
                            List<ControlSample> controls, List<ReplayFrame> trace)
        {
            var raw = h.Provider.GetFrame(side);
            var filtered = h.Provider.GetLegacySlots(side);
            var values = new float[20];
            Assert.That(h.Provider.TryGetRetargetedControls(side, values), Is.True);
            CollectionAssert.AreEqual(values, rig.LastControls);
            controls.Add(new ControlSample {
                action = action, side = side.ToString(), source = raw.inputSource, origin = raw.trackingOriginId,
                sourceTimeSeconds = raw.timestamp, accepted = h.Provider.AcceptedSamples(side), actualRigControls = values
            });
            trace.Add(new ReplayFrame {
                action = action, side = side.ToString(), source = raw.inputSource, origin = raw.trackingOriginId,
                sourceTimeSeconds = raw.timestamp, accepted = h.Provider.AcceptedSamples(side),
                joints = raw.declaredTypedPayload.Select((j, i) => new JointRecord
                {
                    id = (int)j.Id, valid = j.Valid, rawPositionM = j.Value.position,
                    rawRotationXyzw = j.Value.rotation, filteredPositionM = filtered[i + 1].Value.position,
                    filteredRotationXyzw = filtered[i + 1].Value.rotation
                }).ToArray()
            });
        }

        static void Lines<T>(string root, string name, IEnumerable<T> rows)
            => File.WriteAllText(Path.Combine(root, name), string.Join("\n", rows.Select(x => JsonUtility.ToJson(x))) + "\n");
    }
}
