// GLM-H06-103 (P1, LONG-TERM-V112-103): Game03 first-person arm-length /
// wrist-offset regression on the clean release 50a6961.
//
// The spec freezes the contract first, the repair second: no defect is
// asserted until reproduced on this isolated release. These tests pin, for
// SEATED, STANDING and the MIRRORED left hand, across tracked-wrist sweeps:
//   1. arm-length preservation — the two-bone chain never stretches
//      ("long arm" sentinel: bone distances stay at their nominal values);
//   2. wrist-offset preservation — the Elena hand instance stays calibrated
//      to the body wrist bone within the ElenaWristAligner tolerance;
//   3. measured-wrist source identity — the solver reports the measured
//      target intact and distinct from the clamped solve endpoint;
//   4. first-person frame — after a TrackedAvatarBodyAligner correction the
//      tracked wrist still lands on its world target.
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;

namespace StreetCrossing.Tests.EditMode
{
    public sealed class Game03ArmLengthWristOffsetTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const float FixedDeltaTime = 1f / 60f;
        const float ArmLengthToleranceMeters = 0.001f;
        const float WristReachToleranceMeters = 0.005f;
        const float WristOffsetToleranceMeters = 0.02f; // ElenaWristAligner default contract
        const float ElbowMirrorToleranceMeters = 0.020f;

        GameObject _instance;

        [TearDown]
        public void TearDown()
        {
            if (_instance)
                Object.DestroyImmediate(_instance);
        }

