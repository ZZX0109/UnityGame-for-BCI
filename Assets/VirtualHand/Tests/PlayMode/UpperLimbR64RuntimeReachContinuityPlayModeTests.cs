#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR64RuntimeReachContinuityPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "a81d91da6f3ee6b8f5246f19b437a3178a0f04cd";
        const string EvidenceDirectoryName = "B7/shared-core-r2";
        const float MinimumCrossMidlineDepthM = 0.03f;

        GameObject _root;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaChanged = true;

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(bodyPrefab, "The saved Game03 full-body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The saved Elena first-person hands prefab is missing.");

            _root = new GameObject("R85 saved-prefab reach continuity test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(_body.leftUpperArm);
            Assert.IsNotNull(_body.leftElbow);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightUpperArm);
            Assert.IsNotNull(_body.rightElbow);
            Assert.IsNotNull(_body.rightWrist);

            Assert.IsTrue(_body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
            _body.blendPoseTransitions = true;
            _body.poseTransitionDurationSeconds = 0.25f;
            router.providers = new IHandPoseProvider[]
            {
                handsInstance.AddComponent<R59InactiveHandPoseProvider>()
            };

            _controller = _root.AddComponent<BilateralUpperLimbController>();
            _controller.bodyController = _body;
            _controller.handHost = host;
            _controller.bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            _controller.trackingOrigin = handsInstance.transform;
            _controller.applyNaturalSeatedPoseOnStart = true;
            _controller.preventProxyPenetration = false;
            _controller.maximumJointSpeedDegPerSecond = 1000f;
            _controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            yield return null;
            Assert.IsTrue(_controller.IsReady, _controller.LastAdmissionError);
            for (int i = 0; i < 30; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator SavedPrefabsCrossBodyMidlineOnBothSidesWithStableElbowBranchAndLengths()
        {
            var evidence = new R64MidlineRuntimeEvidence
            {
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                simulatedSoftwareOnly = true,
                bodyPrefabPath = BodyPrefabPath,
                handsPrefabPath = HandsPrefabPath,
                positionToleranceM = _controller.ikOptions.positionToleranceM,
                orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg,
                minimumCrossMidlineDepthM = MinimumCrossMidlineDepthM,
                left = new R64MidlineSideEvidence { side = "Left" },
                right = new R64MidlineSideEvidence { side = "Right" }
            };

            yield return RunMidlineCrossing(SeatedHandSide.Left, evidence.left);
            evidence.leftVisualScreenshotPath = CaptureRuntimeScreenshot("left-cross-midline.png");
            yield return RunMidlineCrossing(SeatedHandSide.Right, evidence.right);
            evidence.bilateralVisualScreenshotPath = CaptureRuntimeScreenshot("bilateral-cross-midline.png");
            evidence.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();

            WriteEvidence("midline-runtime.json", JsonUtility.ToJson(evidence, true));
        }

        [UnityTest]
        public IEnumerator SavedPrefabsRemainFiniteAndContinuousAroundFullExtension()
        {
            var evidence = new R64SingularityRuntimeEvidence
            {
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                simulatedSoftwareOnly = true,
                bodyPrefabPath = BodyPrefabPath,
                handsPrefabPath = HandsPrefabPath,
                positionToleranceM = _controller.ikOptions.positionToleranceM,
                orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg,
                approachElbowFlexionDeg = 8f,
                elbowFlexionSequenceDeg = new[] { 4f, 2f, 1f, 0f, 1f, 2f, 4f, 8f },
                sides = new[]
                {
                    new R64SingularitySideEvidence { side = "Left" },
                    new R64SingularitySideEvidence { side = "Right" }
                }
            };

            yield return RunNearExtensionSequence(SeatedHandSide.Left, evidence.sides[0]);
            yield return RunNearExtensionSequence(SeatedHandSide.Right, evidence.sides[1]);
            WriteEvidence("near-extension-runtime.json", JsonUtility.ToJson(evidence, true));
        }

        IEnumerator RunMidlineCrossing(SeatedHandSide side, R64MidlineSideEvidence metrics)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            Transform target = CreateTarget("R64 " + side + " cross-midline target");
            SetSpatialTarget(side, target);

            UpperLimbJointAngles start = CurrentFor(side);
            Assert.IsTrue(TryGetWorldPose(side, start, out Pose startPose));
            float startX = BodyPosition(startPose.position).x;
            Assert.That(Mathf.Abs(startX), Is.GreaterThan(MinimumCrossMidlineDepthM),
                side + " starting wrist should be clearly on one side of the body-space midline.");
            float startSideSign = Mathf.Sign(startX);
            Assert.IsTrue(TryFindCrossMidlineGoal(side, geometry, start,
                startSideSign, out UpperLimbJointAngles goal, out Pose goalPose),
                side + " has no target beyond the opposite side within the configured ROM envelope.");

            target.SetPositionAndRotation(startPose.position, startPose.rotation);
            Assert.IsTrue(_controller.TryReachSpatialTarget(side, out UpperLimbIkResult initialResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(initialResult.IsValid, initialResult.status.ToString());
            for (int i = 0; i < 60; i++) yield return null;

            Vector3 oppositeWristStart = WristFor(Opposite(side)).position;
            metrics.startTargetXBodyM = BodyPosition(startPose.position).x;
            metrics.goalTargetXBodyM = BodyPosition(goalPose.position).x;
            metrics.goalShoulderFlexionDeg = goal.shoulderFlexionDeg;
            metrics.goalShoulderAbductionDeg = goal.shoulderAbductionDeg;
            metrics.goalShoulderRotationDeg = goal.shoulderRotationDeg;
            metrics.goalElbowFlexionDeg = goal.elbowFlexionDeg;
            metrics.targetMotionFrames = 300;
            metrics.positionToleranceM = _controller.ikOptions.positionToleranceM;
            metrics.orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg;
            metrics.samples = new List<R64PathSample>();
            metrics.finalTargetPositionWorldM = goalPose.position;
            metrics.finalTargetRotationWorld = goalPose.rotation;

            metrics.actualStartWristXBodyM = BodyPosition(WristFor(side).position).x;
            metrics.oppositeWristStartPositionWorldM = WristFor(Opposite(side)).position;
            Vector3 previousElbowBody = BodyPosition(ElbowFor(side).position);
            int previousActualSideSign = Mathf.Abs(metrics.actualStartWristXBodyM) > 0.0005f
                ? (int)Mathf.Sign(metrics.actualStartWristXBodyM) : 0;
            for (int frameIndex = 1; frameIndex <= metrics.targetMotionFrames; frameIndex++)
            {
                float t = frameIndex / (float)metrics.targetMotionFrames;
                UpperLimbJointAngles targetAngles = Lerp(start, goal, t);
                Assert.IsTrue(TryGetWorldPose(side, targetAngles, out Pose targetPose),
                    side + " FK path became invalid at target sample " + frameIndex + ".");
                target.SetPositionAndRotation(targetPose.position, targetPose.rotation);
                yield return null;
                Vector3 sampledElbowBody = previousElbowBody;
                CaptureMidlineSample(side, geometry, targetPose, frameIndex, sampledElbowBody,
                    ref previousActualSideSign, metrics, out previousElbowBody);
            }

            for (int settleFrame = 0; settleFrame < 180; settleFrame++)
            {
                Vector3 currentTargetPosition = target.position;
                Quaternion currentTargetRotation = target.rotation;
                yield return null;
                Vector3 sampledElbowBody = previousElbowBody;
                CaptureMidlineSample(side, geometry,
                    new Pose(currentTargetPosition, currentTargetRotation),
                    metrics.targetMotionFrames + settleFrame + 1, sampledElbowBody,
                    ref previousActualSideSign, metrics, out previousElbowBody);
                if (metrics.finalPositionResidualM <= metrics.positionToleranceM &&
                    metrics.finalOrientationResidualDeg <= metrics.orientationToleranceDeg)
                    break;
            }

            metrics.oppositeWristDriftM = Mathf.Max(metrics.oppositeWristDriftM,
                Vector3.Distance(WristFor(Opposite(side)).position, oppositeWristStart));
            metrics.actualFinalWristXBodyM = BodyPosition(WristFor(side).position).x;
            metrics.actualCrossedBodyMidline = Mathf.Sign(metrics.actualFinalWristXBodyM) != startSideSign;
            metrics.finalIkStatus = LastFrameFor(side).ikStatus.ToString();

            Assert.That(BodyPosition(goalPose.position).x * startSideSign,
                Is.LessThan(-MinimumCrossMidlineDepthM), "The generated endpoint must lie across the midline.");
            Assert.IsTrue(metrics.actualCrossedBodyMidline,
                side + " saved wrist did not cross the body-space midline at runtime.");
            Assert.That(metrics.actualCrossingCount, Is.GreaterThan(0),
                side + " saved wrist trajectory did not record a midline crossing.");
            Assert.That(metrics.elbowPoleBranchSwitchCount, Is.EqualTo(0),
                side + " elbow moved to the opposite analytic pole hemisphere during the crossing.");
            Assert.That(metrics.finalPositionResidualM, Is.LessThanOrEqualTo(metrics.positionToleranceM));
            Assert.That(metrics.finalOrientationResidualDeg, Is.LessThanOrEqualTo(metrics.orientationToleranceDeg));
            Assert.That(metrics.maximumUpperArmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.maximumForearmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.oppositeWristDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.poleAlignmentSamples, Is.GreaterThan(0));
        }

        IEnumerator RunNearExtensionSequence(SeatedHandSide side, R64SingularitySideEvidence metrics)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            Transform target = CreateTarget("R64 " + side + " near-extension target");
            SetSpatialTarget(side, target);
            UpperLimbJointAngles start = CurrentFor(side);
            Assert.IsTrue(TryGetWorldPose(side, start, out Pose startPose));
            target.SetPositionAndRotation(startPose.position, startPose.rotation);
            Assert.IsTrue(_controller.TryReachSpatialTarget(side, out UpperLimbIkResult initialResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(initialResult.IsValid, initialResult.status.ToString());
            for (int i = 0; i < 30; i++) yield return null;

            metrics.upperArmLengthM = geometry.upperArmLengthM;
            metrics.forearmLengthM = geometry.forearmLengthM;
            metrics.maximumReachM = geometry.upperArmLengthM + geometry.forearmLengthM;
            metrics.positionToleranceM = _controller.ikOptions.positionToleranceM;
            metrics.orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg;
            metrics.oppositeWristPositionAtStartWorldM = WristFor(Opposite(side)).position;
            UpperLimbJointAngles approachAngles = start.With(3, 8f);
            Assert.IsTrue(TryGetWorldPose(side, approachAngles, out Pose approachPose));
            target.SetPositionAndRotation(approachPose.position, approachPose.rotation);
            metrics.approachElbowFlexionDeg = approachAngles.elbowFlexionDeg;
            for (int approachFrame = 1; approachFrame <= 180; approachFrame++)
            {
                yield return null;
                metrics.approachFrames = approachFrame;
                metrics.approachDurationS += Time.deltaTime;
                metrics.approachMaximumPositionResidualM = Mathf.Max(
                    metrics.approachMaximumPositionResidualM,
                    Vector3.Distance(WristFor(side).position, approachPose.position));
                metrics.approachFinalPositionResidualM = Vector3.Distance(
                    WristFor(side).position, approachPose.position);
                metrics.approachFinalOrientationResidualDeg = Quaternion.Angle(
                    WristFor(side).rotation, approachPose.rotation);
                if (metrics.approachFinalPositionResidualM <= metrics.positionToleranceM &&
                    metrics.approachFinalOrientationResidualDeg <= metrics.orientationToleranceDeg &&
                    Mathf.Abs(CurrentFor(side).elbowFlexionDeg - approachAngles.elbowFlexionDeg) <= 1.5f)
                    break;
            }
            metrics.approachAppliedElbowFlexionDeg = CurrentFor(side).elbowFlexionDeg;
            Assert.That(metrics.approachFinalPositionResidualM, Is.LessThanOrEqualTo(metrics.positionToleranceM),
                side + " did not settle into the pre-singularity approach pose.");
            Assert.That(metrics.approachFinalOrientationResidualDeg,
                Is.LessThanOrEqualTo(metrics.orientationToleranceDeg));
            Assert.That(Mathf.Abs(metrics.approachAppliedElbowFlexionDeg - metrics.approachElbowFlexionDeg),
                Is.LessThanOrEqualTo(1.5f));

            metrics.simulatedTimeS = 0f;
            metrics.samples = new List<R64SingularitySample>();
            float[] sequence = evidenceFlexionSequence();
            Vector3 previousElbowBody = BodyPosition(ElbowFor(side).position);
            int previousBranchSign = 0;
            int frameIndex = 0;
            for (int stepIndex = 0; stepIndex < sequence.Length; stepIndex++)
            {
                UpperLimbJointAngles targetAngles = start.With(3, sequence[stepIndex]);
                Assert.IsTrue(TryGetWorldPose(side, targetAngles, out Pose targetPose));
                target.SetPositionAndRotation(targetPose.position, targetPose.rotation);
                bool stepConverged = false;

                for (int holdFrame = 0; holdFrame < 120; holdFrame++)
                {
                    yield return null;
                    frameIndex++;
                    Vector3 sampledElbowBody = previousElbowBody;
                    R64SingularitySample sample = CaptureSingularitySample(
                        side, geometry, sequence[stepIndex], targetPose, frameIndex,
                        sampledElbowBody, ref previousBranchSign, metrics, out previousElbowBody);
                    metrics.samples.Add(sample);
                    if (sample.positionResidualM <= _controller.ikOptions.positionToleranceM &&
                        sample.orientationResidualDeg <= _controller.ikOptions.orientationToleranceDeg &&
                        Mathf.Abs(CurrentFor(side).elbowFlexionDeg - sequence[stepIndex]) <= 1.5f)
                    {
                        stepConverged = true;
                        break;
                    }
                }
                if (sequence[stepIndex] == 0f)
                {
                    metrics.zeroFlexionTargetSettled = stepConverged;
                    metrics.zeroFlexionAppliedAngleDeg = CurrentFor(side).elbowFlexionDeg;
                }
            }

            R64SingularitySample finalSample = metrics.samples[metrics.samples.Count - 1];
            metrics.finalIkStatus = finalSample.ikStatus;
            metrics.finalPositionResidualM = finalSample.positionResidualM;
            metrics.finalOrientationResidualDeg = finalSample.orientationResidualDeg;
            metrics.oppositeWristDriftM = Mathf.Max(metrics.oppositeWristDriftM,
                Vector3.Distance(WristFor(Opposite(side)).position,
                    metrics.oppositeWristPositionAtStartWorldM));

            Assert.IsTrue(metrics.allOutputsFinite,
                side + " generated a non-finite pose, residual, or joint output near full extension.");
            Assert.That(metrics.maximumUpperArmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.maximumForearmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.maximumReachMarginAtZeroFlexionM,
                Is.LessThanOrEqualTo(0.001f), "The zero-flexion fixture should exercise the fully extended reach boundary.");
            Assert.IsTrue(metrics.zeroFlexionTargetSettled,
                side + " did not settle at the zero-flexion target around the reach singularity.");
            Assert.That(metrics.elbowPoleBranchSwitchCount, Is.EqualTo(0));
            Assert.That(metrics.oppositeWristDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.finalPositionResidualM, Is.LessThanOrEqualTo(_controller.ikOptions.positionToleranceM));
            Assert.That(metrics.finalOrientationResidualDeg, Is.LessThanOrEqualTo(_controller.ikOptions.orientationToleranceDeg));
        }

        bool TryFindCrossMidlineGoal(
            SeatedHandSide side, UpperLimbArmGeometry geometry,
            UpperLimbJointAngles start, float startSideSign,
            out UpperLimbJointAngles bestGoal, out Pose bestPose)
        {
            bestGoal = start;
            bestPose = default;
            float bestCost = float.PositiveInfinity;
            bool found = false;
            UpperLimbRomProfile rom = _controller.romProfile;
            for (int flexIndex = 0; flexIndex <= 13; flexIndex++)
            for (int abductionIndex = 0; abductionIndex <= 15; abductionIndex++)
            for (int rotationIndex = 0; rotationIndex <= 12; rotationIndex++)
            for (int elbowIndex = 0; elbowIndex <= 10; elbowIndex++)
            {
                UpperLimbJointAngles candidate = start;
                candidate = candidate.With(0, Mathf.Lerp(rom.shoulderFlexion.minDeg,
                    rom.shoulderFlexion.maxDeg, flexIndex / 13f));
                candidate = candidate.With(1, Mathf.Lerp(rom.shoulderAbduction.minDeg,
                    rom.shoulderAbduction.maxDeg, abductionIndex / 15f));
                candidate = candidate.With(2, Mathf.Lerp(rom.shoulderRotation.minDeg,
                    rom.shoulderRotation.maxDeg, rotationIndex / 12f));
                candidate = candidate.With(3, Mathf.Lerp(rom.elbowFlexion.minDeg,
                    rom.elbowFlexion.maxDeg, elbowIndex / 10f));
                if (!UpperLimbKinematics.TryForward(geometry, candidate, rom,
                        out UpperLimbKinematicPose pose, out _))
                    continue;
                if (pose.wristPositionBodyM.x * startSideSign >= -MinimumCrossMidlineDepthM)
                    continue;

                float cost = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    0.6f * Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    0.5f * Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                if (cost >= bestCost)
                    continue;

                bestCost = cost;
                bestGoal = candidate;
                bestPose = new Pose(
                    UpperLimbCoordinateFrames.BodyToWorldPosition(_controller.bodySpace, pose.wristPositionBodyM),
                    UpperLimbCoordinateFrames.BodyToWorldRotation(_controller.bodySpace, pose.wristRotationBody));
                found = true;
            }
            return found;
        }

        void CaptureMidlineSample(
            SeatedHandSide side, UpperLimbArmGeometry geometry, Pose targetPose, int frameIndex,
            Vector3 previousElbowBody, ref int previousActualSideSign,
            R64MidlineSideEvidence metrics, out Vector3 nextElbowBody)
        {
            Transform wrist = WristFor(side);
            Transform elbow = ElbowFor(side);
            Transform upperArm = UpperArmFor(side);
            Vector3 actualWristBody = BodyPosition(wrist.position);
            Vector3 actualElbowBody = BodyPosition(elbow.position);
            nextElbowBody = actualElbowBody;
            Vector3 targetWristBody = BodyPosition(targetPose.position);
            float positionResidual = Vector3.Distance(wrist.position, targetPose.position);
            float orientationResidual = Quaternion.Angle(wrist.rotation, targetPose.rotation);
            float upperLength = Vector3.Distance(upperArm.position, elbow.position);
            float forearmLength = Vector3.Distance(elbow.position, wrist.position);
            float upperDrift = Mathf.Abs(upperLength - geometry.upperArmLengthM);
            float forearmDrift = Mathf.Abs(forearmLength - geometry.forearmLengthM);
            metrics.maximumUpperArmLengthDriftM = Mathf.Max(metrics.maximumUpperArmLengthDriftM, upperDrift);
            metrics.maximumForearmLengthDriftM = Mathf.Max(metrics.maximumForearmLengthDriftM, forearmDrift);
            metrics.oppositeWristDriftM = Mathf.Max(metrics.oppositeWristDriftM,
                Vector3.Distance(WristFor(Opposite(side)).position, metrics.oppositeWristStartPositionWorldM));
            metrics.maximumPositionResidualM = Mathf.Max(metrics.maximumPositionResidualM, positionResidual);
            metrics.maximumOrientationResidualDeg = Mathf.Max(metrics.maximumOrientationResidualDeg, orientationResidual);
            metrics.maximumElbowFrameStepM = Mathf.Max(metrics.maximumElbowFrameStepM,
                Vector3.Distance(previousElbowBody, actualElbowBody));
            metrics.simulatedTimeS += Time.deltaTime;
            metrics.finalPositionResidualM = positionResidual;
            metrics.finalOrientationResidualDeg = orientationResidual;
            metrics.finalTargetPositionErrorM = positionResidual;

            int actualSideSign = Mathf.Abs(actualWristBody.x) > 0.0005f
                ? (int)Mathf.Sign(actualWristBody.x) : 0;
            if (actualSideSign != 0 && previousActualSideSign != 0 && actualSideSign != previousActualSideSign)
                metrics.actualCrossingCount++;
            if (actualSideSign != 0)
                previousActualSideSign = actualSideSign;

            UpperLimbMotionFrame motionFrame = LastFrameFor(side);
            if (motionFrame.hasIkSolverMetrics)
                metrics.maximumIkElbowPoleResidualM = Mathf.Max(metrics.maximumIkElbowPoleResidualM,
                    motionFrame.ikSolverElbowPoleResidualM);
            if (positionResidual <= metrics.positionToleranceM &&
                TryGetPoleAlignment(motionFrame, out float poleAlignment))
            {
                metrics.poleAlignmentSamples++;
                metrics.finalPoleAlignment = poleAlignment;
                int poleSign = Mathf.Abs(poleAlignment) > 0.05f ? (int)Mathf.Sign(poleAlignment) : 0;
                if (poleSign != 0 && metrics.hasPreviousPoleSign && poleSign != metrics.previousPoleSign)
                    metrics.elbowPoleBranchSwitchCount++;
                if (poleSign != 0)
                {
                    metrics.previousPoleSign = poleSign;
                    metrics.hasPreviousPoleSign = true;
                }
            }

            metrics.actualFinalWristXBodyM = actualWristBody.x;
            metrics.samples.Add(new R64PathSample
            {
                frame = frameIndex,
                timestampS = metrics.simulatedTimeS,
                targetWristBodyM = targetWristBody,
                actualWristBodyM = actualWristBody,
                actualElbowBodyM = actualElbowBody,
                targetWristWorldM = targetPose.position,
                actualWristWorldM = wrist.position,
                targetWristRotationWorld = targetPose.rotation,
                actualWristRotationWorld = wrist.rotation,
                positionResidualM = positionResidual,
                orientationResidualDeg = orientationResidual,
                upperArmLengthM = upperLength,
                forearmLengthM = forearmLength,
                ikStatus = motionFrame.ikStatus.ToString(),
                poleAlignment = metrics.finalPoleAlignment
            });
        }

        R64SingularitySample CaptureSingularitySample(
            SeatedHandSide side, UpperLimbArmGeometry geometry, float targetElbowFlexionDeg,
            Pose targetPose, int frameIndex, Vector3 previousElbowBody, ref int previousBranchSign,
            R64SingularitySideEvidence metrics, out Vector3 nextElbowBody)
        {
            Transform wrist = WristFor(side);
            Transform elbow = ElbowFor(side);
            Transform upperArm = UpperArmFor(side);
            Vector3 actualWristBody = BodyPosition(wrist.position);
            Vector3 actualElbowBody = BodyPosition(elbow.position);
            nextElbowBody = actualElbowBody;
            float upperLength = Vector3.Distance(upperArm.position, elbow.position);
            float forearmLength = Vector3.Distance(elbow.position, wrist.position);
            metrics.maximumUpperArmLengthDriftM = Mathf.Max(metrics.maximumUpperArmLengthDriftM,
                Mathf.Abs(upperLength - geometry.upperArmLengthM));
            metrics.maximumForearmLengthDriftM = Mathf.Max(metrics.maximumForearmLengthDriftM,
                Mathf.Abs(forearmLength - geometry.forearmLengthM));
            metrics.oppositeWristDriftM = Mathf.Max(metrics.oppositeWristDriftM,
                Vector3.Distance(WristFor(Opposite(side)).position,
                    metrics.oppositeWristPositionAtStartWorldM));
            metrics.maximumElbowFrameStepM = Mathf.Max(metrics.maximumElbowFrameStepM,
                Vector3.Distance(previousElbowBody, actualElbowBody));

            UpperLimbMotionFrame motionFrame = LastFrameFor(side);
            float positionResidual = Vector3.Distance(wrist.position, targetPose.position);
            float orientationResidual = Quaternion.Angle(wrist.rotation, targetPose.rotation);
            UpperLimbJointAngles current = CurrentFor(side);
            Vector3 shoulderBody = motionFrame.shoulderPositionBodyM;
            Vector3 targetWristBody = BodyPosition(targetPose.position);
            float targetReachM = Vector3.Distance(shoulderBody, targetWristBody);
            float reachMargin = metrics.maximumReachM - targetReachM;
            metrics.maximumPositionResidualM = Mathf.Max(metrics.maximumPositionResidualM, positionResidual);
            metrics.maximumOrientationResidualDeg = Mathf.Max(metrics.maximumOrientationResidualDeg,
                orientationResidual);
            if (targetElbowFlexionDeg == 0f)
                metrics.maximumReachMarginAtZeroFlexionM = Mathf.Max(metrics.maximumReachMarginAtZeroFlexionM,
                    Mathf.Abs(reachMargin));
            metrics.simulatedTimeS += Time.deltaTime;
            metrics.allOutputsFinite &= IsFinite(actualWristBody) && IsFinite(actualElbowBody) &&
                IsFinite(current) && IsFinite(positionResidual) && IsFinite(orientationResidual) &&
                IsFinite(targetReachM) && IsFinite(upperLength) && IsFinite(forearmLength);

            if (positionResidual <= _controller.ikOptions.positionToleranceM &&
                TryGetPoleAlignment(motionFrame, out float poleAlignment))
            {
                int poleSign = Mathf.Abs(poleAlignment) > 0.05f ? (int)Mathf.Sign(poleAlignment) : 0;
                if (poleSign != 0 && previousBranchSign != 0 && poleSign != previousBranchSign)
                    metrics.elbowPoleBranchSwitchCount++;
                if (poleSign != 0)
                    previousBranchSign = poleSign;
            }

            return new R64SingularitySample
            {
                frame = frameIndex,
                timestampS = metrics.simulatedTimeS,
                targetElbowFlexionDeg = targetElbowFlexionDeg,
                appliedElbowFlexionDeg = current.elbowFlexionDeg,
                targetReachM = targetReachM,
                reachMarginM = reachMargin,
                actualWristBodyM = actualWristBody,
                actualElbowBodyM = actualElbowBody,
                positionResidualM = positionResidual,
                orientationResidualDeg = orientationResidual,
                upperArmLengthM = upperLength,
                forearmLengthM = forearmLength,
                ikStatus = motionFrame.ikStatus.ToString(),
                outputsFinite = metrics.allOutputsFinite
            };
        }

        bool TryGetPoleAlignment(UpperLimbMotionFrame frame, out float alignment)
        {
            alignment = 0f;
            if (!frame.hasIkSolverMetrics)
                return false;
            Vector3 reachAxis = frame.requestedWristBodyM - frame.shoulderPositionBodyM;
            if (reachAxis.sqrMagnitude <= 0.000001f)
                return false;
            reachAxis.Normalize();
            Vector3 actualRadial = Vector3.ProjectOnPlane(
                frame.elbowPositionBodyM - frame.shoulderPositionBodyM, reachAxis);
            Vector3 referenceRadial = Vector3.ProjectOnPlane(
                frame.ikSolverElbowPoleReferenceBodyM - frame.shoulderPositionBodyM, reachAxis);
            if (actualRadial.sqrMagnitude <= 0.000025f || referenceRadial.sqrMagnitude <= 0.000025f)
                return false;
            alignment = Vector3.Dot(actualRadial.normalized, referenceRadial.normalized);
            return IsFinite(alignment);
        }

        bool TryGetWorldPose(SeatedHandSide side, UpperLimbJointAngles angles, out Pose pose)
        {
            pose = default;
            if (!_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) ||
                !UpperLimbKinematics.TryForward(geometry, angles, _controller.romProfile,
                    out UpperLimbKinematicPose kinematicPose, out _))
                return false;
            pose = new Pose(
                UpperLimbCoordinateFrames.BodyToWorldPosition(_controller.bodySpace,
                    kinematicPose.wristPositionBodyM),
                UpperLimbCoordinateFrames.BodyToWorldRotation(_controller.bodySpace,
                    kinematicPose.wristRotationBody));
            return IsFinite(pose.position) && IsFinite(pose.rotation);
        }

        string CaptureRuntimeScreenshot(string fileName)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return string.Empty;

            const int width = 1280;
            const int height = 720;
            Transform bodySpace = _controller.bodySpace;
            Renderer[] subjectRenderers = _root.GetComponentsInChildren<Renderer>(false);
            bool hasSubjectBounds = false;
            Bounds subjectBounds = default;
            foreach (Renderer subjectRenderer in subjectRenderers)
            {
                if (!subjectRenderer || !subjectRenderer.enabled)
                    continue;
                if (!hasSubjectBounds)
                {
                    subjectBounds = subjectRenderer.bounds;
                    hasSubjectBounds = true;
                }
                else
                {
                    subjectBounds.Encapsulate(subjectRenderer.bounds);
                }
            }
            Assert.IsTrue(hasSubjectBounds, "The saved body and hands produced no visible renderer bounds.");

            Vector3 viewCenter = subjectBounds.center - bodySpace.up * 0.12f;
            GameObject cameraObject = new GameObject("R64 evidence camera");
            GameObject lightObject = new GameObject("R64 evidence light");
            var camera = cameraObject.AddComponent<Camera>();
            var light = lightObject.AddComponent<Light>();
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 40f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.targetTexture = renderTexture;
                float verticalDistance = subjectBounds.extents.y / Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
                float horizontalDistance = subjectBounds.extents.x /
                    (Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * camera.aspect);
                float cameraDistance = Mathf.Max(2.7f, verticalDistance, horizontalDistance) * 1.12f;
                camera.transform.position = viewCenter + bodySpace.rotation * new Vector3(1.3f, 0.45f, cameraDistance);
                camera.transform.rotation = Quaternion.LookRotation(
                    viewCenter - camera.transform.position, bodySpace.up);

                light.type = LightType.Directional;
                light.intensity = 1.25f;
                light.transform.rotation = Quaternion.LookRotation(-bodySpace.forward, bodySpace.up);

                camera.Render();
                RenderTexture.active = renderTexture;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);

                Color32 background = image.GetPixel(0, 0);
                Color32[] pixels = image.GetPixels32();
                int foregroundSamples = 0;
                for (int i = 0; i < pixels.Length; i += 64)
                {
                    Color32 pixel = pixels[i];
                    if (Mathf.Abs(pixel.r - background.r) > 12 ||
                        Mathf.Abs(pixel.g - background.g) > 12 ||
                        Mathf.Abs(pixel.b - background.b) > 12)
                        foregroundSamples++;
                }
                Assert.That(foregroundSamples, Is.GreaterThan(100),
                    "The runtime camera rendered only its clear color; the saved body was not visible.");

                string directory = Path.GetFullPath(Path.Combine(
                    Application.dataPath, "..", "evidence", EvidenceDirectoryName, "visuals"));
                Directory.CreateDirectory(directory);
                string fullPath = Path.Combine(directory, fileName);
                File.WriteAllBytes(fullPath, image.EncodeToPNG());
                return Path.Combine("evidence", EvidenceDirectoryName, "visuals", fileName).Replace('\\', '/');
            }
            finally
            {
                RenderTexture.active = previousActive;
                camera.targetTexture = null;
                renderTexture.Release();
                if (image) Object.DestroyImmediate(image);
                Object.DestroyImmediate(renderTexture);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(lightObject);
            }
        }

        void SetSpatialTarget(SeatedHandSide side, Transform target)
        {
            if (side == SeatedHandSide.Left) _controller.leftSpatialTarget = target;
            else _controller.rightSpatialTarget = target;
        }

        UpperLimbJointAngles CurrentFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _controller.LeftCurrent : _controller.RightCurrent;

        UpperLimbMotionFrame LastFrameFor(SeatedHandSide side)
        {
            Assert.IsTrue(_controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame));
            return frame;
        }

        Transform WristFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftWrist : _body.rightWrist;

        Transform ElbowFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftElbow : _body.rightElbow;

        Transform UpperArmFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftUpperArm : _body.rightUpperArm;

        static SeatedHandSide Opposite(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left;

        Vector3 BodyPosition(Vector3 worldPosition) =>
            UpperLimbCoordinateFrames.WorldToBodyPosition(_controller.bodySpace, worldPosition);

        Transform CreateTarget(string name)
        {
            var target = new GameObject(name).transform;
            target.SetParent(_root.transform, false);
            return target;
        }

        static UpperLimbJointAngles Lerp(
            UpperLimbJointAngles from, UpperLimbJointAngles to, float t)
        {
            UpperLimbJointAngles result = from;
            for (int i = 0; i < 10; i++)
                result = result.With(i, Mathf.Lerp(from.Get(i), to.Get(i), t));
            return result;
        }

        static float[] evidenceFlexionSequence() => new[] { 4f, 2f, 1f, 0f, 1f, 2f, 4f, 8f };

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        static bool IsFinite(UpperLimbJointAngles value) => value.IsFinite;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static void WriteEvidence(string fileName, string contents)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", EvidenceDirectoryName));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, fileName), contents);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            if (_root) Object.Destroy(_root);
            yield return null;
            _root = null;
            _body = null;
        }
    }

    [Serializable]
    public sealed class R64MidlineRuntimeEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public float minimumCrossMidlineDepthM;
        public string graphicsDeviceType;
        public string leftVisualScreenshotPath;
        public string bilateralVisualScreenshotPath;
        public R64MidlineSideEvidence left;
        public R64MidlineSideEvidence right;
    }

    [Serializable]
    public sealed class R64MidlineSideEvidence
    {
        [NonSerialized] public int previousPoleSign;
        [NonSerialized] public bool hasPreviousPoleSign;
        public string side;
        public int targetMotionFrames;
        public float simulatedTimeS;
        public float startTargetXBodyM;
        public float goalTargetXBodyM;
        public float actualStartWristXBodyM;
        public float actualFinalWristXBodyM;
        public float goalShoulderFlexionDeg;
        public float goalShoulderAbductionDeg;
        public float goalShoulderRotationDeg;
        public float goalElbowFlexionDeg;
        public bool actualCrossedBodyMidline;
        public int actualCrossingCount;
        public int elbowPoleBranchSwitchCount;
        public int poleAlignmentSamples;
        public float finalPoleAlignment;
        public float maximumIkElbowPoleResidualM;
        public float maximumElbowFrameStepM;
        public float maximumUpperArmLengthDriftM;
        public float maximumForearmLengthDriftM;
        public float maximumPositionResidualM;
        public float maximumOrientationResidualDeg;
        public float finalPositionResidualM;
        public float finalOrientationResidualDeg;
        public float finalTargetPositionErrorM;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public float oppositeWristDriftM;
        public Vector3 oppositeWristStartPositionWorldM;
        public Vector3 finalTargetPositionWorldM;
        public Quaternion finalTargetRotationWorld;
        public string finalIkStatus;
        public List<R64PathSample> samples;
    }

    [Serializable]
    public sealed class R64PathSample
    {
        public int frame;
        public float timestampS;
        public Vector3 targetWristBodyM;
        public Vector3 actualWristBodyM;
        public Vector3 actualElbowBodyM;
        public Vector3 targetWristWorldM;
        public Vector3 actualWristWorldM;
        public Quaternion targetWristRotationWorld;
        public Quaternion actualWristRotationWorld;
        public float positionResidualM;
        public float orientationResidualDeg;
        public float upperArmLengthM;
        public float forearmLengthM;
        public string ikStatus;
        public float poleAlignment;
    }

    [Serializable]
    public sealed class R64SingularityRuntimeEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public float approachElbowFlexionDeg;
        public float[] elbowFlexionSequenceDeg;
        public R64SingularitySideEvidence[] sides;
    }

    [Serializable]
    public sealed class R64SingularitySideEvidence
    {
        public string side;
        public float upperArmLengthM;
        public float forearmLengthM;
        public float maximumReachM;
        public float approachElbowFlexionDeg;
        public float approachAppliedElbowFlexionDeg;
        public int approachFrames;
        public float approachDurationS;
        public float approachMaximumPositionResidualM;
        public float approachFinalPositionResidualM;
        public float approachFinalOrientationResidualDeg;
        public float maximumReachMarginAtZeroFlexionM;
        public float maximumElbowFrameStepM;
        public float maximumUpperArmLengthDriftM;
        public float maximumForearmLengthDriftM;
        public float maximumPositionResidualM;
        public float maximumOrientationResidualDeg;
        public float finalPositionResidualM;
        public float finalOrientationResidualDeg;
        public float oppositeWristDriftM;
        public int elbowPoleBranchSwitchCount;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public float simulatedTimeS;
        public bool allOutputsFinite = true;
        public bool zeroFlexionTargetSettled;
        public float zeroFlexionAppliedAngleDeg;
        public string finalIkStatus;
        public Vector3 oppositeWristPositionAtStartWorldM;
        public List<R64SingularitySample> samples;
    }

    [Serializable]
    public sealed class R64SingularitySample
    {
        public int frame;
        public float timestampS;
        public float targetElbowFlexionDeg;
        public float appliedElbowFlexionDeg;
        public float targetReachM;
        public float reachMarginM;
        public Vector3 actualWristBodyM;
        public Vector3 actualElbowBodyM;
        public float positionResidualM;
        public float orientationResidualDeg;
        public float upperArmLengthM;
        public float forearmLengthM;
        public string ikStatus;
        public bool outputsFinite;
    }
}
#endif
