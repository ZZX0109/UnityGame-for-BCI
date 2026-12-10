using System;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Creates the Stage 2 lab by saving a configured copy of the accepted R19
    /// scene. The Elena hands, Host, Router, contact chain, objects and sole
    /// physical executor remain the same scene objects; no prefab graph is
    /// duplicated in code.
    /// </summary>
    public static class InHandManipulationLabBuilder
    {
        public const string Directory =
            "Assets/VirtualHand/Experiments/InHandManipulation";
        public const string ScenePath = Directory + "/InHandManipulationLab.unity";
        public const string TracePath = Directory + "/InHandManipulationTrace.ndjson";
        public const string CylinderColliderMeshPath =
            Directory + "/Stage2CylinderCollider.asset";
        const string PinchBallMaterialPath = Directory + "/PinchBall.mat";

        [MenuItem("Neuralife/Virtual Hand/Build R19 Stage 2 In-Hand Lab")]
        public static void BuildScene()
        {
            EnsureFolder();
            Scene scene = EditorSceneManager.OpenScene(
                PhysicalGraspLabBuilder.ScenePath, OpenSceneMode.Single);
            PhysicalGraspLabDriver physical = UnityEngine.Object
                .FindObjectOfType<PhysicalGraspLabDriver>(true);
            if (physical == null || physical.contactDriver == null ||
                physical.executor == null)
                throw new InvalidOperationException(
                    "Accepted R19 scene graph is unavailable.");

            InHandManipulationLabDriver stage2 = physical.GetComponent<
                InHandManipulationLabDriver>();
            if (stage2 == null)
                stage2 = physical.gameObject.AddComponent<
                    InHandManipulationLabDriver>();
            physical.externalExperimentControl = true;
            physical.autoRun = false;
            physical.showOnGui = false;
            // Stage 2 must observe the authored production scene. The R18 lab
            // conveniences would otherwise teleport targets or synthesize hand
            // placement if their defaults drift in the copied upstream scene.
            physical.contactDriver.repositionTargetsForReplay = false;
            physical.contactDriver.configureReplayHandPlacement = false;
            physical.contactDriver.usePreferredReplayContactDepth = true;
            physical.contactDriver.preferredReplayContactDepthM = -0.0055f;
            EnsureAnalyticSceneColliders(physical);
            stage2.physicalLab = physical;
            stage2.contactDriver = physical.contactDriver;
            stage2.executor = physical.executor;
            stage2.palmRecorder = physical.contactDriver.palmRuntimeRecorder;
            stage2.gravityCompensatedFreeSpace = true;
            stage2.supportSurfaceCollider = UnityEngine.Object
                .FindObjectsOfType<Collider>(true)
                .Single(value => value.name == "StaticTable");
            stage2.initialScenario = InHandManipulationScenario.SphereTranslation;
            stage2.autoRun = false;
            stage2.autoStepIntervalS = 0.08f;
            stage2.replaySourceStepS = 1f / 60f;
            stage2.contactDistanceLimitM = 0.006f;
            stage2.maxContactPenetrationM = 0.008f;
            stage2.colliderProbeDistanceM = 0.03f;
            stage2.colliderSurfaceToleranceM = 0.003f;
            stage2.exportRelativePath = TracePath;
            stage2.statusText = physical.statusText;
            stage2.useCalibratedSphereTranslation = true;
            stage2.taskCamera = UnityEngine.Object.FindObjectsOfType<Camera>(true)
                .Single(camera => camera.name == "ExperimentCamera");
            stage2.pinchBallMaterial = AssetDatabase.LoadAssetAtPath<Material>(PinchBallMaterialPath);
            if (!stage2.pinchBallMaterial)
                throw new InvalidOperationException("Could not load " + PinchBallMaterialPath);

            Transform root = physical.transform.root;
            AddMarker(root, "CONTRACT_STAGE2_FingerReplayThroughSingleRouter");
            AddMarker(root, "CONTRACT_STAGE2_ExistingConstraintExecutorOnly");
            AddMarker(root, "CONTRACT_STAGE2_NoObjectTransformTeleport");
            AddMarker(root, "CONTRACT_STAGE2_REPLAY_NotDeviceOrHumanMeasurement");
            foreach (GraspGeometryTarget target in physical.targets.Where(value =>
                         value != null &&
                         (value.shape == GraspGeometryTarget.SurfaceShape.Sphere ||
                          value.shape == GraspGeometryTarget.SurfaceShape.Cylinder)))
                AddOrientationMarker(target);

            Validate(stage2);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath, true))
                throw new InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[R19 Stage2] Built " + ScenePath);
        }

        public static void BuildSceneFromCommandLine() => BuildScene();

        static void Validate(InHandManipulationLabDriver stage2)
        {
            if (stage2.physicalLab.physicalBodies.Length < 3 ||
                stage2.physicalLab.targets.Length < 3 ||
                stage2.contactDriver.handSamplers.Length != 2 ||
                !stage2.gravityCompensatedFreeSpace ||
                stage2.supportSurfaceCollider == null)
                throw new InvalidOperationException("Stage 2 R19 references are incomplete.");
            if (stage2.contactDriver.repositionTargetsForReplay ||
                stage2.contactDriver.configureReplayHandPlacement ||
                !stage2.contactDriver.usePreferredReplayContactDepth ||
                Mathf.Abs(stage2.contactDriver.preferredReplayContactDepthM +
                          0.0055f) > 1e-6f)
                throw new InvalidOperationException(
                    "Stage 2 requires fixed objects, explicit wrist replay and " +
                    "real Elena vertices sampled at the frozen FSM enter depth.");
            if (UnityEngine.Object.FindObjectsOfType<PhysicalGraspExecutor>(true)
                    .Length != 1 ||
                UnityEngine.Object.FindObjectsOfType<VirtualHandHost>(true)
                    .Length != 1 ||
                UnityEngine.Object.FindObjectsOfType<HandInputRouter>(true)
                    .Length != 1)
                throw new InvalidOperationException(
                    "Stage 2 must reuse exactly one Host, Router and executor.");
            if (UnityEngine.Object.FindObjectsOfType<Joint>(true).Length != 0)
                throw new InvalidOperationException(
                    "No serialized Joint may exist before an authorized Attach.");
            if (stage2.physicalLab.targets.Any(value =>
                    value.transform.IsChildOf(stage2.contactDriver.handSamplers[0]
                        .handDriver.transform) ||
                    value.transform.IsChildOf(stage2.contactDriver.handSamplers[1]
                        .handDriver.transform)))
                throw new InvalidOperationException(
                    "A Stage 2 object must never be parented to a hand.");
            foreach (GraspGeometryTarget target in stage2.physicalLab.targets)
            {
                if (target == null || target.sceneCollider == null)
                    throw new InvalidOperationException(
                        "Stage 2 target requires one independent scene collider.");
                if (target.shape == GraspGeometryTarget.SurfaceShape.Cylinder &&
                    (!(target.sceneCollider is MeshCollider cylinderCollider) ||
                     !cylinderCollider.convex))
                    throw new InvalidOperationException(
                        "Stage 2 cylinder requires a convex mesh collider; " +
                        "Unity's primitive CapsuleCollider is not cylindrical.");
                if (target == null ||
                    (target.shape != GraspGeometryTarget.SurfaceShape.Sphere &&
                     target.shape != GraspGeometryTarget.SurfaceShape.Cylinder))
                    continue;
                Transform[] markers = target.transform.Cast<Transform>()
                    .Where(value => value.name == "OrientationMarker").ToArray();
                if (markers.Length != 1 ||
                    markers[0].GetComponent<Renderer>() == null ||
                    markers[0].GetComponent<Collider>() != null ||
                    markers[0].GetComponent<Rigidbody>() != null ||
                    markers[0].GetComponent<Joint>() != null)
                    throw new InvalidOperationException(
                        target.name + " requires one visual-only orientation marker.");
                Vector3 p = markers[0].localPosition;
                if (target.shape == GraspGeometryTarget.SurfaceShape.Sphere &&
                    p.magnitude <= target.sphereRadiusM)
                    throw new InvalidOperationException(
                        "Sphere orientation marker must lie outside the ideal surface.");
                if (target.shape == GraspGeometryTarget.SurfaceShape.Cylinder &&
                    (new Vector2(p.x, p.z).magnitude <= target.cylinderRadiusM ||
                     Mathf.Abs(p.y) <= 1e-6f))
                    throw new InvalidOperationException(
                        "Cylinder marker must be off-axis and axially asymmetric.");
            }
        }

        static void EnsureAnalyticSceneColliders(PhysicalGraspLabDriver physical)
        {
            foreach (GraspGeometryTarget target in physical.targets)
            {
                if (target == null ||
                    target.shape != GraspGeometryTarget.SurfaceShape.Cylinder)
                    continue;
                if (target.sceneCollider is MeshCollider existing &&
                    existing.convex)
                {
                    existing.sharedMesh = LoadOrCreateCylinderColliderMesh();
                    EditorUtility.SetDirty(existing);
                    continue;
                }

                Collider previous = target.sceneCollider;
                if (previous == null)
                    throw new InvalidOperationException(
                        target.targetId + " is missing its authored collider.");
                GameObject colliderObject = previous.gameObject;
                PhysicMaterial material = previous.sharedMaterial;
                bool isTrigger = previous.isTrigger;
                bool enabled = previous.enabled;
                UnityEngine.Object.DestroyImmediate(previous);
                MeshCollider replacement = colliderObject.AddComponent<MeshCollider>();
                replacement.sharedMesh = LoadOrCreateCylinderColliderMesh();
                replacement.convex = true;
                replacement.sharedMaterial = material;
                replacement.isTrigger = isTrigger;
                replacement.enabled = enabled;
                target.sceneCollider = replacement;
                EditorUtility.SetDirty(target);
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);

                PhysicalGraspBody body = physical.physicalBodies.Single(value =>
                    value != null && value.objectId == target.objectId);
                body.colliders = target.GetComponentsInChildren<Collider>(true);
                EditorUtility.SetDirty(body);
                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            }
        }

        static Mesh LoadOrCreateCylinderColliderMesh()
        {
            // The authored cylinder is ~0.20 m in radius. A 48-sided hull can
            // diverge from the analytic surface by more than the frozen 3 mm
            // validation tolerance at some Elena fingertip approach angles.
            // One hundred and twenty sides cook to a 122-face convex hull, below
            // Unity/PhysX's 255-face convex limit, while keeping the independent
            // surface within tolerance at the observed fingertip approach angles.
            const int segments = 120;
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(
                CylinderColliderMeshPath);
            bool create = mesh == null;
            if (create)
                mesh = new Mesh();
            mesh.Clear();
            mesh.name = "Stage2CylinderCollider120";

            var vertices = new Vector3[segments * 2 + 2];
            int bottomCenter = segments * 2;
            int topCenter = bottomCenter + 1;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                float x = Mathf.Cos(angle) * 0.5f;
                float z = Mathf.Sin(angle) * 0.5f;
                vertices[i * 2] = new Vector3(x, -1f, z);
                vertices[i * 2 + 1] = new Vector3(x, 1f, z);
            }
            vertices[bottomCenter] = new Vector3(0f, -1f, 0f);
            vertices[topCenter] = new Vector3(0f, 1f, 0f);

            var triangles = new int[segments * 12];
            int cursor = 0;
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                int bottom = i * 2;
                int top = bottom + 1;
                int nextBottom = next * 2;
                int nextTop = nextBottom + 1;
                triangles[cursor++] = bottom;
                triangles[cursor++] = nextTop;
                triangles[cursor++] = nextBottom;
                triangles[cursor++] = bottom;
                triangles[cursor++] = top;
                triangles[cursor++] = nextTop;
                triangles[cursor++] = topCenter;
                triangles[cursor++] = nextTop;
                triangles[cursor++] = top;
                triangles[cursor++] = bottomCenter;
                triangles[cursor++] = bottom;
                triangles[cursor++] = nextBottom;
            }
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (create)
                AssetDatabase.CreateAsset(mesh, CylinderColliderMeshPath);
            else
                EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static void AddOrientationMarker(GraspGeometryTarget target)
        {
            Transform marker = target.transform.Find("OrientationMarker");
            if (marker == null)
            {
                GameObject value = GameObject.CreatePrimitive(PrimitiveType.Cube);
                value.name = "OrientationMarker";
                marker = value.transform;
                marker.SetParent(target.transform, false);
                Collider collider = value.GetComponent<Collider>();
                if (collider != null)
                    UnityEngine.Object.DestroyImmediate(collider);
            }

            if (target.shape == GraspGeometryTarget.SurfaceShape.Sphere)
            {
                marker.localPosition = new Vector3(
                    target.sphereRadiusM + 0.0015f,
                    target.sphereRadiusM * 0.25f, 0f);
                marker.localScale = new Vector3(0.004f, 0.012f, 0.006f);
            }
            else
            {
                marker.localPosition = new Vector3(
                    target.cylinderRadiusM + 0.0015f,
                    target.cylinderHeightM * 0.22f, 0f);
                marker.localScale = new Vector3(0.004f, 0.018f, 0.007f);
            }
            marker.localRotation = Quaternion.Euler(17f, 29f, 11f);
        }

        static void AddMarker(Transform parent, string name)
        {
            if (parent.Find(name) != null)
                return;
            var value = new GameObject(name);
            value.transform.SetParent(parent, false);
        }

        static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments"))
                AssetDatabase.CreateFolder("Assets/VirtualHand", "Experiments");
            if (!AssetDatabase.IsValidFolder(Directory))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments",
                    "InHandManipulation");
        }
    }
}
