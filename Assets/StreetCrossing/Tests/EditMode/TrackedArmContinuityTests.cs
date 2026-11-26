using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Drives the REAL FirstPersonFullBody prefab through sequences of reachable
    /// tracked-wrist targets and pins the tracked-arm continuity contract:
    /// successive elbow solves must stay within a small step bound, return toward
    /// a path-independent natural bend at a fixed 60 Hz, avoid hemisphere flips
    /// near the straight-arm singularity, preserve both arm-chain lengths, and
    /// put the wrist bone on the latest reachable target without lag.
    ///
    /// The elbow hint lives in BODY space, so a rotated/translated avatar root
    /// between steps must not disturb continuity — one sequence rotates the root
    /// mid-sweep to pin that.
    /// </summary>
    public sealed class TrackedArmContinuityTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const float FixedDeltaTime = 1f / 60f;
        const int NaturalizationFrames = 105; // 1.75 s at the fixed test rate.
        const float WristReachToleranceMeters = 0.005f;
        const float ElbowSettleToleranceMeters = 0.020f;
        const float GeometricStepToleranceMeters = 0.001f;
        GameObject _instance;

        [TearDown]
        public void TearDown()
        {
            if (_instance)
                Object.DestroyImmediate(_instance);
        }

        [Test]
        public void VerticalSweepThroughPoleCollinearityKeepsElbowContinuous()
        {
            var harness = CreateHarness();

            // Sweep the left wrist from front-horizontal, down through straight
            // under the shoulder (solved axis parallel to the default down pole),
            // to back-horizontal. That crossing is where the stateless pole
            // projection degenerates and the elbow could flip hemispheres.
            var targets = new Vector3[41];
            for (int i = 0; i <= 40; i++)
            {
                float angle = Mathf.Lerp(-90f, 90f, i / 40f) * Mathf.Deg2Rad;
                Vector3 bodyDir = new Vector3(0f, -Mathf.Cos(angle), Mathf.Sin(angle));
                targets[i] = harness.FromShoulder(SeatedHandSide.Left, bodyDir);
            }

            harness.Sweep(targets, SeatedHandSide.Left);
        }

        [Test]
        public void HorizontalSweepWithDegeneratePoleKeepsElbowContinuous()
        {
            var harness = CreateHarness();

            // A zero pole removes all pole information: the stateless path falls
            // back to the outward direction, which degenerates exactly when the
            // wrist crosses the shoulder-outward ray. The hint must absorb it.
            harness.Controller.stableElbowPole = Vector3.zero;

            var targets = new Vector3[41];
            for (int i = 0; i <= 40; i++)
            {
                float angle = Mathf.Lerp(120f, -120f, i / 40f) * Mathf.Deg2Rad;
                Vector3 bodyDir = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                targets[i] = harness.FromShoulder(SeatedHandSide.Right, bodyDir);
            }

            harness.Sweep(targets, SeatedHandSide.Right);
        }

        [Test]
        public void RotatedRootBetweenStepsPreservesBodySpaceContinuity()
        {
            var harness = CreateHarness();

            // Same pole-collinear vertical sweep, but the avatar root yaw-rotates
            // between samples. The elbow hint is stored in body space, so the
            // body-space elbow path must stay continuous exactly as without rotation.
            var targets = new Vector3[41];
            for (int i = 0; i <= 40; i++)
            {
                float angle = Mathf.Lerp(-90f, 90f, i / 40f) * Mathf.Deg2Rad;
                Vector3 bodyDir = new Vector3(0f, -Mathf.Cos(angle), Mathf.Sin(angle));
                targets[i] = harness.Root.InverseTransformPoint(harness.FromShoulder(SeatedHandSide.Left, bodyDir));
            }

            Vector3 previousElbowBody = Vector3.zero;
            Vector3 previousTarget = Vector3.zero;
            bool hasPrevious = false;

            foreach (Vector3 bodyTarget in targets)
            {
                // Rotate the root between steps: body-space history must survive.
                harness.Root.rotation = Quaternion.Euler(0f, 30f, 0f) * harness.Root.rotation;
                Vector3 target = harness.Root.TransformPoint(bodyTarget);

                Assert.IsTrue(harness.Controller.ApplyTrackedWrist(SeatedHandSide.Left, target),
                    "every sweep target is reachable");
                Assert.IsTrue(harness.Controller.TryGetSolvedArm(SeatedHandSide.Left, out var solution),
                    "the tracked solve must publish its solution");

                harness.AssertBoneLengthsUnchanged();

                float wristError = Vector3.Distance(harness.WristBoneWorld(SeatedHandSide.Left), target);
                Assert.Less(wristError, 0.005f,
                    "the wrist bone must reach the reachable tracked target");

                if (hasPrevious)
                {
                    float wristStep = Vector3.Distance(previousTarget, bodyTarget);
                    float elbowStep = Vector3.Distance(previousElbowBody, solution.ElbowPositionMeters);
                    Assert.Less(elbowStep, 2f * wristStep + 0.01f,
                        $"elbow jumped {elbowStep:0.000}m for a {wristStep:0.000}m wrist step — " +
                        "the bend hemisphere flipped");
                }

                previousElbowBody = solution.ElbowPositionMeters;
                previousTarget = bodyTarget;
                hasPrevious = true;
            }
        }

        [Test]
        public void SameWristTargetConvergesAfterOverheadAndCrossChestPaths()
        {
            var harness = CreateHarness();
            SeatedHandSide side = SeatedHandSide.Left;
            Vector3 shoulder = harness.ShoulderBody(side);
            float reach = harness.ReachFor(side);
            Vector3 commonTarget = shoulder + new Vector3(0f, -0.10f * reach, 0.52f * reach);
            // The overhead input is collinear with the authored down pole. The crossed
            // input moves the left wrist past the body's midline before returning to the
            // exact same chest-front wrist target.
            Vector3 overheadTarget = shoulder + Vector3.up * (0.82f * reach);
            Vector3 crossChestTarget = shoulder + new Vector3(0.62f * reach, -0.08f * reach, 0.36f * reach);
            TestContext.WriteLine(
                $"Measured left chain: upper={harness.UpperLengthFor(side):F4} m, lower={harness.LowerLengthFor(side):F4} m, reach={reach:F4} m; " +
                $"test target radii: overhead={Vector3.Distance(shoulder, overheadTarget):F4} m, " +
                $"cross-chest={Vector3.Distance(shoulder, crossChestTarget):F4} m, " +
                $"common={Vector3.Distance(shoulder, commonTarget):F4} m.");

            harness.Controller.ResetTrackedElbowContinuity();
            SeatedArmSolver.Solution natural = harness.ApplyBodyTarget(side, commonTarget, FixedDeltaTime);
            for (int frame = 1; frame < NaturalizationFrames; frame++)
                natural = harness.ApplyBodyTarget(side, commonTarget, FixedDeltaTime);
            Vector3 naturalActualElbow = harness.ElbowBody(side);

            SeatedArmSolver.Solution overhead = RunReturnPath(
                harness, side, overheadTarget, commonTarget, natural.ElbowPositionMeters,
                out float overheadInitialError, out float overheadHalfSecondError);
            Vector3 overheadActualElbow = harness.ElbowBody(side);

            SeatedArmSolver.Solution crossed = RunReturnPath(
                harness, side, crossChestTarget, commonTarget, natural.ElbowPositionMeters,
                out float crossedInitialError, out float crossedHalfSecondError);
            Vector3 crossedActualElbow = harness.ElbowBody(side);

            float overheadSolutionError = Vector3.Distance(overhead.ElbowPositionMeters, natural.ElbowPositionMeters);
            float crossedSolutionError = Vector3.Distance(crossed.ElbowPositionMeters, natural.ElbowPositionMeters);
            float overheadRigError = Vector3.Distance(overheadActualElbow, naturalActualElbow);
            float crossedRigError = Vector3.Distance(crossedActualElbow, naturalActualElbow);
            TestContext.WriteLine(
                "1.75 s natural elbow convergence (m): " +
                $"overhead start={overheadInitialError:F4}, 0.5s={overheadHalfSecondError:F4}, final={overheadSolutionError:F4}/{overheadRigError:F4}; " +
                $"cross-chest start={crossedInitialError:F4}, 0.5s={crossedHalfSecondError:F4}, final={crossedSolutionError:F4}/{crossedRigError:F4}");

            Assert.LessOrEqual(overheadSolutionError, ElbowSettleToleranceMeters,
                $"After overhead→same wrist target→1.75 s, solved elbow differs from the clean natural branch by {overheadSolutionError:F3} m.");
            Assert.LessOrEqual(crossedSolutionError, ElbowSettleToleranceMeters,
                $"After cross-chest→same wrist target→1.75 s, solved elbow differs from the clean natural branch by {crossedSolutionError:F3} m.");
            Assert.LessOrEqual(overheadRigError, ElbowSettleToleranceMeters,
                $"After overhead return, the actual elbow bone differs from the settled reference by {overheadRigError:F3} m.");
            Assert.LessOrEqual(crossedRigError, ElbowSettleToleranceMeters,
                $"After cross-chest return, the actual elbow bone differs from the settled reference by {crossedRigError:F3} m.");
        }

        [Test]
        public void RepeatedStationaryWristTargetProducesStableElbowAndImmediateWrist()
        {
            var harness = CreateHarness();
            SeatedHandSide side = SeatedHandSide.Right;
            Vector3 shoulder = harness.ShoulderBody(side);
            float reach = harness.ReachFor(side);
            Vector3 target = shoulder + new Vector3(0.12f * reach, -0.16f * reach, 0.50f * reach);
            harness.Controller.ResetTrackedElbowContinuity();

            SeatedArmSolver.Solution previous = harness.ApplyBodyTarget(side, target, FixedDeltaTime);
            for (int frame = 1; frame < NaturalizationFrames; frame++)
                previous = harness.ApplyBodyTarget(side, target, FixedDeltaTime);

            Vector3 previousRigElbow = harness.ElbowBody(side);
            float maximumSolutionJitter = 0f;
            float maximumRigJitter = 0f;
            for (int frame = 0; frame < 30; frame++)
            {
                SeatedArmSolver.Solution current = harness.ApplyBodyTarget(side, target, FixedDeltaTime);
                Vector3 actualElbow = harness.ElbowBody(side);
                maximumSolutionJitter = Mathf.Max(maximumSolutionJitter,
                    Vector3.Distance(previous.ElbowPositionMeters, current.ElbowPositionMeters));
                maximumRigJitter = Mathf.Max(maximumRigJitter,
                    Vector3.Distance(previousRigElbow, actualElbow));
                previous = current;
                previousRigElbow = actualElbow;
            }

            Assert.LessOrEqual(maximumSolutionJitter, 0.001f,
                $"A stationary wrist target caused {maximumSolutionJitter:F4} m of per-frame solved-elbow movement.");
            Assert.LessOrEqual(maximumRigJitter, 0.001f,
                $"A stationary wrist target caused {maximumRigJitter:F4} m of per-frame elbow-bone movement.");
            TestContext.WriteLine(
                $"Stationary target after 1.75 s: max 30-frame solved-elbow step={maximumSolutionJitter:F5} m, " +
                $"actual elbow-bone step={maximumRigJitter:F5} m.");
        }

        [Test]
        public void TrackedWristBoneFollowsEachReachableTargetWithoutFrameDelay()
        {
            var harness = CreateHarness();
            SeatedHandSide side = SeatedHandSide.Left;
            Vector3 shoulder = harness.ShoulderBody(side);
            float reach = harness.ReachFor(side);
            Vector3 firstTarget = shoulder + new Vector3(-0.24f * reach, -0.18f * reach, 0.34f * reach);
            Vector3 secondTarget = shoulder + new Vector3(0.20f * reach, 0.16f * reach, 0.40f * reach);
            Assert.Greater(Vector3.Distance(firstTarget, secondTarget), 0.15f,
                "the no-delay check must include a substantial wrist step");

            harness.Controller.ResetTrackedElbowContinuity();
            SeatedArmSolver.Solution first = harness.ApplyBodyTarget(side, firstTarget, FixedDeltaTime);
            Assert.Less(Vector3.Distance(first.WristPositionMeters, firstTarget), 0.00001f,
                "the solver must preserve the measured first target");
            SeatedArmSolver.Solution second = harness.ApplyBodyTarget(side, secondTarget, FixedDeltaTime);
            Assert.Less(Vector3.Distance(second.WristPositionMeters, secondTarget), 0.00001f,
                "the solver must preserve the measured latest target");
            Assert.Less(Vector3.Distance(harness.WristBoneWorld(side), harness.WorldFromBody(secondTarget)),
                WristReachToleranceMeters,
                "the wrist bone must reach the latest tracked target on the same update, without elbow smoothing delay");
        }

        [Test]
        public void SymmetricBodyTargetsProduceMirroredLeftAndRightElbows()
        {
            var harness = CreateHarness();
            float reach = Mathf.Min(harness.ReachFor(SeatedHandSide.Left), harness.ReachFor(SeatedHandSide.Right));
            Vector3 leftShoulder = harness.ShoulderBody(SeatedHandSide.Left);
            Vector3 rightShoulder = harness.ShoulderBody(SeatedHandSide.Right);
            Vector3 leftOffset = new Vector3(-0.18f * reach, -0.12f * reach, 0.50f * reach);
            Vector3 rightOffset = new Vector3(-leftOffset.x, leftOffset.y, leftOffset.z);

            harness.Controller.ResetTrackedElbowContinuity();
            SeatedArmSolver.Solution left = harness.ApplyBodyTarget(
                SeatedHandSide.Left, leftShoulder + leftOffset, FixedDeltaTime);
            SeatedArmSolver.Solution right = harness.ApplyBodyTarget(
                SeatedHandSide.Right, rightShoulder + rightOffset, FixedDeltaTime);

            Vector3 leftElbowOffset = left.ElbowPositionMeters - left.ShoulderPositionMeters;
            Vector3 rightElbowOffset = right.ElbowPositionMeters - right.ShoulderPositionMeters;
            Vector3 mirroredLeft = new Vector3(-leftElbowOffset.x, leftElbowOffset.y, leftElbowOffset.z);
            Assert.Less(Vector3.Distance(rightElbowOffset, mirroredLeft), 0.020f,
                $"Symmetric wrist offsets produced non-mirrored solved elbows (difference {Vector3.Distance(rightElbowOffset, mirroredLeft):F3} m).");

            Vector3 leftRigOffset = harness.ElbowBody(SeatedHandSide.Left) - leftShoulder;
            Vector3 rightRigOffset = harness.ElbowBody(SeatedHandSide.Right) - rightShoulder;
            Vector3 mirroredRigLeft = new Vector3(-leftRigOffset.x, leftRigOffset.y, leftRigOffset.z);
            Assert.Less(Vector3.Distance(rightRigOffset, mirroredRigLeft), 0.020f,
                "The actual right elbow bone must mirror the left elbow for mirrored body-space wrist targets.");
        }

        [Test]
        public void NearStraightArmCrossingPoleCollinearityDoesNotFlipElbowHemisphere()
        {
            var harness = CreateHarness();
            SeatedHandSide side = SeatedHandSide.Left;
            Vector3 shoulder = harness.ShoulderBody(side);
            float reach = harness.ReachFor(side);
            Vector3 preferredPole = FullBodyPoseController.NaturalTrackedElbowPole(side);
            Vector3 straightAxis = -preferredPole;
            Vector3 sweepTangent = Vector3.Cross(straightAxis, Vector3.up).normalized;
            Assert.Greater(sweepTangent.sqrMagnitude, 0.5f,
                "the singularity sweep needs a stable tangent to the natural elbow pole");
            harness.Controller.ResetTrackedElbowContinuity();

            Vector3 previousElbow = Vector3.zero;
            Vector3 previousSolvedWrist = Vector3.zero;
            Vector3 previousAxis = Vector3.zero;
            Vector3 previousCenter = Vector3.zero;
            Vector3 previousBend = Vector3.zero;
            float previousHeight = 0f;
            bool hasPrevious = false;
            float minimumBendDot = 1f;
            float maximumElbowStep = 0f;
            float maximumWristStep = 0f;
            float maximumGeometricBound = 0f;

            for (int i = 0; i <= 40; i++)
            {
                float t;
                float polePlaneOffset;
                float reachRatio;
                if (i <= 20)
                {
                    t = i / 20f;
                    polePlaneOffset = Mathf.Lerp(-0.08f, 0f, t);
                    reachRatio = Mathf.Lerp(0.98f, 1.02f, t);
                }
                else
                {
                    t = (i - 20) / 20f;
                    polePlaneOffset = Mathf.Lerp(0f, 0.08f, t);
                    reachRatio = Mathf.Lerp(1.02f, 0.98f, t);
                }

                // The wrist axis passes directly through the actual natural pole at
                // the centre sample while the arm also crosses full extension.
                Vector3 direction = (straightAxis + sweepTangent * polePlaneOffset).normalized;
                Vector3 target = shoulder + direction * (reach * reachRatio);
                SeatedArmSolver.Solution solution = harness.ApplyBodyTarget(
                    side, target, FixedDeltaTime, expectReachable: false);
                Assert.AreNotEqual(SeatedArmReachStatus.InvalidMeasurements, solution.ReachStatus,
                    "near-straight singularity samples must still produce finite arm solutions");

                // Independently construct the two-bone elbow circle from the input
                // target and measured prefab segment lengths. Near full extension the
                // elbow's radial height changes with a square root, so elbow travel is
                // not bounded by a constant multiple of wrist travel.
                Vector3 targetDelta = target - shoulder;
                Vector3 wristAxis = targetDelta.normalized;
                float requestedReach = targetDelta.magnitude;
                float solvedReach = Mathf.Clamp(requestedReach,
                    Mathf.Abs(harness.UpperLengthFor(side) - harness.LowerLengthFor(side)), reach);
                float along = (harness.UpperLengthFor(side) * harness.UpperLengthFor(side) -
                               harness.LowerLengthFor(side) * harness.LowerLengthFor(side) +
                               solvedReach * solvedReach) / (2f * solvedReach);
                float height = Mathf.Sqrt(Mathf.Max(0f,
                    harness.UpperLengthFor(side) * harness.UpperLengthFor(side) - along * along));
                Vector3 center = shoulder + wristAxis * along;

                Vector3 solvedAxis = (solution.SolvedWristPositionMeters - solution.ShoulderPositionMeters).normalized;
                Vector3 bend = Vector3.ProjectOnPlane(
                    solution.ElbowPositionMeters - solution.ShoulderPositionMeters, solvedAxis);
                if (bend.sqrMagnitude > 0.000025f)
                {
                    bend.Normalize();
                    if (hasPrevious)
                    {
                        float bendDot = Vector3.Dot(previousBend, bend);
                        minimumBendDot = Mathf.Min(minimumBendDot, bendDot);
                        Assert.Greater(bendDot, 0f,
                            $"Bend hemisphere flipped at near-straight sample {i} (dot {bendDot:F3}).");
                    }
                    previousBend = bend;
                }

                if (hasPrevious)
                {
                    float elbowStep = Vector3.Distance(previousElbow, solution.ElbowPositionMeters);
                    float wristStep = Vector3.Distance(previousSolvedWrist, solution.SolvedWristPositionMeters);
                    maximumElbowStep = Mathf.Max(maximumElbowStep, elbowStep);
                    maximumWristStep = Mathf.Max(maximumWristStep, wristStep);

                    float wristAxisChangeDeg = Vector3.Angle(previousAxis, wristAxis);
                    float naturalPoleChangeDeg = FullBodyPoseController.NaturalReturnDegreesPerSecond * FixedDeltaTime;
                    float allowedRadialDirectionChangeDeg = Mathf.Min(180f,
                        wristAxisChangeDeg + naturalPoleChangeDeg);
                    float geometricBound = Vector3.Distance(previousCenter, center) +
                                           Mathf.Abs(height - previousHeight) +
                                           Mathf.Max(height, previousHeight) *
                                           allowedRadialDirectionChangeDeg * Mathf.Deg2Rad +
                                           GeometricStepToleranceMeters;
                    maximumGeometricBound = Mathf.Max(maximumGeometricBound, geometricBound);
                    Assert.LessOrEqual(elbowStep, geometricBound,
                        $"Elbow moved {elbowStep:F4} m, above the independent two-bone geometric bound " +
                        $"{geometricBound:F4} m at sample {i} (center travel={Vector3.Distance(previousCenter, center):F4}, " +
                        $"height change={Mathf.Abs(height - previousHeight):F4}, wrist-axis turn={wristAxisChangeDeg:F2}°).");
                }

                previousElbow = solution.ElbowPositionMeters;
                previousSolvedWrist = solution.SolvedWristPositionMeters;
                previousAxis = wristAxis;
                previousCenter = center;
                previousHeight = height;
                hasPrevious = true;
            }

            TestContext.WriteLine(
                $"Near-straight path: reach={reach:F4} m, max solved wrist step={maximumWristStep:F4} m, " +
                $"max elbow step={maximumElbowStep:F4} m, max geometric bound={maximumGeometricBound:F4} m, " +
                $"min non-degenerate bend dot={minimumBendDot:F4}.");
        }

        static SeatedArmSolver.Solution RunReturnPath(
            Harness harness,
            SeatedHandSide side,
            Vector3 pathTarget,
            Vector3 commonTarget,
            Vector3 naturalElbow,
            out float initialError,
            out float halfSecondError)
        {
            harness.Controller.ResetTrackedElbowContinuity();
            harness.ApplyBodyTarget(side, pathTarget, FixedDeltaTime);
            SeatedArmSolver.Solution current = harness.ApplyBodyTarget(side, commonTarget, FixedDeltaTime);
            initialError = Vector3.Distance(current.ElbowPositionMeters, naturalElbow);
            halfSecondError = float.PositiveInfinity;

            // Keep feeding the same physical wrist target at a deterministic 60 Hz.
            // The first call plus these remaining calls total exactly 105 frames = 1.75 s.
            for (int frame = 1; frame < NaturalizationFrames; frame++)
            {
                current = harness.ApplyBodyTarget(side, commonTarget, FixedDeltaTime);
                if (frame == 29)
                    halfSecondError = Vector3.Distance(current.ElbowPositionMeters, naturalElbow);
            }

            Assert.IsFalse(float.IsPositiveInfinity(halfSecondError), "the 0.5 s convergence sample must be captured");
            return current;
        }

        // ------------------------------------------------------------------
        // Harness
        // ------------------------------------------------------------------

        Harness CreateHarness()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The test requires the delivered full-body prefab.");
            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(_instance);

            var controller = _instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(controller.leftUpperArm, "the prefab must bind the left upper arm");
            Assert.IsNotNull(controller.rightUpperArm, "the prefab must bind the right upper arm");
            ElenaWristAligner.HealBody(_instance.transform);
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

            public float Reach => ReachFor(SeatedHandSide.Left);

            public Harness(FullBodyPoseController controller, Transform root)
            {
                Controller = controller;
                Root = root;
                _leftUpperLength = Vector3.Distance(controller.leftUpperArm.position, controller.leftElbow.position);
                _leftLowerLength = Vector3.Distance(controller.leftElbow.position, controller.leftWrist.position);
                _rightUpperLength = Vector3.Distance(controller.rightUpperArm.position, controller.rightElbow.position);
                _rightLowerLength = Vector3.Distance(controller.rightElbow.position, controller.rightWrist.position);
            }

            public Vector3 ShoulderWorld(SeatedHandSide side)
                => (side == SeatedHandSide.Left ? Controller.leftUpperArm : Controller.rightUpperArm).position;

            public Vector3 FromShoulder(SeatedHandSide side, Vector3 bodyDirection)
                => ShoulderWorld(side) + bodyDirection.normalized * (0.6f * ReachFor(side));

            public float ReachFor(SeatedHandSide side)
                => side == SeatedHandSide.Left
                    ? _leftUpperLength + _leftLowerLength
                    : _rightUpperLength + _rightLowerLength;

            public float UpperLengthFor(SeatedHandSide side)
                => side == SeatedHandSide.Left ? _leftUpperLength : _rightUpperLength;

            public float LowerLengthFor(SeatedHandSide side)
                => side == SeatedHandSide.Left ? _leftLowerLength : _rightLowerLength;

            public Vector3 PelvisOrigin
                => Controller.bodySpace ? Controller.bodySpace.position : Controller.transform.position;

            public Vector3 WorldFromBody(Vector3 bodyPosition)
                => PelvisOrigin + Controller.transform.rotation * bodyPosition;

            public Vector3 BodyFromWorld(Vector3 worldPosition)
                => Quaternion.Inverse(Controller.transform.rotation) * (worldPosition - PelvisOrigin);

            public Vector3 ShoulderBody(SeatedHandSide side)
                => BodyFromWorld(ShoulderWorld(side));

            public Vector3 ElbowWorld(SeatedHandSide side)
                => (side == SeatedHandSide.Left ? Controller.leftElbow : Controller.rightElbow).position;

            public Vector3 ElbowBody(SeatedHandSide side)
                => BodyFromWorld(ElbowWorld(side));

            public SeatedArmSolver.Solution ApplyBodyTarget(
                SeatedHandSide side, Vector3 bodyTarget, float deltaTime, bool expectReachable = true)
            {
                Vector3 worldTarget = WorldFromBody(bodyTarget);
                Assert.IsTrue(Controller.ApplyTrackedWrist(side, worldTarget, deltaTime),
                    side + " tracked-wrist target must be accepted");
                Assert.IsTrue(Controller.TryGetSolvedArm(side, out SeatedArmSolver.Solution solution),
                    side + " tracked solve must publish a solution");
                if (expectReachable)
                    Assert.AreEqual(SeatedArmReachStatus.Reachable, solution.ReachStatus,
                        side + " test target must be reachable");
                Assert.Less(Vector3.Distance(WristBoneWorld(side), WorldFromBody(solution.SolvedWristPositionMeters)),
                    WristReachToleranceMeters,
                    side + " wrist bone must immediately reach the current solved target");
                AssertBoneLengthsUnchanged();
                return solution;
            }

            public Vector3 WristBoneWorld(SeatedHandSide side)
                => (side == SeatedHandSide.Left ? Controller.leftWrist : Controller.rightWrist).position;

            public void Sweep(Vector3[] targets, SeatedHandSide side)
            {
                Vector3 previousElbowBody = Vector3.zero;
                Vector3 previousTarget = Vector3.zero;
                bool hasPrevious = false;

                foreach (Vector3 target in targets)
                {
                    Assert.IsTrue(Controller.ApplyTrackedWrist(side, target),
                        "every sweep target is reachable");

                    Assert.IsTrue(Controller.TryGetSolvedArm(side, out var solution),
                        "the tracked solve must publish its solution");

                    AssertBoneLengthsUnchanged();

                    float wristError = Vector3.Distance(WristBoneWorld(side), target);
                    Assert.Less(wristError, 0.005f,
                        "the wrist bone must reach the reachable tracked target");

                    if (hasPrevious)
                    {
                        float wristStep = Vector3.Distance(previousTarget, target);
                        float elbowStep = Vector3.Distance(previousElbowBody, solution.ElbowPositionMeters);
                        Assert.Less(elbowStep, 2f * wristStep + 0.01f,
                            $"elbow jumped {elbowStep:0.000}m for a {wristStep:0.000}m wrist step — " +
                            "the bend hemisphere flipped");
                    }

                    previousElbowBody = solution.ElbowPositionMeters;
                    previousTarget = target;
                    hasPrevious = true;
                }
            }

            public void AssertBoneLengthsUnchanged()
            {
                Assert.That(Vector3.Distance(Controller.leftUpperArm.position, Controller.leftElbow.position),
                    Is.EqualTo(_leftUpperLength).Within(0.001f), "left upper arm bone length changed");
                Assert.That(Vector3.Distance(Controller.leftElbow.position, Controller.leftWrist.position),
                    Is.EqualTo(_leftLowerLength).Within(0.001f), "left forearm bone length changed");
                Assert.That(Vector3.Distance(Controller.rightUpperArm.position, Controller.rightElbow.position),
                    Is.EqualTo(_rightUpperLength).Within(0.001f), "right upper arm bone length changed");
                Assert.That(Vector3.Distance(Controller.rightElbow.position, Controller.rightWrist.position),
                    Is.EqualTo(_rightLowerLength).Within(0.001f), "right forearm bone length changed");
            }
        }
    }
}
