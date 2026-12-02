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
            // Stage 2 must observe the authored production scene. The R18 lab
            // conveniences would otherwise teleport targets or synthesize hand
            // placement if their defaults drift in the copied upstream scene.
            physical.contactDriver.repositionTargetsForReplay = false;
            physical.contactDriver.configureReplayHandPlacement = false;
            stage2.physicalLab = physical;
            stage2.contactDriver = physical.contactDriver;
            stage2.executor = physical.executor;
            stage2.palmRecorder = physical.contactDriver.palmRuntimeRecorder;
            stage2.initialScenario = InHandManipulationScenario.SphereTranslation;
            stage2.autoRun = true;
            stage2.autoStepIntervalS = 0.08f;
            stage2.replaySourceStepS = 1f / 60f;
            stage2.contactDistanceLimitM = 0.006f;
            stage2.maxContactPenetrationM = 0.16f;
            stage2.exportRelativePath = TracePath;
            stage2.statusText = physical.statusText;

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
                stage2.contactDriver.handSamplers.Length != 2)
                throw new InvalidOperationException("Stage 2 R19 references are incomplete.");
            if (stage2.contactDriver.repositionTargetsForReplay ||
                stage2.contactDriver.configureReplayHandPlacement)
                throw new InvalidOperationException(
                    "Stage 2 may not teleport targets or synthesize replay hand placement.");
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
