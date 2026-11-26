#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using StreetCrossing.Integration;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Audits the delivered full-body prefab using baked SkinnedMeshRenderer geometry,
    /// not only wrist transform pivots. The emitted measurements are intended to be
    /// compared with a PICO capture of the same reachable arm poses.
    /// </summary>
    public sealed class PicoBodySurfaceAuditTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const float WristPivotToleranceMeters = 0.02f;
        const float LocalSurfaceRadiusMeters = 0.14f;

        GameObject _instance;
        GameObject _headsetObject;

        readonly struct ArmPoseCase
        {
            public readonly string Name;
            public readonly float MidlineComponent;
            public readonly float VerticalComponent;
            public readonly float ForwardComponent;
            public readonly float ReachFraction;
            public readonly Vector3 PalmEuler;

            public ArmPoseCase(string name, float midline, float vertical, float forward,
                               float reachFraction, Vector3 palmEuler)
            {
                Name = name;
                MidlineComponent = midline;
                VerticalComponent = vertical;
                ForwardComponent = forward;
                ReachFraction = reachFraction;
                PalmEuler = palmEuler;
            }
        }

        sealed class BakedSurface
        {
            public string Name;
            public Vector3[] WorldVertices;
            public int[] Triangles;
        }

        [TearDown]
        public void TearDown()
        {
            if (_headsetObject) UnityEngine.Object.DestroyImmediate(_headsetObject);
            if (_instance) UnityEngine.Object.DestroyImmediate(_instance);
        }

        [Test]
        public void TrackedHeadAlignmentReportsAndRemovesRealPrefabEyeOffset()
        {
            FullBodyPoseController controller = InstantiateBody(out _instance);
            Transform eyes = _instance.transform.Find("BodyRoot/EyeCenter");
            Assert.IsNotNull(eyes, "The delivered body must expose BodyRoot/EyeCenter.");

            _headsetObject = new GameObject("Synthetic seated PICO headset");
            _headsetObject.transform.SetPositionAndRotation(
                new Vector3(0.24f, 1.13f, -0.31f), Quaternion.Euler(0f, 67f, 0f));

            Vector3 prefabEye = eyes.position;
            float authoredEyeHeight = _instance.transform.InverseTransformPoint(prefabEye).y;
            var aligner = _instance.AddComponent<TrackedAvatarBodyAligner>();
            Assert.IsTrue(aligner.Bind(_headsetObject.transform, eyes));

            Vector3 residual = _headsetObject.transform.position - eyes.position;
            TestContext.WriteLine(
                "head-eye alignment: authoredEyeHeight={0:F4}m preOffset=({1:F4},{2:F4},{3:F4})m " +
                "rootCorrection=({4:F4},{5:F4},{6:F4})m postResidual=({7:F5},{8:F5},{9:F5})m " +
                "yawCorrection={10:F2}deg yawResidual={11:F3}deg",
                authoredEyeHeight,
                aligner.LastEyeOffsetBeforeCorrectionMeters.x,
                aligner.LastEyeOffsetBeforeCorrectionMeters.y,
                aligner.LastEyeOffsetBeforeCorrectionMeters.z,
                aligner.LastRootCorrectionMeters.x,
                aligner.LastRootCorrectionMeters.y,
                aligner.LastRootCorrectionMeters.z,
                residual.x, residual.y, residual.z,
                aligner.LastYawCorrectionDegrees,
                aligner.LastYawResidualDegrees);

            Assert.Less(residual.magnitude, 0.001f, "The avatar eye anchor must follow the HMD position.");
            Assert.Less(aligner.LastYawResidualDegrees, 0.1f, "The upright avatar heading must match HMD yaw.");
            Assert.Greater(Mathf.Abs(aligner.LastRootCorrectionMeters.y), 0.2f,
                "This seated-height case must expose the standing-prefab versus seated-HMD vertical mismatch.");

            _headsetObject.transform.SetPositionAndRotation(
                new Vector3(-0.18f, 1.08f, 0.42f), Quaternion.Euler(0f, -28f, 0f));
            Assert.IsTrue(aligner.AlignNow());
            residual = _headsetObject.transform.position - eyes.position;
            TestContext.WriteLine("head move residual=({0:F5},{1:F5},{2:F5})m yawResidual={3:F3}deg",
                residual.x, residual.y, residual.z, aligner.LastYawResidualDegrees);
            Assert.Less(residual.magnitude, 0.001f);
            Assert.Less(aligner.LastYawResidualDegrees, 0.1f);
        }

        [Test]
        public void BakedWristAndTorsoSurfacesAreMeasuredAcrossTrackedArmBends()
        {
            FullBodyPoseController controller = InstantiateBody(out _instance);
            HandRigDriver[] drivers = controller.GetComponentsInChildren<HandRigDriver>(true);
            Assert.AreEqual(2, drivers.Length, "The delivered prefab must have both Elena hands.");
            foreach (HandRigDriver driver in drivers)
                Assert.IsTrue(driver && driver.CacheBones(), "The native hand rig must be cacheable.");

            Assert.AreEqual(2, ElenaWristAligner.HealBody(_instance.transform),
                "Both authored hand wrist landmarks should align to their body bones.");

            var trackedHands = _instance.AddComponent<StreetTrackedHands>();
            trackedHands.Bind(controller, null);
            Assert.IsTrue(controller.ApplyPose(FullBodyPoseController.PoseStanding));

            HandRigDriver leftDriver = FindDriver(drivers, true);
            HandRigDriver rightDriver = FindDriver(drivers, false);
            Assert.IsNotNull(leftDriver);
            Assert.IsNotNull(rightDriver);
            SkinnedMeshRenderer leftHandRenderer = leftDriver.GetComponentInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer rightHandRenderer = rightDriver.GetComponentInChildren<SkinnedMeshRenderer>(true);
            Assert.IsNotNull(leftHandRenderer);
            Assert.IsNotNull(rightHandRenderer);

            SkinnedMeshRenderer[] bodyRenderers = GetBodySurfaceRenderers(_instance.transform, drivers);
            Assert.IsNotEmpty(bodyRenderers, "The prefab must expose torso/sleeve skin meshes.");
            LogBodyRendererBindContract(bodyRenderers);
            var baseline = new Dictionary<SkinnedMeshRenderer, BakedSurface>();
            foreach (SkinnedMeshRenderer renderer in bodyRenderers)
                baseline.Add(renderer, Bake(renderer));

            ArmPoseCase[] cases =
            {
                new ArmPoseCase("forward", 0f, -0.12f, 1f, 0.82f, new Vector3(12f, 0f, 0f)),
                new ArmPoseCase("cross-body", 0.48f, -0.18f, 0.86f, 0.78f, new Vector3(35f, 42f, 18f)),
                new ArmPoseCase("raised", 0.18f, 0.82f, 0.50f, 0.78f, new Vector3(-28f, -35f, 24f))
            };

            foreach (ArmPoseCase pose in cases)
            {
                Assert.IsTrue(controller.ApplyPose(FullBodyPoseController.PoseStanding));
                ApplyTrackedArmPose(controller, trackedHands, SeatedHandSide.Left, pose);
                ApplyTrackedArmPose(controller, trackedHands, SeatedHandSide.Right, pose);

                BakedSurface leftHand = Bake(leftHandRenderer);
                BakedSurface rightHand = Bake(rightHandRenderer);
                BakedSurface[] currentBody = new BakedSurface[bodyRenderers.Length];
                for (int i = 0; i < bodyRenderers.Length; i++)
                    currentBody[i] = Bake(bodyRenderers[i]);

                LogSideSurfaceMeasurements(controller, leftDriver, leftHand, currentBody, bodyRenderers,
                    SeatedHandSide.Left, pose.Name);
                LogSideSurfaceMeasurements(controller, rightDriver, rightHand, currentBody, bodyRenderers,
                    SeatedHandSide.Right, pose.Name);
                LogWristCuffFit(controller, leftDriver, leftHandRenderer, leftHand, currentBody, bodyRenderers,
                    SeatedHandSide.Left, pose.Name);
                LogWristCuffFit(controller, rightDriver, rightHandRenderer, rightHand, currentBody, bodyRenderers,
                    SeatedHandSide.Right, pose.Name);

                for (int i = 0; i < bodyRenderers.Length; i++)
                    LogTorsoDeformation(bodyRenderers[i], baseline[bodyRenderers[i]], currentBody[i], pose.Name);
            }
        }

        FullBodyPoseController InstantiateBody(out GameObject instance)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The audit requires the delivered FirstPersonFullBody prefab.");
            instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(instance);
            FullBodyPoseController controller = instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(controller);
            return controller;
        }

        static HandRigDriver FindDriver(HandRigDriver[] drivers, bool left)
        {
            foreach (HandRigDriver driver in drivers)
                if (driver && driver.IsMirrored == left) return driver;
            return null;
        }

        static SkinnedMeshRenderer[] GetBodySurfaceRenderers(Transform root, HandRigDriver[] drivers)
        {
            var result = new List<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer || !renderer.sharedMesh) continue;
                bool isHand = false;
                foreach (HandRigDriver driver in drivers)
                    if (renderer.transform == driver.transform || renderer.transform.IsChildOf(driver.transform))
                    {
                        isHand = true;
                        break;
                    }
                if (isHand) continue;

                string name = renderer.gameObject.name;
                if (name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("clothing", StringComparison.OrdinalIgnoreCase) >= 0)
                    result.Add(renderer);
            }
            return result.ToArray();
        }

        static void ApplyTrackedArmPose(FullBodyPoseController controller, StreetTrackedHands trackedHands,
                                        SeatedHandSide side, ArmPoseCase pose)
        {
            bool left = side == SeatedHandSide.Left;
            Transform upper = left ? controller.leftUpperArm : controller.rightUpperArm;
            Transform elbow = left ? controller.leftElbow : controller.rightElbow;
            Transform wrist = left ? controller.leftWrist : controller.rightWrist;
            Assert.IsNotNull(upper);
            Assert.IsNotNull(elbow);
            Assert.IsNotNull(wrist);

            float sideSign = left ? -1f : 1f;
            Vector3 localDirection = new Vector3(-sideSign * pose.MidlineComponent,
                pose.VerticalComponent, pose.ForwardComponent).normalized;
            float armReach = Vector3.Distance(upper.position, elbow.position) +
                             Vector3.Distance(elbow.position, wrist.position);
            Vector3 target = upper.position + controller.transform.rotation *
                             (localDirection * (armReach * pose.ReachFraction));
            Assert.IsTrue(controller.ApplyTrackedWrist(side, target),
                pose.Name + " tracked wrist should solve on " + side + ".");
            Assert.IsTrue(controller.TryGetSolvedArm(side, out SeatedArmSolver.Solution solution));
            Assert.AreEqual(SeatedArmReachStatus.Reachable, solution.ReachStatus,
                pose.Name + " target should remain inside the measured arm reach.");
            Assert.LessOrEqual(solution.DisplayWristSeparationMeters, 0.002f,
                pose.Name + " must not hide a clamped wrist gap.");

            Quaternion palmFrame = controller.transform.rotation * Quaternion.Euler(pose.PalmEuler);
            Assert.IsTrue(trackedHands.ApplyTrackedPalmOrientation(side, palmFrame),
                pose.Name + " palm frame should be applied on " + side + ".");
        }

        static void LogSideSurfaceMeasurements(FullBodyPoseController controller, HandRigDriver driver,
                                               BakedSurface hand, BakedSurface[] body,
                                               SkinnedMeshRenderer[] bodyRenderers,
                                               SeatedHandSide side, string poseName)
        {
            Transform wristBone = side == SeatedHandSide.Left ? controller.leftWrist : controller.rightWrist;
            Transform modelWrist = FindLandmark(driver.transform, "hand.R_02");
            Assert.IsNotNull(wristBone);
            Assert.IsNotNull(modelWrist);

            float pivotGap = Vector3.Distance(modelWrist.position, wristBone.position);
            Assert.LessOrEqual(pivotGap, WristPivotToleranceMeters,
                poseName + " " + side + " wrist landmark must stay attached to its body wrist.");

            Transform middleBase = FindLandmark(driver.transform, "middle_01.R_025");
            Assert.IsNotNull(middleBase, poseName + " " + side + " needs a middle-finger base landmark.");
            Vector3 palmForward = (middleBase.position - modelWrist.position).normalized;
            Assert.Greater(palmForward.sqrMagnitude, 0.9f);

            int[] boundaryVertices = GetBoundaryVertices(hand.Triangles);
            var wristContour = new List<Vector3>();
            var nearWristBoundary = new List<Vector3>();
            if (boundaryVertices.Length > 0)
            {
                foreach (int vertex in boundaryVertices)
                {
                    Vector3 point = hand.WorldVertices[vertex];
                    Vector3 offset = point - modelWrist.position;
                    if (offset.magnitude > 0.06f) continue;
                    nearWristBoundary.Add(point);

                    // Keep the open hand/forearm cut ring near the wrist plane. This avoids
                    // letting finger-tip and palm-side mesh boundaries dominate the cuff metric.
                    if (Mathf.Abs(Vector3.Dot(offset, palmForward)) <= 0.015f)
                        wristContour.Add(point);
                }
            }
            bool usedWristContour = wristContour.Count >= 8;
            var samples = usedWristContour ? wristContour : nearWristBoundary;
            if (samples.Count < 8)
            {
                samples.Clear();
                foreach (Vector3 vertex in hand.WorldVertices)
                    if (Vector3.Distance(vertex, modelWrist.position) <= 0.035f)
                        samples.Add(vertex);
            }
            if (samples.Count == 0)
            {
                var nearest = new List<Vector3>(hand.WorldVertices);
                nearest.Sort((a, b) => Vector3.SqrMagnitude(a - modelWrist.position)
                    .CompareTo(Vector3.SqrMagnitude(b - modelWrist.position)));
                int take = Mathf.Min(32, nearest.Count);
                for (int i = 0; i < take; i++)
                    if (Vector3.Distance(nearest[i], modelWrist.position) <= 0.08f)
                        samples.Add(nearest[i]);
            }
            Assert.IsNotEmpty(samples, poseName + " " + side + " must have hand surface samples near its wrist.");

            for (int surfaceIndex = 0; surfaceIndex < body.Length; surfaceIndex++)
            {
                BakedSurface bodySurface = body[surfaceIndex];
                List<Vector3[]> localTriangles = GetLocalTriangles(bodySurface, modelWrist.position,
                    LocalSurfaceRadiusMeters);
                if (localTriangles.Count == 0) continue;

                var distances = new List<float>(samples.Count);
                foreach (Vector3 sample in samples)
                {
                    float nearest = float.PositiveInfinity;
                    foreach (Vector3[] triangle in localTriangles)
                    {
                        float distanceSquared = PointTriangleDistanceSquared(sample,
                            triangle[0], triangle[1], triangle[2]);
                        if (distanceSquared < nearest) nearest = distanceSquared;
                    }
                    distances.Add(Mathf.Sqrt(nearest));
                }

                distances.Sort();
                float p95 = distances[Mathf.Clamp(Mathf.CeilToInt(distances.Count * 0.95f) - 1,
                    0, distances.Count - 1)];
                float maximum = distances[distances.Count - 1];
                TestContext.WriteLine(
                    "surface seam {0} {1} vs {2}: pivotGap={3:F4}m sampleCount={4} " +
                    "uniqueBoundary={5} wristPlaneBoundary={6} localTriangles={7} " +
                    "nearestSurfaceP95={8:F4}m max={9:F4}m",
                    poseName, side, bodySurface.Name, pivotGap, samples.Count,
                    boundaryVertices.Length, usedWristContour,
                    localTriangles.Count, p95, maximum);

                if (surfaceIndex < bodyRenderers.Length && bodyRenderers[surfaceIndex])
                    LogWristChainWeightedTriangles(bodyRenderers[surfaceIndex], bodySurface,
                        wristBone, side, poseName);
            }
        }

        static void LogWristChainWeightedTriangles(SkinnedMeshRenderer renderer, BakedSurface baked,
                                                    Transform wristBone, SeatedHandSide side,
                                                    string poseName)
        {
            Mesh mesh = renderer.sharedMesh;
            if (!mesh) return;

            Transform[] bones = renderer.bones;
            var wristChain = new HashSet<int>();
            for (int bone = 0; bone < bones.Length; bone++)
                if (bones[bone] && (bones[bone] == wristBone || bones[bone].IsChildOf(wristBone)))
                    wristChain.Add(bone);
            if (wristChain.Count == 0)
            {
                TestContext.WriteLine("wrist-chain weights {0} {1} {2}: no wrist descendants in renderer bones",
                    poseName, side, renderer.name);
                return;
            }

            BoneWeight[] weights = mesh.boneWeights;
            var usedVertices = new HashSet<int>();
            int nearTriangles = 0;
            int nearHandWeightedTriangles = 0;
            int nearFullyHandWeightedTriangles = 0;
            float handWeightSum = 0f;
            int nearVertices = 0;
            int nearHandWeightedVertices = 0;

            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                if (mesh.GetTopology(submesh) != MeshTopology.Triangles) continue;
                int[] indices = mesh.GetTriangles(submesh);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    Vector3 centroid = (baked.WorldVertices[a] + baked.WorldVertices[b] + baked.WorldVertices[c]) / 3f;
                    if (Vector3.Distance(centroid, wristBone.position) > 0.09f) continue;

                    float wa = HandChainWeight(a, weights, wristChain);
                    float wb = HandChainWeight(b, weights, wristChain);
                    float wc = HandChainWeight(c, weights, wristChain);
                    float average = (wa + wb + wc) / 3f;
                    nearTriangles++;
                    handWeightSum += average;
                    if (average >= 0.5f) nearHandWeightedTriangles++;
                    if (wa >= 0.5f && wb >= 0.5f && wc >= 0.5f)
                        nearFullyHandWeightedTriangles++;
                    usedVertices.Add(a);
                    usedVertices.Add(b);
                    usedVertices.Add(c);
                }
            }

            foreach (int vertex in usedVertices)
            {
                if (vertex < 0 || vertex >= baked.WorldVertices.Length ||
                    Vector3.Distance(baked.WorldVertices[vertex], wristBone.position) > 0.09f)
                    continue;
                nearVertices++;
                if (HandChainWeight(vertex, weights, wristChain) >= 0.5f)
                    nearHandWeightedVertices++;
            }

            TestContext.WriteLine(
                "wrist-chain weights {0} {1} {2}: descendantBones={3} nearTriangles={4} " +
                "trianglesWithMeanWeight>=0.5={5} allVerticesWeight>=0.5={6} meanChainWeight={7:F3} " +
                "nearVertices={8} verticesWeight>=0.5={9}",
                poseName, side, renderer.name, wristChain.Count, nearTriangles,
                nearHandWeightedTriangles, nearFullyHandWeightedTriangles,
                nearTriangles > 0 ? handWeightSum / nearTriangles : 0f,
                nearVertices, nearHandWeightedVertices);
        }

        static void LogWristCuffFit(FullBodyPoseController controller, HandRigDriver driver,
                                    SkinnedMeshRenderer handRenderer, BakedSurface hand, BakedSurface[] body,
                                    SkinnedMeshRenderer[] bodyRenderers,
                                    SeatedHandSide side, string poseName)
        {
            bool left = side == SeatedHandSide.Left;
            Transform wrist = left ? controller.leftWrist : controller.rightWrist;
            Transform elbow = left ? controller.leftElbow : controller.rightElbow;
            Transform modelWrist = FindLandmark(driver.transform, "hand.R_02");
            Transform middleBase = FindLandmark(driver.transform, "middle_01.R_025");
            Assert.IsNotNull(wrist);
            Assert.IsNotNull(elbow);
            Assert.IsNotNull(modelWrist);
            Assert.IsNotNull(middleBase);

            Vector3 forearmAxis = (wrist.position - elbow.position).normalized;
            Vector3 palmAxis = (middleBase.position - modelWrist.position).normalized;
            float wristFlexion = Vector3.Angle(forearmAxis, palmAxis);
            TestContext.WriteLine(
                "wrist axes {0} {1}: bodyElbow=({2:F4},{3:F4},{4:F4}) bodyWrist=({5:F4},{6:F4},{7:F4}) " +
                "handWrist=({8:F4},{9:F4},{10:F4}) middleBase=({11:F4},{12:F4},{13:F4}) " +
                "palmForward=({14:F3},{15:F3},{16:F3}) elbowToWrist=({17:F3},{18:F3},{19:F3}) " +
                "forearmToPalmAngle={20:F1}deg",
                poseName, side,
                elbow.position.x, elbow.position.y, elbow.position.z,
                wrist.position.x, wrist.position.y, wrist.position.z,
                modelWrist.position.x, modelWrist.position.y, modelWrist.position.z,
                middleBase.position.x, middleBase.position.y, middleBase.position.z,
                palmAxis.x, palmAxis.y, palmAxis.z,
                forearmAxis.x, forearmAxis.y, forearmAxis.z, wristFlexion);

            float handCuffP95 = LogHandCuffProfile(handRenderer, hand, modelWrist.position,
                modelWrist, palmAxis, poseName, side, wristFlexion);

            // The transparent avatar uses the anatomical Body renderer only. Clothing is
            // intentionally excluded so cloth thickness cannot disguise a small skin cuff.
            for (int rendererIndex = 0; rendererIndex < bodyRenderers.Length; rendererIndex++)
            {
                SkinnedMeshRenderer renderer = bodyRenderers[rendererIndex];
                if (!renderer || renderer.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) < 0 ||
                    renderer.name.IndexOf("clothing", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                BakedSurface surface = body[rendererIndex];
                foreach (float proximalOffset in new[] { 0.02f, 0.04f, 0.06f })
                {
                    Vector3 center = wrist.position - forearmAxis * proximalOffset;
                    List<Vector3> section = IntersectMeshPlane(surface, center, forearmAxis, 0.045f);
                    var radii = new List<float>(section.Count);
                    foreach (Vector3 point in section)
                    {
                        Vector3 offset = point - center;
                        Vector3 radial = offset - forearmAxis * Vector3.Dot(offset, forearmAxis);
                        if (radial.magnitude <= 0.045f)
                            radii.Add(radial.magnitude);
                    }
                    if (Mathf.Abs(proximalOffset - 0.02f) < 1e-6f && radii.Count > 0 &&
                        !float.IsNaN(handCuffP95))
                    {
                        float bodyP95 = Percentile(radii, 0.95f);
                        TestContext.WriteLine(
                            "wrist radius comparison {0} {1}: handCuffP95={2:F4}m " +
                            "bodySkin20mmP95={3:F4}m radialGainToMatch={4:F2}x",
                            poseName, side, handCuffP95, bodyP95,
                            bodyP95 / Mathf.Max(handCuffP95, 1e-6f));
                    }
                    LogRadiusStats(poseName, side,
                        "body skin " + (proximalOffset * 1000f).ToString("F0") + "mm proximal",
                        radii, wristFlexion);
                }
            }
        }

        static float LogHandCuffProfile(SkinnedMeshRenderer renderer, BakedSurface hand,
                                        Vector3 wristCenter, Transform wristBone, Vector3 palmAxis,
                                        string poseName, SeatedHandSide side, float wristFlexion)
        {
            float[] planeOffsets = { -0.010f, -0.005f, 0f, 0.005f, 0.010f, 0.015f, 0.020f };
            float selectedP95 = float.NaN;
            bool selected = false;
            HashSet<int> selectedVertices = null;
            float selectedOffset = 0f;
            foreach (float offset in planeOffsets)
            {
                Vector3 center = wristCenter + palmAxis * offset;
                List<Vector3> section = IntersectMeshPlane(hand, center, palmAxis, 0.065f);
                var radii = new List<float>(section.Count);
                foreach (Vector3 point in section)
                {
                    Vector3 delta = point - center;
                    Vector3 radial = delta - palmAxis * Vector3.Dot(delta, palmAxis);
                    if (radial.magnitude <= 0.065f)
                        radii.Add(radial.magnitude);
                }
                LogRadiusStats(poseName, side,
                    "hand skin section " + (offset * 1000f).ToString("+0;-0;0") + "mm palmward",
                    radii, wristFlexion);

                if (!selected && radii.Count >= 12)
                {
                    selected = true;
                    selectedOffset = offset;
                    selectedP95 = Percentile(radii, 0.95f);
                    selectedVertices = GetPlaneCrossingVertices(hand, center, palmAxis, 0.065f);
                }
            }

            TestContext.WriteLine(
                "hand cuff plane {0} {1}: selectedOffset={2:F0}mm palmward p95={3:F4}m " +
                "crossingSourceVertices={4}",
                poseName, side, selected ? selectedOffset * 1000f : float.NaN,
                selectedP95, selectedVertices != null ? selectedVertices.Count : 0);
            LogHandCuffInfluences(renderer, selectedVertices ?? new HashSet<int>(),
                wristBone, poseName, side);
            return selectedP95;
        }

        static HashSet<int> GetPlaneCrossingVertices(BakedSurface surface, Vector3 center,
                                                     Vector3 normal, float localRadius)
        {
            normal.Normalize();
            float radiusSquared = localRadius * localRadius;
            const float onPlaneTolerance = 0.00001f;
            var selected = new HashSet<int>();
            for (int i = 0; i + 2 < surface.Triangles.Length; i += 3)
            {
                int ia = surface.Triangles[i];
                int ib = surface.Triangles[i + 1];
                int ic = surface.Triangles[i + 2];
                Vector3 a = surface.WorldVertices[ia];
                Vector3 b = surface.WorldVertices[ib];
                Vector3 c = surface.WorldVertices[ic];
                if ((a - center).sqrMagnitude > radiusSquared &&
                    (b - center).sqrMagnitude > radiusSquared &&
                    (c - center).sqrMagnitude > radiusSquared)
                    continue;

                float da = Vector3.Dot(a - center, normal);
                float db = Vector3.Dot(b - center, normal);
                float dc = Vector3.Dot(c - center, normal);
                if (Mathf.Abs(da) <= onPlaneTolerance || CrossesPlane(da, db) || CrossesPlane(dc, da))
                {
                    selected.Add(ia);
                    selected.Add(ib);
                    selected.Add(ic);
                }
                else if (Mathf.Abs(db) <= onPlaneTolerance || CrossesPlane(db, dc))
                {
                    selected.Add(ia);
                    selected.Add(ib);
                    selected.Add(ic);
                }
                else if (Mathf.Abs(dc) <= onPlaneTolerance)
                {
                    selected.Add(ia);
                    selected.Add(ib);
                    selected.Add(ic);
                }
            }
            return selected;
        }

        static bool CrossesPlane(float a, float b)
        {
            const float tolerance = 0.00001f;
            return (a < -tolerance && b > tolerance) || (a > tolerance && b < -tolerance);
        }

        static float Percentile(List<float> values, float percentile)
        {
            if (values == null || values.Count == 0) return float.NaN;
            values.Sort();
            int index = Mathf.Clamp(Mathf.CeilToInt(values.Count * percentile) - 1,
                0, values.Count - 1);
            return values[index];
        }

        static void LogHandCuffInfluences(SkinnedMeshRenderer renderer, HashSet<int> cuffVertices,
                                          Transform wristBone, string poseName, SeatedHandSide side)
        {
            if (!renderer || !renderer.sharedMesh || cuffVertices.Count == 0)
            {
                TestContext.WriteLine("wrist cuff skin weights {0} {1}: no renderer/vertices",
                    poseName, side);
                return;
            }

            Mesh mesh = renderer.sharedMesh;
            Transform[] bones = renderer.bones;
            BoneWeight[] weights = mesh.boneWeights;
            var totals = new Dictionary<int, float>();
            var affectedCounts = new Dictionary<int, int>();
            foreach (int vertex in cuffVertices)
            {
                if (vertex < 0 || vertex >= weights.Length) continue;
                BoneWeight weight = weights[vertex];
                Accumulate(weight.boneIndex0, weight.weight0, totals, affectedCounts);
                Accumulate(weight.boneIndex1, weight.weight1, totals, affectedCounts);
                Accumulate(weight.boneIndex2, weight.weight2, totals, affectedCounts);
                Accumulate(weight.boneIndex3, weight.weight3, totals, affectedCounts);
            }

            var ranked = new List<int>(totals.Keys);
            ranked.Sort((a, b) => totals[b].CompareTo(totals[a]));
            var topBones = new List<string>();
            for (int i = 0; i < Mathf.Min(6, ranked.Count); i++)
            {
                int index = ranked[i];
                Transform bone = index >= 0 && index < bones.Length ? bones[index] : null;
                float mean = totals[index] / cuffVertices.Count;
                float represented = affectedCounts[index] * 100f / cuffVertices.Count;
                bool wristChain = bone && (bone == wristBone || bone.IsChildOf(wristBone));
                topBones.Add(string.Format("{0}:{1:F3}/{2:F0}%{3}",
                    bone ? bone.name : "bone#" + index, mean, represented,
                    wristChain ? "(wrist+)" : string.Empty));
            }

            TestContext.WriteLine(
                "wrist cuff skin weights {0} {1}: renderer={2} rootBone={3} cuffVertices={4} " +
                "bones={5} bindposes={6} top={7}",
                poseName, side, renderer.name, renderer.rootBone ? renderer.rootBone.name : "null",
                cuffVertices.Count, bones.Length, mesh.bindposes.Length, string.Join(",", topBones));
        }

        static void Accumulate(int boneIndex, float weight, Dictionary<int, float> totals,
                               Dictionary<int, int> affectedCounts)
        {
            if (weight <= 1e-5f) return;
            totals.TryGetValue(boneIndex, out float total);
            totals[boneIndex] = total + weight;
            affectedCounts.TryGetValue(boneIndex, out int count);
            affectedCounts[boneIndex] = count + 1;
        }

        static List<Vector3> IntersectMeshPlane(BakedSurface surface, Vector3 center,
                                                Vector3 normal, float localRadius)
        {
            normal.Normalize();
            float radiusSquared = localRadius * localRadius;
            var intersections = new List<Vector3>();
            const float onPlaneTolerance = 0.00001f;
            for (int i = 0; i + 2 < surface.Triangles.Length; i += 3)
            {
                Vector3 a = surface.WorldVertices[surface.Triangles[i]];
                Vector3 b = surface.WorldVertices[surface.Triangles[i + 1]];
                Vector3 c = surface.WorldVertices[surface.Triangles[i + 2]];
                if ((a - center).sqrMagnitude > radiusSquared &&
                    (b - center).sqrMagnitude > radiusSquared &&
                    (c - center).sqrMagnitude > radiusSquared)
                    continue;

                Vector3[] vertices = { a, b, c };
                float[] distances = {
                    Vector3.Dot(a - center, normal),
                    Vector3.Dot(b - center, normal),
                    Vector3.Dot(c - center, normal)
                };
                for (int edge = 0; edge < 3; edge++)
                {
                    int next = (edge + 1) % 3;
                    float d0 = distances[edge];
                    float d1 = distances[next];
                    if (Mathf.Abs(d0) <= onPlaneTolerance)
                        intersections.Add(vertices[edge]);
                    if ((d0 < -onPlaneTolerance && d1 > onPlaneTolerance) ||
                        (d0 > onPlaneTolerance && d1 < -onPlaneTolerance))
                    {
                        float t = d0 / (d0 - d1);
                        intersections.Add(Vector3.LerpUnclamped(vertices[edge], vertices[next], t));
                    }
                }
            }
            return intersections;
        }

        static void LogRadiusStats(string poseName, SeatedHandSide side, string location,
                                   List<float> radii, float wristFlexion)
        {
            if (radii.Count == 0)
            {
                TestContext.WriteLine("wrist radius {0} {1} {2}: no section samples",
                    poseName, side, location);
                return;
            }

            radii.Sort();
            float minimum = radii[0];
            float median = radii[radii.Count / 2];
            float p95 = radii[Mathf.Clamp(Mathf.CeilToInt(radii.Count * 0.95f) - 1, 0, radii.Count - 1)];
            float maximum = radii[radii.Count - 1];
            TestContext.WriteLine(
                "wrist radius {0} {1} {2}: n={3} min={4:F4}m median={5:F4}m p95={6:F4}m max={7:F4}m forearmToPalmAngle={8:F1}deg",
                poseName, side, location, radii.Count, minimum, median, p95, maximum, wristFlexion);
        }

        static void LogBodyRendererBindContract(SkinnedMeshRenderer[] renderers)
        {
            Transform sharedRootBone = renderers[0] ? renderers[0].rootBone : null;
            for (int i = 0; i < renderers.Length; i++)
            {
                SkinnedMeshRenderer renderer = renderers[i];
                if (!renderer || !renderer.sharedMesh) continue;
                Mesh mesh = renderer.sharedMesh;
                bool sameRoot = renderer.rootBone == sharedRootBone;
                bool bindPoseMatchesBoneArray = mesh.bindposes.Length == renderer.bones.Length;
                TestContext.WriteLine(
                    "body renderer bind {0}: rootBone={1} sharedRoot={2} bones={3} bindposes={4} " +
                    "boneArrayMatchesBindposes={5}",
                    renderer.name, renderer.rootBone ? renderer.rootBone.name : "null", sameRoot,
                    renderer.bones != null ? renderer.bones.Length : 0, mesh.bindposes.Length,
                    bindPoseMatchesBoneArray);
            }
        }

        static float HandChainWeight(int vertex, BoneWeight[] weights, HashSet<int> wristChain)
        {
            if (vertex < 0 || vertex >= weights.Length) return 0f;
            BoneWeight weight = weights[vertex];
            float total = weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;
            if (total <= 1e-6f) return 0f;
            float chain = 0f;
            if (wristChain.Contains(weight.boneIndex0)) chain += weight.weight0;
            if (wristChain.Contains(weight.boneIndex1)) chain += weight.weight1;
            if (wristChain.Contains(weight.boneIndex2)) chain += weight.weight2;
            if (wristChain.Contains(weight.boneIndex3)) chain += weight.weight3;
            return chain / total;
        }

        static Transform FindLandmark(Transform root, string semanticName)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, semanticName)) return candidate;
            return null;
        }

        static BakedSurface Bake(SkinnedMeshRenderer renderer)
        {
            var baked = new Mesh { name = renderer.name + "__PicoSurfaceAudit" };
            renderer.BakeMesh(baked, true);
            Vector3[] vertices = baked.vertices;
            var world = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
                world[i] = renderer.transform.TransformPoint(vertices[i]);

            var triangles = new List<int>();
            for (int submesh = 0; submesh < baked.subMeshCount; submesh++)
                triangles.AddRange(baked.GetTriangles(submesh));

            UnityEngine.Object.DestroyImmediate(baked);
            return new BakedSurface
            {
                Name = renderer.gameObject.name,
                WorldVertices = world,
                Triangles = triangles.ToArray()
            };
        }

        static int[] GetBoundaryVertices(int[] triangles)
        {
            var edgeCounts = new Dictionary<ulong, int>();
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                AddEdge(edgeCounts, triangles[i], triangles[i + 1]);
                AddEdge(edgeCounts, triangles[i + 1], triangles[i + 2]);
                AddEdge(edgeCounts, triangles[i + 2], triangles[i]);
            }

            var result = new HashSet<int>();
            foreach (KeyValuePair<ulong, int> edge in edgeCounts)
            {
                if (edge.Value != 1) continue;
                result.Add((int)(edge.Key >> 32));
                result.Add((int)(edge.Key & 0xffffffff));
            }
            int[] unique = new int[result.Count];
            result.CopyTo(unique);
            return unique;
        }

        static void AddEdge(Dictionary<ulong, int> edges, int a, int b)
        {
            int min = Math.Min(a, b);
            int max = Math.Max(a, b);
            ulong key = ((ulong)(uint)min << 32) | (uint)max;
            edges.TryGetValue(key, out int count);
            edges[key] = count + 1;
        }

        static List<Vector3[]> GetLocalTriangles(BakedSurface surface, Vector3 center, float radius)
        {
            float radiusSquared = radius * radius;
            var result = new List<Vector3[]>();
            for (int i = 0; i + 2 < surface.Triangles.Length; i += 3)
            {
                Vector3 a = surface.WorldVertices[surface.Triangles[i]];
                Vector3 b = surface.WorldVertices[surface.Triangles[i + 1]];
                Vector3 c = surface.WorldVertices[surface.Triangles[i + 2]];
                if ((a - center).sqrMagnitude > radiusSquared &&
                    (b - center).sqrMagnitude > radiusSquared &&
                    (c - center).sqrMagnitude > radiusSquared)
                    continue;
                result.Add(new[] { a, b, c });
            }
            return result;
        }

        static float PointTriangleDistanceSquared(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 ap = p - a;
            float d1 = Vector3.Dot(ab, ap);
            float d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return ap.sqrMagnitude;

            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp);
            float d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return bp.sqrMagnitude;

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float v = d1 / (d1 - d3);
                return (p - (a + v * ab)).sqrMagnitude;
            }

            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp);
            float d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return cp.sqrMagnitude;

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float w = d2 / (d2 - d6);
                return (p - (a + w * ac)).sqrMagnitude;
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            {
                float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return (p - (b + w * (c - b))).sqrMagnitude;
            }

            float denominator = 1f / (va + vb + vc);
            float baryV = vb * denominator;
            float baryW = vc * denominator;
            Vector3 projection = a + ab * baryV + ac * baryW;
            return (p - projection).sqrMagnitude;
        }

        static void LogTorsoDeformation(SkinnedMeshRenderer renderer, BakedSurface baseline,
                                        BakedSurface current, string poseName)
        {
            Transform root = renderer.transform.root;
            Vector3 eyeLocal = root.InverseTransformPoint(root.Find("BodyRoot/EyeCenter").position);
            var displacements = new List<float>();
            var trunkOnlyDisplacements = new List<float>();
            Mesh mesh = renderer.sharedMesh;
            BoneWeight[] weights = mesh != null ? mesh.boneWeights : Array.Empty<BoneWeight>();
            Transform[] bones = renderer.bones;
            int count = Mathf.Min(baseline.WorldVertices.Length, current.WorldVertices.Length);
            for (int i = 0; i < count; i++)
            {
                Vector3 local = root.InverseTransformPoint(baseline.WorldVertices[i]);
                if (Mathf.Abs(local.x) > 0.16f || Mathf.Abs(local.z) > 0.23f ||
                    local.y < eyeLocal.y - 1.0f || local.y > eyeLocal.y - 0.12f)
                    continue;
                float displacement = Vector3.Distance(baseline.WorldVertices[i], current.WorldVertices[i]);
                displacements.Add(displacement);
                if (i >= weights.Length || !HasArmInfluence(weights[i], bones))
                    trunkOnlyDisplacements.Add(displacement);
            }

            if (displacements.Count == 0)
            {
                TestContext.WriteLine("torso mesh {0} {1}: no torso-region vertices selected", poseName, renderer.name);
                return;
            }

            displacements.Sort();
            float p95 = displacements[Mathf.Clamp(Mathf.CeilToInt(displacements.Count * 0.95f) - 1,
                0, displacements.Count - 1)];
            float maximum = displacements[displacements.Count - 1];
            float trunkP95 = Percentile95(trunkOnlyDisplacements);
            float trunkMax = trunkOnlyDisplacements.Count > 0
                ? trunkOnlyDisplacements[trunkOnlyDisplacements.Count - 1]
                : float.NaN;
            TestContext.WriteLine(
                "torso-region movement {0} {1}: allVertices={2} p95={3:F4}m max={4:F4}m; " +
                "no-arm-weight vertices={5} p95={6:F4}m max={7:F4}m",
                poseName, renderer.name, displacements.Count, p95, maximum,
                trunkOnlyDisplacements.Count, trunkP95, trunkMax);
        }

        static bool HasArmInfluence(BoneWeight weight, Transform[] bones)
        {
            return IsArmInfluence(weight.boneIndex0, weight.weight0, bones) ||
                   IsArmInfluence(weight.boneIndex1, weight.weight1, bones) ||
                   IsArmInfluence(weight.boneIndex2, weight.weight2, bones) ||
                   IsArmInfluence(weight.boneIndex3, weight.weight3, bones);
        }

        static bool IsArmInfluence(int boneIndex, float weight, Transform[] bones)
        {
            if (weight <= 1e-4f || boneIndex < 0 || boneIndex >= bones.Length || !bones[boneIndex])
                return false;
            string name = bones[boneIndex].name;
            return name.IndexOf("arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("wrist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("finger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("pinky", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static float Percentile95(List<float> values)
        {
            if (values == null || values.Count == 0) return float.NaN;
            values.Sort();
            return values[Mathf.Clamp(Mathf.CeilToInt(values.Count * 0.95f) - 1,
                0, values.Count - 1)];
        }
    }
}
#endif
