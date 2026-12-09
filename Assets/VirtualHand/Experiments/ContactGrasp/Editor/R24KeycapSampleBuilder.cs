using System;
using System.IO;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    public static class R24KeycapSampleBuilder
    {
        private const string ArtPath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Art/KeyboardSample";
        private const string HousingName = "KeyboardSampleFrontHousing";
        private const float OriginalLetterWidthM = 0.017f;
        private const float LayoutScale = 0.028f / 0.019f;
        private const int VerticesPerCorner = 5;
        private const int VerticesPerRing = 4 * VerticesPerCorner;

        [MenuItem("Neuralife/Virtual Hand/Apply R24 Keyboard Appearance Sample")]
        private static void ApplyFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Build();
        }

        public static void Build()
        {
            string scenePath = UnifiedDexterousInputLabBuilder.ScenePath;
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(scenePath);
            var driver = UnityEngine.Object.FindObjectOfType<IntegratedDexterousInputLabDriver>();
            if (driver == null || driver.gameObject.scene != scene)
                throw new InvalidOperationException("Open the saved R24 DexterousInputLab scene.");

            Apply(driver);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("Could not save the R24 sample scene.");
            AssetDatabase.SaveAssets();
        }

        internal static void Apply(IntegratedDexterousInputLabDriver driver)
        {
            Transform visualRoot = Array.Find(driver.keyboardModeVisualRoots,
                root => root != null && root.Find("KeyboardLetterLabels") != null);
            if (visualRoot == null)
                throw new InvalidOperationException("R24 keyboard visual root is missing.");
            Transform board = visualRoot.parent;
            Transform labels = visualRoot.Find("KeyboardLetterLabels");
            Transform slab = board.Find("LogicalKeyboardBoardSlab");
            ResizeKeyboard(driver, board, labels, slab);

            Directory.CreateDirectory(ArtPath);
            AssetDatabase.Refresh();

            Material capSource = driver.keyboardVisuals[FindKey(driver, 1006)].KeyRenderer.sharedMaterial;
            Material ivory = SaveMaterial("Ivory Matte", capSource, new Color32(236, 227, 205, 255), 0.16f);
            Material gray = SaveMaterial("Function Light Gray", capSource, new Color32(193, 196, 199, 255), 0.16f);
            Material charcoal = SaveMaterial("Housing Charcoal", slab.GetComponent<MeshRenderer>().sharedMaterial,
                new Color32(56, 58, 61, 255), 0.20f);

            // F and J share one dish profile. Their existing visual root has local Z down.
            Mesh letter = SaveMesh("R24 Rounded Letter Cap", new Vector2(0.017f, 0.017f), true,
                new Ring(0.471f, 0.471f, -0.50f, 0.0011f),
                new Ring(0.500f, 0.500f, -0.40f, 0.0014f),
                new Ring(0.447f, 0.460f,  0.30f, 0.0015f),
                new Ring(0.428f, 0.438f,  0.44f, 0.0016f),
                new Ring(0.413f, 0.423f,  0.50f, 0.0017f),
                new Ring(0.302f, 0.317f,  0.479f, 0.0015f),
                new Ring(0.189f, 0.199f,  0.467f, 0.0013f));
            Mesh space = SaveMesh("R24 Rounded Space Cap", new Vector2(0.105f, 0.018f), false,
                new Ring(0.485f, 0.473f, -0.50f, 0.0016f),
                new Ring(0.500f, 0.500f, -0.40f, 0.0021f),
                new Ring(0.478f, 0.455f,  0.31f, 0.0021f),
                new Ring(0.465f, 0.403f,  0.46f, 0.0022f),
                new Ring(0.425f, 0.292f,  0.50f, 0.0020f));

            ApplyKey(driver, board, 1006, labels.Find("KeyLabel_F"), letter, ivory, 0.0036f * LayoutScale, -0.00007f);
            ApplyKey(driver, board, 1010, labels.Find("KeyLabel_J"), letter, ivory, 0.0036f * LayoutScale, -0.00007f);
            Transform spaceVisual = driver.keyboardVisuals[FindKey(driver, 1030)].KeyRenderer.transform;
            ApplyKey(driver, board, 1030, spaceVisual.parent.Find("Label_Space"), space, gray, 0.00445f * LayoutScale, 0.00006f);
            ApplyHousing(board, visualRoot, slab, charcoal);
        }

        private static void ResizeKeyboard(IntegratedDexterousInputLabDriver driver, Transform board,
            Transform labels, Transform slab)
        {
            HostContactBatchRouter router = driver.contactRouter;
            GraspGeometryTarget anchor = Array.Find(router.targets, target => target.objectId == 1006);
            float scale = (OriginalLetterWidthM * LayoutScale) / anchor.boxSizeM.x;
            if (Mathf.Approximately(scale, 1f)) return;

            // Keep F and the board frame fixed. Enlarge only in the tabletop plane.
            Vector3 pivot = board.InverseTransformPoint(anchor.transform.position);
            var boardScale = new Vector3(scale, 1f, scale);
            foreach (KeyboardTargetDescriptor descriptor in router.keyboardTargetDescriptors)
            {
                GraspGeometryTarget target = Array.Find(router.targets, item => item.objectId == descriptor.ObjectId);
                Transform cap = driver.keyboardVisuals[FindKey(driver, descriptor.ObjectId)].KeyRenderer.transform;
                Transform legend = FindLegend(labels, cap, descriptor);
                Vector3 capPosition = ScalePoint(board, cap.position, pivot, boardScale);
                Vector3 legendPosition = ScalePoint(board, legend.position, pivot, boardScale);
                target.transform.position = ScalePoint(board, target.transform.position, pivot, boardScale);
                target.boxSizeM = Vector3.Scale(target.boxSizeM, boardScale);
                cap.position = capPosition;
                cap.localScale = Vector3.Scale(cap.localScale, descriptor.Kind == KeyboardTargetKind.Letter
                    ? new Vector3(scale, scale, 1f) : boardScale);
                legend.position = legendPosition;
            }

            slab.position = ScalePoint(board, slab.position, pivot, boardScale);
            slab.localScale = Vector3.Scale(slab.localScale, boardScale);
            Transform header = board.Find("Label_QWERTY");
            header.position = ScalePoint(board, header.position, pivot, boardScale);
        }

        private static Transform FindLegend(Transform labels, Transform cap, KeyboardTargetDescriptor descriptor)
        {
            return descriptor.Kind == KeyboardTargetKind.Letter
                ? labels.Find("KeyLabel_" + descriptor.Label)
                : cap.parent.Find("Label_" + descriptor.Label);
        }

        private static Vector3 ScalePoint(Transform board, Vector3 world, Vector3 pivot, Vector3 scale)
        {
            return board.TransformPoint(pivot + Vector3.Scale(board.InverseTransformPoint(world) - pivot, scale));
        }


        private static int FindKey(IntegratedDexterousInputLabDriver driver, int objectId)
        {
            int index = Array.FindIndex(driver.keyboardVisuals, key => key.ObjectId == objectId);
            if (index < 0) throw new InvalidOperationException($"Missing R24 key ObjectId {objectId}.");
            return index;
        }

        private static void ApplyKey(IntegratedDexterousInputLabDriver driver, Transform board, int id,
            Transform legend, Mesh mesh, Material material, float legendSize, float legendOffsetM)
        {
            int index = FindKey(driver, id);
            KeyboardVisualKey key = driver.keyboardVisuals[index];
            MeshFilter filter = key.KeyRenderer.GetComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            key.KeyRenderer.sharedMaterial = material;

            var text = legend.GetComponent<TextMesh>();
            text.characterSize = legendSize;
            text.color = new Color32(28, 28, 27, 255);
            Vector3 labelOnBoard = board.InverseTransformPoint(legend.position);
            // The original visible keys all extend 5 mm above the render transform center.
            float capCenterHeight = board.InverseTransformPoint(filter.transform.position).y;
            labelOnBoard.y = capCenterHeight + 0.005f + legendOffsetM;
            legend.position = board.TransformPoint(labelOnBoard);

            var cap = filter.GetComponent<KeyboardSampleKeycap>();
            if (cap == null) cap = filter.gameObject.AddComponent<KeyboardSampleKeycap>();
            cap.board = board;
            cap.legend = legend;
            key.SampleKeycap = cap;
            driver.keyboardVisuals[index] = key;
        }

        private static void ApplyHousing(Transform board, Transform visualRoot, Transform slab, Material material)
        {
            var dimensions = new Vector3(0.178f * LayoutScale, 0.017f, 0.013f);
            Mesh mesh = SaveMesh("R24 Front Housing Section", new Vector2(dimensions.x, dimensions.z), false,
                new Ring(0.482f, 0.410f, -0.50f, 0.0028f),
                new Ring(0.500f, 0.500f, -0.36f, 0.0034f),
                new Ring(0.500f, 0.492f,  0.24f, 0.0034f),
                new Ring(0.485f, 0.397f,  0.50f, 0.0031f));

            Transform housing = visualRoot.Find(HousingName);
            if (housing == null)
            {
                var section = new GameObject(HousingName, typeof(MeshFilter), typeof(MeshRenderer));
                housing = section.transform;
                housing.SetParent(visualRoot, false);
            }

            Vector3 frontOfSlab = slab.localPosition - Vector3.forward * (slab.localScale.z * 0.5f);
            housing.SetPositionAndRotation(
                board.TransformPoint(frontOfSlab + new Vector3(0f, -0.0002f, -0.0018f)), board.rotation);
            housing.localScale = dimensions;
            housing.GetComponent<MeshFilter>().sharedMesh = mesh;
            housing.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static Material SaveMaterial(string name, Material source, Color color, float smoothness)
        {
            string path = $"{ArtPath}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(source) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }

            material.color = color;
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Glossiness", smoothness);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Mesh SaveMesh(string name, Vector2 footprint, bool turnForLetters, params Ring[] rings)
        {
            var vertices = new Vector3[VerticesPerRing * rings.Length + 2];
            var triangles = new int[VerticesPerRing * rings.Length * 6];
            int triangleIndex = 0;
            for (int ring = 0; ring < rings.Length; ring++)
            {
                int offset = ring * VerticesPerRing;
                rings[ring].WriteVertices(vertices, offset, footprint);
                if (ring == 0) continue;
                for (int i = 0; i < VerticesPerRing; i++)
                {
                    int current = offset + i;
                    int next = offset + (i + 1) % VerticesPerRing;
                    AddTriangle(triangles, ref triangleIndex, current - VerticesPerRing, current,
                        next - VerticesPerRing);
                    AddTriangle(triangles, ref triangleIndex, next - VerticesPerRing, current, next);
                }
            }

            int lastRing = (rings.Length - 1) * VerticesPerRing;
            int bottomCenter = vertices.Length - 2;
            int topCenter = vertices.Length - 1;
            vertices[bottomCenter].y = rings[0].Height;
            vertices[topCenter].y = rings[rings.Length - 1].Height;
            for (int i = 0; i < VerticesPerRing; i++)
            {
                int next = (i + 1) % VerticesPerRing;
                AddTriangle(triangles, ref triangleIndex, bottomCenter, i, next);
                AddTriangle(triangles, ref triangleIndex, topCenter, lastRing + next, lastRing + i);
            }
            if (turnForLetters)
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 vertex = vertices[i];
                    vertices[i] = new Vector3(vertex.x, vertex.z, -vertex.y);
                }
            }

            var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            string path = $"{ArtPath}/{name}.asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            EditorUtility.CopySerialized(mesh, saved);
            UnityEngine.Object.DestroyImmediate(mesh);
            return saved;
        }

        private static void AddTriangle(int[] triangles, ref int index, int a, int b, int c)
        {
            triangles[index++] = a;
            triangles[index++] = b;
            triangles[index++] = c;
        }

        private readonly struct Ring
        {
            public readonly float Height;
            private readonly float _halfWidth;
            private readonly float _halfDepth;
            private readonly float _radiusMeters;

            public Ring(float halfWidth, float halfDepth, float height, float radiusMeters)
            {
                _halfWidth = halfWidth;
                _halfDepth = halfDepth;
                Height = height;
                _radiusMeters = radiusMeters;
            }

            public void WriteVertices(Vector3[] vertices, int offset, Vector2 footprint)
            {
                float radiusX = _radiusMeters / footprint.x;
                float radiusZ = _radiusMeters / footprint.y;
                for (int corner = 0; corner < 4; corner++)
                {
                    float centerX = corner == 0 || corner == 3 ? _halfWidth - radiusX : radiusX - _halfWidth;
                    float centerZ = corner < 2 ? _halfDepth - radiusZ : radiusZ - _halfDepth;
                    for (int point = 0; point < VerticesPerCorner; point++)
                    {
                        float angle = (corner + point / (VerticesPerCorner - 1f)) * Mathf.PI * 0.5f;
                        vertices[offset++] = new Vector3(centerX + radiusX * Mathf.Cos(angle),
                            Height, centerZ + radiusZ * Mathf.Sin(angle));
                    }
                }
            }
        }
    }
}
