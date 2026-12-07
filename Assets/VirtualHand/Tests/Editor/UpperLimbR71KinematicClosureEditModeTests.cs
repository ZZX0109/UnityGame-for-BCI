#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbR71KinematicClosureEditModeTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const float PositionToleranceM = UpperLimbKinematics.ElbowPoleConvergenceToleranceMeters;
        const float SegmentLengthToleranceM = 0.0005f;
        const float RotationNumericToleranceDeg = 0.01f;
        const float NonTargetPositionToleranceM = 0.00001f;

        [Test]
        public void SavedGame03RigClosesForwardKinematicsAcrossBilateralJointExcitations()
        {
            var samples = new List<R71ClosureSample>();
            SeatedHandSide[] sides = { SeatedHandSide.Left, SeatedHandSide.Right };
            foreach (SeatedHandSide side in sides)
                for (int channel = 0; channel < 10; channel++)
                    samples.Add(MeasureOneChannel(side, channel));

            R71ClosureEvidence evidence = BuildEvidence(samples);
            WriteEvidence(evidence);
            Assert.Greater(evidence.measuredSamples, 0, "No bound-rig anatomical channels were measured.");
            Assert.AreEqual(20, evidence.requestedSamples, "Both sides and all ten named channels must be considered.");
            foreach (R71ClosureSample sample in samples)
            {
                if (sample.skipped)
                    continue;
                string label = sample.side + " channel " + sample.channel + " (" + sample.joint + ")";
                Assert.IsTrue(sample.accepted, label + " was not accepted: " + sample.failure);
                Assert.IsFalse(sample.wasClamped, label + " was unexpectedly clamped.");
                Assert.That(sample.shoulderPositionErrorM, Is.LessThanOrEqualTo(PositionToleranceM), label + " shoulder FK position mismatch.");
                Assert.That(sample.elbowPositionErrorM, Is.LessThanOrEqualTo(PositionToleranceM), label + " elbow FK position mismatch.");
                Assert.That(sample.wristPositionErrorM, Is.LessThanOrEqualTo(PositionToleranceM), label + " wrist FK position mismatch.");
                Assert.That(sample.upperArmLengthErrorM, Is.LessThanOrEqualTo(SegmentLengthToleranceM), label + " upper-arm length drift.");
                Assert.That(sample.forearmLengthErrorM, Is.LessThanOrEqualTo(SegmentLengthToleranceM), label + " forearm length drift.");
                Assert.That(sample.shoulderRotationErrorDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg), label + " upper-arm quaternion mismatch.");
                Assert.That(sample.elbowRotationErrorDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg), label + " forearm quaternion mismatch.");
                Assert.That(sample.wristRotationErrorDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg), label + " wrist quaternion mismatch.");
                Assert.That(sample.nonTargetPositionDriftM, Is.LessThanOrEqualTo(NonTargetPositionToleranceM), label + " moved the opposite arm.");
                Assert.That(sample.nonTargetRotationDriftDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg), label + " rotated the opposite arm.");
                Assert.IsTrue(sample.finite, label + " produced a non-finite bone pose.");
            }
        }

        static R71ClosureSample MeasureOneChannel(SeatedHandSide side, int channel)
        {
            var sample = new R71ClosureSample
            {
                side = side.ToString(),
                channel = channel,
                joint = JointName(channel),
                tolerancePositionM = PositionToleranceM,
                toleranceSegmentLengthM = SegmentLengthToleranceM,
                toleranceRotationDeg = RotationNumericToleranceDeg,
                toleranceNonTargetPositionM = NonTargetPositionToleranceM
            };
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The baseline Game03 full-body prefab is missing.");
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(instance);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body, "The saved prefab must retain its existing single bone writer.");
                Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
                SeatedHandSide otherSide = side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left;
                Assert.IsTrue(body.TryGetUpperLimbGeometry(otherSide, out _));
                sample.supportsClavicleArticulation = geometry.supportsClavicleArticulation;
                if (channel >= 7 && !geometry.supportsClavicleArticulation)
                {
                    sample.skipped = true;
                    sample.failure = "Saved rig has no bound clavicle transform for this channel.";
                    return sample;
                }

                BoneSet target = GetBones(body, side);
                BoneSet nonTarget = GetBones(body, otherSide);
                Vector3 nonTargetUpperBefore = nonTarget.upper.position;
                Vector3 nonTargetElbowBefore = nonTarget.elbow.position;
                Vector3 nonTargetWristBefore = nonTarget.wrist.position;
                Quaternion nonTargetUpperRotationBefore = nonTarget.upper.rotation;
                Quaternion nonTargetElbowRotationBefore = nonTarget.elbow.rotation;
                Quaternion nonTargetWristRotationBefore = nonTarget.wrist.rotation;

                float requestedAngle = ExcitationAngle(channel, side);
                UpperLimbJointAngles requested = UpperLimbJointAngles.Neutral.With(channel, requestedAngle);
                sample.requestedAngleDeg = requestedAngle;
                sample.accepted = body.TryApplyUpperLimbJointAngles(
                    side, requested, UpperLimbRomProfile.LabDefault,
                    out UpperLimbKinematicPose pose, out sample.wasClamped);
                if (!sample.accepted)
                {
                    sample.failure = "FullBodyPoseController rejected the FK pose.";
                    return sample;
                }

                Transform bodySpace = body.bodySpace ? body.bodySpace : body.transform;
                Vector3 expectedShoulder = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.shoulderPositionBodyM);
                Vector3 expectedElbow = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.elbowPositionBodyM);
                Vector3 expectedWrist = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.wristPositionBodyM);
                Quaternion expectedUpperRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, pose.upperArmRotationBody);
                Quaternion expectedForearmRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, pose.forearmRotationBody);
                Quaternion expectedWristRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, pose.wristRotationBody);

                sample.shoulderPositionErrorM = Vector3.Distance(target.upper.position, expectedShoulder);
                sample.elbowPositionErrorM = Vector3.Distance(target.elbow.position, expectedElbow);
                sample.wristPositionErrorM = Vector3.Distance(target.wrist.position, expectedWrist);
                sample.shoulderRotationErrorDeg = Quaternion.Angle(target.upper.rotation, expectedUpperRotation);
                sample.elbowRotationErrorDeg = Quaternion.Angle(target.elbow.rotation, expectedForearmRotation);
                sample.wristRotationErrorDeg = Quaternion.Angle(target.wrist.rotation, expectedWristRotation);
                sample.upperArmLengthErrorM = Mathf.Abs(Vector3.Distance(target.upper.position, target.elbow.position) - geometry.upperArmLengthM);
                sample.forearmLengthErrorM = Mathf.Abs(Vector3.Distance(target.elbow.position, target.wrist.position) - geometry.forearmLengthM);
                sample.nonTargetPositionDriftM = Mathf.Max(
                    Vector3.Distance(nonTargetUpperBefore, nonTarget.upper.position),
                    Vector3.Distance(nonTargetElbowBefore, nonTarget.elbow.position),
                    Vector3.Distance(nonTargetWristBefore, nonTarget.wrist.position));
                sample.nonTargetRotationDriftDeg = Mathf.Max(
                    Quaternion.Angle(nonTargetUpperRotationBefore, nonTarget.upper.rotation),
                    Quaternion.Angle(nonTargetElbowRotationBefore, nonTarget.elbow.rotation),
                    Quaternion.Angle(nonTargetWristRotationBefore, nonTarget.wrist.rotation));
                sample.finite = IsFinite(target.upper.position) && IsFinite(target.elbow.position) && IsFinite(target.wrist.position) &&
                    IsFinite(target.upper.rotation) && IsFinite(target.elbow.rotation) && IsFinite(target.wrist.rotation);
                if (!sample.finite)
                    sample.failure = "A driven bone pose was non-finite.";
                return sample;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        static float ExcitationAngle(int channel, SeatedHandSide side)
        {
            float mirror = side == SeatedHandSide.Left ? 1f : -1f;
            switch (channel)
            {
                case 0: return 40f;
                case 1: return 15f * mirror;
                case 2: return -20f * mirror;
                case 3: return 65f;
                case 4: return 30f * mirror;
                case 5: return 25f;
                case 6: return -12f * mirror;
                case 7: return 10f * mirror;
                case 8: return 8f * mirror;
                case 9: return -10f * mirror;
                default: throw new ArgumentOutOfRangeException(nameof(channel));
            }
        }

        static string JointName(int channel)
        {
            switch (channel)
            {
                case 0: return "shoulderFlexion";
                case 1: return "shoulderAbduction";
                case 2: return "shoulderRotation";
                case 3: return "elbowFlexion";
                case 4: return "forearmPronation";
                case 5: return "wristFlexion";
                case 6: return "wristDeviation";
                case 7: return "clavicleProtraction";
                case 8: return "clavicleElevation";
                case 9: return "clavicleAxialRotation";
                default: return "unknown";
            }
        }

        static BoneSet GetBones(FullBodyPoseController body, SeatedHandSide side) => side == SeatedHandSide.Left
            ? new BoneSet { upper = body.leftUpperArm, elbow = body.leftElbow, wrist = body.leftWrist }
            : new BoneSet { upper = body.rightUpperArm, elbow = body.rightElbow, wrist = body.rightWrist };

        static R71ClosureEvidence BuildEvidence(List<R71ClosureSample> samples)
        {
            var evidence = new R71ClosureEvidence
            {
                schemaVersion = 1,
                baselineCommit = "a81d91da6f3ee6b8f5246f19b437a3178a0f04cd",
                prefabPath = FullBodyPrefabPath,
                requestedSamples = samples.Count,
                positionToleranceM = PositionToleranceM,
                segmentLengthToleranceM = SegmentLengthToleranceM,
                rotationNumericToleranceDeg = RotationNumericToleranceDeg,
                nonTargetPositionToleranceM = NonTargetPositionToleranceM,
                toleranceBasis = "1 mm existing software FK/pole integration tolerance; 0.5 mm R58 segment-length check; 10 micrometre R58 non-target drift check; quaternion identity numeric tolerance only. None are clinical thresholds."
            };
            float shoulder = 0f, elbow = 0f, wrist = 0f, upperLength = 0f, forearmLength = 0f;
            float upperRotation = 0f, forearmRotation = 0f, wristRotation = 0f, oppositePosition = 0f, oppositeRotation = 0f;
            foreach (R71ClosureSample sample in samples)
            {
                if (sample.skipped) { evidence.skippedSamples++; continue; }
                evidence.measuredSamples++;
                shoulder = Mathf.Max(shoulder, sample.shoulderPositionErrorM);
                elbow = Mathf.Max(elbow, sample.elbowPositionErrorM);
                wrist = Mathf.Max(wrist, sample.wristPositionErrorM);
                upperLength = Mathf.Max(upperLength, sample.upperArmLengthErrorM);
                forearmLength = Mathf.Max(forearmLength, sample.forearmLengthErrorM);
                upperRotation = Mathf.Max(upperRotation, sample.shoulderRotationErrorDeg);
                forearmRotation = Mathf.Max(forearmRotation, sample.elbowRotationErrorDeg);
                wristRotation = Mathf.Max(wristRotation, sample.wristRotationErrorDeg);
                oppositePosition = Mathf.Max(oppositePosition, sample.nonTargetPositionDriftM);
                oppositeRotation = Mathf.Max(oppositeRotation, sample.nonTargetRotationDriftDeg);
            }
            evidence.samples = samples.ToArray();
            evidence.maximumShoulderPositionErrorM = shoulder;
            evidence.maximumElbowPositionErrorM = elbow;
            evidence.maximumWristPositionErrorM = wrist;
            evidence.maximumUpperArmLengthErrorM = upperLength;
            evidence.maximumForearmLengthErrorM = forearmLength;
            evidence.maximumUpperArmRotationErrorDeg = upperRotation;
            evidence.maximumForearmRotationErrorDeg = forearmRotation;
            evidence.maximumWristRotationErrorDeg = wristRotation;
            evidence.maximumOppositeArmPositionDriftM = oppositePosition;
            evidence.maximumOppositeArmRotationDriftDeg = oppositeRotation;
            evidence.softwareRigOnly = true;
            return evidence;
        }

        static void WriteEvidence(R71ClosureEvidence evidence)
        {
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_UPPER_LIMB_EVIDENCE_DIR");
            if (string.IsNullOrEmpty(directory))
                directory = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "evidence", "R71");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "fk-rig-closure-editmode.json"),
                JsonUtility.ToJson(evidence, true), new System.Text.UTF8Encoding(false));
        }

        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsFinite(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        struct BoneSet { public Transform upper; public Transform elbow; public Transform wrist; }

        [Serializable]
        sealed class R71ClosureEvidence
        {
            public int schemaVersion;
            public string baselineCommit;
            public string prefabPath;
            public int requestedSamples;
            public int measuredSamples;
            public int skippedSamples;
            public float positionToleranceM;
            public float segmentLengthToleranceM;
            public float rotationNumericToleranceDeg;
            public float nonTargetPositionToleranceM;
            public string toleranceBasis;
            public float maximumShoulderPositionErrorM;
            public float maximumElbowPositionErrorM;
            public float maximumWristPositionErrorM;
            public float maximumUpperArmLengthErrorM;
            public float maximumForearmLengthErrorM;
            public float maximumUpperArmRotationErrorDeg;
            public float maximumForearmRotationErrorDeg;
            public float maximumWristRotationErrorDeg;
            public float maximumOppositeArmPositionDriftM;
            public float maximumOppositeArmRotationDriftDeg;
            public bool softwareRigOnly;
            public R71ClosureSample[] samples;
        }

        [Serializable]
        struct R71ClosureSample
        {
            public string side;
            public int channel;
            public string joint;
            public float requestedAngleDeg;
            public bool supportsClavicleArticulation;
            public bool skipped;
            public bool accepted;
            public bool wasClamped;
            public bool finite;
            public string failure;
            public float shoulderPositionErrorM;
            public float elbowPositionErrorM;
            public float wristPositionErrorM;
            public float upperArmLengthErrorM;
            public float forearmLengthErrorM;
            public float shoulderRotationErrorDeg;
            public float elbowRotationErrorDeg;
            public float wristRotationErrorDeg;
            public float nonTargetPositionDriftM;
            public float nonTargetRotationDriftDeg;
            public float tolerancePositionM;
            public float toleranceSegmentLengthM;
            public float toleranceRotationDeg;
            public float toleranceNonTargetPositionM;
        }
    }
}
#endif
