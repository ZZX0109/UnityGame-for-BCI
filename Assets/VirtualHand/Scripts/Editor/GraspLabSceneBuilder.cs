using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H09-151: programmatically builds the isolated Grasp Lab scene.
    ///
    /// Each prop root is an UNSCALED object frame (metric meters, no reflected
    /// basis); the scaled primitive mesh + collider hangs off a child, so the
    /// authored object-local contact targets keep exact metric meaning.
    /// Run via -executeMethod Neuralife.VirtualHand.Editor.GraspLabSceneBuilder.BuildScene
    /// or the "Neuralife/Grasp Lab/Build Scene" menu.
    /// </summary>
    public static class GraspLabSceneBuilder
    {
        private const string ScenePath = "Assets/VirtualHand/Scenes/Diagnostics/GraspLab.unity";
        private const string EvidenceJsonPath = "evidence/GLM-H09-151/targets.json";

        [MenuItem("Neuralife/Grasp Lab/Build Scene")]
        public static void BuildSceneMenuItem()
        {
            BuildScene();
        }

        /// <summary>Builds and saves the Grasp Lab scene; returns the saved scene path.</summary>
        public static string BuildScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            MakeTable();

            MakeProp(GraspLabFixture.GraspLabShape.Sphere, "GraspLab_Sphere",
                PrimitiveType.Sphere, new Vector3(0.06f, 0.06f, 0.06f), new Vector3(-0.15f, 0.03f, 0f));
            MakeProp(GraspLabFixture.GraspLabShape.Cylinder, "GraspLab_Cylinder",
                PrimitiveType.Cylinder, new Vector3(0.04f, 0.04f, 0.04f), new Vector3(0f, 0.04f, 0f));
            MakeProp(GraspLabFixture.GraspLabShape.Block, "GraspLab_Block",
                PrimitiveType.Cube, new Vector3(0.04f, 0.02f, 0.06f), new Vector3(0.15f, 0.01f, 0f));

            EnsureDirectory(ScenePath);
            if (!EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath))
            {
                throw new InvalidOperationException("SaveScene failed for " + ScenePath);
            }

            string jsonPath = Path.GetFullPath(EvidenceJsonPath);
            GraspLabGeometry.ExportTargets(jsonPath);
            Debug.Log("[GraspLabSceneBuilder] scene saved to " + ScenePath
                + ", targets exported to " + jsonPath);
            return ScenePath;
        }

        private static void MakeTable()
        {
            var table = GameObject.CreatePrimitive(PrimitiveType.Plane);
            table.name = "GraspLab_Table";
            table.transform.position = Vector3.zero;
            table.isStatic = true;
        }

        private static void MakeProp(GraspLabFixture.GraspLabShape shapeKind, string rootName,
            PrimitiveType meshType, Vector3 meshLocalScale, Vector3 rootPosition)
        {
            var root = new GameObject(rootName);
            root.transform.position = rootPosition;

            var mesh = GameObject.CreatePrimitive(meshType);
            mesh.name = rootName + "_Mesh";
            mesh.transform.SetParent(root.transform, false);
            mesh.transform.localScale = meshLocalScale;

            var fixture = root.AddComponent<GraspLabFixture>();
            fixture.shapeKind = shapeKind;
            fixture.props.Add(new GraspLabFixture.PropEntry
            {
                prop = mesh.transform,
                initialLocalPosition = mesh.transform.localPosition,
                initialLocalRotation = mesh.transform.localRotation,
                initialLocalScale = mesh.transform.localScale,
            });

            string shapeId = shapeKind.ToString().ToLowerInvariant();
            foreach (var target in GraspLabGeometry.Targets)
            {
                if (!string.Equals(target.ShapeId, shapeId, StringComparison.Ordinal))
                {
                    continue;
                }
                MakeMarker(root.transform, target);
            }
        }

        private static void MakeMarker(Transform root, GraspLabGeometry.ContactTarget target)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.DestroyImmediate(marker.GetComponent<Collider>());
            marker.name = "Target_" + target.AffordanceId + "_" + target.RoleId;
            marker.transform.SetParent(root, false);
            marker.transform.localPosition = target.PointM;
            marker.transform.localScale = new Vector3(0.004f, 0.004f, 0.004f);

            var arrow = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            UnityEngine.Object.DestroyImmediate(arrow.GetComponent<Collider>());
            arrow.name = "Normal_" + target.AffordanceId + "_" + target.RoleId;
            arrow.transform.SetParent(root, false);
            arrow.transform.localPosition = target.PointM + target.NormalUnit * 0.005f;
            arrow.transform.localRotation = Quaternion.FromToRotation(Vector3.up, target.NormalUnit);
            arrow.transform.localScale = new Vector3(0.001f, 0.005f, 0.001f);
        }

        private static void EnsureDirectory(string unityRelativePath)
        {
            string full = Path.GetDirectoryName(Path.GetFullPath(unityRelativePath));
            if (!string.IsNullOrEmpty(full))
            {
                Directory.CreateDirectory(full);
            }
        }
    }
}
