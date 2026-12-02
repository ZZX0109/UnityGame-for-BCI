using System;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Shared Editor-only authoring for the reusable analytic geometry target.
    /// Runtime projection/contact authority remains in <see cref="GraspGeometryTarget"/>.
    /// </summary>
    public static class GraspGeometryTargetAuthoring
    {
        public readonly struct Dimensions
        {
            public readonly float SphereRadiusM;
            public readonly Vector3 BoxSizeM;
            public readonly float CylinderRadiusM;
            public readonly float CylinderHeightM;
            public readonly Vector2 PlaneSizeM;

            public Dimensions(float sphereRadiusM, Vector3 boxSizeM,
                float cylinderRadiusM, float cylinderHeightM, Vector2 planeSizeM)
            {
                if (!IsPositiveFinite(sphereRadiusM) || !IsPositiveFinite(boxSizeM.x) ||
                    !IsPositiveFinite(boxSizeM.y) || !IsPositiveFinite(boxSizeM.z) ||
                    !IsPositiveFinite(cylinderRadiusM) ||
                    !IsPositiveFinite(cylinderHeightM) ||
                    !IsPositiveFinite(planeSizeM.x) || !IsPositiveFinite(planeSizeM.y))
                {
                    throw new ArgumentOutOfRangeException(nameof(sphereRadiusM),
                        "Every authored geometry dimension must be finite and positive metres.");
                }

                SphereRadiusM = sphereRadiusM;
                BoxSizeM = boxSizeM;
                CylinderRadiusM = cylinderRadiusM;
                CylinderHeightM = cylinderHeightM;
                PlaneSizeM = planeSizeM;
            }
        }

        public static GameObject EnsureReusableTargetPrefab(string prefabPath)
        {
            UnityEngine.Object existingAsset = AssetDatabase.LoadMainAssetAtPath(prefabPath);
            if (existingAsset != null)
                return ValidateTargetPrefab(existingAsset as GameObject, prefabPath);

            var root = new GameObject("GraspGeometryTarget");
            try
            {
                var target = root.AddComponent<GraspGeometryTarget>();
                target.objectId = 1;
                target.targetId = "configure-in-scene";
                target.shape = GraspGeometryTarget.SurfaceShape.Sphere;
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                return ValidateTargetPrefab(saved, prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        public static GameObject LoadRequiredTargetPrefab(string prefabPath) =>
            ValidateTargetPrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath), prefabPath);

        public static GraspGeometryTarget InstantiateTarget(GameObject prefab, Transform parent,
            int objectId, string targetId, GraspGeometryTarget.SurfaceShape shape,
            Dimensions dimensions, Material surfaceMaterial = null,
            string visualNamePrefix = "SurfaceVisual_")
        {
            if (parent == null)
                throw new ArgumentNullException(nameof(parent));
            ValidateTargetPrefab(prefab, prefab != null ? prefab.name : "<null>");
            if (objectId <= 0)
                throw new ArgumentOutOfRangeException(nameof(objectId));
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Target id is required.", nameof(targetId));

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab,
                parent.gameObject.scene);
            if (instance == null)
                throw new InvalidOperationException("Could not instantiate target prefab: " + prefab.name);

            try
            {
                instance.name = targetId;
                instance.transform.SetParent(parent, false);
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;

                GraspGeometryTarget target = instance.GetComponent<GraspGeometryTarget>();
                target.objectId = objectId;
                target.targetId = targetId;
                target.shape = shape;
                target.sphereRadiusM = dimensions.SphereRadiusM;
                target.boxSizeM = dimensions.BoxSizeM;
                target.cylinderRadiusM = dimensions.CylinderRadiusM;
                target.cylinderHeightM = dimensions.CylinderHeightM;
                target.planeSizeM = dimensions.PlaneSizeM;
                target.sceneCollider = CreateSurfaceVisual(target, surfaceMaterial,
                    visualNamePrefix).GetComponent<Collider>();

                if (!target.TryValidate(out string reason))
                    throw new InvalidOperationException(targetId + " invalid: " + reason);
                return target;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(instance);
                throw;
            }
        }

        static GameObject ValidateTargetPrefab(GameObject prefab, string prefabPath)
        {
            if (prefab == null)
                throw new InvalidOperationException("Missing reusable geometry target prefab: " + prefabPath);
            if (prefab.GetComponent<GraspGeometryTarget>() == null)
            {
                throw new InvalidOperationException(
                    "Reusable geometry target prefab is missing GraspGeometryTarget: " + prefabPath);
            }
            return prefab;
        }

        static GameObject CreateSurfaceVisual(GraspGeometryTarget target, Material material,
            string visualNamePrefix)
        {
            PrimitiveType primitive;
            Vector3 localScale;
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    primitive = PrimitiveType.Sphere;
                    localScale = Vector3.one * (target.sphereRadiusM * 2f);
                    break;
                case GraspGeometryTarget.SurfaceShape.Box:
                    primitive = PrimitiveType.Cube;
                    localScale = target.boxSizeM;
                    break;
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    primitive = PrimitiveType.Cylinder;
                    localScale = new Vector3(target.cylinderRadiusM * 2f,
                        target.cylinderHeightM * 0.5f, target.cylinderRadiusM * 2f);
                    break;
                case GraspGeometryTarget.SurfaceShape.Plane:
                    primitive = PrimitiveType.Cube;
                    localScale = new Vector3(target.planeSizeM.x, 0.001f, target.planeSizeM.y);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(target.shape), target.shape,
                        "Unsupported grasp geometry surface shape.");
            }

            GameObject visual = GameObject.CreatePrimitive(primitive);
            visual.name = (visualNamePrefix ?? string.Empty) + target.shape;
            visual.transform.SetParent(target.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = localScale;
            if (material != null)
                visual.GetComponent<Renderer>().sharedMaterial = material;
            return visual;
        }

        static bool IsPositiveFinite(float value) =>
            value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
