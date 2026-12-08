using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Tests.Cycle01Kimi
{
    /// <summary>
    /// K12: 20-channel independence audit on the actual Elena hand assets.
    /// Neutral is the profile Open pose; each channel is then swept to 0, 0.5 and 1
    /// while the other nineteen remain at neutral. All evidence is Transform readback.
    /// </summary>
    public sealed class ControlChannelIndependenceTests
    {
        static readonly string[] Sides = { "left", "right" };
        static readonly string[] FingerSegments = { "thumb", "index", "middle", "ring", "pinky" };

        [Test]
        [Order(0)]
        public void RealElenaTwentyChannelPerturbationsProduceInfluenceMatrices()
        {
            using var h = new ElenaControlAuditHarness();
            var neutral = Sides.ToDictionary(side => side, side => h.Apply(side, h.Neutral(), "Neutral"));
            var local = new float[2, 20, h.Profile.bones.Length];
            var world = new float[2, 20, h.Profile.bones.Length];
            var perturbationRows = new List<IEnumerable<object>>();
            var matrixRecords = new List<IEnumerable<object>>();
            var coverage = new List<CoverageRecord>();

            for (int s = 0; s < Sides.Length; s++)
            {
                string side = Sides[s];
                for (int c = 0; c < 20; c++)
                {
                    float original = neutral[side].controls[c];
                    for (int level = 0; level < 3; level++)
                    {
                        float[] values = h.Neutral();
                        values[c] = ElenaControlAuditHarness.LevelValues[level];
                        var posed = h.Apply(side, values, ElenaControlAuditHarness.LevelNames[level]);
                        for (int b = 0; b < h.Profile.bones.Length; b++)
                        {
                            float localAngle = ElenaControlAuditHarness.LocalDelta(neutral[side], posed, b);
                            float worldAngle = ElenaControlAuditHarness.WorldDelta(neutral[side], posed, b);
                            local[s, c, b] = Mathf.Max(local[s, c, b], localAngle);
                            world[s, c, b] = Mathf.Max(world[s, c, b], worldAngle);
                            perturbationRows.Add(new object[]
                            {
                                side, c, ElenaControlAuditHarness.ChannelNames[c], original,
                                ElenaControlAuditHarness.LevelNames[level], values[c],
                                h.Profile.bones[b].path, h.Profile.bones[b].name,
                                localAngle, worldAngle,
                                ElenaControlAuditHarness.EndpointDelta(neutral[side], posed, b),
                                h.Association(c, b)
                            });
                        }
                    }

                    int[] direct = h.DirectBindings(c);
                    int directReadback = direct.Count(b => local[s, c, b] > ElenaControlAuditHarness.ZeroToleranceDegrees);
                    int responding = Enumerable.Range(0, h.Profile.bones.Length)
                        .Count(b => local[s, c, b] > ElenaControlAuditHarness.ZeroToleranceDegrees);
                    float maxLocal = Enumerable.Range(0, h.Profile.bones.Length).Max(b => local[s, c, b]);
                    float maxWorld = Enumerable.Range(0, h.Profile.bones.Length).Max(b => world[s, c, b]);
                    float nonTarget = Enumerable.Range(0, h.Profile.bones.Length)
                        .Where(b => ElenaControlAuditHarness.FingerOfBone(h.Profile.bones[b].name) >= 0 &&
                                    ElenaControlAuditHarness.FingerOfBone(h.Profile.bones[b].name) !=
                                    ElenaControlAuditHarness.FingerOfControl(c))
                        .Select(b => local[s, c, b]).DefaultIfEmpty(0f).Max();
                    string[] unlisted = Enumerable.Range(0, h.Profile.bones.Length)
                        .Where(b => local[s, c, b] > ElenaControlAuditHarness.ZeroToleranceDegrees &&
                                    !h.DeclaredLocalAssociation(c, b))
                        .Select(b => h.Profile.bones[b].name).ToArray();
                    coverage.Add(new CoverageRecord
                    {
                        side = side,
                        control = c,
                        semantic = ElenaControlAuditHarness.ChannelNames[c],
                        neutralValue = original,
                        runsIncludingNeutral = 4,
                        directBindingCount = direct.Length,
                        directBindingsWithLocalReadback = directReadback,
                        respondingLocalBoneCount = responding,
                        maxLocalDegrees = maxLocal,
                        maxWorldDegrees = maxWorld,
                        nonTargetFingerMaxLocalDegrees = nonTarget,
                        unlistedLocalCouplings = string.Join("|", unlisted),
                        active = maxLocal > ElenaControlAuditHarness.ActiveThresholdDegrees
                    });
                    for (int b = 0; b < h.Profile.bones.Length; b++)
                        matrixRecords.Add(new object[]
                        {
                            side, c, ElenaControlAuditHarness.ChannelNames[c], b,
                            h.Profile.bones[b].path, h.Profile.bones[b].name,
                            local[s, c, b], world[s, c, b], h.Association(c, b)
                        });
                }
            }

            ElenaControlAuditHarness.WriteCsv("ChannelPerturbations.csv",
                new[] { "side", "control_id", "control_semantic", "original_value", "level", "perturbed_value",
                    "bone_path", "imported_bone_name", "local_rotation_delta_deg", "world_rotation_delta_deg",
                    "world_position_delta_m", "association" }, perturbationRows);
            ElenaControlAuditHarness.WriteCsv("MatrixRecords.csv",
                new[] { "side", "control_id", "control_semantic", "bone_index", "bone_path", "imported_bone_name",
                    "max_local_rotation_delta_deg", "max_world_rotation_delta_deg", "association" }, matrixRecords);
            WriteMatrix(h, "ControlInfluenceMatrix.csv", Sides, local);
            WriteMatrix(h, "LeftHandInfluenceMatrix.csv", new[] { "left" }, local);
            WriteMatrix(h, "RightHandInfluenceMatrix.csv", new[] { "right" }, local);
            WriteMatrix(h, "LeftHandWorldInfluenceMatrix.csv", new[] { "left" }, world);
            WriteMatrix(h, "RightHandWorldInfluenceMatrix.csv", new[] { "right" }, world);
            WriteBilateralComparison(h, local, world);
            System.IO.File.WriteAllText(ElenaControlAuditHarness.OutputPath("Coverage.json"),
                JsonUtility.ToJson(new CoverageDocument
                {
                    baselineCommit = "34457cc26c26af2785824053ca2e6cb9390220d4",
                    assetLeft = ElenaControlAuditHarness.PrefabFolder + "ElenaHand_L.prefab",
                    assetRight = ElenaControlAuditHarness.PrefabFolder + "ElenaHand_R.prefab",
                    boneCountPerHand = h.Profile.bones.Length,
                    zeroToleranceDegrees = ElenaControlAuditHarness.ZeroToleranceDegrees,
                    activeThresholdDegrees = ElenaControlAuditHarness.ActiveThresholdDegrees,
                    matrixRule = "max absolute Quaternion.Angle from Neutral across Low=0, Mid=0.5, High=1",
                    records = coverage.ToArray()
                }, true) + "\n");

            string[] inactive = coverage.Where(r => !r.active).Select(r => r.side + ":" + r.semantic).ToArray();
            string[] missingDirect = coverage.Where(r => r.directBindingsWithLocalReadback != r.directBindingCount)
                .Select(r => r.side + ":" + r.semantic + " " + r.directBindingsWithLocalReadback + "/" + r.directBindingCount).ToArray();
            Assert.That(coverage, Has.Count.EqualTo(40));
            Assert.That(coverage.All(r => r.runsIncludingNeutral == 4), Is.True);
            Assert.That(inactive, Is.Empty, "Channels without a real Elena bone response: " + string.Join(", ", inactive));
            Assert.That(missingDirect, Is.Empty, "Declared bindings without local Transform readback: " + string.Join(", ", missingDirect));
        }

        [Test]
        [Order(1)]
        public void McpPipDipAreSeparatelyMeasurableWithoutNonTargetFingerMotion()
        {
            using var h = new ElenaControlAuditHarness();
            var rows = new List<IEnumerable<object>>();
            var failures = new List<string>();
            foreach (string side in Sides)
            {
                var neutral = h.Apply(side, h.Neutral(), "Neutral");
                for (int finger = 1; finger <= 4; finger++)
                {
                    string segment = FingerSegments[finger];
                    for (int joint = 0; joint < 3; joint++)
                    {
                        int control = finger * 4 + joint;
                        float[] values = h.Neutral();
                        values[control] = 1f;
                        var posed = h.Apply(side, values, "High");
                        int target = h.BoneIndex(segment + "_0" + (joint + 1));
                        float targetDelta = ElenaControlAuditHarness.LocalDelta(neutral, posed, target);
                        if (targetDelta <= ElenaControlAuditHarness.ActiveThresholdDegrees)
                            failures.Add(side + " " + ElenaControlAuditHarness.ChannelNames[control] + " target=" + targetDelta);
                        rows.Add(new object[] { side, control, ElenaControlAuditHarness.ChannelNames[control],
                            h.Profile.bones[target].path, targetDelta, "declared-target" });

                        for (int otherJoint = 0; otherJoint < 3; otherJoint++)
                        {
                            if (otherJoint == joint) continue;
                            int other = h.BoneIndex(segment + "_0" + (otherJoint + 1));
                            float delta = ElenaControlAuditHarness.LocalDelta(neutral, posed, other);
                            rows.Add(new object[] { side, control, ElenaControlAuditHarness.ChannelNames[control],
                                h.Profile.bones[other].path, delta, "same-finger-other-joint" });
                            if (delta > ElenaControlAuditHarness.ZeroToleranceDegrees)
                                failures.Add(side + " " + ElenaControlAuditHarness.ChannelNames[control] +
                                             " moved " + h.Profile.bones[other].name + " by " + delta + " deg");
                        }
                        for (int b = 0; b < h.Profile.bones.Length; b++)
                        {
                            int otherFinger = ElenaControlAuditHarness.FingerOfBone(h.Profile.bones[b].name);
                            if (otherFinger < 0 || otherFinger == finger) continue;
                            float delta = ElenaControlAuditHarness.LocalDelta(neutral, posed, b);
                            if (delta > ElenaControlAuditHarness.ZeroToleranceDegrees)
                                failures.Add(side + " " + ElenaControlAuditHarness.ChannelNames[control] +
                                             " non-target " + h.Profile.bones[b].name + "=" + delta + " deg");
                        }
                    }
                }
            }
            ElenaControlAuditHarness.WriteCsv("JointIndependence.csv",
                new[] { "side", "control_id", "control_semantic", "bone_path", "local_rotation_delta_deg", "role" }, rows);
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        [Order(2)]
        public void SpreadAndThumbOppositionHaveIndependentAnatomicalEffects()
        {
            using var h = new ElenaControlAuditHarness();
            var spreadRows = new List<IEnumerable<object>>();
            var oppositionRows = new List<IEnumerable<object>>();
            var failures = new List<string>();
            foreach (string side in Sides)
            {
                var neutral = h.Apply(side, h.Neutral(), "Neutral");
                for (int finger = 1; finger <= 4; finger++)
                {
                    int control = finger * 4 + 3;
                    string segment = FingerSegments[finger];
                    int mcp = h.BoneIndex(segment + "_01");
                    int pip = h.BoneIndex(segment + "_02");
                    int dip = h.BoneIndex(segment + "_03");
                    int endpoint = h.BoneIndex(segment + "_03.R_end");
                    float[] lowValues = h.Neutral(); lowValues[control] = 0f;
                    float[] highValues = h.Neutral(); highValues[control] = 1f;
                    var low = h.Apply(side, lowValues, "Low");
                    var high = h.Apply(side, highValues, "High");
                    float lowTarget = ElenaControlAuditHarness.LocalDelta(neutral, low, mcp);
                    float highTarget = ElenaControlAuditHarness.LocalDelta(neutral, high, mcp);
                    float highMotion = ElenaControlAuditHarness.EndpointDelta(neutral, high, endpoint);
                    float lowMotion = ElenaControlAuditHarness.EndpointDelta(neutral, low, endpoint);
                    Vector3 highDirection = high.bones[endpoint].rootLocalPosition - neutral.bones[endpoint].rootLocalPosition;
                    Vector3 lowDirection = low.bones[endpoint].rootLocalPosition - neutral.bones[endpoint].rootLocalPosition;
                    Vector3 palmCentre = Vector3.zero;
                    for (int other = 1; other <= 4; other++)
                        if (other != finger) palmCentre += neutral.bones[h.BoneIndex(FingerSegments[other] + "_03.R_end")].rootLocalPosition;
                    palmCentre /= 3f;
                    Vector3 away = (neutral.bones[endpoint].rootLocalPosition - palmCentre).normalized;
                    float highAway = Vector3.Dot(highDirection, away);
                    float lowAway = Vector3.Dot(lowDirection, away);
                    spreadRows.Add(new object[] { side, control, ElenaControlAuditHarness.ChannelNames[control],
                        h.Profile.bones[mcp].path, lowTarget, highTarget, lowMotion, highMotion, lowAway, highAway });
                    if (lowTarget <= 0.1f || highTarget <= 0.1f || lowMotion <= 0.000001f || highMotion <= 0.000001f)
                        failures.Add(side + " spread has no independent MCP/endpoint response: " + segment);
                    if (highAway <= 0f || lowAway >= 0f)
                        failures.Add(side + " spread direction is not anatomically away/toward the other fingers: " + segment);
                    foreach (int otherJoint in new[] { pip, dip })
                        if (ElenaControlAuditHarness.LocalDelta(neutral, high, otherJoint) > 0.03f ||
                            ElenaControlAuditHarness.LocalDelta(neutral, low, otherJoint) > 0.03f)
                            failures.Add(side + " spread changed a non-MCP local joint: " + segment);
                    AssertOtherFingersQuiet(h, neutral, high, finger, side + " " + segment + " spread", failures);
                }

                int thumbBase = h.BoneIndex("thumb_base");
                int thumbEnd = h.BoneIndex("thumb_03.R_end");
                int indexEnd = h.BoneIndex("index_03.R_end");
                float[] oppositionLowValues = h.Neutral(); oppositionLowValues[3] = 0f;
                float[] oppositionHighValues = h.Neutral(); oppositionHighValues[3] = 1f;
                var oppositionLow = h.Apply(side, oppositionLowValues, "Low");
                var oppositionHigh = h.Apply(side, oppositionHighValues, "High");
                float neutralDistance = Vector3.Distance(neutral.bones[thumbEnd].worldPosition, neutral.bones[indexEnd].worldPosition);
                float lowDistance = Vector3.Distance(oppositionLow.bones[thumbEnd].worldPosition, oppositionLow.bones[indexEnd].worldPosition);
                float highDistance = Vector3.Distance(oppositionHigh.bones[thumbEnd].worldPosition, oppositionHigh.bones[indexEnd].worldPosition);
                float neutralAngle = EndpointSeparationAngle(neutral, thumbBase, thumbEnd, indexEnd);
                float lowAngle = EndpointSeparationAngle(oppositionLow, thumbBase, thumbEnd, indexEnd);
                float highAngle = EndpointSeparationAngle(oppositionHigh, thumbBase, thumbEnd, indexEnd);
                oppositionRows.Add(new object[] { side, 3, neutralDistance, lowDistance, highDistance,
                    neutralAngle, lowAngle, highAngle,
                    ElenaControlAuditHarness.LocalDelta(neutral, oppositionLow, thumbBase),
                    ElenaControlAuditHarness.LocalDelta(neutral, oppositionHigh, thumbBase) });
                if (!(highDistance < neutralDistance - 0.000001f && lowDistance > neutralDistance + 0.000001f &&
                      highAngle < neutralAngle && lowAngle > neutralAngle))
                    failures.Add(side + " opposition did not move the thumb endpoint toward/away from the index endpoint");
                AssertOtherFingersQuiet(h, neutral, oppositionHigh, 0, side + " opposition", failures);
            }
            ElenaControlAuditHarness.WriteCsv("SpreadMeasurements.csv",
                new[] { "side", "control_id", "control_semantic", "mcp_bone_path", "low_mcp_delta_deg", "high_mcp_delta_deg",
                    "low_endpoint_delta_m", "high_endpoint_delta_m", "low_away_dot_m", "high_away_dot_m" }, spreadRows);
            ElenaControlAuditHarness.WriteCsv("OppositionMeasurements.csv",
                new[] { "side", "control_id", "neutral_tip_distance_m", "low_tip_distance_m", "high_tip_distance_m",
                    "neutral_tip_separation_deg", "low_tip_separation_deg", "high_tip_separation_deg",
                    "low_thumb_base_local_delta_deg", "high_thumb_base_local_delta_deg" }, oppositionRows);
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        [Order(3)]
        public void NativeBindingInfluenceScalesFlexSpreadAndOppositionOnRealBones()
        {
            using var h = new ElenaControlAuditHarness();
            var halfProfile = h.CloneProfile();
            SetBindingInfluence(halfProfile, 5, centered: false, influence: 0.5f);
            SetBindingInfluence(halfProfile, 7, centered: true, influence: 0.5f);
            SetBindingInfluence(halfProfile, 3, centered: true, influence: 0.5f);
            h.RebindBoth(halfProfile);
            var halfResponses = new Dictionary<string, float[]>();
            foreach (string side in Sides)
            {
                var neutral = h.Apply(side, h.Neutral(), "Influence half neutral");
                halfResponses[side] = new[]
                {
                    MeasureInfluencedChannel(h, side, neutral, 5, "index_02", "Flex influence half"),
                    MeasureInfluencedChannel(h, side, neutral, 7, "index_01", "Spread influence half"),
                    MeasureInfluencedChannel(h, side, neutral, 3, "thumb_base", "Opposition influence half")
                };
            }

            var fullProfile = h.CloneProfile();
            SetBindingInfluence(fullProfile, 5, centered: false, influence: 1f);
            SetBindingInfluence(fullProfile, 7, centered: true, influence: 1f);
            SetBindingInfluence(fullProfile, 3, centered: true, influence: 1f);
            h.RebindBoth(fullProfile);
            foreach (string side in Sides)
            {
                var neutral = h.Apply(side, h.Neutral(), "Influence full neutral");
                float[] fullResponses =
                {
                    MeasureInfluencedChannel(h, side, neutral, 5, "index_02", "Flex influence full"),
                    MeasureInfluencedChannel(h, side, neutral, 7, "index_01", "Spread influence full"),
                    MeasureInfluencedChannel(h, side, neutral, 3, "thumb_base", "Opposition influence full")
                };

                AssertHalfScale(side + " index PIP flexion", halfResponses[side][0], fullResponses[0]);
                AssertHalfScale(side + " index spread", halfResponses[side][1], fullResponses[1]);
                AssertHalfScale(side + " thumb opposition", halfResponses[side][2], fullResponses[2]);
                TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}: actual local-rotation delta (deg) PIP={1:F4}/{2:F4}, spread={3:F4}/{4:F4}, " +
                    "opposition={5:F4}/{6:F4}; half/full ratios={7:F4}/{8:F4}/{9:F4}",
                    side, halfResponses[side][0], fullResponses[0], halfResponses[side][1], fullResponses[1],
                    halfResponses[side][2], fullResponses[2], halfResponses[side][0] / fullResponses[0],
                    halfResponses[side][1] / fullResponses[1], halfResponses[side][2] / fullResponses[2]));
            }
        }

        static float MeasureInfluencedChannel(ElenaControlAuditHarness h, string side,
            ElenaControlAuditHarness.PoseSnapshot neutral, int control, string bone, string label)
        {
            float[] controls = h.Neutral();
            controls[control] = 1f;
            var posed = h.Apply(side, controls, label);
            return ElenaControlAuditHarness.LocalDelta(neutral, posed, h.BoneIndex(bone));
        }

        static void SetBindingInfluence(ElenaNativeRigProfile profile, int control, bool centered, float influence)
        {
            var binding = profile.bindings.Single(b => b.control == control && b.centered == centered);
            binding.influence = influence;
        }

        static void AssertHalfScale(string channel, float halfResponse, float fullResponse)
        {
            Assert.That(fullResponse, Is.GreaterThan(0.1f), channel + " must move the actual Elena bone");
            Assert.That(halfResponse / fullResponse, Is.EqualTo(0.5f).Within(0.03f),
                channel + " must apply ControlBinding.influence proportionally");
        }

        [Test]
        [Order(4)]
        public void LeftAndRightUseTheDocumentedAnatomicalMirror()
        {
            using var h = new ElenaControlAuditHarness();
            Assert.That(Mathf.Sign(h.Left.transform.lossyScale.x), Is.LessThan(0));
            Assert.That(Mathf.Sign(h.Right.transform.lossyScale.x), Is.GreaterThan(0));
            var rows = new List<IEnumerable<object>>();
            float maxLocal = 0f, maxPosition = 0f, maxDirection = 0f;
            for (int control = 0; control < 20; control++)
            {
                float[] values = h.Neutral(); values[control] = 1f;
                var left = h.Apply("left", values, "High");
                var right = h.Apply("right", values, "High");
                for (int b = 0; b < h.Profile.bones.Length; b++)
                {
                    float localAngle = Quaternion.Angle(left.bones[b].localRotation, right.bones[b].localRotation);
                    Vector3 leftRelative = left.bones[b].worldPosition - h.Left.transform.position;
                    Vector3 rightRelative = right.bones[b].worldPosition - h.Right.transform.position;
                    Vector3 reflectedRight = new Vector3(-rightRelative.x, rightRelative.y, rightRelative.z);
                    float positionError = Vector3.Distance(leftRelative, reflectedRight);
                    float directionError = Mathf.Max(
                        MirroredDirectionError(left.bones[b].worldAxisX, right.bones[b].worldAxisX),
                        MirroredDirectionError(left.bones[b].worldAxisY, right.bones[b].worldAxisY),
                        MirroredDirectionError(left.bones[b].worldAxisZ, right.bones[b].worldAxisZ));
                    maxLocal = Mathf.Max(maxLocal, localAngle);
                    maxPosition = Mathf.Max(maxPosition, positionError);
                    maxDirection = Mathf.Max(maxDirection, directionError);
                    rows.Add(new object[] { control, ElenaControlAuditHarness.ChannelNames[control], h.Profile.bones[b].path,
                        localAngle, positionError, directionError });
                }
            }
            ElenaControlAuditHarness.WriteCsv("MirrorMeasurements.csv",
                new[] { "control_id", "control_semantic", "bone_path", "left_right_local_rotation_difference_deg",
                    "reflected_world_position_error_m", "reflected_world_axis_error_deg" }, rows);
            Assert.That(maxLocal, Is.LessThanOrEqualTo(0.03f), "Native local pose mismatch");
            Assert.That(maxPosition, Is.LessThanOrEqualTo(0.000002f), "Reflected world position mismatch");
            Assert.That(maxDirection, Is.LessThanOrEqualTo(0.05f), "Reflected world bone-axis mismatch");
        }

        [Test]
        [Order(5)]
        public void NegativeControlsDetectDeliberateMappingFaultsAndRejectInvalidInput()
        {
            using var h = new ElenaControlAuditHarness();
            var rows = new List<NegativeRecord>();
            var neutralLeft = h.Apply("left", h.Neutral(), "Neutral");
            var neutralRight = h.Apply("right", h.Neutral(), "Neutral");

            float[] indexPipValues = h.Neutral(); indexPipValues[5] = 1f;
            var indexPip = h.Apply("left", indexPipValues, "Index PIP only");
            float indexPipTarget = ElenaControlAuditHarness.LocalDelta(neutralLeft, indexPip, h.BoneIndex("index_02"));
            float indexPipOther = Mathf.Max(ElenaControlAuditHarness.LocalDelta(neutralLeft, indexPip, h.BoneIndex("index_01")),
                ElenaControlAuditHarness.LocalDelta(neutralLeft, indexPip, h.BoneIndex("index_03")));
            AddNegative(rows, "N1-index-pip-only", indexPipTarget > 0.1f && indexPipOther <= 0.03f,
                "target >0.1 deg; MCP/DIP <=0.03 deg", "target=" + indexPipTarget + "; other=" + indexPipOther);

            float[] middlePipValues = h.Neutral(); middlePipValues[9] = 1f;
            var middlePip = h.Apply("left", middlePipValues, "Middle PIP only");
            float indexCrossTalk = MaxFingerDelta(h, neutralLeft, middlePip, "index");
            AddNegative(rows, "N2-middle-pip-index-quiet", indexCrossTalk <= 0.03f,
                "all index local deltas <=0.03 deg", "max=" + indexCrossTalk);

            float[] oppositionValues = h.Neutral(); oppositionValues[3] = 1f;
            var opposition = h.Apply("left", oppositionValues, "Opposition only");
            float beforeDistance = TipDistance(h, neutralLeft);
            float afterDistance = TipDistance(h, opposition);
            AddNegative(rows, "N3-opposition-tip-relationship", afterDistance < beforeDistance - 0.000001f,
                "thumb-index endpoint distance decreases", "before=" + beforeDistance + "; after=" + afterDistance);

            float[] spreadValues = h.Neutral(); spreadValues[7] = 1f;
            var spread = h.Apply("left", spreadValues, "Index spread only");
            float spreadCrossTalk = Mathf.Max(MaxFingerDelta(h, neutralLeft, spread, "middle"),
                Mathf.Max(MaxFingerDelta(h, neutralLeft, spread, "ring"), MaxFingerDelta(h, neutralLeft, spread, "pinky")));
            AddNegative(rows, "N4-index-spread-other-fingers-quiet", spreadCrossTalk <= 0.03f,
                "middle/ring/little local deltas <=0.03 deg", "max=" + spreadCrossTalk);

            // Healthy signature, then a deliberately corrupted clone of the real profile.
            float[] healthyPipValues = h.Neutral(); healthyPipValues[5] = 1f;
            var healthyRightPip = h.Apply("right", healthyPipValues, "Healthy index PIP");
            Transform[] actualRightBones = (Transform[])h.RightBones.Clone();
            var corrupted = h.CloneProfileWithSwappedPaths("index_02", "middle_02");
            h.RebindRight(corrupted);
            h.Apply("right", h.Neutral(), "Corrupted neutral");
            h.Right.SetControls(healthyPipValues);
            float signatureDistance = 0f;
            float corruptedIndex = 0f, corruptedMiddle = 0f;
            for (int b = 0; b < actualRightBones.Length; b++)
            {
                float angle = Quaternion.Angle(healthyRightPip.bones[b].localRotation, actualRightBones[b].localRotation);
                signatureDistance += angle;
                if (ElenaNativeRigProfile.MatchesBone(h.Profile.bones[b].name, "index_02")) corruptedIndex = angle;
                if (ElenaNativeRigProfile.MatchesBone(h.Profile.bones[b].name, "middle_02")) corruptedMiddle = angle;
            }
            AddNegative(rows, "N5-swapped-index-middle-pip-detected",
                signatureDistance > 1f && corruptedIndex > 0.1f && corruptedMiddle > 0.1f,
                "healthy/corrupt matrix distance >1 deg and both affected rows differ",
                "signature=" + signatureDistance + "; index=" + corruptedIndex + "; middle=" + corruptedMiddle);

            // Restore the real profile before the remaining production-input checks.
            h.RebindRight(h.Profile);
            float[] fixedValues = h.Neutral(); fixedValues[5] = 0.75f;
            var fixedBefore = h.Apply("left", fixedValues, "PIP fixed");
            fixedValues[4] = 1f; fixedValues[6] = 1f; fixedValues[9] = 1f;
            var fixedAfter = h.Apply("left", fixedValues, "Other channels changed");
            float fixedDelta = ElenaControlAuditHarness.LocalDelta(fixedBefore, fixedAfter, h.BoneIndex("index_02"));
            fixedValues[5] = 0f;
            var released = h.Apply("left", fixedValues, "PIP released");
            float releasedDelta = ElenaControlAuditHarness.LocalDelta(fixedAfter, released, h.BoneIndex("index_02"));
            AddNegative(rows, "N6-fixed-channel-stops-local-response", fixedDelta <= 0.03f && releasedDelta > 0.1f,
                "fixed PIP <=0.03 deg while others move; release >0.1 deg",
                "fixed=" + fixedDelta + "; released=" + releasedDelta);

            float[] leftOnly = h.Neutral(); leftOnly[4] = 1f;
            var leftMoved = h.Apply("left", leftOnly, "Left only");
            var rightHeld = h.Apply("right", h.Neutral(), "Right neutral");
            float rightCross = MaxAllLocal(neutralRight, rightHeld);
            var leftHeld = h.Apply("left", leftOnly, "Left held");
            float[] rightOnly = h.Neutral(); rightOnly[9] = 1f;
            h.Apply("right", rightOnly, "Right only");
            var leftAfterRight = h.Capture("left", leftOnly, "Left after right");
            float leftCross = MaxAllLocal(leftHeld, leftAfterRight);
            AddNegative(rows, "N7-bilateral-isolation", rightCross <= 0.03f && leftCross <= 0.03f,
                "opposite-hand local deltas <=0.03 deg", "right=" + rightCross + "; left=" + leftCross);
            Assert.That(leftMoved, Is.Not.Null);

            float[] trusted = h.Neutral(); trusted[5] = 0.4f;
            var beforeInvalid = h.Apply("left", trusted, "Trusted");
            var invalidCases = new List<float[]>
            {
                (float[])trusted.Clone(), (float[])trusted.Clone(),
                (float[])trusted.Clone(), (float[])trusted.Clone()
            };
            invalidCases[0][5] = float.NaN;
            invalidCases[1][5] = float.PositiveInfinity;
            invalidCases[2][5] = -0.01f;
            invalidCases[3][5] = 1.01f;
            bool invalidRejected = true;
            string invalidEvidence = "";
            for (int i = 0; i < invalidCases.Count; i++)
            {
                LogAssert.Expect(LogType.Warning, new Regex("SetControls rejected"));
                h.Left.SetControls(invalidCases[i]);
                var after = h.Capture("left", trusted, "Invalid rejected");
                float drift = MaxAllLocal(beforeInvalid, after);
                bool controlsPreserved = h.Left.LastControls.SequenceEqual(trusted);
                invalidRejected &= drift <= 0.03f && controlsPreserved;
                invalidEvidence += "case" + i + ":drift=" + drift + ",preserved=" + controlsPreserved + ";";
            }
            LogAssert.Expect(LogType.Warning, new Regex("SetControls expects 20 values"));
            h.Left.SetControls(new float[19]);
            var wrongLength = h.Capture("left", trusted, "Wrong length rejected");
            invalidRejected &= MaxAllLocal(beforeInvalid, wrongLength) <= 0.03f && h.Left.LastControls.SequenceEqual(trusted);
            AddNegative(rows, "N8-invalid-input-rejected", invalidRejected,
                "NaN/Infinity/out-of-range/wrong-length preserve last trusted controls and bones", invalidEvidence);

            ElenaControlAuditHarness.WriteCsv("NegativeControls.csv",
                new[] { "negative_control_id", "passed", "acceptance_rule", "actual_transform_evidence" },
                rows.Select(r => new object[] { r.id, r.passed, r.rule, r.evidence }));
            Assert.That(rows.Where(r => !r.passed).Select(r => r.id), Is.Empty,
                "Negative controls must be able to detect faults, not merely record normal data.");
        }

        [Test]
        [Order(6)]
        public void ActualAssetRunsAreDeterministic()
        {
            using var first = new ElenaControlAuditHarness();
            using var second = new ElenaControlAuditHarness();
            var rows = new List<IEnumerable<object>>();
            float maxLocal = 0f, maxWorld = 0f, maxPosition = 0f;
            foreach (string side in Sides)
                for (int control = 0; control < 20; control++)
                {
                    float[] values = first.Neutral(); values[control] = control % 4 == 3 ? 0f : 0.73f;
                    var a = first.Apply(side, values, "run-A");
                    var b = second.Apply(side, values, "run-B");
                    float local = 0f, world = 0f, position = 0f;
                    for (int bone = 0; bone < first.Profile.bones.Length; bone++)
                    {
                        local = Mathf.Max(local, ElenaControlAuditHarness.LocalDelta(a, b, bone));
                        world = Mathf.Max(world, ElenaControlAuditHarness.WorldDelta(a, b, bone));
                        position = Mathf.Max(position, ElenaControlAuditHarness.EndpointDelta(a, b, bone));
                    }
                    maxLocal = Mathf.Max(maxLocal, local);
                    maxWorld = Mathf.Max(maxWorld, world);
                    maxPosition = Mathf.Max(maxPosition, position);
                    rows.Add(new object[] { side, control, ElenaControlAuditHarness.ChannelNames[control], local, world, position });
                    var repeated = first.Apply(side, values, "run-A-repeat");
                    for (int bone = 0; bone < first.Profile.bones.Length; bone++)
                        Assert.That(ElenaControlAuditHarness.LocalDelta(a, repeated, bone), Is.LessThanOrEqualTo(0.001f));
                }
            ElenaControlAuditHarness.WriteCsv("Determinism.csv",
                new[] { "side", "control_id", "control_semantic", "max_local_difference_deg",
                    "max_world_difference_deg", "max_world_position_difference_m" }, rows);
            Assert.That(maxLocal, Is.LessThanOrEqualTo(0.001f));
            Assert.That(maxWorld, Is.LessThanOrEqualTo(0.001f));
            Assert.That(maxPosition, Is.LessThanOrEqualTo(0.0000001f));
        }

        static void WriteMatrix(ElenaControlAuditHarness h, string filename, string[] sides, float[,,] values)
        {
            var headers = new List<string> { "side", "control_id", "control_semantic" };
            headers.AddRange(h.Profile.bones.Select(b => b.path));
            var rows = new List<IEnumerable<object>>();
            foreach (string side in sides)
            {
                int s = Array.IndexOf(Sides, side);
                for (int c = 0; c < 20; c++)
                {
                    var row = new List<object> { side, c, ElenaControlAuditHarness.ChannelNames[c] };
                    for (int b = 0; b < h.Profile.bones.Length; b++) row.Add(values[s, c, b]);
                    rows.Add(row);
                }
            }
            ElenaControlAuditHarness.WriteCsv(filename, headers, rows);
        }

        static void WriteBilateralComparison(ElenaControlAuditHarness h, float[,,] local, float[,,] world)
        {
            var rows = new List<IEnumerable<object>>();
            for (int c = 0; c < 20; c++)
                for (int b = 0; b < h.Profile.bones.Length; b++)
                    rows.Add(new object[] { c, ElenaControlAuditHarness.ChannelNames[c], h.Profile.bones[b].path,
                        local[0, c, b], local[1, c, b], Mathf.Abs(local[0, c, b] - local[1, c, b]),
                        world[0, c, b], world[1, c, b], Mathf.Abs(world[0, c, b] - world[1, c, b]) });
            ElenaControlAuditHarness.WriteCsv("BilateralInfluenceComparison.csv",
                new[] { "control_id", "control_semantic", "bone_path", "left_local_deg", "right_local_deg",
                    "absolute_local_difference_deg", "left_world_deg", "right_world_deg", "absolute_world_difference_deg" }, rows);
        }

        static float EndpointSeparationAngle(ElenaControlAuditHarness.PoseSnapshot pose, int thumbBase, int thumbEnd, int indexEnd)
        {
            Vector3 pivot = pose.bones[thumbBase].worldPosition;
            Vector3 thumb = pose.bones[thumbEnd].worldPosition - pivot;
            Vector3 index = pose.bones[indexEnd].worldPosition - pivot;
            return Vector3.Angle(thumb, index);
        }

        static float MirroredDirectionError(Vector3 leftWorldDirection, Vector3 rightWorldDirection)
        {
            // Anatomical mirror contract: the left bone's full rendered world direction
            // (including the negative-scale parity of the mirrored rig) must equal the
            // right bone's world direction reflected across the YZ plane.
            return Vector3.Angle(leftWorldDirection,
                new Vector3(-rightWorldDirection.x, rightWorldDirection.y, rightWorldDirection.z));
        }

        static float MaxFingerDelta(ElenaControlAuditHarness h, ElenaControlAuditHarness.PoseSnapshot before,
            ElenaControlAuditHarness.PoseSnapshot after, string segment)
        {
            float result = 0f;
            for (int b = 0; b < h.Profile.bones.Length; b++)
                if (h.Profile.bones[b].name.StartsWith(segment, StringComparison.OrdinalIgnoreCase))
                    result = Mathf.Max(result, ElenaControlAuditHarness.LocalDelta(before, after, b));
            return result;
        }

        static float MaxAllLocal(ElenaControlAuditHarness.PoseSnapshot before, ElenaControlAuditHarness.PoseSnapshot after)
        {
            float result = 0f;
            for (int b = 0; b < before.bones.Length; b++)
                result = Mathf.Max(result, ElenaControlAuditHarness.LocalDelta(before, after, b));
            return result;
        }

        static float TipDistance(ElenaControlAuditHarness h, ElenaControlAuditHarness.PoseSnapshot pose) =>
            Vector3.Distance(pose.bones[h.BoneIndex("thumb_03.R_end")].worldPosition,
                pose.bones[h.BoneIndex("index_03.R_end")].worldPosition);

        static void AssertOtherFingersQuiet(ElenaControlAuditHarness h, ElenaControlAuditHarness.PoseSnapshot before,
            ElenaControlAuditHarness.PoseSnapshot after, int targetFinger, string context, List<string> failures)
        {
            for (int b = 0; b < h.Profile.bones.Length; b++)
            {
                int finger = ElenaControlAuditHarness.FingerOfBone(h.Profile.bones[b].name);
                if (finger < 0 || finger == targetFinger) continue;
                float delta = ElenaControlAuditHarness.LocalDelta(before, after, b);
                if (delta > 0.03f) failures.Add(context + " moved " + h.Profile.bones[b].name + " by " + delta + " deg");
            }
        }

        static void AddNegative(List<NegativeRecord> rows, string id, bool passed, string rule, string evidence) =>
            rows.Add(new NegativeRecord { id = id, passed = passed, rule = rule, evidence = evidence });

        [Serializable]
        sealed class CoverageDocument
        {
            public string baselineCommit;
            public string assetLeft;
            public string assetRight;
            public int boneCountPerHand;
            public float zeroToleranceDegrees;
            public float activeThresholdDegrees;
            public string matrixRule;
            public CoverageRecord[] records;
        }

        [Serializable]
        sealed class CoverageRecord
        {
            public string side;
            public int control;
            public string semantic;
            public float neutralValue;
            public int runsIncludingNeutral;
            public int directBindingCount;
            public int directBindingsWithLocalReadback;
            public int respondingLocalBoneCount;
            public float maxLocalDegrees;
            public float maxWorldDegrees;
            public float nonTargetFingerMaxLocalDegrees;
            public string unlistedLocalCouplings;
            public bool active;
        }

        sealed class NegativeRecord
        {
            public string id;
            public bool passed;
            public string rule;
            public string evidence;
        }
    }
}
