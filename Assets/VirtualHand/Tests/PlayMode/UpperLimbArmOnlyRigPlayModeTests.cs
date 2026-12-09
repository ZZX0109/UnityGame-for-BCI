using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbArmOnlyRigPlayModeTests
    {
        const string SourceBodyResource = "FirstPersonFullBody";
        const string ArmOnlyResource = "UpperLimbArmOnly";
        const float PositionToleranceM = 0.0005f;
        const float RotationToleranceDeg = 0.05f;
        const float MinimumAverageArmWeight = 0.12f;

        [System.Serializable]
        sealed class ShoulderGirdleBoneAudit
        {
            public string project;
            public string prefab;
            public string[] clavicleBones;
            public string[] scapulaLikeBones;
            public bool leftSupportsClavicleArticulation;
            public bool rightSupportsClavicleArticulation;
            public string conclusion;
        }

        [UnityTest]
        public IEnumerator SavedGame03Rig_ContainsBilateralClavicleToHandBones()
        {
            GameObject prefab = Resources.Load<GameObject>(SourceBodyResource);
            Assert.IsNotNull(prefab, "The saved Game03 rig source is required.");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                SkinnedMeshRenderer body = GetBodyRenderer(instance);
                Assert.IsNotNull(body);
                Assert.IsNotNull(body.sharedMesh);
                string[] requiredBones =
                {
                    "clavicle_l", "clavicle_r", "upperarm_l", "upperarm_r",
                    "lowerarm_l", "lowerarm_r", "hand_l", "hand_r"
                };
                for (int i = 0; i < requiredBones.Length; i++)
                    Assert.That(FindBone(body.bones, requiredBones[i]), Is.GreaterThanOrEqualTo(0),
                        "The saved arm rig is missing " + requiredBones[i]);

                BoneWeight[] weights = body.sharedMesh.boneWeights;
                int weightedArmBoneCount = 0;
                for (int bone = 0; bone < body.bones.Length; bone++)
                {
                    string name = body.bones[bone] ? body.bones[bone].name : string.Empty;
                    if (!IsArmBone(name)) continue;
                    int weightedVertices = CountVerticesWeightedTo(weights, bone, 0.05f);
                    if (weightedVertices <= 0) continue;
                    weightedArmBoneCount++;
                    Debug.LogFormat("Game03 arm source: bone={0}, weightedVertices={1}.", name, weightedVertices);
                }
                Assert.That(weightedArmBoneCount, Is.GreaterThanOrEqualTo(requiredBones.Length));
                Debug.LogFormat("Game03 source rig: mesh={0}, vertices={1}, triangles={2}, bones={3}. " +
                    "This asset is used as an arm skeleton source; non-arm body motion is outside this fixture.",
                    body.sharedMesh.name, body.sharedMesh.vertexCount, TriangleCount(body.sharedMesh), body.bones.Length);
            }
            finally
            {
                Object.Destroy(instance);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_ReportsClaviclesAndDoesNotInventScapulaBones()
        {
            GameObject prefab = Resources.Load<GameObject>(ArmOnlyResource);
            Assert.IsNotNull(prefab, "The arm-only development prefab is required.");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                SkinnedMeshRenderer armBody = FindRendererByMeshName(
                    instance, "Human_Body_UpperLimbArmOnly");
                Assert.IsNotNull(body);
                Assert.IsNotNull(armBody);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry leftGeometry), body.LastUpperLimbAxisCalibrationError);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry rightGeometry), body.LastUpperLimbAxisCalibrationError);

                List<string> clavicleBones = new List<string>();
                List<string> scapulaLikeBones = new List<string>();
                Transform[] bones = armBody.bones;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (!bones[i]) continue;
                    string name = bones[i].name;
                    if (string.Equals(name, "clavicle_l", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "clavicle_r", System.StringComparison.OrdinalIgnoreCase))
                        clavicleBones.Add(name);
                    string normalized = name.ToLowerInvariant().Replace("_", string.Empty)
                        .Replace("-", string.Empty).Replace(" ", string.Empty);
                    if (normalized.Contains("scapula") || normalized.Contains("shoulderblade"))
                        scapulaLikeBones.Add(name);
                }

                Assert.Contains("clavicle_l", clavicleBones);
                Assert.Contains("clavicle_r", clavicleBones);
                Assert.IsTrue(leftGeometry.supportsClavicleArticulation);
                Assert.IsTrue(rightGeometry.supportsClavicleArticulation);
                Assert.IsEmpty(scapulaLikeBones,
                    "This source rig has no independent scapula bone; do not synthesize scapular movement by shifting the upper-arm root.");

                ShoulderGirdleBoneAudit audit = new ShoulderGirdleBoneAudit
                {
                    project = "Game03",
                    prefab = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab",
                    clavicleBones = clavicleBones.ToArray(),
                    scapulaLikeBones = scapulaLikeBones.ToArray(),
                    leftSupportsClavicleArticulation = leftGeometry.supportsClavicleArticulation,
                    rightSupportsClavicleArticulation = rightGeometry.supportsClavicleArticulation,
                    conclusion = "Use the bound clavicle bones and shoulder axes; no independent scapula channel is exposed."
                };
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string evidenceDirectory = Path.Combine(projectRoot, "evidence", "ARM-ONLY-CHAIN-R4");
                Directory.CreateDirectory(evidenceDirectory);
                File.WriteAllText(Path.Combine(evidenceDirectory,
                    "game03-shoulder-girdle-bone-audit.json"), JsonUtility.ToJson(audit, true));
                Debug.LogFormat("Game03 shoulder-girdle audit: clavicles={0}, scapula-like bones={1}, " +
                    "supports clavicle L/R={2}/{3}.", clavicleBones.Count, scapulaLikeBones.Count,
                    leftGeometry.supportsClavicleArticulation, rightGeometry.supportsClavicleArticulation);
            }
            finally
            {
                Object.Destroy(instance);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_RendersOnlyArmSkinAndPreservesSourceSkinning()
        {
            GameObject sourcePrefab = Resources.Load<GameObject>(SourceBodyResource);
            GameObject armPrefab = Resources.Load<GameObject>(ArmOnlyResource);
            Assert.IsNotNull(sourcePrefab);
            Assert.IsNotNull(armPrefab, "The arm-only development prefab must be built before this test.");
            GameObject source = Object.Instantiate(sourcePrefab);
            GameObject armOnly = Object.Instantiate(armPrefab);
            try
            {
                SkinnedMeshRenderer sourceBody = GetBodyRenderer(source);
                SkinnedMeshRenderer armBody = FindRendererByMeshName(armOnly, "Human_Body_UpperLimbArmOnly");
                Assert.IsNotNull(sourceBody);
                Assert.IsNotNull(armBody);
                Assert.IsTrue(armBody.enabled && armBody.gameObject.activeInHierarchy);

                Renderer[] renderers = armOnly.GetComponentsInChildren<Renderer>(true);
                int enabledRendererCount = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (!renderers[i].enabled) continue;
                    enabledRendererCount++;
                    Assert.AreSame(armBody, renderers[i], "Only the arm skin mesh may render in this fixture.");
                }
                Assert.AreEqual(1, enabledRendererCount);

                Animator[] animators = armOnly.GetComponentsInChildren<Animator>(true);
                for (int i = 0; i < animators.Length; i++)
                    Assert.IsFalse(animators[i].enabled, "Full-body animation must not drive the arm-only fixture.");

                Mesh sourceMesh = sourceBody.sharedMesh;
                Mesh armMesh = armBody.sharedMesh;
                Assert.AreEqual(sourceMesh.vertexCount, armMesh.vertexCount);
                Assert.IsTrue(VerticesMatch(sourceMesh.vertices, armMesh.vertices));
                Assert.IsTrue(SkinWeightsMatch(sourceMesh.boneWeights, armMesh.boneWeights));
                Assert.IsTrue(BindPosesMatch(sourceMesh.bindposes, armMesh.bindposes));
                Assert.IsTrue(BoneNamesMatch(sourceBody.bones, armBody.bones));
                Assert.That(TriangleCount(armMesh), Is.GreaterThan(0));
                Assert.That(TriangleCount(armMesh), Is.LessThan(TriangleCount(sourceMesh)));
                Assert.That(armMesh.bounds.size.y, Is.LessThan(sourceMesh.bounds.size.y),
                    "The development mesh should bound only the visible shoulder-to-hand geometry.");
                Assert.AreEqual(0, CountNonArmTriangles(armMesh, armBody.bones));

                FullBodyPoseController writer = armOnly.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(writer, "The existing Game03 bone writer must remain the sole writer.");
                Assert.IsTrue(writer.enabled);
                Debug.LogFormat("Game03 arm-only fixture: source triangles={0}, visible arm triangles={1}, " +
                    "visible renderer count={2}, source skinning and bind poses preserved.",
                    TriangleCount(sourceMesh), TriangleCount(armMesh), enabledRendererCount);
            }
            finally
            {
                Object.Destroy(source);
                Object.Destroy(armOnly);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_WritesBilateralClaviclesWithoutMovingBodyAnchor()
        {
            GameObject prefab = Resources.Load<GameObject>(ArmOnlyResource);
            Assert.IsNotNull(prefab, "The arm-only development prefab is required.");
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry leftGeometry), body.LastUpperLimbAxisCalibrationError);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry rightGeometry), body.LastUpperLimbAxisCalibrationError);
                Assert.IsTrue(leftGeometry.supportsClavicleArticulation);
                Assert.IsTrue(rightGeometry.supportsClavicleArticulation);
                Assert.AreEqual("clavicle_l", body.leftUpperArm.parent.name);
                Assert.AreEqual("clavicle_r", body.rightUpperArm.parent.name);

                Transform bodyAnchor = body.bodySpace ? body.bodySpace : body.transform;
                Vector3 bodyAnchorPosition = bodyAnchor.position;
                Quaternion bodyAnchorRotation = bodyAnchor.rotation;
                ArmSnapshot leftBefore = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist);
                ArmSnapshot rightBefore = Capture(body.rightUpperArm.parent, body.rightUpperArm,
                    body.rightElbow, body.rightWrist);

                UpperLimbJointAngles leftInput = CreateInput(1f, 6f, 2f, 16f, 9f, 6f, 24f, 12f, 8f, 5f);
                Assert.IsTrue(body.TryApplyUpperLimbJointAngles(SeatedHandSide.Left, leftInput,
                    UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose leftPose, out bool leftClamped));
                ArmSnapshot leftAfter = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist);
                Assert.IsFalse(leftClamped, "The left arm sample is inside the lab ROM profile.");
                Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Left,
                    out UpperLimbJointAngles leftAccepted));
                float leftJointAngleResidualDeg = MaxJointAngleResidual(leftInput, leftAccepted);
                float leftPoseRotationResidualDeg = AssertPoseRotationReadback(
                    bodyAnchor, body.leftUpperArm.parent, body.leftUpperArm, body.leftElbow,
                    body.leftWrist, leftPose, "left");
                ArmSnapshot rightAfterLeft = Capture(body.rightUpperArm.parent, body.rightUpperArm,
                    body.rightElbow, body.rightWrist);
                float leftRotationDeltaDeg = Quaternion.Angle(leftBefore.clavicleRotation, leftAfter.clavicleRotation);
                float leftShoulderShiftM = Vector3.Distance(leftBefore.upperPosition, leftAfter.upperPosition);
                float rightDriftAfterLeftDeg = Quaternion.Angle(rightBefore.clavicleRotation,
                    rightAfterLeft.clavicleRotation);

                Assert.That(leftRotationDeltaDeg, Is.GreaterThan(1f));
                Assert.That(leftShoulderShiftM, Is.GreaterThan(0.001f));
                Assert.That(rightDriftAfterLeftDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
                AssertSnapshotLengths(leftAfter, leftGeometry);

                ArmSnapshot leftBeforeRight = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist);
                UpperLimbJointAngles rightInput = CreateInput(-1f, 5f, -2f, 13f, -8f, -5f, 21f, -10f, -7f, -4f);
                Assert.IsTrue(body.TryApplyUpperLimbJointAngles(SeatedHandSide.Right, rightInput,
                    UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose rightPose, out bool rightClamped));
                ArmSnapshot rightAfter = Capture(body.rightUpperArm.parent, body.rightUpperArm,
                    body.rightElbow, body.rightWrist);
                Assert.IsFalse(rightClamped, "The right arm sample is inside the lab ROM profile.");
                Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Right,
                    out UpperLimbJointAngles rightAccepted));
                float rightJointAngleResidualDeg = MaxJointAngleResidual(rightInput, rightAccepted);
                float rightPoseRotationResidualDeg = AssertPoseRotationReadback(
                    bodyAnchor, body.rightUpperArm.parent, body.rightUpperArm, body.rightElbow,
                    body.rightWrist, rightPose, "right");
                ArmSnapshot leftAfterRight = Capture(body.leftUpperArm.parent, body.leftUpperArm,
                    body.leftElbow, body.leftWrist);
                float rightRotationDeltaDeg = Quaternion.Angle(rightAfterLeft.clavicleRotation,
                    rightAfter.clavicleRotation);
                float rightShoulderShiftM = Vector3.Distance(rightAfterLeft.upperPosition, rightAfter.upperPosition);
                float leftDriftAfterRightDeg = Quaternion.Angle(leftBeforeRight.clavicleRotation,
                    leftAfterRight.clavicleRotation);

                Assert.That(rightRotationDeltaDeg, Is.GreaterThan(1f));
                Assert.That(rightShoulderShiftM, Is.GreaterThan(0.001f));
                Assert.That(leftDriftAfterRightDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
                AssertSnapshotLengths(rightAfter, rightGeometry);
                Assert.That(Vector3.Distance(bodyAnchorPosition, bodyAnchor.position),
                    Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Quaternion.Angle(bodyAnchorRotation, bodyAnchor.rotation),
                    Is.LessThanOrEqualTo(RotationToleranceDeg));

                WriteEvidence(leftGeometry, rightGeometry, leftClamped, rightClamped,
                    leftRotationDeltaDeg, rightRotationDeltaDeg,
                    leftShoulderShiftM, rightShoulderShiftM,
                    leftJointAngleResidualDeg, rightJointAngleResidualDeg,
                    leftPoseRotationResidualDeg, rightPoseRotationResidualDeg,
                    leftAfter, rightAfter);
                Debug.LogFormat("Game03 arm-only runtime: L clavicle delta={0:F4} deg, shoulder shift={1:F6} m; " +
                    "R delta={2:F4} deg, shoulder shift={3:F6} m; max arm-length residual={4:F9} m; " +
                    "max FK bone-rotation residual={5:F6} deg, max joint-angle residual={6:F6} deg; " +
                    "body anchor drift <={7:F6} m.", leftRotationDeltaDeg, leftShoulderShiftM,
                    rightRotationDeltaDeg, rightShoulderShiftM,
                    Mathf.Max(MaxLengthResidual(leftAfter, leftGeometry), MaxLengthResidual(rightAfter, rightGeometry)),
                    Mathf.Max(leftPoseRotationResidualDeg, rightPoseRotationResidualDeg),
                    Mathf.Max(leftJointAngleResidualDeg, rightJointAngleResidualDeg),
                    Vector3.Distance(bodyAnchorPosition, bodyAnchor.position));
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
            GameObject prefab = Resources.Load<GameObject>(ArmOnlyResource);
            Assert.IsNotNull(prefab, "The arm-only development prefab is required.");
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
                    Assert.IsTrue(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry),
                        body.LastUpperLimbAxisCalibrationError);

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
                            float oppositeRotationDrift = MaxSnapshotRotationDelta(oppositeBefore, oppositeAfter);
                            float oppositePositionDrift = MaxSnapshotPositionDelta(oppositeBefore, oppositeAfter);
                            Assert.That(oppositeRotationDrift, Is.LessThanOrEqualTo(RotationToleranceDeg),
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
                            maxOppositeArmRotationDrift = Mathf.Max(maxOppositeArmRotationDrift, oppositeRotationDrift);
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
                                ", \"oppositeArmRotationDriftDeg\": " + Number(oppositeRotationDrift) +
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
                Debug.LogFormat("Game03 independent arm channels: samples={0}, max angle residual={1:F6} deg, " +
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

        static SkinnedMeshRenderer GetBodyRenderer(GameObject root)
        {
            Transform body = root.transform.Find("BodyRoot/Visuals/Body");
            return body ? body.GetComponent<SkinnedMeshRenderer>() : null;
        }

        static SkinnedMeshRenderer FindRendererByMeshName(GameObject root, string meshName)
        {
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] && renderers[i].sharedMesh && renderers[i].sharedMesh.name == meshName)
                    return renderers[i];
            return null;
        }

        static UpperLimbJointAngles CreateInput(
            float protraction, float elevation, float axial,
            float shoulderFlexion, float shoulderAbduction, float shoulderRotation,
            float elbowFlexion, float pronation, float wristFlexion, float wristDeviation)
        {
            return new UpperLimbJointAngles
            {
                clavicleProtractionDeg = protraction,
                clavicleElevationDeg = elevation,
                clavicleAxialRotationDeg = axial,
                shoulderFlexionDeg = shoulderFlexion,
                shoulderAbductionDeg = shoulderAbduction,
                shoulderRotationDeg = shoulderRotation,
                elbowFlexionDeg = elbowFlexion,
                forearmPronationDeg = pronation,
                wristFlexionDeg = wristFlexion,
                wristDeviationDeg = wristDeviation
            };
        }

        static int FindBone(Transform[] bones, string expectedName)
        {
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] && bones[i].name == expectedName) return i;
            return -1;
        }

        static bool IsArmBone(string name)
        {
            return name.IndexOf("clavicle", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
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
        }

        static int CountVerticesWeightedTo(BoneWeight[] weights, int boneIndex, float threshold)
        {
            int count = 0;
            for (int i = 0; i < weights.Length; i++)
                if (WeightForBone(weights[i], boneIndex) > threshold) count++;
            return count;
        }

        static int CountNonArmTriangles(Mesh mesh, Transform[] bones)
        {
            bool[] armBoneMask = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                armBoneMask[i] = bones[i] && IsArmBone(bones[i].name);
            BoneWeight[] weights = mesh.boneWeights;
            int count = 0;
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                int[] triangles = mesh.GetTriangles(submesh);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    float averageArmWeight = (ArmWeight(weights[triangles[i]], armBoneMask) +
                        ArmWeight(weights[triangles[i + 1]], armBoneMask) +
                        ArmWeight(weights[triangles[i + 2]], armBoneMask)) / 3f;
                    if (averageArmWeight < MinimumAverageArmWeight) count++;
                }
            }
            return count;
        }

        static float ArmWeight(BoneWeight weight, bool[] mask)
        {
            float total = 0f;
            if (weight.boneIndex0 >= 0 && weight.boneIndex0 < mask.Length && mask[weight.boneIndex0]) total += weight.weight0;
            if (weight.boneIndex1 >= 0 && weight.boneIndex1 < mask.Length && mask[weight.boneIndex1]) total += weight.weight1;
            if (weight.boneIndex2 >= 0 && weight.boneIndex2 < mask.Length && mask[weight.boneIndex2]) total += weight.weight2;
            if (weight.boneIndex3 >= 0 && weight.boneIndex3 < mask.Length && mask[weight.boneIndex3]) total += weight.weight3;
            return total;
        }

        static float WeightForBone(BoneWeight weight, int boneIndex)
        {
            float total = 0f;
            if (weight.boneIndex0 == boneIndex) total += weight.weight0;
            if (weight.boneIndex1 == boneIndex) total += weight.weight1;
            if (weight.boneIndex2 == boneIndex) total += weight.weight2;
            if (weight.boneIndex3 == boneIndex) total += weight.weight3;
            return total;
        }

        static bool VerticesMatch(Vector3[] source, Vector3[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++)
                if (Vector3.Distance(source[i], copy[i]) > 0.000001f) return false;
            return true;
        }

        static bool SkinWeightsMatch(BoneWeight[] source, BoneWeight[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i].boneIndex0 != copy[i].boneIndex0 || source[i].boneIndex1 != copy[i].boneIndex1 ||
                    source[i].boneIndex2 != copy[i].boneIndex2 || source[i].boneIndex3 != copy[i].boneIndex3 ||
                    source[i].weight0 != copy[i].weight0 || source[i].weight1 != copy[i].weight1 ||
                    source[i].weight2 != copy[i].weight2 || source[i].weight3 != copy[i].weight3)
                    return false;
            }
            return true;
        }

        static bool BindPosesMatch(Matrix4x4[] source, Matrix4x4[] copy)
        {
            if (source.Length != copy.Length) return false;
            for (int i = 0; i < source.Length; i++)
                if (source[i] != copy[i]) return false;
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
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                count += mesh.GetTriangles(submesh).Length / 3;
            return count;
        }

        static ArmSnapshot Capture(Transform clavicle, Transform upper, Transform elbow, Transform wrist,
            Transform bodyAnchor = null)
        {
            Vector3 upperPosition = bodyAnchor
                ? UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, upper.position)
                : upper.position;
            Vector3 elbowPosition = bodyAnchor
                ? UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, elbow.position)
                : elbow.position;
            Vector3 wristPosition = bodyAnchor
                ? UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, wrist.position)
                : wrist.position;
            return new ArmSnapshot
            {
                clavicleRotation = bodyAnchor
                    ? UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, clavicle.rotation)
                    : clavicle.rotation,
                upperRotation = bodyAnchor
                    ? UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, upper.rotation)
                    : upper.rotation,
                forearmRotation = bodyAnchor
                    ? UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, elbow.rotation)
                    : elbow.rotation,
                wristRotation = bodyAnchor
                    ? UpperLimbCoordinateFrames.WorldToBodyRotation(bodyAnchor, wrist.rotation)
                    : wrist.rotation,
                upperPosition = upperPosition,
                elbowPosition = elbowPosition,
                wristPosition = wristPosition,
                upperLocalPosition = upper.localPosition,
                upperLengthM = Vector3.Distance(upperPosition, elbowPosition),
                forearmLengthM = Vector3.Distance(elbowPosition, wristPosition)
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
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "GAME03-ARM-ONLY-R1"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated Game03 real-rig per-channel bone readback\",\n" +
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
            File.WriteAllText(Path.Combine(directory, "game03-independent-joint-channel-readback.json"), json);
        }

        static void AssertSnapshotLengths(ArmSnapshot snapshot, UpperLimbArmGeometry geometry)
        {
            Assert.That(Mathf.Abs(snapshot.upperLengthM - geometry.upperArmLengthM),
                Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(Mathf.Abs(snapshot.forearmLengthM - geometry.forearmLengthM),
                Is.LessThanOrEqualTo(PositionToleranceM));
        }

        static float MaxLengthResidual(ArmSnapshot snapshot, UpperLimbArmGeometry geometry)
        {
            return Mathf.Max(Mathf.Abs(snapshot.upperLengthM - geometry.upperArmLengthM),
                Mathf.Abs(snapshot.forearmLengthM - geometry.forearmLengthM));
        }

        static float MaxJointAngleResidual(UpperLimbJointAngles expected, UpperLimbJointAngles actual)
        {
            float residual = 0f;
            for (int i = 0; i < 10; i++)
                residual = Mathf.Max(residual, Mathf.Abs(expected.Get(i) - actual.Get(i)));
            Assert.That(residual, Is.LessThanOrEqualTo(0.001f),
                "The accepted arm command must preserve all ten requested channels.");
            return residual;
        }

        static float AssertPoseRotationReadback(
            Transform bodyAnchor, Transform clavicle, Transform upperArm,
            Transform forearm, Transform wrist, UpperLimbKinematicPose expected, string side)
        {
            float clavicleResidualDeg = Quaternion.Angle(clavicle.rotation,
                bodyAnchor.rotation * expected.clavicleRotationBody);
            float upperResidualDeg = Quaternion.Angle(upperArm.rotation,
                bodyAnchor.rotation * expected.upperArmRotationBody);
            float forearmResidualDeg = Quaternion.Angle(forearm.rotation,
                bodyAnchor.rotation * expected.forearmRotationBody);
            float wristResidualDeg = Quaternion.Angle(wrist.rotation,
                bodyAnchor.rotation * expected.wristRotationBody);
            Assert.That(clavicleResidualDeg, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " clavicle FK rotation readback.");
            Assert.That(upperResidualDeg, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " upper-arm FK rotation readback.");
            Assert.That(forearmResidualDeg, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " forearm FK rotation readback.");
            Assert.That(wristResidualDeg, Is.LessThanOrEqualTo(RotationToleranceDeg), side + " wrist FK rotation readback.");
            return Mathf.Max(Mathf.Max(clavicleResidualDeg, upperResidualDeg),
                Mathf.Max(forearmResidualDeg, wristResidualDeg));
        }

        static void WriteEvidence(
            UpperLimbArmGeometry leftGeometry, UpperLimbArmGeometry rightGeometry,
            bool leftClamped, bool rightClamped,
            float leftRotationDeltaDeg, float rightRotationDeltaDeg,
            float leftShoulderShiftM, float rightShoulderShiftM,
            float leftJointAngleResidualDeg, float rightJointAngleResidualDeg,
            float leftPoseRotationResidualDeg, float rightPoseRotationResidualDeg,
            ArmSnapshot leftAfter, ArmSnapshot rightAfter)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "GAME03-ARM-ONLY-R1"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated arm-rig readback\",\n" +
                "  \"avatarPrefab\": \"Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab\",\n" +
                "  \"visibleScope\": \"clavicle-to-hand arm mesh only\",\n" +
                "  \"leftSupportedClavicle\": " + leftGeometry.supportsClavicleArticulation.ToString().ToLowerInvariant() + ",\n" +
                "  \"rightSupportedClavicle\": " + rightGeometry.supportsClavicleArticulation.ToString().ToLowerInvariant() + ",\n" +
                "  \"leftInputClamped\": " + leftClamped.ToString().ToLowerInvariant() + ",\n" +
                "  \"rightInputClamped\": " + rightClamped.ToString().ToLowerInvariant() + ",\n" +
                "  \"leftClavicleRotationDeltaDeg\": " + Number(leftRotationDeltaDeg) + ",\n" +
                "  \"rightClavicleRotationDeltaDeg\": " + Number(rightRotationDeltaDeg) + ",\n" +
                "  \"leftShoulderPointShiftM\": " + Number(leftShoulderShiftM) + ",\n" +
                "  \"rightShoulderPointShiftM\": " + Number(rightShoulderShiftM) + ",\n" +
                "  \"maxLeftJointAngleReadbackResidualDeg\": " + Number(leftJointAngleResidualDeg) + ",\n" +
                "  \"maxRightJointAngleReadbackResidualDeg\": " + Number(rightJointAngleResidualDeg) + ",\n" +
                "  \"maxLeftFkBoneRotationResidualDeg\": " + Number(leftPoseRotationResidualDeg) + ",\n" +
                "  \"maxRightFkBoneRotationResidualDeg\": " + Number(rightPoseRotationResidualDeg) + ",\n" +
                "  \"maxSegmentLengthResidualM\": " + Number(Mathf.Max(
                    MaxLengthResidual(leftAfter, leftGeometry), MaxLengthResidual(rightAfter, rightGeometry))) + "\n" +
                "}\n";
            File.WriteAllText(Path.Combine(directory, "game03-arm-only-runtime.json"), json);
        }

        static string Number(float value) => value.ToString("F9", CultureInfo.InvariantCulture);

        struct ArmSnapshot
        {
            public Quaternion clavicleRotation;
            public Quaternion upperRotation;
            public Quaternion forearmRotation;
            public Quaternion wristRotation;
            public Vector3 upperPosition;
            public Vector3 elbowPosition;
            public Vector3 wristPosition;
            public Vector3 upperLocalPosition;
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
