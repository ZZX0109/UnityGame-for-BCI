using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Exercises the cuff fitter on the delivered full-body prefab. The before and
    /// after cuff measurements are independently collected from BakeMesh output at
    /// the same pose; source meshes and every non-hand renderer are also snapshotted.
    /// </summary>
    public sealed class AvatarWristCuffFitTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const float BakeAgreementToleranceMeters = 0.0015f;
        const float VertexPositionToleranceMeters = 0.00001f;
        const float CuffSampleAxialMinMeters = -0.012f;
        const float CuffSampleAxialMaxMeters = -0.008f;
        const float CuffSampleDistanceLimitMeters = 0.040f;
        const float DeformationAxialMinMeters = -0.030f;
        const float DeformationAxialMaxMeters = 0.015f;
        GameObject _instance;
        SkinWeights _originalSkinWeights;

        sealed class MeshSnapshot
        {
            public Mesh mesh;
            public Vector3[] vertices;
            public int[][] triangles;
            public Matrix4x4[] bindposes;
            public BoneWeight[] weights;
        }

        sealed class RendererSnapshot
        {
            public Renderer renderer;
            public Material[] materials;
            public bool enabled;
            public bool forceRenderingOff;
            public Mesh mesh;
        }

        sealed class TransformSnapshot
        {
            public Transform transform;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
        }

        sealed class SectionMeasure
        {
            public float width;
            public float depth;
            public int count;
        }

        sealed class CuffBake
        {
            public Vector3[] worldVertices;
            public int[] sampleIndices;
            public float width;
            public float depth;
            public int sampleCount;
        }

        sealed class HandBaseline
        {
            public string side;
            public Transform root;
            public SkinnedMeshRenderer renderer;
            public Transform wrist;
            public Transform middle;
            public Transform index;
            public MeshSnapshot source;
            public CuffBake beforeCuff;
            public SectionMeasure target;
            public Dictionary<TrackedJoint, Vector3> tipPositions;
        }

        [SetUp]
        public void SetUp()
        {
            _originalSkinWeights = QualitySettings.skinWeights;
            QualitySettings.skinWeights = SkinWeights.FourBones;
        }

        [TearDown]
        public void TearDown()
        {
            if (_instance)
                Object.DestroyImmediate(_instance);
            QualitySettings.skinWeights = _originalSkinWeights;
        }

        [Test]
        public void FitTouchesOnlyBothPalmWeightedWristSectionsAndRestoresOnDestroy()
        {
            Assert.IsTrue(AvatarWristCuffFit.IsPalmSupportBone("hand.R_02"));
            Assert.IsTrue(AvatarWristCuffFit.IsPalmSupportBone("hand.R.001_011"));
            Assert.IsTrue(AvatarWristCuffFit.IsPalmSupportBone("index_base.R_012"));
            Assert.IsTrue(AvatarWristCuffFit.IsPalmSupportBone("thumb_01.R_08"));
            Assert.IsTrue(AvatarWristCuffFit.IsPalmSupportBone("thumb_02.R_09"));
            Assert.IsFalse(AvatarWristCuffFit.IsPalmSupportBone("index_03.R_end_053"));

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The test requires the delivered full-body prefab.");
            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(_instance);

            // Make BakeMesh and the production weighted-matrix measurement use
            // the same influence cap regardless of the QA project's active tier.
            foreach (SkinnedMeshRenderer renderer in _instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                renderer.quality = SkinQuality.Bone4;

            ElenaWristAligner.HealBody(_instance.transform);
            FullBodyPoseController controller = _instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(controller, "The delivered body rig must expose both elbows and wrists.");
            SkinnedMeshRenderer body = FindSkinnedRenderer(_instance.transform, "Body");
            Assert.IsNotNull(body, "The underlying body skin renderer must exist.");

            Debug.Log("[CuffSkinningDiagnostic] global skinWeights=" + QualitySettings.skinWeights +
                      "; project tier=" + QualitySettings.GetQualityLevel() +
                      " (" + QualitySettings.names[QualitySettings.GetQualityLevel()] + ")");
            LogRendererSkinningConfiguration("body", body);
            foreach (string side in new[] { "L", "R" })
            {
                Transform handRoot = FindTransform(_instance.transform,
                    side == "L" ? "ElenaHand_L" : "ElenaHand_R");
                Assert.IsNotNull(handRoot);
                SkinnedMeshRenderer handRenderer = handRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.IsNotNull(handRenderer);
                LogRendererSkinningConfiguration("hand " + side, handRenderer);
                DiagnoseFirstCuffVertex(handRenderer,
                    FindBone(handRoot, "hand.R_02"),
                    FindBone(handRoot, "middle_01.R_025"),
                    FindBone(handRoot, "index_01.R_017"));
            }

            HandBaseline left = CaptureHand("L", _instance.transform, controller.leftWrist,
                controller.leftElbow, body);
            HandBaseline right = CaptureHand("R", _instance.transform, controller.rightWrist,
                controller.rightElbow, body);
            Assert.AreNotSame(left.renderer, right.renderer);

            Renderer[] allRenderers = _instance.GetComponentsInChildren<Renderer>(true);
            var rendererSnapshots = new Dictionary<Renderer, RendererSnapshot>();
            foreach (Renderer renderer in allRenderers)
                rendererSnapshots.Add(renderer, CaptureRenderer(renderer));

            SkinnedMeshRenderer[] allSkinned = _instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var meshSnapshots = new Dictionary<SkinnedMeshRenderer, MeshSnapshot>();
            foreach (SkinnedMeshRenderer renderer in allSkinned)
            {
                Assert.IsNotNull(renderer.sharedMesh, renderer.name + " has no source mesh");
                Assert.IsTrue(renderer.sharedMesh.isReadable, renderer.name + " source mesh must be readable");
                meshSnapshots.Add(renderer, CaptureMesh(renderer.sharedMesh));
            }

            TransformSnapshot[] transformsBefore = CaptureTransforms(_instance.transform);
            var fit = _instance.AddComponent<AvatarWristCuffFit>();
            int fittedCount = fit.Apply();

            Assert.AreEqual(2, fittedCount, "Apply must fit exactly the left and right Elena hand meshes.");
            Assert.AreEqual(2, fit.Measurements.Count, "one independent fit measurement is required per side");
            Assert.AreNotEqual(fit.Measurements[0].side, fit.Measurements[1].side,
                "measurements must report two distinct anatomical sides");
            Assert.Contains("L", new[] { fit.Measurements[0].side, fit.Measurements[1].side });
            Assert.Contains("R", new[] { fit.Measurements[0].side, fit.Measurements[1].side });

            // Apply is render-only. It must leave the complete articulated body pose intact.
            AssertTransformsUnchanged(transformsBefore, "the fitter must not move or rotate any rig transform");

            AssertHandFit(left, fit.Measurements, meshSnapshots[left.renderer], rendererSnapshots);
            AssertHandFit(right, fit.Measurements, meshSnapshots[right.renderer], rendererSnapshots);

            // Neither the body nor clothes/shoes/head may change meshes, materials,
            // component-enabled state, or force-rendering visibility.
            var handRenderers = new HashSet<SkinnedMeshRenderer> { left.renderer, right.renderer };
            AssertNonHandRenderersUnchanged(rendererSnapshots, handRenderers,
                "cuff fitting is scoped to the two Elena hand renderers");

            // Every imported library mesh remains bit-for-bit equivalent at the
            // vertex/index/bindpose/weight levels, including both hand source meshes.
            foreach (KeyValuePair<SkinnedMeshRenderer, MeshSnapshot> pair in meshSnapshots)
                AssertMeshUnchanged(pair.Value, pair.Key.name + " source library mesh must remain untouched");

            Mesh leftClone = left.renderer.sharedMesh;
            Mesh rightClone = right.renderer.sharedMesh;
            Assert.AreNotSame(left.source.mesh, leftClone);
            Assert.AreNotSame(right.source.mesh, rightClone);
            Assert.AreNotSame(leftClone, rightClone, "each side must own a separate fitted mesh clone");

            // Unity does not dispatch OnDestroy for this never-enabled component
            // in EditMode. Invoke only this cleanup callback, then destroy it.
            MethodInfo onDestroy = typeof(AvatarWristCuffFit).GetMethod("OnDestroy",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(onDestroy, "The fitter must expose its private cleanup callback.");
            onDestroy.Invoke(fit, null);
            Object.DestroyImmediate(fit);
            Assert.AreSame(left.source.mesh, left.renderer.sharedMesh,
                "destroying the fitter must restore the original left mesh");
            Assert.AreSame(right.source.mesh, right.renderer.sharedMesh,
                "destroying the fitter must restore the original right mesh");
            Assert.IsTrue(leftClone == null && rightClone == null,
                "destroying the fitter must release its per-instance mesh clones");
            AssertNonHandRenderersUnchanged(rendererSnapshots, handRenderers,
                "restoring fitted hand meshes must not affect body or garment renderers");
            AssertHandRenderersUnchanged(rendererSnapshots, handRenderers,
                "destroying the fitter must preserve each hand renderer's original materials and visibility");
            foreach (KeyValuePair<SkinnedMeshRenderer, MeshSnapshot> pair in meshSnapshots)
                AssertMeshUnchanged(pair.Value, pair.Key.name + " source mesh must stay unchanged after restore");
        }

        static void LogRendererSkinningConfiguration(string label, SkinnedMeshRenderer renderer)
        {
            Transform rootBone = renderer.rootBone;
            Mesh mesh = renderer.sharedMesh;
            Debug.Log("[CuffSkinningDiagnostic] " + label + " renderer=" + renderer.name +
                      " quality=" + renderer.quality + " blendShapeCount=" +
                      (mesh ? mesh.blendShapeCount : -1) +
                      " localScale=" + Format(renderer.transform.localScale) +
                      " lossyScale=" + Format(renderer.transform.lossyScale) +
                      " rootBone=" + (rootBone ? rootBone.name : "<null>") +
                      " rootLocalScale=" + (rootBone ? Format(rootBone.localScale) : "<null>") +
                      " rootLossyScale=" + (rootBone ? Format(rootBone.lossyScale) : "<null>"));
            if (!mesh)
                return;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                float weight = renderer.GetBlendShapeWeight(i);
                if (!Mathf.Approximately(weight, 0f))
                    Debug.Log("[CuffSkinningDiagnostic] " + label + " active blendShape[" + i + "]=" +
                              mesh.GetBlendShapeName(i) + " weight=" + weight.ToString("F3"));
            }
        }

        static void DiagnoseFirstCuffVertex(SkinnedMeshRenderer renderer,
            Transform wrist, Transform middle, Transform index)
        {
            Mesh source = renderer.sharedMesh;
            if (!source || !wrist || !middle || !index)
            {
                Debug.LogWarning("[CuffSkinningDiagnostic] Missing hand mesh/landmark; first-vertex probe skipped.");
                return;
            }

            Vector3 forward = (middle.position - wrist.position).normalized;
            Vector3 width = Vector3.ProjectOnPlane(index.position - wrist.position, forward).normalized;
            bool[] palmBones = PalmBoneMask(renderer.bones);
            Matrix4x4[] maps = new Matrix4x4[renderer.bones.Length];
            Matrix4x4[] bindposes = source.bindposes;
            for (int i = 0; i < maps.Length; i++)
            {
                if (!renderer.bones[i] || i >= bindposes.Length)
                {
                    Debug.LogWarning("[CuffSkinningDiagnostic] Invalid bone/bindpose at slot " + i +
                                     "; first-vertex probe skipped.");
                    return;
                }
                maps[i] = renderer.transform.worldToLocalMatrix *
                          renderer.bones[i].localToWorldMatrix * bindposes[i];
            }

            Mesh bakeFalse = new Mesh();
            Mesh bakeTrue = new Mesh();
            try
            {
                renderer.BakeMesh(bakeFalse, false);
                renderer.BakeMesh(bakeTrue, true);
                Vector3[] bakedWithoutScale = bakeFalse.vertices;
                Vector3[] bakedWithScale = bakeTrue.vertices;
                BoneWeight[] weights = source.boneWeights;
                Vector3[] vertices = source.vertices;
                int selected = -1;
                Vector3 manualLocal = default;
                Vector3 manualWorld = default;
                foreach (int candidate in UniqueTriangleVertices(source))
                {
                    if (candidate >= weights.Length || candidate >= bakedWithoutScale.Length ||
                        candidate >= bakedWithScale.Length || PalmWeight(weights[candidate], palmBones) < .7f)
                        continue;
                    Matrix4x4 skin = DiagnosticSkin(maps, weights[candidate]);
                    Vector3 candidateLocal = skin.MultiplyPoint3x4(vertices[candidate]);
                    Vector3 candidateWorld = renderer.transform.TransformPoint(candidateLocal);
                    Vector3 delta = candidateWorld - wrist.position;
                    float axial = Vector3.Dot(delta, forward);
                    if (axial < CuffSampleAxialMinMeters || axial > CuffSampleAxialMaxMeters ||
                        delta.sqrMagnitude > CuffSampleDistanceLimitMeters * CuffSampleDistanceLimitMeters)
                        continue;
                    selected = candidate;
                    manualLocal = candidateLocal;
                    manualWorld = candidateWorld;
                    break;
                }

                if (selected < 0)
                {
                    Debug.LogWarning("[CuffSkinningDiagnostic] No first eligible cuff vertex found.");
                    return;
                }

                Vector3 falseLocal = bakedWithoutScale[selected];
                Vector3 trueLocal = bakedWithScale[selected];
                Vector3 falseWorld = renderer.transform.TransformPoint(falseLocal);
                Vector3 trueWorldNoScale = Matrix4x4.TRS(renderer.transform.position,
                    renderer.transform.rotation, Vector3.one).MultiplyPoint3x4(trueLocal);
                Debug.Log("[CuffSkinningDiagnostic] " + renderer.name + " firstVertex=" + selected +
                          " global=" + QualitySettings.skinWeights + " renderer=" + renderer.quality +
                          " manualLocal=" + Format(manualLocal) +
                          " bakeFalseLocal=" + Format(falseLocal) +
                          " bakeTrueLocal=" + Format(trueLocal) +
                          " | false-true=" + Vector3.Distance(falseLocal, trueLocal).ToString("F6") + "m" +
                          " manual-false(local/world)=" +
                          Vector3.Distance(manualLocal, falseLocal).ToString("F6") + "/" +
                          Vector3.Distance(manualWorld, falseWorld).ToString("F6") + "m" +
                          " manual-true(local/noScaleWorld)=" +
                          Vector3.Distance(manualLocal, trueLocal).ToString("F6") + "/" +
                          Vector3.Distance(manualWorld, trueWorldNoScale).ToString("F6") + "m" +
                          " manualWorld=" + Format(manualWorld) +
                          " bakeFalseWorld=" + Format(falseWorld) +
                          " bakeTrueNoScaleWorld=" + Format(trueWorldNoScale));
            }
            finally
            {
                Object.DestroyImmediate(bakeFalse);
                Object.DestroyImmediate(bakeTrue);
            }
        }

        static Matrix4x4 DiagnosticSkin(Matrix4x4[] maps, BoneWeight weight)
        {
            Matrix4x4 result = Matrix4x4.zero;
            for (int i = 0; i < 16; i++)
                result[i] = maps[weight.boneIndex0][i] * weight.weight0 +
                            maps[weight.boneIndex1][i] * weight.weight1 +
                            maps[weight.boneIndex2][i] * weight.weight2 +
                            maps[weight.boneIndex3][i] * weight.weight3;
            return result;
        }

        static string Format(Vector3 value) => "(" + value.x.ToString("F6") + "," +
            value.y.ToString("F6") + "," + value.z.ToString("F6") + ")";

        HandBaseline CaptureHand(string side, Transform avatarRoot, Transform bodyWrist,
            Transform elbow, SkinnedMeshRenderer body)
        {
            string handName = side == "L" ? "ElenaHand_L" : "ElenaHand_R";
            Transform root = FindTransform(avatarRoot, handName);
            Assert.IsNotNull(root, "The prefab must contain " + handName + ".");
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Assert.AreEqual(1, renderers.Length,
                handName + " must own exactly one actual skinned hand mesh, independently of its bone driver.");

            Transform wrist = FindBone(root, "hand.R_02");
            Transform middle = FindBone(root, "middle_01.R_025");
            Transform index = FindBone(root, "index_01.R_017");
            Assert.IsNotNull(wrist, handName + " wrist landmark is required");
            Assert.IsNotNull(middle, handName + " middle-finger landmark is required");
            Assert.IsNotNull(index, handName + " index-finger landmark is required");
            Assert.IsNotNull(bodyWrist, side + " body wrist must be wired");
            Assert.IsNotNull(elbow, side + " body elbow must be wired");

            Mesh source = renderers[0].sharedMesh;
            Assert.IsNotNull(source);
            Assert.IsTrue(source.isReadable, handName + " cuff source mesh must be readable");
            MeshSnapshot snapshot = CaptureMesh(source);
            CuffBake before = BakeCuffSection(renderers[0], source, wrist, middle, index, null);
            Assert.Greater(before.sampleCount, 5, handName + " needs wrist/palm-weighted cuff samples");
            SectionMeasure target = BakeBodyForearmSection(body, bodyWrist, elbow, wrist, middle, index);
            Assert.Greater(target.count, 5, handName + " needs actual elbow-to-wrist skin samples");

            return new HandBaseline
            {
                side = side,
                root = root,
                renderer = renderers[0],
                wrist = wrist,
                middle = middle,
                index = index,
                source = snapshot,
                beforeCuff = before,
                target = target,
                tipPositions = CaptureTipPositions(root)
            };
        }

        static void AssertHandFit(HandBaseline baseline,
            List<AvatarWristCuffFit.FitMeasurement> measurements,
            MeshSnapshot original, Dictionary<Renderer, RendererSnapshot> rendererSnapshots)
        {
            AvatarWristCuffFit.FitMeasurement measurement = FindMeasurement(measurements, baseline.side);
            Assert.That(measurement.gainWidth, Is.InRange(1f, 2.5f), baseline.side + " width gain must be bounded");
            Assert.That(measurement.gainDepth, Is.InRange(1f, 2.5f), baseline.side + " depth gain must be bounded");
            Assert.Greater(measurement.beforeWidth, 0.003f);
            Assert.Greater(measurement.beforeDepth, 0.003f);
            Assert.Greater(measurement.targetWidth, 0.003f);
            Assert.Greater(measurement.targetDepth, 0.003f);
            Assert.Greater(measurement.changedVertices, 0,
                baseline.side + " fit must alter the proximal wrist surface");

            Assert.That(measurement.beforeWidth,
                Is.EqualTo(baseline.beforeCuff.width).Within(BakeAgreementToleranceMeters),
                baseline.side + " reported cuff width must match the independent pre-fit BakeMesh measurement");
            Assert.That(measurement.beforeDepth,
                Is.EqualTo(baseline.beforeCuff.depth).Within(BakeAgreementToleranceMeters),
                baseline.side + " reported cuff depth must match the independent pre-fit BakeMesh measurement");
            Assert.That(measurement.targetWidth,
                Is.EqualTo(baseline.target.width).Within(BakeAgreementToleranceMeters),
                baseline.side + " reported body width must match the independent elbow-section measurement");
            Assert.That(measurement.targetDepth,
                Is.EqualTo(baseline.target.depth).Within(BakeAgreementToleranceMeters),
                baseline.side + " reported body depth must match the independent elbow-section measurement");

            Mesh fitted = baseline.renderer.sharedMesh;
            Assert.IsNotNull(fitted);
            Assert.AreNotSame(original.mesh, fitted, baseline.side + " must use a per-instance fitted clone");
            AssertHandRendererUnchanged(rendererSnapshots, baseline.renderer,
                baseline.side + " fit must preserve hand renderer materials, enabled state and force-off state");
            AssertMeshStructureEqual(original, fitted,
                baseline.side + " fitted clone must preserve source topology, weights and bind poses");

            CuffBake after = BakeCuffSection(baseline.renderer, fitted,
                baseline.wrist, baseline.middle, baseline.index, baseline.beforeCuff.sampleIndices);
            Assert.AreEqual(baseline.beforeCuff.sampleCount, after.sampleCount,
                baseline.side + " before/after sections must use identical wrist-weighted vertices");

            float beforeError = Mathf.Abs(baseline.beforeCuff.width - baseline.target.width) +
                                Mathf.Abs(baseline.beforeCuff.depth - baseline.target.depth);
            float afterError = Mathf.Abs(after.width - baseline.target.width) +
                               Mathf.Abs(after.depth - baseline.target.depth);
            Assert.Less(afterError, beforeError - 0.00001f,
                baseline.side + " fitted BakeMesh p95 width/depth must reduce the measured body-skin gap");
            Assert.LessOrEqual(Mathf.Abs(after.width - baseline.target.width),
                Mathf.Abs(baseline.beforeCuff.width - baseline.target.width) + BakeAgreementToleranceMeters,
                baseline.side + " width error must not grow after fitting");
            Assert.LessOrEqual(Mathf.Abs(after.depth - baseline.target.depth),
                Mathf.Abs(baseline.beforeCuff.depth - baseline.target.depth) + BakeAgreementToleranceMeters,
                baseline.side + " depth error must not grow after fitting");

            Vector3[] beforeVertices = original.vertices;
            Vector3[] afterVertices = fitted.vertices;
            BoneWeight[] weights = original.weights;
            Transform[] bones = baseline.renderer.bones;
            bool[] palmBones = PalmBoneMask(bones);
            Vector3[] sourceWorld = baseline.beforeCuff.worldVertices;
            Vector3[] fittedWorld = after.worldVertices;
            int[] referenced = original.mesh.triangles;
            var referencedSet = new HashSet<int>(referenced);
            Vector3 forward = (baseline.middle.position - baseline.wrist.position).normalized;
            int changed = 0;

            for (int i = 0; i < beforeVertices.Length; i++)
            {
                bool vertexChanged = !SameComponents(beforeVertices[i], afterVertices[i]);
                if (vertexChanged)
                {
                    changed++;
                    Assert.IsTrue(referencedSet.Contains(i),
                        baseline.side + " must not edit an unreferenced mesh vertex");
                    Assert.GreaterOrEqual(PalmWeight(weights[i], palmBones), 0.25f,
                        baseline.side + " moved vertices must be wrist/palm weighted");
                    Vector3 delta = sourceWorld[i] - baseline.wrist.position;
                    float palmward = Vector3.Dot(delta, forward);
                    float radial = Vector3.ProjectOnPlane(delta, forward).magnitude;
                    Assert.That(palmward, Is.InRange(
                            DeformationAxialMinMeters - 0.0001f,
                            DeformationAxialMaxMeters + 0.00001f),
                        baseline.side + " moved vertex must stay inside the -30..+15 mm wrist fit zone");
                    Assert.LessOrEqual(radial, 0.0501f,
                        baseline.side + " moved vertex must remain within the measured wrist envelope");
                    Assert.Greater(Vector3.Distance(sourceWorld[i], fittedWorld[i]), 0.000001f,
                        baseline.side + " changed bind vertices must move the rendered cuff surface");
                }
                else
                {
                    float palmward = Vector3.Dot(sourceWorld[i] - baseline.wrist.position, forward);
                    if (palmward < DeformationAxialMinMeters ||
                        palmward >= DeformationAxialMaxMeters)
                        Assert.Less(Vector3.Distance(sourceWorld[i], fittedWorld[i]), VertexPositionToleranceMeters,
                            baseline.side + " vertices outside the -30..+15 mm fit zone must remain unchanged in BakeMesh");
                }
            }
            Assert.AreEqual(measurement.changedVertices, changed,
                baseline.side + " reported changed vertex count must match the cloned vertex array");

            Dictionary<TrackedJoint, Vector3> tipsAfter = CaptureTipPositions(baseline.root);
            foreach (KeyValuePair<TrackedJoint, Vector3> tip in baseline.tipPositions)
                Assert.Less(Vector3.Distance(tip.Value, tipsAfter[tip.Key]), VertexPositionToleranceMeters,
                    baseline.side + " finger tip joint " + tip.Key + " must remain in place");

        }

        static AvatarWristCuffFit.FitMeasurement FindMeasurement(
            List<AvatarWristCuffFit.FitMeasurement> measurements, string side)
        {
            foreach (AvatarWristCuffFit.FitMeasurement measurement in measurements)
                if (measurement.side == side)
                    return measurement;
            Assert.Fail("No cuff fit measurement was reported for side " + side);
            return default;
        }

        static CuffBake BakeCuffSection(SkinnedMeshRenderer renderer, Mesh mesh,
            Transform wrist, Transform middle, Transform index, int[] fixedSampleIndices)
        {
            Vector3 forward = (middle.position - wrist.position).normalized;
            Vector3 width = Vector3.ProjectOnPlane(index.position - wrist.position, forward).normalized;
            Vector3 depth = Vector3.Cross(forward, width).normalized;
            bool[] palmBones = PalmBoneMask(renderer.bones);
            var baked = new Mesh();
            try
            {
                renderer.BakeMesh(baked, true);
                Vector3[] vertices = baked.vertices;
                var worldVertices = new Vector3[vertices.Length];
                for (int i = 0; i < vertices.Length; i++)
                    worldVertices[i] = renderer.transform.TransformPoint(vertices[i]);

                int[] candidates = fixedSampleIndices ?? UniqueTriangleVertices(mesh);
                var indices = new List<int>();
                var widthValues = new List<float>();
                var depthValues = new List<float>();
                BoneWeight[] weights = mesh.boneWeights;
                foreach (int i in candidates)
                {
                    if (fixedSampleIndices == null)
                    {
                        if (PalmWeight(weights[i], palmBones) < 0.7f)
                            continue;
                        Vector3 delta = worldVertices[i] - wrist.position;
                        float axial = Vector3.Dot(delta, forward);
                        if (axial < CuffSampleAxialMinMeters || axial > CuffSampleAxialMaxMeters ||
                            delta.sqrMagnitude > CuffSampleDistanceLimitMeters * CuffSampleDistanceLimitMeters)
                            continue;
                    }

                    Vector3 sampleDelta = worldVertices[i] - wrist.position;
                    widthValues.Add(Mathf.Abs(Vector3.Dot(sampleDelta, width)));
                    depthValues.Add(Mathf.Abs(Vector3.Dot(sampleDelta, depth)));
                    indices.Add(i);
                }
                return new CuffBake
                {
                    worldVertices = worldVertices,
                    sampleIndices = indices.ToArray(),
                    width = Percentile95(widthValues),
                    depth = Percentile95(depthValues),
                    sampleCount = indices.Count
                };
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        static SectionMeasure BakeBodyForearmSection(SkinnedMeshRenderer body,
            Transform bodyWrist, Transform elbow, Transform handWrist, Transform middle, Transform index)
        {
            Vector3 armAxis = (bodyWrist.position - elbow.position).normalized;
            Vector3 forward = (middle.position - handWrist.position).normalized;
            Vector3 handWidth = Vector3.ProjectOnPlane(index.position - handWrist.position, forward).normalized;
            Vector3 bodyWidth = Vector3.ProjectOnPlane(handWidth, armAxis).normalized;
            Vector3 bodyDepth = Vector3.Cross(armAxis, bodyWidth).normalized;
            var baked = new Mesh();
            try
            {
                body.BakeMesh(baked, true);
                Vector3[] vertices = baked.vertices;
                Mesh mesh = body.sharedMesh;
                var widthValues = new List<float>();
                var depthValues = new List<float>();
                foreach (int i in UniqueTriangleVertices(mesh))
                {
                    Vector3 delta = body.transform.TransformPoint(vertices[i]) - bodyWrist.position;
                    float axial = Vector3.Dot(delta, armAxis);
                    Vector3 radial = Vector3.ProjectOnPlane(delta, armAxis);
                    if (axial < -0.028f || axial > -0.012f || radial.sqrMagnitude > 0.05f * 0.05f)
                        continue;
                    widthValues.Add(Mathf.Abs(Vector3.Dot(delta, bodyWidth)));
                    depthValues.Add(Mathf.Abs(Vector3.Dot(delta, bodyDepth)));
                }
                return new SectionMeasure
                {
                    width = Percentile95(widthValues),
                    depth = Percentile95(depthValues),
                    count = widthValues.Count
                };
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        static bool[] PalmBoneMask(Transform[] bones)
        {
            var palmBones = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                palmBones[i] = bones[i] && AvatarWristCuffFit.IsPalmSupportBone(bones[i].name);
            return palmBones;
        }

        static bool SameComponents(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

        static float PalmWeight(BoneWeight weight, bool[] palmBones)
        {
            return (palmBones[weight.boneIndex0] ? weight.weight0 : 0f) +
                   (palmBones[weight.boneIndex1] ? weight.weight1 : 0f) +
                   (palmBones[weight.boneIndex2] ? weight.weight2 : 0f) +
                   (palmBones[weight.boneIndex3] ? weight.weight3 : 0f);
        }

        static Dictionary<TrackedJoint, Vector3> CaptureTipPositions(Transform handRoot)
        {
            TrackedJoint[] tips =
            {
                TrackedJoint.ThumbTip, TrackedJoint.IndexTip, TrackedJoint.MiddleTip,
                TrackedJoint.RingTip, TrackedJoint.LittleTip
            };
            var result = new Dictionary<TrackedJoint, Vector3>();
            foreach (TrackedJoint tip in tips)
            {
                Transform bone = FindBone(handRoot, HandJointRetargeter.ElenaBoneName(tip));
                Assert.IsNotNull(bone, "Missing hand tip bone for " + tip);
                result.Add(tip, bone.position);
            }
            return result;
        }

        static TransformSnapshot[] CaptureTransforms(Transform root)
        {
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            var result = new TransformSnapshot[transforms.Length];
            for (int i = 0; i < transforms.Length; i++)
                result[i] = new TransformSnapshot
                {
                    transform = transforms[i],
                    localPosition = transforms[i].localPosition,
                    localRotation = transforms[i].localRotation,
                    localScale = transforms[i].localScale
                };
            return result;
        }

        static void AssertTransformsUnchanged(TransformSnapshot[] snapshots, string message)
        {
            foreach (TransformSnapshot snapshot in snapshots)
            {
                Assert.AreEqual(snapshot.localPosition, snapshot.transform.localPosition,
                    message + " (position: " + snapshot.transform.name + ")");
                Assert.AreEqual(snapshot.localRotation, snapshot.transform.localRotation,
                    message + " (rotation: " + snapshot.transform.name + ")");
                Assert.AreEqual(snapshot.localScale, snapshot.transform.localScale,
                    message + " (scale: " + snapshot.transform.name + ")");
            }
        }

        static MeshSnapshot CaptureMesh(Mesh mesh)
        {
            var triangles = new int[mesh.subMeshCount][];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = mesh.GetTriangles(i);
            return new MeshSnapshot
            {
                mesh = mesh,
                vertices = (Vector3[])mesh.vertices.Clone(),
                triangles = triangles,
                bindposes = (Matrix4x4[])mesh.bindposes.Clone(),
                weights = (BoneWeight[])mesh.boneWeights.Clone()
            };
        }

        static RendererSnapshot CaptureRenderer(Renderer renderer)
        {
            return new RendererSnapshot
            {
                renderer = renderer,
                materials = (Material[])renderer.sharedMaterials.Clone(),
                enabled = renderer.enabled,
                forceRenderingOff = renderer.forceRenderingOff,
                mesh = SharedMesh(renderer)
            };
        }

        static void AssertNonHandRenderersUnchanged(
            Dictionary<Renderer, RendererSnapshot> snapshots,
            HashSet<SkinnedMeshRenderer> handRenderers, string message)
        {
            foreach (KeyValuePair<Renderer, RendererSnapshot> pair in snapshots)
            {
                if (pair.Key is SkinnedMeshRenderer && handRenderers.Contains((SkinnedMeshRenderer)pair.Key))
                    continue;
                RendererSnapshot before = pair.Value;
                Assert.AreEqual(before.enabled, before.renderer.enabled,
                    message + " (enabled: " + before.renderer.name + ")");
                Assert.AreEqual(before.forceRenderingOff, before.renderer.forceRenderingOff,
                    message + " (forceRenderingOff: " + before.renderer.name + ")");
                CollectionAssert.AreEqual(before.materials, before.renderer.sharedMaterials,
                    message + " (materials: " + before.renderer.name + ")");
                Assert.AreSame(before.mesh, SharedMesh(before.renderer),
                    message + " (mesh: " + before.renderer.name + ")");
            }
        }

        static void AssertMeshUnchanged(MeshSnapshot snapshot, string message)
        {
            CollectionAssert.AreEqual(snapshot.vertices, snapshot.mesh.vertices, message + " (vertices)");
            Assert.AreEqual(snapshot.triangles.Length, snapshot.mesh.subMeshCount, message + " (submeshes)");
            for (int i = 0; i < snapshot.triangles.Length; i++)
                CollectionAssert.AreEqual(snapshot.triangles[i], snapshot.mesh.GetTriangles(i),
                    message + " (submesh " + i + " triangles)");
            CollectionAssert.AreEqual(snapshot.bindposes, snapshot.mesh.bindposes, message + " (bindposes)");
            CollectionAssert.AreEqual(snapshot.weights, snapshot.mesh.boneWeights, message + " (bone weights)");
        }

        static void AssertMeshStructureEqual(MeshSnapshot original, Mesh clone, string message)
        {
            Assert.AreEqual(original.mesh.vertexCount, clone.vertexCount, message + " (vertex count)");
            Assert.AreEqual(original.mesh.subMeshCount, clone.subMeshCount, message + " (submesh count)");
            for (int i = 0; i < original.triangles.Length; i++)
                CollectionAssert.AreEqual(original.triangles[i], clone.GetTriangles(i),
                    message + " (submesh " + i + " triangles)");
            CollectionAssert.AreEqual(original.bindposes, clone.bindposes, message + " (bindposes)");
            CollectionAssert.AreEqual(original.weights, clone.boneWeights, message + " (bone weights)");
        }

        static RendererSnapshot GetRendererSnapshot(
            Dictionary<Renderer, RendererSnapshot> snapshots, Renderer renderer)
        {
            Assert.IsTrue(snapshots.ContainsKey(renderer), "renderer must be inside the prefab snapshot");
            return snapshots[renderer];
        }

        static void AssertHandRenderersUnchanged(
            Dictionary<Renderer, RendererSnapshot> snapshots,
            HashSet<SkinnedMeshRenderer> handRenderers, string message)
        {
            foreach (SkinnedMeshRenderer renderer in handRenderers)
                AssertHandRendererUnchanged(snapshots, renderer, message);
        }

        static void AssertHandRendererUnchanged(
            Dictionary<Renderer, RendererSnapshot> snapshots,
            SkinnedMeshRenderer renderer, string message)
        {
            RendererSnapshot before = GetRendererSnapshot(snapshots, renderer);
            Assert.AreEqual(before.enabled, renderer.enabled, message + " (enabled)");
            Assert.AreEqual(before.forceRenderingOff, renderer.forceRenderingOff, message + " (forceRenderingOff)");
            CollectionAssert.AreEqual(before.materials, renderer.sharedMaterials, message + " (materials)");
        }

        static Mesh SharedMesh(Renderer renderer)
        {
            SkinnedMeshRenderer skinned = renderer as SkinnedMeshRenderer;
            if (skinned) return skinned.sharedMesh;
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            return filter ? filter.sharedMesh : null;
        }

        static int[] UniqueTriangleVertices(Mesh mesh) => new List<int>(new HashSet<int>(mesh.triangles)).ToArray();

        static float Percentile95(List<float> values)
        {
            if (values.Count == 0) return 0f;
            values.Sort();
            return values[Mathf.Clamp(Mathf.CeilToInt(0.95f * values.Count) - 1, 0, values.Count - 1)];
        }

        static Transform FindTransform(Transform root, string name)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (candidate.name == name)
                    return candidate;
            return null;
        }

        static SkinnedMeshRenderer FindSkinnedRenderer(Transform root, string name)
        {
            foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer.name == name)
                    return renderer;
            return null;
        }

        static Transform FindBone(Transform root, string semanticName)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, semanticName))
                    return candidate;
            return null;
        }
    }
}
