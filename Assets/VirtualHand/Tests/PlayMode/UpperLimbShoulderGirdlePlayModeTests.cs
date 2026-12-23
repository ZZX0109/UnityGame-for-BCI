using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// Verifies shoulder-girdle support on the saved Game04 arm rig without
    /// inventing clavicle or scapula motion when the corresponding bone is absent.
    /// </summary>
    public sealed class UpperLimbShoulderGirdlePlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string EvidencePath = "evidence/ARM-ONLY-R1/game04-shoulder-girdle-runtime.json";

        [UnityTest]
        public IEnumerator ActualRigMovesOnlyBoundClaviclesAndNeverFakesGirdleMotion()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null);
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null);
            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorStart = bodySpace.position;
            Quaternion anchorRotationStart = bodySpace.rotation;
            var report = new ShoulderGirdleRuntimeReport
            {
                simulatedSoftwareOnly = true,
                scene = ScenePath,
                evidenceType = "Unity actual Game04 arm-rig shoulder-girdle binding readback"
            };

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Assert.That(body.TryGetUpperLimbGeometry(side,
                    out UpperLimbArmGeometry geometry), Is.True);
                Transform upperArm = side == SeatedHandSide.Left
                    ? body.leftUpperArm : body.rightUpperArm;
                Transform oppositeUpperArm = side == SeatedHandSide.Left
                    ? body.rightUpperArm : body.leftUpperArm;
                Transform boundClavicle = geometry.supportsClavicleArticulation
                    ? upperArm.parent : null;
                Assert.That(upperArm, Is.Not.Null);
                if (geometry.supportsClavicleArticulation)
                {
                    Assert.That(boundClavicle, Is.Not.Null);
                    Assert.That(upperArm.parent, Is.SameAs(boundClavicle));
                }

                UpperLimbJointAngles start = side == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                UpperLimbJointAngles target = start;
                target.clavicleProtractionDeg += 4f;
                UpperLimbJointAngles clampedTarget = controller.romProfile.Clamp(
                    target, out bool profileClamped);
                Assert.That(profileClamped, Is.False);

                Vector3 upperArmLocalPositionStart = upperArm.localPosition;
                Quaternion upperArmLocalRotationStart = upperArm.localRotation;
                Vector3 clavicleLocalPositionStart = boundClavicle
                    ? boundClavicle.localPosition : Vector3.zero;
                Quaternion clavicleLocalRotationStart = boundClavicle
                    ? boundClavicle.localRotation : Quaternion.identity;
                Vector3 upperArmWorldPositionStart = upperArm.position;
                Quaternion upperArmWorldRotationStart = upperArm.rotation;
                Vector3 oppositeUpperArmPositionStart = oppositeUpperArm.position;

                bool accepted = controller.TrySetJointAngles(side, clampedTarget,
                    out UpperLimbJointAngles acceptedTarget, out bool wasClamped);
                float clavicleRotationDeltaDeg = 0f;
                bool reachedTarget = false;
                UpperLimbMotionFrame lastFrame = default;
                bool hasLastFrame = false;
                if (geometry.supportsClavicleArticulation)
                {
                    Assert.That(accepted, Is.True, controller.LastAdmissionError);
                    Assert.That(wasClamped, Is.False);
                    Assert.That(acceptedTarget.ApproximatelyEquals(clampedTarget, 0.001f), Is.True);
                    for (int i = 0; i < 1200; i++)
                    {
                        yield return null;
                        if (!controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame))
                            continue;
                        lastFrame = frame;
                        hasLastFrame = true;
                        UpperLimbJointAngles current = side == SeatedHandSide.Left
                            ? controller.LeftCurrent : controller.RightCurrent;
                        reachedTarget = current.ApproximatelyEquals(clampedTarget, 0.05f) &&
                            MaximumAbsolute(frame.jointVelocityDegS) < 0.5f;
                        if (reachedTarget) break;
                    }
                    Assert.That(reachedTarget, Is.True,
                        $"{side} did not settle at bound clavicle target: supported={geometry.supportsClavicleArticulation}, " +
                        $"bone='{boundClavicle.name}', accepted={accepted}, wasClamped={wasClamped}, " +
                        $"currentClavicle={(side == SeatedHandSide.Left ? controller.LeftCurrent.clavicleProtractionDeg : controller.RightCurrent.clavicleProtractionDeg):F3}, " +
                        $"targetClavicle={clampedTarget.clavicleProtractionDeg:F3}, " +
                        $"velocity={(hasLastFrame ? MaximumAbsolute(lastFrame.jointVelocityDegS) : -1f):F3}, " +
                        $"clavicleVelocity={(hasLastFrame ? lastFrame.jointVelocityDegS.clavicleProtractionDeg : -1f):F3}, " +
                        $"collision={(hasLastFrame ? lastFrame.collisionStatus.ToString() : "no-frame")}, " +
                        $"limited={controller.CollisionMotionLimited}, error='{controller.LastAdmissionError}'.");
                    clavicleRotationDeltaDeg = Quaternion.Angle(
                        clavicleLocalRotationStart, boundClavicle.localRotation);
                    Assert.That(clavicleRotationDeltaDeg, Is.GreaterThan(0.1f),
                        side + " had a bound clavicle but the writer did not rotate it.");
                    Assert.That(Vector3.Distance(upperArmLocalPositionStart, upperArm.localPosition),
                        Is.LessThan(0.0001f), "The upper-arm root must not be translated to fake clavicle motion.");
                    Assert.That(Vector3.Distance(clavicleLocalPositionStart, boundClavicle.localPosition),
                        Is.LessThan(0.0001f), "The clavicle bone position must remain authored.");

                    Assert.That(controller.TrySetJointAngles(side, start, out _, out _),
                        Is.True, controller.LastAdmissionError);
                    bool restored = false;
                    for (int i = 0; i < 1200; i++)
                    {
                        yield return null;
                        if (!controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame))
                            continue;
                        UpperLimbJointAngles current = side == SeatedHandSide.Left
                            ? controller.LeftCurrent : controller.RightCurrent;
                        restored = current.ApproximatelyEquals(start, 0.05f) &&
                            MaximumAbsolute(frame.jointVelocityDegS) < 0.5f;
                        if (restored) break;
                    }
                    Assert.That(restored, Is.True, side + " failed to return to its original arm pose.");
                }
                else
                {
                    Assert.That(accepted, Is.False,
                        "Clavicle input must be rejected when this avatar has no bound clavicle bone.");
                    StringAssert.Contains("no bound clavicle bone", controller.LastAdmissionError.ToLowerInvariant());
                    UpperLimbJointAngles current = side == SeatedHandSide.Left
                        ? controller.LeftCurrent : controller.RightCurrent;
                    Assert.That(current.ApproximatelyEquals(start, 0.0001f), Is.True,
                        "A rejected clavicle command must not partially mutate joint state.");
                    Assert.That(Vector3.Distance(upperArmWorldPositionStart, upperArm.position),
                        Is.LessThan(0.0001f));
                    Assert.That(Quaternion.Angle(upperArmWorldRotationStart, upperArm.rotation),
                        Is.LessThan(0.01f));
                }

                Assert.That(Vector3.Distance(oppositeUpperArmPositionStart, oppositeUpperArm.position),
                    Is.LessThan(0.0001f), "A one-side girdle command moved the opposite arm.");
                Assert.That(Vector3.Distance(anchorStart, bodySpace.position), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(anchorRotationStart, bodySpace.rotation), Is.LessThan(0.01f));
                report.sides.Add(new ShoulderGirdleSideRuntimeResult
                {
                    side = side.ToString(),
                    supportsClavicleArticulation = geometry.supportsClavicleArticulation,
                    clavicleBoneName = boundClavicle ? boundClavicle.name : string.Empty,
                    clavicleCommandAccepted = accepted,
                    targetReached = reachedTarget,
                    clavicleRotationDeltaDeg = clavicleRotationDeltaDeg,
                    upperArmLocalPositionDriftM = Vector3.Distance(
                        upperArmLocalPositionStart, upperArm.localPosition),
                    clavicleLocalPositionDriftM = boundClavicle
                        ? Vector3.Distance(clavicleLocalPositionStart, boundClavicle.localPosition) : 0f
                });
            }

            foreach (Transform child in body.GetComponentsInChildren<Transform>(true))
            {
                if (child.name.IndexOf("scapula", StringComparison.OrdinalIgnoreCase) >= 0)
                    report.scapulaBoneNames.Add(child.name);
            }
            report.staticAnchorPositionDriftM = Vector3.Distance(anchorStart, bodySpace.position);
            report.staticAnchorRotationDriftDeg = Quaternion.Angle(anchorRotationStart, bodySpace.rotation);
            Assert.That(report.staticAnchorPositionDriftM, Is.LessThan(0.0001f));
            Assert.That(report.staticAnchorRotationDriftDeg, Is.LessThan(0.01f));
            WriteReport(report);
            yield return null;
        }

        static float MaximumAbsolute(UpperLimbJointAngles values)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++) maximum = Mathf.Max(maximum, Mathf.Abs(values.Get(i)));
            return maximum;
        }

        static void WriteReport(ShoulderGirdleRuntimeReport report)
        {
            string outputPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", EvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(report, true));
            Debug.Log("[UpperLimbShoulderGirdle] Runtime evidence saved: " + outputPath);
        }
    }

    [Serializable]
    public sealed class ShoulderGirdleRuntimeReport
    {
        public int schemaVersion = 1;
        public string evidenceType;
        public string scene;
        public List<ShoulderGirdleSideRuntimeResult> sides = new List<ShoulderGirdleSideRuntimeResult>();
        public List<string> scapulaBoneNames = new List<string>();
        public float staticAnchorPositionDriftM;
        public float staticAnchorRotationDriftDeg;
        public bool simulatedSoftwareOnly;
    }

    [Serializable]
    public sealed class ShoulderGirdleSideRuntimeResult
    {
        public string side;
        public bool supportsClavicleArticulation;
        public string clavicleBoneName;
        public bool clavicleCommandAccepted;
        public bool targetReached;
        public float clavicleRotationDeltaDeg;
        public float upperArmLocalPositionDriftM;
        public float clavicleLocalPositionDriftM;
    }
}
