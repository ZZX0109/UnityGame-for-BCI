#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbAxisCalibrationTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string BodyCoordinateConvention =
            "pelvis-origin/metres/+X-wearer-right/+Y-up/+Z-forward";

        [Test]
        public void SavedGame03RigReportsUncalibratedAxesAsRigDerivedApproximation()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The saved Game03 full-body prefab is required for B2 axis audit.");
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(instance);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body, "B2 must inspect the real saved-prefab bone writer.");
                Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry left));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry right));

                Assert.AreEqual(UpperLimbAxisCalibrationProvenance.RigDerivedApproximation,
                    left.axisCalibrationProvenance);
                Assert.AreEqual(UpperLimbAxisCalibrationProvenance.RigDerivedApproximation,
                    right.axisCalibrationProvenance);
                Assert.IsFalse(left.HasAnatomicallyCalibratedAxes);
                Assert.IsFalse(right.HasAnatomicallyCalibratedAxes);
                Assert.AreEqual("Neuralife.FullBodyPoseController.RigDerivedAxes.v1",
                    left.axisCalibrationId);
                Assert.AreEqual("Neuralife.FullBodyPoseController.RigDerivedAxes.v1",
                    right.axisCalibrationId);
                Assert.AreEqual(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                    left.upperArmLengthM, 0.00001f);
                Assert.AreEqual(Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                    left.forearmLengthM, 0.00001f);

                B2AxisAuditEvidence evidence = CaptureEvidence(body, instance.transform);
                WriteEvidence(evidence);
                Assert.AreEqual(2, evidence.sides.Length);
                Assert.IsTrue(evidence.bodySpaceConventionId == BodyCoordinateConvention);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void SideCalibrationsOverrideOnlyTheirOwnSavedRigAxesAndKeepSource()
        {
            GameObject bodyObject = InstantiateSavedBody();
            try
            {
                FullBodyPoseController body = bodyObject.GetComponentInChildren<FullBodyPoseController>(true);
                UpperLimbSideAxisCalibration leftCalibration = CreateCalibration(
                    "B2.EditMode.Left", Vector3.left);
                UpperLimbSideAxisCalibration rightCalibration = CreateCalibration(
                    "B2.EditMode.Right", Vector3.right);
                body.leftJointAxisCalibration = leftCalibration;
                body.rightJointAxisCalibration = rightCalibration;
                Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));

                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry left), body.LastUpperLimbAxisCalibrationError);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry right), body.LastUpperLimbAxisCalibrationError);
                Assert.AreEqual(Vector3.left, left.shoulderFlexionAxisBody);
                Assert.AreEqual(Vector3.right, right.shoulderFlexionAxisBody);
                Assert.AreEqual("B2.EditMode.Left", left.axisCalibrationId);
                Assert.AreEqual("B2.EditMode.Right", right.axisCalibrationId);
                Assert.AreEqual("SyntheticEditModeAxisFixture", left.axisCalibrationEvidenceReference);
                Assert.AreEqual(UpperLimbAxisCalibrationProvenance.ManualEdit,
                    left.axisCalibrationProvenance);
                Assert.IsFalse(left.HasAnatomicallyCalibratedAxes,
                    "A manual axis fixture is not anatomical-landmark evidence.");
            }
            finally
            {
                Object.DestroyImmediate(bodyObject);
            }
        }

        [Test]
        public void CalibratedAxesRejectMissingProvenanceAndDegenerateMovementAxes()
        {
            UpperLimbSideAxisCalibration calibration = CreateCalibration("B2.Valid", Vector3.left);
            Assert.IsTrue(calibration.TryNormalize(out UpperLimbSideAxisCalibration normalized,
                out string validError), validError);
            Assert.AreEqual(1f, normalized.wristFlexionAxisLocal.magnitude, 0.000001f);

            calibration.evidenceReference = string.Empty;
            Assert.IsFalse(calibration.TryNormalize(out _, out string missingEvidenceError));
            Assert.IsNotEmpty(missingEvidenceError);

            calibration = CreateCalibration("B2.Degenerate", Vector3.left);
            calibration.wristDeviationAxisLocal = calibration.wristFlexionAxisLocal;
            Assert.IsFalse(calibration.TryNormalize(out _, out string parallelAxisError));
            Assert.IsNotEmpty(parallelAxisError);

            calibration = CreateCalibration("B2.Zero", Vector3.left);
            calibration.elbowFlexionAxisBody = Vector3.zero;
            Assert.IsFalse(calibration.TryNormalize(out _, out string zeroAxisError));
            Assert.IsNotEmpty(zeroAxisError);
        }

        static GameObject InstantiateSavedBody()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The saved Game03 full-body prefab is required.");
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(instance);
            FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(body);
            return instance;
        }

        static UpperLimbSideAxisCalibration CreateCalibration(string id, Vector3 flexionAxis) =>
            new UpperLimbSideAxisCalibration
            {
                enabled = true,
                provenance = UpperLimbAxisCalibrationProvenance.ManualEdit,
                calibrationId = id,
                evidenceReference = "SyntheticEditModeAxisFixture",
                shoulderFlexionAxisBody = flexionAxis,
                shoulderAbductionAxisBody = Vector3.forward,
                shoulderRotationAxisBody = Vector3.down,
                elbowFlexionAxisBody = Vector3.right,
                forearmLongAxisLocal = Vector3.down,
                wristFlexionAxisLocal = Vector3.left,
                wristDeviationAxisLocal = Vector3.forward,
                clavicleProtractionAxisBody = Vector3.down,
                clavicleElevationAxisBody = Vector3.forward,
                clavicleAxialRotationAxisBody = Vector3.right
            };

        static B2AxisAuditEvidence CaptureEvidence(FullBodyPoseController body, Transform rigRoot)
        {
            List<string> modelBoneNames = new List<string>();
            bool hasScapulaNamedTransform = false;
            bool hasRadiusNamedTransform = false;
            bool hasUlnaNamedTransform = false;
            Transform[] transforms = rigRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                string name = transforms[i].name;
                string lower = name.ToLowerInvariant();
                bool relevant = lower.Contains("clavicle") || lower.Contains("scapula") ||
                    lower.Contains("radius") || lower.Contains("ulna") || lower.Contains("upperarm") ||
                    lower.Contains("lowerarm") || lower.Contains("wrist") || lower.Contains("hand_");
                if (!relevant) continue;
                modelBoneNames.Add(name);
                hasScapulaNamedTransform |= lower.Contains("scapula");
                hasRadiusNamedTransform |= lower.Contains("radius");
                hasUlnaNamedTransform |= lower.Contains("ulna");
            }

            return new B2AxisAuditEvidence
            {
                schemaVersion = 1,
                bodyPrefabPath = FullBodyPrefabPath,
                bodyPrefabGuid = AssetDatabase.AssetPathToGUID(FullBodyPrefabPath),
                bodySpaceConventionId = BodyCoordinateConvention,
                rotationRepresentation = "Unity Quaternion x,y,z,w; FK uses quaternion axis-angle composition",
                sourceReference = "ISB-Wu-2005-Part-II; local anatomical frames require landmark, calibration-movement, or documented approximation mapping",
                modelBoneNames = modelBoneNames.ToArray(),
                hasScapulaNamedTransform = hasScapulaNamedTransform,
                hasRadiusNamedTransform = hasRadiusNamedTransform,
                hasUlnaNamedTransform = hasUlnaNamedTransform,
                sides = new[]
                {
                    CaptureSide(body, SeatedHandSide.Left),
                    CaptureSide(body, SeatedHandSide.Right)
                }
            };
        }

        static B2AxisSideEvidence CaptureSide(FullBodyPoseController body, SeatedHandSide side)
        {
            Transform upper = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            Assert.IsTrue(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry),
                body.LastUpperLimbAxisCalibrationError);
            return new B2AxisSideEvidence
            {
                side = side.ToString(),
                shoulderBone = upper ? upper.name : string.Empty,
                elbowBone = elbow ? elbow.name : string.Empty,
                wristBone = wrist ? wrist.name : string.Empty,
                upperArmParentBone = upper && upper.parent ? upper.parent.name : string.Empty,
                elbowParentBone = elbow && elbow.parent ? elbow.parent.name : string.Empty,
                wristParentBone = wrist && wrist.parent ? wrist.parent.name : string.Empty,
                supportsClavicleArticulation = geometry.supportsClavicleArticulation,
                shoulderPositionBodyM = geometry.shoulderPositionBodyM,
                upperArmLengthM = geometry.upperArmLengthM,
                forearmLengthM = geometry.forearmLengthM,
                neutralUpperDirectionBody = geometry.neutralUpperDirectionBody,
                neutralForearmDirectionBody = geometry.neutralForearmDirectionBody,
                upperArmSegmentVectorLocalM = geometry.upperArmSegmentVectorLocalM,
                forearmSegmentVectorLocalM = geometry.forearmSegmentVectorLocalM,
                shoulderFlexionAxisBody = geometry.shoulderFlexionAxisBody,
                shoulderAbductionAxisBody = geometry.shoulderAbductionAxisBody,
                shoulderRotationAxisBody = geometry.shoulderRotationAxisBody,
                elbowFlexionAxisBody = geometry.elbowFlexionAxisBody,
                forearmLongAxisLocal = geometry.forearmLongAxisLocal,
                wristFlexionAxisLocal = geometry.wristFlexionAxisLocal,
                wristDeviationAxisLocal = geometry.wristDeviationAxisLocal,
                axisCalibrationProvenance = geometry.axisCalibrationProvenance.ToString(),
                axisCalibrationId = geometry.axisCalibrationId,
                axisCalibrationEvidenceReference = geometry.axisCalibrationEvidenceReference
            };
        }

        static void WriteEvidence(B2AxisAuditEvidence evidence)
        {
            string path = Path.Combine(Directory.GetCurrentDirectory(),
                "evidence/B2/axis-calibration/saved-game03-rig-editmode.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true),
                new System.Text.UTF8Encoding(false));
        }

        [Serializable]
        sealed class B2AxisAuditEvidence
        {
            public int schemaVersion;
            public string bodyPrefabPath;
            public string bodyPrefabGuid;
            public string bodySpaceConventionId;
            public string rotationRepresentation;
            public string sourceReference;
            public string[] modelBoneNames;
            public bool hasScapulaNamedTransform;
            public bool hasRadiusNamedTransform;
            public bool hasUlnaNamedTransform;
            public B2AxisSideEvidence[] sides;
        }

        [Serializable]
        sealed class B2AxisSideEvidence
        {
            public string side;
            public string shoulderBone;
            public string elbowBone;
            public string wristBone;
            public string upperArmParentBone;
            public string elbowParentBone;
            public string wristParentBone;
            public bool supportsClavicleArticulation;
            public Vector3 shoulderPositionBodyM;
            public float upperArmLengthM;
            public float forearmLengthM;
            public Vector3 neutralUpperDirectionBody;
            public Vector3 neutralForearmDirectionBody;
            public Vector3 upperArmSegmentVectorLocalM;
            public Vector3 forearmSegmentVectorLocalM;
            public Vector3 shoulderFlexionAxisBody;
            public Vector3 shoulderAbductionAxisBody;
            public Vector3 shoulderRotationAxisBody;
            public Vector3 elbowFlexionAxisBody;
            public Vector3 forearmLongAxisLocal;
            public Vector3 wristFlexionAxisLocal;
            public Vector3 wristDeviationAxisLocal;
            public string axisCalibrationProvenance;
            public string axisCalibrationId;
            public string axisCalibrationEvidenceReference;
        }
    }
}
#endif