        [Test]
        public void SeatedTrackedTargets_PreserveArmLengthWristOffsetAndMeasurement()
        {
            var harness = CreateHarness();
            harness.Controller.ResetTrackedElbowContinuity();

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Vector3 shoulder = harness.ShoulderWorld(side);
                float reach = harness.ReachFor(side);
                Vector3[] directions =
                {
                    new Vector3(0f, 0f, 1f),
                    new Vector3(0.30f, 0.20f, 0.80f),
                    new Vector3(-0.20f, -0.30f, 0.90f),
                    new Vector3(0f, 1f, 0f),
                    new Vector3(0.45f, -0.10f, 0.60f),
                };
                foreach (Vector3 direction in directions)
                {
                    Vector3 target = shoulder + direction.normalized * (0.55f * reach);
                    Assert.IsTrue(harness.Controller.ApplyTrackedWrist(side, target, FixedDeltaTime),
                        side + " seated target must be accepted");

                    harness.AssertArmLengthsPreserved(side,
                        "seated tracked sweep");
                    harness.AssertWristOffset(side, "seated tracked sweep");

                    Assert.IsTrue(harness.Controller.TryGetSolvedArm(side, out var solution));
                    Assert.AreEqual(SeatedArmReachStatus.Reachable, solution.ReachStatus,
                        side + " seated sweep target must be reachable");
                    Assert.Less(Vector3.Distance(solution.WristPositionMeters,
                            harness.BodyFromWorld(target)),
                        WristReachToleranceMeters,
                        side + " the measured wrist must be reported intact (source identity)");
                    Assert.Less(Vector3.Distance(harness.WristBoneWorld(side), target),
                        WristReachToleranceMeters,
                        side + " the wrist bone must reach the seated tracked target");
                }
            }
        }

        [Test]
        public void StandingTrackedTargets_PreserveArmLengthWristOffsetAndMeasurement()
        {
            var harness = CreateHarness();
            harness.Controller.Seated = false;
            Assert.AreEqual(FullBodyPoseController.PoseStanding,
                harness.Controller.CurrentPoseName,
                "leaving the seat must apply the standing idle pose");
            harness.Controller.ResetTrackedElbowContinuity();

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Vector3 shoulder = harness.ShoulderWorld(side);
                float reach = harness.ReachFor(side);
                Vector3[] directions =
                {
                    new Vector3(0f, 0f, 1f),
                    new Vector3(0.25f, 0.35f, 0.75f),
                    new Vector3(-0.15f, -0.40f, 0.85f),
                    new Vector3(0f, 0.6f, 0.4f),
                };
                foreach (Vector3 direction in directions)
                {
                    Vector3 target = shoulder + direction.normalized * (0.50f * reach);
                    Assert.IsTrue(harness.Controller.ApplyTrackedWrist(side, target, FixedDeltaTime),
                        side + " standing target must be accepted");

                    harness.AssertArmLengthsPreserved(side, "standing tracked sweep");
                    harness.AssertWristOffset(side, "standing tracked sweep");

                    Assert.Less(Vector3.Distance(harness.WristBoneWorld(side), target),
                        WristReachToleranceMeters,
                        side + " the wrist bone must reach the standing tracked target");
                }
            }

            // The standing REST wrist target (the NaturalRest fallback branch)
            // must stay inside the arm's reach: a beyond-reach rest target would
            // read as a stretched "long arm" whenever optical tracking drops.
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Vector3 restTarget = FullBodyPoseController.GetBodySpaceWristTarget(
                    FullBodyPoseController.PoseStanding, side);
                Vector3 shoulder = FullBodyPoseController.GetBodySpaceShoulder(side);
                Assert.LessOrEqual(Vector3.Distance(restTarget, shoulder),
                    harness.ReachFor(side),
                    side + " standing rest wrist target must remain within arm reach");
            }
        }

        [Test]
        public void MirroredLeftHand_AlignsAndMirrorsAcrossModes()
        {
            var harness = CreateHarness();
            Assert.IsTrue(harness.HasMirroredLeftAndPlainRightDrivers(),
                "the body must bind exactly one mirrored (left) and one plain (right) hand driver");

            foreach (bool standing in new[] { false, true })
            {
                harness.Controller.Seated = !standing;
                // Symmetric body-space targets must produce mirrored elbow
                // solutions on the mirrored-left and plain-right hands.
                float reach = Mathf.Min(harness.ReachFor(SeatedHandSide.Left),
                    harness.ReachFor(SeatedHandSide.Right));
                Vector3 leftShoulder = harness.ShoulderBody(SeatedHandSide.Left);
                Vector3 rightShoulder = harness.ShoulderBody(SeatedHandSide.Right);
                Vector3 leftOffset = new Vector3(-0.16f * reach, -0.10f * reach, 0.48f * reach);

                harness.Controller.ResetTrackedElbowContinuity();
                Assert.IsTrue(harness.Controller.ApplyTrackedWrist(SeatedHandSide.Left,
                    harness.WorldFromBody(leftShoulder + leftOffset), FixedDeltaTime));
                Assert.IsTrue(harness.Controller.ApplyTrackedWrist(SeatedHandSide.Right,
                    harness.WorldFromBody(rightShoulder + new Vector3(
                        -leftOffset.x, leftOffset.y, leftOffset.z)), FixedDeltaTime));

                Assert.IsTrue(harness.Controller.TryGetSolvedArm(SeatedHandSide.Left, out var left));
                Assert.IsTrue(harness.Controller.TryGetSolvedArm(SeatedHandSide.Right, out var right));
                Vector3 mirroredLeft = new Vector3(
                    -(left.ElbowPositionMeters.x - left.ShoulderPositionMeters.x),
                    left.ElbowPositionMeters.y - left.ShoulderPositionMeters.y,
                    left.ElbowPositionMeters.z - left.ShoulderPositionMeters.z);
                Vector3 rightOffset = right.ElbowPositionMeters - right.ShoulderPositionMeters;
                Assert.Less(Vector3.Distance(rightOffset, mirroredLeft), ElbowMirrorToleranceMeters,
                    (standing ? "standing" : "seated") + " mirrored targets must mirror the solved elbows");

                harness.AssertWristOffset(SeatedHandSide.Left,
                    (standing ? "standing" : "seated") + " mirrored left hand");
                harness.AssertWristOffset(SeatedHandSide.Right,
                    (standing ? "standing" : "seated") + " plain right hand");
            }
        }

        [Test]
        public void BeyondReachTargets_NeverStretchTheArmChain()
        {
            var harness = CreateHarness();
            harness.Controller.ResetTrackedElbowContinuity();
            SeatedHandSide side = SeatedHandSide.Right;
            float reach = harness.ReachFor(side);
            Vector3 target = harness.ShoulderWorld(side) +
                new Vector3(0f, 0f, 1f) * (1.5f * reach);

            Assert.IsTrue(harness.Controller.ApplyTrackedWrist(side, target, FixedDeltaTime),
                "a beyond-reach target is still valid input");
            Assert.IsTrue(harness.Controller.TryGetSolvedArm(side, out var solution));
            Assert.AreEqual(SeatedArmReachStatus.ClampedTooFar, solution.ReachStatus,
                "a 1.5x reach target must be clamped, not solved as reachable");
            Assert.Less(Vector3.Distance(solution.WristPositionMeters,
                    harness.BodyFromWorld(target)),
                WristReachToleranceMeters,
                "the measured wrist must survive clamping untouched (source identity)");
            Assert.Less(Vector3.Distance(solution.WristPositionMeters,
                    solution.SolvedWristPositionMeters),
                Vector3.Distance(target, harness.ShoulderWorld(side)) - reach + WristReachToleranceMeters,
                "the clamp must visibly shorten the solve endpoint");

            harness.AssertArmLengthsPreserved(side, "beyond-reach clamp");
            float renderedShoulderToWrist = Vector3.Distance(
                harness.WristBoneWorld(side), harness.ShoulderWorld(side));
            Assert.LessOrEqual(renderedShoulderToWrist, reach + WristReachToleranceMeters,
                "the rendered wrist must stay at the anatomical reach — never beyond it");
        }

        [Test]
        public void FirstPersonBodyAligner_KeepsTrackedWristInWorldFrame()
        {
            var harness = CreateHarness();

            Transform eyes = _instance.transform.Find("BodyRoot/EyeCenter");
            Assert.IsNotNull(eyes, "the first-person camera anchor must be BodyRoot/EyeCenter");
            var headsetGo = new GameObject("H06-103 simulated HMD");
            var headset = headsetGo.transform;
            headset.position = eyes.position + Vector3.up * 0.25f;
            headset.rotation = Quaternion.Euler(0f, 90f, 0f);

            var aligner = _instance.AddComponent<TrackedAvatarBodyAligner>();
            Assert.IsTrue(aligner.Bind(headset, eyes), "the first align must succeed");
            Assert.Less(aligner.LastEyeResidualMeters.magnitude, 1e-4f,
                "the eye residual after correction must vanish");

            // After the body snaps to the simulated headset, the tracked wrist
            // solve operates in the SAME world frame: the target is reached
            // exactly, and the arm chain keeps its length.
            harness.Controller.ResetTrackedElbowContinuity();
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Vector3 target = harness.ShoulderWorld(side) +
                    new Vector3(0f, -0.1f, 0.8f).normalized * (0.55f * harness.ReachFor(side));
                Assert.IsTrue(harness.Controller.ApplyTrackedWrist(side, target, FixedDeltaTime),
                    side + " tracked target must be accepted after first-person alignment");
                harness.AssertArmLengthsPreserved(side, "first-person aligned frame");
                harness.AssertWristOffset(side, "first-person aligned frame");
                Assert.Less(Vector3.Distance(harness.WristBoneWorld(side), target),
                    WristReachToleranceMeters,
                    side + " the wrist bone must reach the target in the aligned world frame");
            }

            // A seated→standing headset rise must be absorbed by the aligner
            // without disturbing the solved frame contract.
            harness.Controller.Seated = false;
            headset.position += Vector3.up * 0.35f;
            Assert.IsTrue(aligner.AlignNow(), "the standing re-align must succeed");
            Assert.Less(aligner.LastEyeResidualMeters.magnitude, 1e-4f,
                "the standing eye residual must vanish");
            Vector3 standingTarget = harness.ShoulderWorld(SeatedHandSide.Right) +
                new Vector3(0f, 0f, 1f) * (0.5f * harness.ReachFor(SeatedHandSide.Right));
            Assert.IsTrue(harness.Controller.ApplyTrackedWrist(SeatedHandSide.Right,
                standingTarget, FixedDeltaTime));
            harness.AssertArmLengthsPreserved(SeatedHandSide.Right, "first-person standing");
            Assert.Less(Vector3.Distance(harness.WristBoneWorld(SeatedHandSide.Right), standingTarget),
                WristReachToleranceMeters,
                "the standing tracked wrist must stay exact in the aligned frame");

            Object.DestroyImmediate(headsetGo);
        }

        // ------------------------------------------------------------------
        // Harness
        // ------------------------------------------------------------------

        Harness CreateHarness()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "the delivered full-body prefab must exist");
            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(_instance);

            var controller = _instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(controller.leftUpperArm, "the prefab must bind the left upper arm");
            Assert.IsNotNull(controller.rightUpperArm, "the prefab must bind the right upper arm");
            int healed = ElenaWristAligner.HealBody(_instance.transform);
            Assert.AreEqual(2, healed, "both Elena hands must calibrate to the body wrists");
            controller.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
            return new Harness(controller, _instance.transform);
        }

        class Harness
        {
            public readonly FullBodyPoseController Controller;
            public readonly Transform Root;
            readonly float _leftUpperLength;
            readonly float _leftLowerLength;
            readonly float _rightUpperLength;
            readonly float _rightLowerLength;
            readonly HandRigDriver _leftDriver;
            readonly HandRigDriver _rightDriver;

            public Harness(FullBodyPoseController controller, Transform root)
            {
                Controller = controller;
                Root = root;
                _leftUpperLength = Vector3.Distance(controller.leftUpperArm.position, controller.leftElbow.position);
                _leftLowerLength = Vector3.Distance(controller.leftElbow.position, controller.leftWrist.position);
                _rightUpperLength = Vector3.Distance(controller.rightUpperArm.position, controller.rightElbow.position);
                _rightLowerLength = Vector3.Distance(controller.rightElbow.position, controller.rightWrist.position);

                foreach (var driver in root.GetComponentsInChildren<HandRigDriver>(true))
                {
                    if (driver.IsMirrored) _leftDriver = driver;
                    else _rightDriver = driver;
                }
            }

            public bool HasMirroredLeftAndPlainRightDrivers() =>
                _leftDriver != null && _rightDriver != null;

            public float ReachFor(SeatedHandSide side) =>
                side == SeatedHandSide.Left
                    ? _leftUpperLength + _leftLowerLength
                    : _rightUpperLength + _rightLowerLength;

            public Vector3 ShoulderWorld(SeatedHandSide side) =>
                (side == SeatedHandSide.Left ? Controller.leftUpperArm : Controller.rightUpperArm).position;

            public Vector3 ShoulderBody(SeatedHandSide side) =>
                BodyFromWorld(ShoulderWorld(side));

            public Vector3 WristBoneWorld(SeatedHandSide side) =>
                (side == SeatedHandSide.Left ? Controller.leftWrist : Controller.rightWrist).position;

            public Vector3 WorldFromBody(Vector3 bodyPosition) =>
                (Controller.bodySpace ? Controller.bodySpace : Root).position +
                Controller.transform.rotation * bodyPosition;

            public Vector3 BodyFromWorld(Vector3 worldPosition) =>
                Quaternion.Inverse(Controller.transform.rotation) *
                (worldPosition - (Controller.bodySpace ? Controller.bodySpace : Root).position);

            public void AssertArmLengthsPreserved(SeatedHandSide side, string context)
            {
                float upper = side == SeatedHandSide.Left ? _leftUpperLength : _rightUpperLength;
                float lower = side == SeatedHandSide.Left ? _leftLowerLength : _rightLowerLength;
                Transform upperT = side == SeatedHandSide.Left ? Controller.leftUpperArm : Controller.rightUpperArm;
                Transform elbowT = side == SeatedHandSide.Left ? Controller.leftElbow : Controller.rightElbow;
                Transform wristT = side == SeatedHandSide.Left ? Controller.leftWrist : Controller.rightWrist;
                Assert.That(Vector3.Distance(upperT.position, elbowT.position),
                    Is.EqualTo(upper).Within(ArmLengthToleranceMeters),
                    side + " upper-arm bone length changed (" + context + ") — long-arm defect");
                Assert.That(Vector3.Distance(elbowT.position, wristT.position),
                    Is.EqualTo(lower).Within(ArmLengthToleranceMeters),
                    side + " forearm bone length changed (" + context + ") — long-arm defect");
            }

            /// <summary>The Elena hand landmark must stay calibrated to the body
            /// wrist bone: the wrist-offset contract of ElenaWristAligner.</summary>
            public void AssertWristOffset(SeatedHandSide side, string context)
            {
                Transform wristBone = side == SeatedHandSide.Left
                    ? Controller.leftWrist : Controller.rightWrist;
                Assert.IsNotNull(wristBone, side + " wrist bone must be bound");
                Transform handRoot = FindHandRoot(side == SeatedHandSide.Left
                    ? "ElenaHand_L" : "ElenaHand_R");
                Assert.IsNotNull(handRoot, side + " Elena hand instance must exist (" + context + ")");

                Transform landmark = FindWristLandmark(handRoot);
                Assert.IsNotNull(landmark,
                    side + " Elena wrist landmark (hand.L_02/hand.R_02) must exist (" + context + ")");
                float offset = Vector3.Distance(landmark.position, wristBone.position);
                Assert.LessOrEqual(offset, WristOffsetToleranceMeters,
                    side + " Elena hand drifted " + offset.ToString("F4") + " m from the body wrist bone (" +
                    context + ") — wrist-offset defect");
            }

            Transform FindHandRoot(string name)
            {
                foreach (Transform t in Root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
                return null;
            }

            static Transform FindWristLandmark(Transform handRoot)
            {
                foreach (Transform t in handRoot.GetComponentsInChildren<Transform>(true))
                    if (ElenaNativeRigProfile.MatchesBone(t.name, "hand.L_02") ||
                        ElenaNativeRigProfile.MatchesBone(t.name, "hand.R_02"))
                        return t;
                return null;
            }
        }
    }
}
