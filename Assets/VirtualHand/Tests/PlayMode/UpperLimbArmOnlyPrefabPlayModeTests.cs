using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Checks the Game04 arm-only visual fixture and its existing bone writer.</summary>
    public sealed class UpperLimbArmOnlyPrefabPlayModeTests
    {
        const string SourcePrefabPath = "Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab";
        const string ArmOnlyPrefabPath = "Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbArmOnlyShoulderCut.prefab";
        const string ArmMeshName = "Human_Body_UpperLimbArmOnlyShoulderCut";
        const float PositionToleranceM = 0.0005f;
        const float RotationToleranceDeg = 0.05f;
        const float MinimumAverageArmWeight = 0.12f;
        const float MaximumArmSurfaceDistanceToUpperArmRatio = 0.52f;
        const float MaximumProximalOverlapRatio = 0.25f;
        const float MaximumShoulderCapRadiusRatio = 0.72f;

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_RendersBareArmsAndHandsWithoutSleevesOrBodyParts()
        {
            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            Assert.IsNotNull(sourcePrefab);
            Assert.IsNotNull(armPrefab, "Build the arm-only Game04 review prefab before running this test.");

            GameObject source = Object.Instantiate(sourcePrefab);
            GameObject armOnly = Object.Instantiate(armPrefab);
            try
            {
                SkinnedMeshRenderer sourceBody = FindBodyRenderer(source);
                SkinnedMeshRenderer armBody = FindBodyRenderer(armOnly);
                Assert.IsNotNull(sourceBody);
                Assert.IsNotNull(armBody);
                Assert.AreEqual(ArmMeshName, armBody.sharedMesh.name);
                Assert.IsTrue(armBody.enabled && armBody.gameObject.activeInHierarchy);

                Renderer[] renderers = armOnly.GetComponentsInChildren<Renderer>(true);
                int enabledCount = 0;
                int enabledHandRendererCount = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (!renderer.enabled) continue;
                    enabledCount++;
                    bool isArmSkin = renderer == armBody;
                    bool isHand = IsUnderElenaHand(renderer.transform);
                    Assert.IsTrue(isArmSkin || isHand,
                        "Only the bare shoulder-to-wrist skin and the Elena hands may render: " + renderer.name);
                    if (isHand) enabledHandRendererCount++;
                    Material[] materials = renderer.sharedMaterials;
                    for (int material = 0; material < materials.Length; material++)
                    {
                        string name = materials[material] ? materials[material].name.ToLowerInvariant() : string.Empty;
                        Assert.IsFalse(name.Contains("sweater") || name.Contains("sleeve") ||
                            name.Contains("shirt") || name.Contains("jacket"),
                            "The arm-only fixture must not use sleeve or clothing materials.");
                    }
                }
                Assert.That(enabledCount, Is.GreaterThanOrEqualTo(3),
                    "Both bare arms and both hands must be represented by renderers.");
                Assert.That(enabledHandRendererCount, Is.GreaterThanOrEqualTo(2));

                Animator[] animators = armOnly.GetComponentsInChildren<Animator>(true);
                for (int i = 0; i < animators.Length; i++) Assert.IsFalse(animators[i].enabled);
                AssertDisabledByTypeName(armOnly, "WalkCycleDriver");
                AssertDisabledByTypeName(armOnly, "LowerBodyPoseController");
                AssertDisabledByTypeName(armOnly, "FullBodyAppearanceController");
                AssertDisabledByTypeName(armOnly, "FirstPersonVisibility");
                AssertDisabledByTypeName(armOnly, "BilateralUpperLimbController");

                FullBodyPoseController[] writers = armOnly.GetComponentsInChildren<FullBodyPoseController>(true);
                Assert.AreEqual(1, writers.Length, "Keep exactly the existing Game04 bone writer.");
                Assert.IsTrue(writers[0].enabled);

                Mesh sourceMesh = sourceBody.sharedMesh;
                Mesh armMesh = armBody.sharedMesh;
                Assert.AreEqual(sourceMesh.vertexCount, armMesh.vertexCount);
                Assert.IsTrue(VerticesMatch(sourceMesh.vertices, armMesh.vertices));
                Assert.IsTrue(SkinWeightsMatch(sourceMesh.boneWeights, armMesh.boneWeights));
                Assert.IsTrue(BindPosesMatch(sourceMesh.bindposes, armMesh.bindposes));
                Assert.IsTrue(BoneNamesMatch(sourceBody.bones, armBody.bones));
                Assert.That(TriangleCount(armMesh), Is.GreaterThan(0));
                Assert.That(TriangleCount(armMesh), Is.LessThan(TriangleCount(sourceMesh)));
                Assert.AreEqual(0, CountInvalidArmTriangles(armBody));

                Debug.LogFormat("Game04 arm-only fixture: source triangles={0}, visible bare-arm skin triangles={1}, " +
                    "enabled renderers={2}, Elena hand renderers={3}; no clothing or body-part renderers enabled.",
                    TriangleCount(sourceMesh), TriangleCount(armMesh), enabledCount, enabledHandRendererCount);
            }
            finally
            {
                Object.Destroy(source);
                Object.Destroy(armOnly);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_AppliesBothTenChannelArmPosesThroughGame04Writer()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            Assert.IsNotNull(prefab, "The arm-only Game04 review prefab is required.");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry leftGeometry));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry rightGeometry));
                Assert.IsTrue(leftGeometry.supportsClavicleArticulation);
                Assert.IsTrue(rightGeometry.supportsClavicleArticulation);

                Transform bodyAnchor = body.bodySpace ? body.bodySpace : body.transform;
                Vector3 anchorPosition = bodyAnchor.position;
                Quaternion anchorRotation = bodyAnchor.rotation;
                ArmSnapshot leftBefore = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist, bodyAnchor);
                ArmSnapshot rightBefore = Capture(body.rightUpperArm.parent, body.rightUpperArm,
                    body.rightElbow, body.rightWrist, bodyAnchor);
                UpperLimbJointAngles leftInput = CreateInput(1f, 6f, 2f, 16f, 9f, 6f, 24f, 12f, 8f, 5f);
                Assert.IsTrue(body.TryApplyUpperLimbJointAngles(SeatedHandSide.Left, leftInput,
                    UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose leftPose, out bool leftClamped));
                Assert.IsFalse(leftClamped);
                Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Left, out UpperLimbJointAngles leftAccepted));
                float leftAngleResidual = MaxJointAngleResidual(leftInput, leftAccepted);
                float leftRotationResidual = AssertPoseRotationReadback(bodyAnchor,
                    body.leftUpperArm.parent, body.leftUpperArm, body.leftElbow, body.leftWrist, leftPose, "left");
                ArmSnapshot leftAfterLeft = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist, bodyAnchor);
                ArmSnapshot rightAfterLeft = Capture(body.rightUpperArm.parent, body.rightUpperArm,
                    body.rightElbow, body.rightWrist, bodyAnchor);
                float leftShoulderShift = Vector3.Distance(leftBefore.upperPosition, leftAfterLeft.upperPosition);
                float rightDriftAfterLeft = Quaternion.Angle(rightBefore.clavicleRotation,
                    rightAfterLeft.clavicleRotation);

                Assert.That(leftShoulderShift, Is.GreaterThan(0.001f));
                Assert.That(rightDriftAfterLeft, Is.LessThanOrEqualTo(RotationToleranceDeg));
                AssertSnapshotLengths(leftAfterLeft, leftGeometry);

                UpperLimbJointAngles rightInput = CreateInput(-1f, 5f, -2f, 13f, -8f, -5f, 21f, -10f, -7f, -4f);
                Assert.IsTrue(body.TryApplyUpperLimbJointAngles(SeatedHandSide.Right, rightInput,
                    UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose rightPose, out bool rightClamped));
                Assert.IsFalse(rightClamped);
                Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Right, out UpperLimbJointAngles rightAccepted));
                float rightAngleResidual = MaxJointAngleResidual(rightInput, rightAccepted);
                float rightRotationResidual = AssertPoseRotationReadback(bodyAnchor,
                    body.rightUpperArm.parent, body.rightUpperArm, body.rightElbow, body.rightWrist, rightPose, "right");
                ArmSnapshot rightAfterRight = Capture(body.rightUpperArm.parent, body.rightUpperArm,
                    body.rightElbow, body.rightWrist, bodyAnchor);
                ArmSnapshot leftAfterRight = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist, bodyAnchor);
                float rightShoulderShift = Vector3.Distance(rightAfterLeft.upperPosition, rightAfterRight.upperPosition);
                float leftDriftAfterRight = Quaternion.Angle(leftAfterLeft.clavicleRotation,
                    leftAfterRight.clavicleRotation);

                Assert.That(rightShoulderShift, Is.GreaterThan(0.001f));
                Assert.That(leftDriftAfterRight, Is.LessThanOrEqualTo(RotationToleranceDeg));
                AssertSnapshotLengths(rightAfterRight, rightGeometry);
                Assert.That(Vector3.Distance(anchorPosition, bodyAnchor.position), Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Quaternion.Angle(anchorRotation, bodyAnchor.rotation), Is.LessThanOrEqualTo(RotationToleranceDeg));

                WriteRuntimeEvidence(leftAngleResidual, rightAngleResidual,
                    leftRotationResidual, rightRotationResidual,
                    leftShoulderShift, rightShoulderShift,
                    leftAfterLeft, rightAfterRight, leftGeometry, rightGeometry);
                Debug.LogFormat("Game04 arm-only runtime: max joint-angle residual={0:F6} deg, " +
                    "max FK bone-rotation residual={1:F6} deg, max segment-length residual={2:F9} m, " +
                    "body anchor drift={3:F9} m.", Mathf.Max(leftAngleResidual, rightAngleResidual),
                    Mathf.Max(leftRotationResidual, rightRotationResidual),
                    Mathf.Max(MaxLengthResidual(leftAfterLeft, leftGeometry), MaxLengthResidual(rightAfterRight, rightGeometry)),
                    Vector3.Distance(anchorPosition, bodyAnchor.position));
            }
            finally
            {
                Object.Destroy(instance);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_ReadsBackEachOfTenJointChannelsIndependentlyOnBothSides()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            Assert.IsNotNull(prefab, "The arm-only Game04 review prefab is required.");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body);
                Transform bodyAnchor = body.bodySpace ? body.bodySpace : body.transform;
                Vector3 anchorPosition = bodyAnchor.position;
                Quaternion anchorRotation = bodyAnchor.rotation;
                JointChannelCase[] channels =
                {
                    new JointChannelCase(0, "shoulder_flexion", -15f, 15f),
                    new JointChannelCase(1, "shoulder_abduction", -15f, 15f),
                    new JointChannelCase(2, "shoulder_rotation", -15f, 15f),
                    new JointChannelCase(3, "elbow_flexion", 35f, 85f),
                    new JointChannelCase(4, "forearm_pronation", -30f, 30f),
                    new JointChannelCase(5, "wrist_flexion", -20f, 20f),
                    new JointChannelCase(6, "wrist_deviation", -12f, 12f),
                    new JointChannelCase(7, "clavicle_protraction", -8f, 8f),
                    new JointChannelCase(8, "clavicle_elevation", -5f, 8f),
                    new JointChannelCase(9, "clavicle_axial_rotation", -6f, 8f)
                };
                List<string> samples = new List<string>(channels.Length * 4);
                float maxJointAngleResidual = 0f;
                float maxFkRotationResidual = 0f;
                float maxSegmentLengthResidual = 0f;
                float maxOppositeArmRotationDrift = 0f;
                float maxOppositeArmPositionDrift = 0f;
                float maxAnchorDrift = 0f;
                float minAxisDirectionDot = 1f;

                for (int sideIndex = 0; sideIndex < 2; sideIndex++)
                {
                    SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
                    SeatedHandSide oppositeSide = sideIndex == 0 ? SeatedHandSide.Right : SeatedHandSide.Left;
                    Transform clavicle = sideIndex == 0 ? body.leftUpperArm.parent : body.rightUpperArm.parent;
                    Transform upper = sideIndex == 0 ? body.leftUpperArm : body.rightUpperArm;
                    Transform elbow = sideIndex == 0 ? body.leftElbow : body.rightElbow;
                    Transform wrist = sideIndex == 0 ? body.leftWrist : body.rightWrist;
                    Transform oppositeClavicle = sideIndex == 0 ? body.rightUpperArm.parent : body.leftUpperArm.parent;
                    Transform oppositeUpper = sideIndex == 0 ? body.rightUpperArm : body.leftUpperArm;
                    Transform oppositeElbow = sideIndex == 0 ? body.rightElbow : body.leftElbow;
                    Transform oppositeWrist = sideIndex == 0 ? body.rightWrist : body.leftWrist;
                    Assert.IsTrue(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));

                    for (int channelIndex = 0; channelIndex < channels.Length; channelIndex++)
                    {
                        JointChannelCase channel = channels[channelIndex];
                        for (int signIndex = 0; signIndex < 2; signIndex++)
                        {
                            UpperLimbJointAngles neutral = UpperLimbJointAngles.Neutral;
                            Assert.IsTrue(body.TryApplyUpperLimbJointAngles(side, neutral,
                                UpperLimbRomProfile.LabDefault, out _, out bool neutralClamped));
                            Assert.IsFalse(neutralClamped);
                            Assert.IsTrue(body.TryApplyUpperLimbJointAngles(oppositeSide, neutral,
                                UpperLimbRomProfile.LabDefault, out _, out neutralClamped));
                            Assert.IsFalse(neutralClamped);
                            ArmSnapshot before = Capture(clavicle, upper, elbow, wrist, bodyAnchor);
                            ArmSnapshot oppositeBefore = Capture(oppositeClavicle, oppositeUpper,
                                oppositeElbow, oppositeWrist, bodyAnchor);

                            float requestedValue = signIndex == 0 ? channel.firstDeg : channel.secondDeg;
                            UpperLimbJointAngles requested = neutral.With(channel.index, requestedValue);
                            Assert.IsTrue(body.TryApplyUpperLimbJointAngles(side, requested,
                                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose pose,
                                out bool wasClamped), side + " " + channel.name);
                            Assert.IsFalse(wasClamped, side + " " + channel.name + " unexpectedly hit the engineering ROM envelope.");
                            Assert.IsTrue(body.TryGetUpperLimbJointAngles(side, out UpperLimbJointAngles accepted));
                            float angleResidual = MaxJointAngleResidual(requested, accepted);
                            for (int inputIndex = 0; inputIndex < 10; inputIndex++)
                                if (inputIndex != channel.index)
                                    Assert.That(accepted.Get(inputIndex), Is.EqualTo(0f).Within(0.001f),
                                        side + " " + channel.name + " must not alter another input channel.");

                            float rotationResidual = AssertPoseRotationReadback(bodyAnchor,
                                clavicle, upper, elbow, wrist, pose, side + " " + channel.name);
                            ArmSnapshot after = Capture(clavicle, upper, elbow, wrist, bodyAnchor);
                            ArmSnapshot oppositeAfter = Capture(oppositeClavicle, oppositeUpper,
                                oppositeElbow, oppositeWrist, bodyAnchor);
                            AssertSnapshotLengths(after, geometry);
                            float lengthResidual = MaxLengthResidual(after, geometry);
                            float oppositeDrift = MaxSnapshotRotationDelta(oppositeBefore, oppositeAfter);
                            float oppositePositionDrift = MaxSnapshotPositionDelta(oppositeBefore, oppositeAfter);
                            Assert.That(oppositeDrift, Is.LessThanOrEqualTo(RotationToleranceDeg),
                                side + " " + channel.name + " must not rotate the opposite arm.");
                            Assert.That(oppositePositionDrift, Is.LessThanOrEqualTo(PositionToleranceM),
                                side + " " + channel.name + " must not translate the opposite arm.");

                            float channelMotion = AssertExpectedChannelMotion(channel.index, before, after,
                                side + " " + channel.name);
                            float axisDirectionDot = AssertChannelAxisDirection(channel.index,
                                requestedValue, side, geometry, before, after, side + " " + channel.name);
                            float isolatedDrift = AssertExpectedChannelIsolation(channel.index, before, after,
                                side + " " + channel.name);
                            float anchorDrift = Vector3.Distance(anchorPosition, bodyAnchor.position);
                            Assert.That(anchorDrift, Is.LessThanOrEqualTo(PositionToleranceM));
                            Assert.That(Quaternion.Angle(anchorRotation, bodyAnchor.rotation),
                                Is.LessThanOrEqualTo(RotationToleranceDeg));

                            maxJointAngleResidual = Mathf.Max(maxJointAngleResidual, angleResidual);
                            maxFkRotationResidual = Mathf.Max(maxFkRotationResidual, rotationResidual);
                            maxSegmentLengthResidual = Mathf.Max(maxSegmentLengthResidual, lengthResidual);
                            maxOppositeArmRotationDrift = Mathf.Max(maxOppositeArmRotationDrift, oppositeDrift);
                            maxOppositeArmPositionDrift = Mathf.Max(maxOppositeArmPositionDrift, oppositePositionDrift);
                            maxAnchorDrift = Mathf.Max(maxAnchorDrift, anchorDrift);
                            minAxisDirectionDot = Mathf.Min(minAxisDirectionDot, axisDirectionDot);
                            samples.Add("    {\"side\": \"" + side.ToString().ToLowerInvariant() +
                                "\", \"channel\": \"" + channel.name + "\", \"requestedDeg\": " + Number(requestedValue) +
                                ", \"jointAngleResidualDeg\": " + Number(angleResidual) +
                                ", \"fkBoneRotationResidualDeg\": " + Number(rotationResidual) +
                                ", \"targetSegmentMotionDeg\": " + Number(channelMotion) +
                                ", \"axisDirectionDot\": " + Number(axisDirectionDot) +
                                ", \"unrelatedSegmentDriftDeg\": " + Number(isolatedDrift) +
                                ", \"oppositeArmRotationDriftDeg\": " + Number(oppositeDrift) +
                                ", \"oppositeArmPositionDriftM\": " + Number(oppositePositionDrift) +
                                ", \"segmentLengthResidualM\": " + Number(lengthResidual) +
                                ", \"bodyAnchorDriftM\": " + Number(anchorDrift) + " }");
                            yield return null;
                        }
                    }
                }

                WriteIndependentChannelEvidence(samples, maxJointAngleResidual, maxFkRotationResidual,
                    maxSegmentLengthResidual, maxOppositeArmRotationDrift,
                    maxOppositeArmPositionDrift, maxAnchorDrift, minAxisDirectionDot);
                Debug.LogFormat("Game04 independent arm channels: samples={0}, max angle residual={1:F6} deg, " +
                    "max FK rotation residual={2:F6} deg, min axis-direction dot={3:F6}, " +
                    "max segment residual={4:F9} m, max opposite-arm drift={5:F6} deg / {6:F9} m, " +
                    "body-anchor drift={7:F9} m.", samples.Count, maxJointAngleResidual,
                    maxFkRotationResidual, minAxisDirectionDot, maxSegmentLengthResidual,
                    maxOppositeArmRotationDrift, maxOppositeArmPositionDrift, maxAnchorDrift);
            }
            finally
            {
                Object.Destroy(instance);
            }
            yield return null;
        }

        static SkinnedMeshRenderer FindBodyRenderer(GameObject root)
        {
            Transform body = root.transform.Find("BodyRoot/Visuals/Body");
            return body ? body.GetComponent<SkinnedMeshRenderer>() : null;
        }

        static UpperLimbJointAngles CreateInput(float protraction, float elevation, float axial,
            float flexion, float abduction, float rotation, float elbow, float pronation,
            float wristFlexion, float deviation)
        {
            return new UpperLimbJointAngles
            {
                clavicleProtractionDeg = protraction,
                clavicleElevationDeg = elevation,
                clavicleAxialRotationDeg = axial,
                shoulderFlexionDeg = flexion,
                shoulderAbductionDeg = abduction,
                shoulderRotationDeg = rotation,
                elbowFlexionDeg = elbow,
                forearmPronationDeg = pronation,
                wristFlexionDeg = wristFlexion,
                wristDeviationDeg = deviation
            };
        }

        static ArmSnapshot Capture(Transform clavicle, Transform upper, Transform elbow, Transform wrist, Transform bodyAnchor)
        {
            Vector3 upperBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, upper.position);
            Vector3 elbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, elbow.position);
            Vector3 wristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, wrist.position);
            return new ArmSnapshot
            {
                clavicleRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, clavicle.rotation),
                upperRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, upper.rotation),
                forearmRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, elbow.rotation),
                wristRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, wrist.rotation),
                upperPosition = upperBody,
                elbowPosition = elbowBody,
                wristPosition = wristBody,
                upperLengthM = Vector3.Distance(upperBody, elbowBody),
                forearmLengthM = Vector3.Distance(elbowBody, wristBody)
            };
        }

        static float AssertExpectedChannelMotion(int channelIndex, ArmSnapshot before,
            ArmSnapshot after, string label)
        {
            float motion;
            if (channelIndex <= 2) motion = Quaternion.Angle(before.upperRotation, after.upperRotation);
            else if (channelIndex <= 4) motion = Quaternion.Angle(before.forearmRotation, after.forearmRotation);
            else if (channelIndex <= 6) motion = Quaternion.Angle(before.wristRotation, after.wristRotation);
            else motion = Quaternion.Angle(before.clavicleRotation, after.clavicleRotation);
            Assert.That(motion, Is.GreaterThan(1f), label + " must visibly move its mapped anatomical bone.");
            return motion;
        }

        static float AssertExpectedChannelIsolation(int channelIndex, ArmSnapshot before,
            ArmSnapshot after, string label)
        {
            float drift = 0f;
            if (channelIndex <= 2)
                drift = Quaternion.Angle(before.clavicleRotation, after.clavicleRotation);
            else if (channelIndex <= 4)
            {
                drift = Mathf.Max(Quaternion.Angle(before.upperRotation, after.upperRotation),
                    Quaternion.Angle(before.clavicleRotation, after.clavicleRotation));
                if (channelIndex == 4)
                {
                    Assert.That(Vector3.Distance(before.elbowPosition, after.elbowPosition),
                        Is.LessThanOrEqualTo(PositionToleranceM), label + " must keep the elbow point fixed.");
                    Assert.That(Vector3.Distance(before.wristPosition, after.wristPosition),
                        Is.LessThanOrEqualTo(PositionToleranceM), label + " must keep the wrist point fixed.");
                }
            }
            else if (channelIndex <= 6)
            {
                drift = Mathf.Max(Quaternion.Angle(before.forearmRotation, after.forearmRotation),
                    Quaternion.Angle(before.upperRotation, after.upperRotation));
                Assert.That(Vector3.Distance(before.elbowPosition, after.elbowPosition),
                    Is.LessThanOrEqualTo(PositionToleranceM), label + " must keep the elbow point fixed.");
                Assert.That(Vector3.Distance(before.wristPosition, after.wristPosition),
                    Is.LessThanOrEqualTo(PositionToleranceM), label + " must keep the wrist point fixed.");
            }
            else
            {
                Assert.That(Vector3.Distance(before.upperPosition, after.upperPosition), Is.GreaterThan(0.0001f),
                    label + " must move the shoulder point through clavicle articulation.");
            }
            Assert.That(drift, Is.LessThanOrEqualTo(RotationToleranceDeg),
                label + " leaked into an unrelated proximal segment.");
            return drift;
        }

        static float AssertChannelAxisDirection(int channelIndex, float requestedValue,
            SeatedHandSide side, UpperLimbArmGeometry geometry,
            ArmSnapshot before, ArmSnapshot after, string label)
        {
            Quaternion beforeRotation;
            Quaternion afterRotation;
            Vector3 expectedAxis;
            float sign = Mathf.Sign(requestedValue);
            switch (channelIndex)
            {
                case 0:
                    beforeRotation = before.upperRotation;
                    afterRotation = after.upperRotation;
                    expectedAxis = geometry.shoulderFlexionAxisBody;
                    break;
                case 1:
                    beforeRotation = before.upperRotation;
                    afterRotation = after.upperRotation;
                    expectedAxis = geometry.shoulderAbductionAxisBody;
                    break;
                case 2:
                    beforeRotation = before.upperRotation;
                    afterRotation = after.upperRotation;
                    expectedAxis = geometry.shoulderRotationAxisBody;
                    sign *= side == SeatedHandSide.Right ? 1f : -1f;
                    break;
                case 3:
                    beforeRotation = before.forearmRotation;
                    afterRotation = after.forearmRotation;
                    expectedAxis = geometry.elbowFlexionAxisBody;
                    break;
                case 4:
                    beforeRotation = before.forearmRotation;
                    afterRotation = after.forearmRotation;
                    expectedAxis = geometry.neutralForearmRotationBody * geometry.forearmLongAxisLocal;
                    sign *= side == SeatedHandSide.Right ? 1f : -1f;
                    break;
                case 5:
                    beforeRotation = before.wristRotation;
                    afterRotation = after.wristRotation;
                    expectedAxis = before.wristRotation * geometry.wristFlexionAxisLocal;
                    break;
                case 6:
                    beforeRotation = before.wristRotation;
                    afterRotation = after.wristRotation;
                    expectedAxis = before.wristRotation * geometry.wristDeviationAxisLocal;
                    break;
                case 7:
                    beforeRotation = before.clavicleRotation;
                    afterRotation = after.clavicleRotation;
                    expectedAxis = geometry.clavicleProtractionAxisBody;
                    break;
                case 8:
                    beforeRotation = before.clavicleRotation;
                    afterRotation = after.clavicleRotation;
                    expectedAxis = geometry.clavicleElevationAxisBody;
                    break;
                case 9:
                    beforeRotation = before.clavicleRotation;
                    afterRotation = after.clavicleRotation;
                    expectedAxis = geometry.clavicleAxialRotationAxisBody;
                    break;
                default:
                    Assert.Fail(label + " has an unknown joint channel.");
                    return 0f;
            }

            Quaternion delta = (afterRotation * Quaternion.Inverse(beforeRotation)).normalized;
            delta.ToAngleAxis(out float angleDeg, out Vector3 actualAxis);
            float signedAngleDeg = Mathf.DeltaAngle(0f, angleDeg);
            Assert.That(Mathf.Abs(signedAngleDeg), Is.GreaterThan(1f), label + " produced no measurable axis rotation.");
            Vector3 actualSignedAxis = actualAxis.normalized * Mathf.Sign(signedAngleDeg);
            Vector3 expectedSignedAxis = expectedAxis.normalized * sign;
            float directionDot = Vector3.Dot(actualSignedAxis, expectedSignedAxis);
            Assert.That(directionDot, Is.GreaterThan(0.99f),
                label + " actual bone rotation axis did not match the calibrated anatomical axis.");
            return directionDot;
        }

        static float MaxSnapshotRotationDelta(ArmSnapshot before, ArmSnapshot after) => Mathf.Max(
            Quaternion.Angle(before.clavicleRotation, after.clavicleRotation),
            Mathf.Max(Quaternion.Angle(before.upperRotation, after.upperRotation),
                Mathf.Max(Quaternion.Angle(before.forearmRotation, after.forearmRotation),
                    Quaternion.Angle(before.wristRotation, after.wristRotation))));

        static float MaxSnapshotPositionDelta(ArmSnapshot before, ArmSnapshot after) => Mathf.Max(
            Vector3.Distance(before.upperPosition, after.upperPosition),
            Mathf.Max(Vector3.Distance(before.elbowPosition, after.elbowPosition),
                Vector3.Distance(before.wristPosition, after.wristPosition)));

        static void WriteIndependentChannelEvidence(List<string> samples,
            float angleResidual, float rotationResidual, float segmentResidual,
            float oppositeRotationDrift, float oppositePositionDrift, float anchorDrift,
            float minAxisDirectionDot)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "ARM-ONLY-R1"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated Game04 real-rig per-channel bone readback\",\n" +
                "  \"armScope\": \"bilateral shoulder girdle, shoulder, elbow, forearm and wrist; torso is a fixed reference\",\n" +
                "  \"sampleCount\": " + samples.Count + ",\n" +
                "  \"maxJointAngleResidualDeg\": " + Number(angleResidual) + ",\n" +
                "  \"maxFkBoneRotationResidualDeg\": " + Number(rotationResidual) + ",\n" +
                "  \"maxSegmentLengthResidualM\": " + Number(segmentResidual) + ",\n" +
                "  \"maxOppositeArmRotationDriftDeg\": " + Number(oppositeRotationDrift) + ",\n" +
                "  \"maxOppositeArmPositionDriftM\": " + Number(oppositePositionDrift) + ",\n" +
                "  \"maxBodyAnchorDriftM\": " + Number(anchorDrift) + ",\n" +
                "  \"minAxisDirectionDot\": " + Number(minAxisDirectionDot) + ",\n" +
                "  \"samples\": [\n" + string.Join(",\n", samples.ToArray()) + "\n  ]\n}\n";
            File.WriteAllText(Path.Combine(directory, "game04-independent-joint-channel-readback.json"), json);
        }

        static void AssertSnapshotLengths(ArmSnapshot snapshot, UpperLimbArmGeometry geometry)
        {
            Assert.That(Mathf.Abs(snapshot.upperLengthM - geometry.upperArmLengthM), Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(Mathf.Abs(snapshot.forearmLengthM - geometry.forearmLengthM), Is.LessThanOrEqualTo(PositionToleranceM));
        }

        static float MaxLengthResidual(ArmSnapshot snapshot, UpperLimbArmGeometry geometry) =>
            Mathf.Max(Mathf.Abs(snapshot.upperLengthM - geometry.upperArmLengthM),
                Mathf.Abs(snapshot.forearmLengthM - geometry.forearmLengthM));

        static float MaxJointAngleResidual(UpperLimbJointAngles expected, UpperLimbJointAngles actual)
        {
            float max = 0f;
            for (int i = 0; i < 10; i++) max = Mathf.Max(max, Mathf.Abs(expected.Get(i) - actual.Get(i)));
            Assert.That(max, Is.LessThanOrEqualTo(0.001f));
            return max;
        }

        static float AssertPoseRotationReadback(Transform bodyAnchor, Transform clavicle,
            Transform upper, Transform forearm, Transform wrist, UpperLimbKinematicPose expected, string side)
        {
            float clavicleError = Quaternion.Angle(clavicle.rotation, bodyAnchor.rotation * expected.clavicleRotationBody);
            float upperError = Quaternion.Angle(upper.rotation, bodyAnchor.rotation * expected.upperArmRotationBody);
            float forearmError = Quaternion.Angle(forearm.rotation, bodyAnchor.rotation * expected.forearmRotationBody);
            float wristError = Quaternion.Angle(wrist.rotation, bodyAnchor.rotation * expected.wristRotationBody);
            Assert.That(clavicleError, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " clavicle FK readback.");
            Assert.That(upperError, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " upper-arm FK readback.");
            Assert.That(forearmError, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " forearm FK readback.");
            Assert.That(wristError, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " wrist FK readback.");
            return Mathf.Max(Mathf.Max(clavicleError, upperError), Mathf.Max(forearmError, wristError));
        }

        static void WriteRuntimeEvidence(float leftAngleResidual, float rightAngleResidual,
            float leftRotationResidual, float rightRotationResidual,
            float leftShoulderShift, float rightShoulderShift,
            ArmSnapshot left, ArmSnapshot right,
            UpperLimbArmGeometry leftGeometry, UpperLimbArmGeometry rightGeometry)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "ARM-ONLY-R1"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated Game04 arm-rig readback\",\n" +
                "  \"visibleScope\": \"bare bilateral shoulder-to-hand skin and Elena hands only\",\n" +
                "  \"leftJointAngleReadbackResidualDeg\": " + Number(leftAngleResidual) + ",\n" +
                "  \"rightJointAngleReadbackResidualDeg\": " + Number(rightAngleResidual) + ",\n" +
                "  \"leftFkBoneRotationResidualDeg\": " + Number(leftRotationResidual) + ",\n" +
                "  \"rightFkBoneRotationResidualDeg\": " + Number(rightRotationResidual) + ",\n" +
                "  \"leftShoulderPointShiftM\": " + Number(leftShoulderShift) + ",\n" +
                "  \"rightShoulderPointShiftM\": " + Number(rightShoulderShift) + ",\n" +
                "  \"maxSegmentLengthResidualM\": " + Number(Mathf.Max(
                    MaxLengthResidual(left, leftGeometry), MaxLengthResidual(right, rightGeometry))) + "\n" +
                "}\n";
            File.WriteAllText(Path.Combine(directory, "game04-arm-only-shoulder-cut-runtime.json"), json);
        }

        static string Number(float value) => value.ToString("F9", CultureInfo.InvariantCulture);

        static bool IsUnderElenaHand(Transform transform)
        {
            for (Transform current = transform; current != null; current = current.parent)
                if (current.name == "ElenaHand_L" || current.name == "ElenaHand_R") return true;
            return false;
        }

        static void AssertDisabledByTypeName(GameObject root, string typeName)
        {
            MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
                if (behaviours[i] && behaviours[i].GetType().Name == typeName)
                    Assert.IsFalse(behaviours[i].enabled, typeName + " must be disabled in an arm-only fixture.");
        }

        static int CountInvalidArmTriangles(SkinnedMeshRenderer renderer)
        {
            Mesh mesh = renderer.sharedMesh;
            Transform[] bones = renderer.bones;
            bool[] mask = new bool[bones.Length];
            bool[] leftMask = new bool[bones.Length];
            bool[] rightMask = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                if (!bones[i]) continue;
                mask[i] = IsArmBone(bones[i].name);
                leftMask[i] = IsLeftArmBone(bones[i].name);
                rightMask[i] = IsRightArmBone(bones[i].name);
            }
            BoneWeight[] weights = mesh.boneWeights;
            Matrix4x4[] bindPoses = mesh.bindposes;
            ArmSurfaceRegion leftRegion = BuildArmSurfaceRegion(bones, "l");
            ArmSurfaceRegion rightRegion = BuildArmSurfaceRegion(bones, "r");
            Vector3[] vertices = mesh.vertices;
            int count = 0;
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                int[] triangles = mesh.GetTriangles(submesh);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    float average = (ArmWeight(weights[a], mask) + ArmWeight(weights[b], mask) +
                        ArmWeight(weights[c], mask)) / 3f;
                    float averageLeft = (ArmWeight(weights[a], leftMask) + ArmWeight(weights[b], leftMask) +
                        ArmWeight(weights[c], leftMask)) / 3f;
                    float averageRight = (ArmWeight(weights[a], rightMask) + ArmWeight(weights[b], rightMask) +
                        ArmWeight(weights[c], rightMask)) / 3f;
                    Vector3 centerWorld = (SkinnedVertexWorldPosition(vertices, weights, bindPoses, bones, a) +
                        SkinnedVertexWorldPosition(vertices, weights, bindPoses, bones, b) +
                        SkinnedVertexWorldPosition(vertices, weights, bindPoses, bones, c)) / 3f;
                    if (average < MinimumAverageArmWeight ||
                        !IsInsideArmSurfaceRegion(centerWorld,
                            averageLeft >= averageRight ? leftRegion : rightRegion)) count++;
                }
            }
            return count;
        }

        static ArmSurfaceRegion BuildArmSurfaceRegion(Transform[] bones, string side)
        {
            Transform upper = FindBone(bones, "upperarm_" + side);
            Transform elbow = FindBone(bones, "lowerarm_" + side);
            Transform wrist = FindBone(bones, "hand_" + side);
            Transform oppositeUpper = FindBone(bones, "upperarm_" + (side == "l" ? "r" : "l"));
            Assert.IsNotNull(upper);
            Assert.IsNotNull(elbow);
            Assert.IsNotNull(wrist);
            Assert.IsNotNull(oppositeUpper);
            Vector3 shoulderMidline = (upper.position + oppositeUpper.position) * 0.5f;
            Vector3 outward = (upper.position - shoulderMidline).normalized;
            float upperArmLength = Vector3.Distance(upper.position, elbow.position);
            Assert.That(outward.sqrMagnitude, Is.GreaterThan(0.5f));
            Assert.That(upperArmLength, Is.GreaterThan(0.000001f));
            return new ArmSurfaceRegion
            {
                shoulder = upper.position,
                outwardAxis = outward,
                upperArmLength = upperArmLength,
                segments = new List<BoneSegment>
                {
                    new BoneSegment { start = upper.position, end = elbow.position },
                    new BoneSegment { start = elbow.position, end = wrist.position }
                }
            };
        }

        static bool IsInsideArmSurfaceRegion(Vector3 point, ArmSurfaceRegion region)
        {
            float lateralDistance = Vector3.Dot(point - region.shoulder, region.outwardAxis);
            if (lateralDistance < -region.upperArmLength * MaximumProximalOverlapRatio) return false;
            if (DistanceToArmSegments(point, region.segments) <=
                region.upperArmLength * MaximumArmSurfaceDistanceToUpperArmRatio) return true;
            return Vector3.Distance(point, region.shoulder) <=
                region.upperArmLength * MaximumShoulderCapRadiusRatio;
        }

        static Vector3 SkinnedVertexWorldPosition(
            Vector3[] vertices, BoneWeight[] weights, Matrix4x4[] bindPoses,
            Transform[] bones, int vertexIndex)
        {
            BoneWeight weight = weights[vertexIndex];
            Vector3 source = vertices[vertexIndex];
            Vector3 result = Vector3.zero;
            float totalWeight = 0f;
            AddSkinnedInfluence(weight.boneIndex0, weight.weight0, source, bindPoses, bones, ref result, ref totalWeight);
            AddSkinnedInfluence(weight.boneIndex1, weight.weight1, source, bindPoses, bones, ref result, ref totalWeight);
            AddSkinnedInfluence(weight.boneIndex2, weight.weight2, source, bindPoses, bones, ref result, ref totalWeight);
            AddSkinnedInfluence(weight.boneIndex3, weight.weight3, source, bindPoses, bones, ref result, ref totalWeight);
            Assert.That(totalWeight, Is.GreaterThan(0.000001f));
            return result / totalWeight;
        }

        static void AddSkinnedInfluence(int boneIndex, float weight, Vector3 vertex,
            Matrix4x4[] bindPoses, Transform[] bones, ref Vector3 result, ref float totalWeight)
        {
            if (weight <= 0f) return;
            Assert.That(boneIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(boneIndex, Is.LessThan(bones.Length));
            Assert.That(boneIndex, Is.LessThan(bindPoses.Length));
            Assert.IsNotNull(bones[boneIndex]);
            result += (bones[boneIndex].localToWorldMatrix * bindPoses[boneIndex]).MultiplyPoint3x4(vertex) * weight;
            totalWeight += weight;
        }

        static Transform FindBone(Transform[] bones, string name)
        {
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] && bones[i].name == name) return bones[i];
            return null;
        }

        static float DistanceToArmSegments(Vector3 point, System.Collections.Generic.List<BoneSegment> segments)
        {
            float minDistance = float.PositiveInfinity;
            for (int i = 0; i < segments.Count; i++)
            {
                Vector3 delta = segments[i].end - segments[i].start;
                float t = delta.sqrMagnitude > 1e-8f
                    ? Mathf.Clamp01(Vector3.Dot(point - segments[i].start, delta) / delta.sqrMagnitude)
                    : 0f;
                minDistance = Mathf.Min(minDistance, Vector3.Distance(point, segments[i].start + delta * t));
            }
            return minDistance;
        }

        static bool IsArmBone(string name) =>
            name.IndexOf("clavicle", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("shoulder", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("upperarm", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("lowerarm", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("forearm", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("wrist", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("hand", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("finger", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("thumb", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("index", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("middle", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("ring", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("pinky", System.StringComparison.OrdinalIgnoreCase) >= 0;

        static bool IsLeftArmBone(string name) =>
            IsArmBone(name) && name.EndsWith("_l", System.StringComparison.OrdinalIgnoreCase);

        static bool IsRightArmBone(string name) =>
            IsArmBone(name) && name.EndsWith("_r", System.StringComparison.OrdinalIgnoreCase);

        static float ArmWeight(BoneWeight weight, bool[] mask)
        {
            float total = 0f;
            if (weight.boneIndex0 >= 0 && weight.boneIndex0 < mask.Length && mask[weight.boneIndex0]) total += weight.weight0;
            if (weight.boneIndex1 >= 0 && weight.boneIndex1 < mask.Length && mask[weight.boneIndex1]) total += weight.weight1;
            if (weight.boneIndex2 >= 0 && weight.boneIndex2 < mask.Length && mask[weight.boneIndex2]) total += weight.weight2;
            if (weight.boneIndex3 >= 0 && weight.boneIndex3 < mask.Length && mask[weight.boneIndex3]) total += weight.weight3;
            return total;
        }

        static bool VerticesMatch(Vector3[] source, Vector3[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++) if (Vector3.Distance(source[i], copy[i]) > 0.000001f) return false;
            return true;
        }

        static bool SkinWeightsMatch(BoneWeight[] source, BoneWeight[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++)
                if (source[i].boneIndex0 != copy[i].boneIndex0 || source[i].boneIndex1 != copy[i].boneIndex1 ||
                    source[i].boneIndex2 != copy[i].boneIndex2 || source[i].boneIndex3 != copy[i].boneIndex3 ||
                    source[i].weight0 != copy[i].weight0 || source[i].weight1 != copy[i].weight1 ||
                    source[i].weight2 != copy[i].weight2 || source[i].weight3 != copy[i].weight3) return false;
            return true;
        }

        static bool BindPosesMatch(Matrix4x4[] source, Matrix4x4[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++) if (source[i] != copy[i]) return false;
            return true;
        }

        static bool BoneNamesMatch(Transform[] source, Transform[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++)
                if (!source[i] || !copy[i] || source[i].name != copy[i].name) return false;
            return true;
        }

        static int TriangleCount(Mesh mesh)
        {
            int count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++) count += mesh.GetTriangles(i).Length / 3;
            return count;
        }

        struct BoneSegment
        {
            public Vector3 start;
            public Vector3 end;
        }

        struct ArmSurfaceRegion
        {
            public Vector3 shoulder;
            public Vector3 outwardAxis;
            public float upperArmLength;
            public List<BoneSegment> segments;
        }

        struct ArmSnapshot
        {
            public Quaternion clavicleRotation;
            public Quaternion upperRotation;
            public Quaternion forearmRotation;
            public Quaternion wristRotation;
            public Vector3 upperPosition;
            public Vector3 elbowPosition;
            public Vector3 wristPosition;
            public float upperLengthM;
            public float forearmLengthM;
        }

        struct JointChannelCase
        {
            public int index;
            public string name;
            public float firstDeg;
            public float secondDeg;

            public JointChannelCase(int channelIndex, string channelName, float first, float second)
            {
                index = channelIndex;
                name = channelName;
                firstDeg = first;
                secondDeg = second;
            }
        }
    }
}
