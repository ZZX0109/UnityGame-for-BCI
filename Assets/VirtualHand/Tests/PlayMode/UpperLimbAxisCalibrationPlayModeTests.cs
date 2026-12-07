using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEngine;
using AmbientMode = UnityEngine.Rendering.AmbientMode;
using Object = UnityEngine.Object;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbAxisCalibrationPlayModeTests
    {
        const string BodyResource = "FirstPersonFullBody";
        const float PositionToleranceM = 0.0005f;
        const float RotationToleranceDeg = 0.02f;

        readonly List<GameObject> _ownedObjects = new List<GameObject>();
        GameObject _bodyObject;

        [UnityTest]
        public IEnumerator SideSpecificAxisCalibrationDrivesSavedBodyBonesAndExportsFrameEvidence()
        {
            GameObject bodyPrefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(bodyPrefab, "The saved FirstPersonFullBody resource is required.");
            _bodyObject = Object.Instantiate(bodyPrefab);
            _ownedObjects.Add(_bodyObject);
            FullBodyPoseController body = _bodyObject.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(body);

            body.leftJointAxisCalibration = CreateCalibration("B2.PlayMode.Left", Vector3.left,
                Vector3.forward * -1f, Vector3.up);
            body.rightJointAxisCalibration = CreateCalibration("B2.PlayMode.Right", Vector3.right,
                Vector3.forward, Vector3.down);
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                out UpperLimbArmGeometry leftGeometry), body.LastUpperLimbAxisCalibrationError);
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                out UpperLimbArmGeometry rightGeometry), body.LastUpperLimbAxisCalibrationError);
            Assert.AreEqual("B2.PlayMode.Left", leftGeometry.axisCalibrationId);
            Assert.AreEqual("B2.PlayMode.Right", rightGeometry.axisCalibrationId);
            Assert.AreEqual(UpperLimbAxisCalibrationProvenance.ManualEdit,
                leftGeometry.axisCalibrationProvenance);
            Assert.IsFalse(leftGeometry.HasAnatomicallyCalibratedAxes,
                "The synthetic axis fixture is not anatomical measurement evidence.");

            UpperLimbJointAngles leftInput = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 16f,
                shoulderAbductionDeg = 9f,
                shoulderRotationDeg = 6f,
                elbowFlexionDeg = 24f,
                forearmPronationDeg = 12f,
                wristFlexionDeg = 8f,
                wristDeviationDeg = 5f
            };
            UpperLimbJointAngles rightInput = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 13f,
                shoulderAbductionDeg = -8f,
                shoulderRotationDeg = -5f,
                elbowFlexionDeg = 21f,
                forearmPronationDeg = -10f,
                wristFlexionDeg = -7f,
                wristDeviationDeg = -4f
            };

            ArmSnapshot rightBeforeLeft = CaptureArm(body, SeatedHandSide.Right);
            Assert.IsTrue(body.TryApplyUpperLimbJointAngles(SeatedHandSide.Left, leftInput,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose leftPose, out bool leftClamped));
            Assert.IsFalse(leftClamped);
            ArmSnapshot leftAfterLeft = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterLeft = CaptureArm(body, SeatedHandSide.Right);
            ArmSnapshot leftBeforeRight = CaptureArm(body, SeatedHandSide.Left);
            Assert.IsTrue(body.TryApplyUpperLimbJointAngles(SeatedHandSide.Right, rightInput,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose rightPose, out bool rightClamped));
            Assert.IsFalse(rightClamped);
            ArmSnapshot leftAfterRight = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterRight = CaptureArm(body, SeatedHandSide.Right);

            Assert.That(MeasurePoseResidual(body, SeatedHandSide.Left, leftPose).maximumPositionErrorM,
                Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(MeasurePoseResidual(body, SeatedHandSide.Left, leftPose).maximumRotationErrorDeg,
                Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(MeasurePoseResidual(body, SeatedHandSide.Right, rightPose).maximumPositionErrorM,
                Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(MeasurePoseResidual(body, SeatedHandSide.Right, rightPose).maximumRotationErrorDeg,
                Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(MeasureArmDrift(rightBeforeLeft, rightAfterLeft).maximumPositionM,
                Is.LessThanOrEqualTo(PositionToleranceM), "Left-side input must not move right bones.");
            Assert.That(MeasureArmDrift(rightBeforeLeft, rightAfterLeft).maximumRotationDeg,
                Is.LessThanOrEqualTo(RotationToleranceDeg), "Left-side input must not rotate right bones.");
            Assert.That(MeasureArmDrift(leftAfterLeft, leftAfterRight).maximumPositionM,
                Is.LessThanOrEqualTo(PositionToleranceM), "Right-side calibration must not move left bones.");
            Assert.That(MeasureArmDrift(leftBeforeRight, leftAfterRight).maximumRotationDeg,
                Is.LessThanOrEqualTo(RotationToleranceDeg), "Right-side input must not rotate left bones.");
            Assert.That(MeasureArmDrift(rightAfterLeft, rightAfterRight).maximumPositionM,
                Is.GreaterThan(0f), "The right-side target must move the right bones.");
            Assert.That(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                Is.EqualTo(leftGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightElbow.position, body.rightWrist.position),
                Is.EqualTo(rightGeometry.forearmLengthM).Within(PositionToleranceM));

            B2PlayModeEvidence evidence = BuildEvidence(leftGeometry, rightGeometry,
                leftInput, rightInput, leftPose, rightPose);
            evidence.maximumPositionErrorM = Mathf.Max(
                MeasurePoseResidual(body, SeatedHandSide.Left, leftPose).maximumPositionErrorM,
                MeasurePoseResidual(body, SeatedHandSide.Right, rightPose).maximumPositionErrorM);
            evidence.maximumRotationErrorDeg = Mathf.Max(
                MeasurePoseResidual(body, SeatedHandSide.Left, leftPose).maximumRotationErrorDeg,
                MeasurePoseResidual(body, SeatedHandSide.Right, rightPose).maximumRotationErrorDeg);
            evidence.leftDriftAfterRightInputM = MeasureArmDrift(leftAfterLeft, leftAfterRight).maximumPositionM;
            evidence.leftRotationDriftAfterRightInputDeg =
                MeasureArmDrift(leftBeforeRight, leftAfterRight).maximumRotationDeg;
            evidence.rightDriftAfterLeftInputM = MeasureArmDrift(rightBeforeLeft, rightAfterLeft).maximumPositionM;
            evidence.rightRotationDriftAfterLeftInputDeg =
                MeasureArmDrift(rightBeforeLeft, rightAfterLeft).maximumRotationDeg;
            evidence.rightMotionOnRightInputM = MeasureArmDrift(rightAfterLeft, rightAfterRight).maximumPositionM;
            evidence.screenshotPath = CaptureAxisScreenshot(body, leftGeometry, rightGeometry);
            WriteEvidence(evidence);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
            for (int i = _ownedObjects.Count - 1; i >= 0; i--)
                if (_ownedObjects[i]) Object.Destroy(_ownedObjects[i]);
            _ownedObjects.Clear();
        }

        static UpperLimbSideAxisCalibration CreateCalibration(
            string id, Vector3 flexion, Vector3 abduction, Vector3 shoulderRotation) =>
            new UpperLimbSideAxisCalibration
            {
                enabled = true,
                provenance = UpperLimbAxisCalibrationProvenance.ManualEdit,
                calibrationId = id,
                evidenceReference = "SyntheticRuntimeAxisFixture",
                shoulderFlexionAxisBody = flexion,
                shoulderAbductionAxisBody = abduction,
                shoulderRotationAxisBody = shoulderRotation,
                elbowFlexionAxisBody = Vector3.left,
                forearmLongAxisLocal = Vector3.up,
                wristFlexionAxisLocal = Vector3.left,
                wristDeviationAxisLocal = Vector3.forward,
                clavicleProtractionAxisBody = Vector3.down,
                clavicleElevationAxisBody = Vector3.forward,
                clavicleAxialRotationAxisBody = Vector3.right
            };

        static ArmSnapshot CaptureArm(FullBodyPoseController body, SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            Transform upper = left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = left ? body.leftElbow : body.rightElbow;
            Transform wrist = left ? body.leftWrist : body.rightWrist;
            return new ArmSnapshot
            {
                upperPosition = upper.position,
                elbowPosition = elbow.position,
                wristPosition = wrist.position,
                upperRotation = upper.rotation,
                elbowRotation = elbow.rotation,
                wristRotation = wrist.rotation
            };
        }

        static PoseResidual MeasurePoseResidual(
            FullBodyPoseController body, SeatedHandSide side, UpperLimbKinematicPose expected)
        {
            Transform space = body.bodySpace ? body.bodySpace : body.transform;
            bool left = side == SeatedHandSide.Left;
            Transform upper = left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = left ? body.leftElbow : body.rightElbow;
            Transform wrist = left ? body.leftWrist : body.rightWrist;
            Vector3 expectedShoulder = UpperLimbCoordinateFrames.BodyToWorldPosition(
                space, expected.shoulderPositionBodyM);
            Vector3 expectedElbow = UpperLimbCoordinateFrames.BodyToWorldPosition(
                space, expected.elbowPositionBodyM);
            Vector3 expectedWrist = UpperLimbCoordinateFrames.BodyToWorldPosition(
                space, expected.wristPositionBodyM);
            Quaternion expectedUpperRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(
                space, expected.upperArmRotationBody);
            Quaternion expectedForearmRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(
                space, expected.forearmRotationBody);
            Quaternion expectedWristRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(
                space, expected.wristRotationBody);
            return new PoseResidual
            {
                maximumPositionErrorM = Mathf.Max(
                    Vector3.Distance(upper.position, expectedShoulder),
                    Vector3.Distance(elbow.position, expectedElbow),
                    Vector3.Distance(wrist.position, expectedWrist)),
                maximumRotationErrorDeg = Mathf.Max(
                    Quaternion.Angle(upper.rotation, expectedUpperRotation),
                    Quaternion.Angle(elbow.rotation, expectedForearmRotation),
                    Quaternion.Angle(wrist.rotation, expectedWristRotation))
            };
        }

        static ArmDrift MeasureArmDrift(ArmSnapshot before, ArmSnapshot after) => new ArmDrift
        {
            maximumPositionM = Mathf.Max(
                Vector3.Distance(before.upperPosition, after.upperPosition),
                Vector3.Distance(before.elbowPosition, after.elbowPosition),
                Vector3.Distance(before.wristPosition, after.wristPosition)),
            maximumRotationDeg = Mathf.Max(
                Quaternion.Angle(before.upperRotation, after.upperRotation),
                Quaternion.Angle(before.elbowRotation, after.elbowRotation),
                Quaternion.Angle(before.wristRotation, after.wristRotation))
        };

        static B2PlayModeEvidence BuildEvidence(
            UpperLimbArmGeometry leftGeometry, UpperLimbArmGeometry rightGeometry,
            UpperLimbJointAngles leftInput, UpperLimbJointAngles rightInput,
            UpperLimbKinematicPose leftPose, UpperLimbKinematicPose rightPose)
        {
            return new B2PlayModeEvidence
            {
                schemaVersion = 1,
                unityVersion = Application.unityVersion,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                savedPrefabResource = BodyResource,
                bodySpaceConventionId = "pelvis-origin/metres/+X-wearer-right/+Y-up/+Z-forward",
                inputAxisProvenance = UpperLimbAxisCalibrationProvenance.ManualEdit.ToString(),
                syntheticFixture = true,
                leftCalibrationId = leftGeometry.axisCalibrationId,
                rightCalibrationId = rightGeometry.axisCalibrationId,
                leftUpperArmLengthM = leftGeometry.upperArmLengthM,
                leftForearmLengthM = leftGeometry.forearmLengthM,
                rightUpperArmLengthM = rightGeometry.upperArmLengthM,
                rightForearmLengthM = rightGeometry.forearmLengthM,
                leftShoulderFlexionAxisBody = leftGeometry.shoulderFlexionAxisBody,
                leftShoulderAbductionAxisBody = leftGeometry.shoulderAbductionAxisBody,
                leftShoulderRotationAxisBody = leftGeometry.shoulderRotationAxisBody,
                leftElbowFlexionAxisBody = leftGeometry.elbowFlexionAxisBody,
                leftForearmLongAxisLocal = leftGeometry.forearmLongAxisLocal,
                leftWristFlexionAxisLocal = leftGeometry.wristFlexionAxisLocal,
                leftWristDeviationAxisLocal = leftGeometry.wristDeviationAxisLocal,
                rightShoulderFlexionAxisBody = rightGeometry.shoulderFlexionAxisBody,
                rightShoulderAbductionAxisBody = rightGeometry.shoulderAbductionAxisBody,
                rightShoulderRotationAxisBody = rightGeometry.shoulderRotationAxisBody,
                rightElbowFlexionAxisBody = rightGeometry.elbowFlexionAxisBody,
                rightForearmLongAxisLocal = rightGeometry.forearmLongAxisLocal,
                rightWristFlexionAxisLocal = rightGeometry.wristFlexionAxisLocal,
                rightWristDeviationAxisLocal = rightGeometry.wristDeviationAxisLocal,
                leftInput = leftInput,
                rightInput = rightInput,
                leftShoulderPositionBodyM = leftPose.shoulderPositionBodyM,
                leftElbowPositionBodyM = leftPose.elbowPositionBodyM,
                leftWristPositionBodyM = leftPose.wristPositionBodyM,
                rightShoulderPositionBodyM = rightPose.shoulderPositionBodyM,
                rightElbowPositionBodyM = rightPose.elbowPositionBodyM,
                rightWristPositionBodyM = rightPose.wristPositionBodyM
            };
        }

        static string CaptureAxisScreenshot(FullBodyPoseController body,
            UpperLimbArmGeometry left, UpperLimbArmGeometry right)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return string.Empty;
            const int width = 1280;
            const int height = 720;
            Transform space = body.bodySpace ? body.bodySpace : body.transform;
            Vector3 center = (body.leftUpperArm.position + body.rightUpperArm.position +
                body.leftWrist.position + body.rightWrist.position) * 0.25f;
            GameObject cameraObject = new GameObject("B2 calibrated axis frame camera");
            GameObject lightObject = new GameObject("B2 calibrated axis frame light");
            GameObject linesRoot = new GameObject("B2 anatomical axis vectors (synthetic fixture)");
            Camera camera = cameraObject.AddComponent<Camera>();
            Light light = lightObject.AddComponent<Light>();
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            Material material = shader ? new Material(shader) : null;
            RenderTexture target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            AmbientMode ambientMode = RenderSettings.ambientMode;
            Color ambientSky = RenderSettings.ambientSkyColor;
            Color ambientEquator = RenderSettings.ambientEquatorColor;
            Color ambientGround = RenderSettings.ambientGroundColor;
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 42f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.transform.position = center + space.forward * 1.35f +
                    space.right * 0.45f + space.up * 0.035f;
                camera.transform.rotation = Quaternion.LookRotation(
                    center - camera.transform.position, space.up);
                light.type = LightType.Directional;
                light.intensity = 2.1f;
                light.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.48f, 0.52f, 0.60f);
                RenderSettings.ambientEquatorColor = new Color(0.34f, 0.34f, 0.38f);
                RenderSettings.ambientGroundColor = new Color(0.20f, 0.20f, 0.23f);
                if (material)
                {
                    Vector3 cameraForward = camera.transform.forward;
                    DrawAxis(linesRoot.transform, material, cameraForward,
                        UpperLimbCoordinateFrames.BodyToWorldPosition(space, left.shoulderPositionBodyM),
                        space.TransformDirection(left.shoulderFlexionAxisBody), new Color(1f, 0.25f, 0.2f));
                    DrawAxis(linesRoot.transform, material, cameraForward,
                        UpperLimbCoordinateFrames.BodyToWorldPosition(space, left.shoulderPositionBodyM),
                        space.TransformDirection(left.shoulderAbductionAxisBody), new Color(0.25f, 1f, 0.25f));
                    DrawAxis(linesRoot.transform, material, cameraForward,
                        UpperLimbCoordinateFrames.BodyToWorldPosition(space, left.shoulderPositionBodyM),
                        space.TransformDirection(left.shoulderRotationAxisBody), new Color(0.25f, 0.5f, 1f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.leftElbow.position,
                        space.TransformDirection(left.elbowFlexionAxisBody), new Color(1f, 0.85f, 0.2f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.leftElbow.position,
                        body.leftElbow.TransformDirection(left.forearmLongAxisLocal), new Color(0.2f, 0.95f, 1f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.leftWrist.position,
                        body.leftWrist.TransformDirection(left.wristFlexionAxisLocal), new Color(1f, 0.25f, 0.9f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.leftWrist.position,
                        body.leftWrist.TransformDirection(left.wristDeviationAxisLocal), new Color(1f, 0.5f, 0.15f));
                    DrawAxis(linesRoot.transform, material, cameraForward,
                        UpperLimbCoordinateFrames.BodyToWorldPosition(space, right.shoulderPositionBodyM),
                        space.TransformDirection(right.shoulderFlexionAxisBody), new Color(1f, 0.25f, 0.2f));
                    DrawAxis(linesRoot.transform, material, cameraForward,
                        UpperLimbCoordinateFrames.BodyToWorldPosition(space, right.shoulderPositionBodyM),
                        space.TransformDirection(right.shoulderAbductionAxisBody), new Color(0.25f, 1f, 0.25f));
                    DrawAxis(linesRoot.transform, material, cameraForward,
                        UpperLimbCoordinateFrames.BodyToWorldPosition(space, right.shoulderPositionBodyM),
                        space.TransformDirection(right.shoulderRotationAxisBody), new Color(0.25f, 0.5f, 1f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.rightElbow.position,
                        space.TransformDirection(right.elbowFlexionAxisBody), new Color(1f, 0.85f, 0.2f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.rightElbow.position,
                        body.rightElbow.TransformDirection(right.forearmLongAxisLocal), new Color(0.2f, 0.95f, 1f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.rightWrist.position,
                        body.rightWrist.TransformDirection(right.wristFlexionAxisLocal), new Color(1f, 0.25f, 0.9f));
                    DrawAxis(linesRoot.transform, material, cameraForward, body.rightWrist.position,
                        body.rightWrist.TransformDirection(right.wristDeviationAxisLocal), new Color(1f, 0.5f, 0.15f));
                }

                DrawAxisLegend(camera.transform);

                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                string path = Path.Combine(Directory.GetCurrentDirectory(),
                    "evidence/B2/axis-calibration/saved-rig-axis-frames.png");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToPNG());
                return "evidence/B2/axis-calibration/saved-rig-axis-frames.png";
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previous;
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientSkyColor = ambientSky;
                RenderSettings.ambientEquatorColor = ambientEquator;
                RenderSettings.ambientGroundColor = ambientGround;
                if (image) Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
                if (material) Object.DestroyImmediate(material);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(lightObject);
                Object.DestroyImmediate(linesRoot);
            }
        }

        static void DrawAxis(Transform parent, Material material, Vector3 cameraForward, Vector3 origin,
            Vector3 direction, Color color)
        {
            GameObject lineObject = new GameObject("Axis " + color);
            lineObject.transform.SetParent(parent, false);
            LineRenderer line = lineObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.alignment = LineAlignment.View;
            line.positionCount = 2;
            origin += cameraForward * 0.11f;
            line.SetPosition(0, origin - direction.normalized * 0.09f);
            line.SetPosition(1, origin + direction.normalized * 0.09f);
            line.startWidth = 0.012f;
            line.endWidth = 0.012f;
            line.startColor = color;
            line.endColor = color;
            line.sharedMaterial = material;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
        }

        static void DrawAxisLegend(Transform camera)
        {
            DrawAxisLegendEntry(camera, "Shoulder flexion", new Color(1f, 0.25f, 0.2f), 0.27f);
            DrawAxisLegendEntry(camera, "Shoulder abduction", new Color(0.25f, 1f, 0.25f), 0.22f);
            DrawAxisLegendEntry(camera, "Shoulder rotation", new Color(0.25f, 0.5f, 1f), 0.17f);
            DrawAxisLegendEntry(camera, "Elbow flexion", new Color(1f, 0.85f, 0.2f), 0.12f);
            DrawAxisLegendEntry(camera, "Forearm long axis", new Color(0.2f, 0.95f, 1f), 0.07f);
            DrawAxisLegendEntry(camera, "Wrist flexion", new Color(1f, 0.25f, 0.9f), 0.02f);
            DrawAxisLegendEntry(camera, "Wrist deviation", new Color(1f, 0.5f, 0.15f), -0.03f);
        }

        static void DrawAxisLegendEntry(Transform camera, string label, Color color, float y)
        {
            GameObject labelObject = new GameObject("Axis legend " + label);
            labelObject.transform.SetParent(camera, false);
            labelObject.transform.localPosition = new Vector3(-0.47f, y, 0.8f);
            TextMesh text = labelObject.AddComponent<TextMesh>();
            text.text = label;
            text.color = color;
            text.fontSize = 36;
            text.characterSize = 0.009f;
            text.anchor = TextAnchor.MiddleLeft;
            text.alignment = TextAlignment.Left;
        }

        static void WriteEvidence(B2PlayModeEvidence evidence)
        {
            string path = Path.Combine(Directory.GetCurrentDirectory(),
                "evidence/B2/axis-calibration/saved-rig-axis-playmode.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true),
                new System.Text.UTF8Encoding(false));
        }

        [Serializable]
        struct ArmSnapshot
        {
            public Vector3 upperPosition;
            public Vector3 elbowPosition;
            public Vector3 wristPosition;
            public Quaternion upperRotation;
            public Quaternion elbowRotation;
            public Quaternion wristRotation;
        }

        struct PoseResidual
        {
            public float maximumPositionErrorM;
            public float maximumRotationErrorDeg;
        }

        struct ArmDrift
        {
            public float maximumPositionM;
            public float maximumRotationDeg;
        }

        [Serializable]
        sealed class B2PlayModeEvidence
        {
            public int schemaVersion;
            public string unityVersion;
            public string graphicsDeviceType;
            public string savedPrefabResource;
            public string bodySpaceConventionId;
            public string inputAxisProvenance;
            public bool syntheticFixture;
            public string leftCalibrationId;
            public string rightCalibrationId;
            public float leftUpperArmLengthM;
            public float leftForearmLengthM;
            public float rightUpperArmLengthM;
            public float rightForearmLengthM;
            public Vector3 leftShoulderFlexionAxisBody;
            public Vector3 leftShoulderAbductionAxisBody;
            public Vector3 leftShoulderRotationAxisBody;
            public Vector3 leftElbowFlexionAxisBody;
            public Vector3 leftForearmLongAxisLocal;
            public Vector3 leftWristFlexionAxisLocal;
            public Vector3 leftWristDeviationAxisLocal;
            public Vector3 rightShoulderFlexionAxisBody;
            public Vector3 rightShoulderAbductionAxisBody;
            public Vector3 rightShoulderRotationAxisBody;
            public Vector3 rightElbowFlexionAxisBody;
            public Vector3 rightForearmLongAxisLocal;
            public Vector3 rightWristFlexionAxisLocal;
            public Vector3 rightWristDeviationAxisLocal;
            public UpperLimbJointAngles leftInput;
            public UpperLimbJointAngles rightInput;
            public Vector3 leftShoulderPositionBodyM;
            public Vector3 leftElbowPositionBodyM;
            public Vector3 leftWristPositionBodyM;
            public Vector3 rightShoulderPositionBodyM;
            public Vector3 rightElbowPositionBodyM;
            public Vector3 rightWristPositionBodyM;
            public float maximumPositionErrorM;
            public float maximumRotationErrorDeg;
            public float leftDriftAfterRightInputM;
            public float leftRotationDriftAfterRightInputDeg;
            public float rightDriftAfterLeftInputM;
            public float rightRotationDriftAfterLeftInputDeg;
            public float rightMotionOnRightInputM;
            public string screenshotPath;
        }
    }
}
