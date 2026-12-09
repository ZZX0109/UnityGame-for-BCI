using System;
using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    public static class R24KeyboardBuilder
    {
        private const string ArtPath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Art/KeyboardSample";
        private const float OriginalLetterWidthM = VirtualKeyboardGeometry.KeyExtentUM * 1e-6f;
        private const float LetterPitchM = 0.028f;
        private const float LayoutScale = LetterPitchM / (VirtualKeyboardGeometry.PitchUM * 1e-6f);
        private const float KeyGapM = 0.003f;
        private const float CaseMarginM = 0.012f;
        private const int FirstDigitObjectId = 1101;
        private const float DigitWidthM = 0.038f;
        private const float DigitPitchM = 0.044f;
        private static readonly Vector3 KeypadCenter = new Vector3(0.108f, 0f, 0.064f);
        private const int VerticesPerCorner = 5;
        private const int VerticesPerRing = 4 * VerticesPerCorner;

        [MenuItem("Neuralife/Virtual Hand/Apply R24 Keyboard Models")]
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
                throw new InvalidOperationException("Could not save the R24 keyboard scene.");
            AssetDatabase.SaveAssets();
        }

        internal static void Apply(IntegratedDexterousInputLabDriver driver)
        {
            HostContactBatchRouter router = driver.contactRouter;
            Transform board = router.board;
            Transform visuals = board.Find("KeyboardKeyVisuals_KeyboardBoardMeshBuilder");
            Transform labels = visuals.Find("KeyboardLetterLabels");
            Transform slab = board.Find("LogicalKeyboardBoardSlab");
            LayoutQwerty(driver, labels, slab);
            Transform oldHousing = visuals.Find("KeyboardSampleFrontHousing");
            if (oldHousing != null) UnityEngine.Object.DestroyImmediate(oldHousing.gameObject);
            if (Array.IndexOf(driver.keyboardModeVisualRoots, slab) < 0)
            {
                var roots = driver.keyboardModeVisualRoots;
                Array.Resize(ref roots, roots.Length + 1);
                roots[roots.Length - 1] = slab;
                driver.keyboardModeVisualRoots = roots;
            }

            EnsureNineKey(driver);
            Transform nineKeyRoot = driver.nineKeyModeVisualRoots[0];
            Vector3 currentPad = board.InverseTransformPoint(nineKeyRoot.Find("Digit_5").position);
            nineKeyRoot.localPosition += new Vector3(KeypadCenter.x - currentPad.x, 0f,
                KeypadCenter.z - currentPad.z);
            UnifiedDexterousInputLabBuilder.ConfigureSurfaceLabels(driver);

            Directory.CreateDirectory(ArtPath);
            AssetDatabase.Refresh();

            Material capSource = driver.keyboardVisuals[0].KeyRenderer.sharedMaterial;
            Material ivory = SaveMaterial("Ivory Matte", capSource, new Color32(236, 227, 205, 255), 0.13f);
            Material gray = SaveMaterial("Function Light Gray", capSource, new Color32(191, 196, 200, 255), 0.15f);
            Material charcoal = SaveMaterial("Housing Charcoal", slab.GetComponent<MeshRenderer>().sharedMaterial,
                new Color32(51, 54, 58, 255), 0.19f);

            Mesh letter = SaveDish("R24 Rounded Letter Cap", Vector2.one * OriginalLetterWidthM * LayoutScale,
                turnForLetters: true, cornerM: 0.00205f);
            Mesh digit = SaveDish("R24 Rounded Digit Cap", Vector2.one * DigitWidthM,
                turnForLetters: false, cornerM: 0.0029f);
            Mesh function = SaveWideCap("R24 Rounded Function Cap",
                new Vector2(0.046f, 0.018f) * LayoutScale);
            Mesh space = SaveWideCap("R24 Rounded Space Cap",
                new Vector2(0.105f, 0.018f) * LayoutScale);

            for (int i = 0; i < driver.keyboardVisuals.Length; i++)
            {
                KeyboardVisualKey key = driver.keyboardVisuals[i];
                KeyboardTargetDescriptor descriptor = Array.Find(router.keyboardTargetDescriptors,
                    item => item.ObjectId == key.ObjectId);
                Transform legend = FindLegend(labels, key.KeyRenderer.transform, descriptor);
                bool isLetter = descriptor.Kind == KeyboardTargetKind.Letter;
                bool isSpace = descriptor.Kind == KeyboardTargetKind.Space;
                Mesh mesh = isLetter ? letter : isSpace ? space : function;
                float legendSize = isLetter ? 0.0052f : isSpace ? 0.0064f : 0.0051f;
                driver.keyboardVisuals[i] = ApplyKey(key, board, legend, mesh,
                    isLetter ? ivory : gray, legendSize);
            }

            for (int i = 0; i < driver.nineKeyVisuals.Length; i++)
            {
                KeyboardVisualKey key = driver.nineKeyVisuals[i];
                Transform legend = key.KeyRenderer.transform.parent.Find("Label_" + (i + 1));
                driver.nineKeyVisuals[i] = ApplyKey(key, board, legend, digit, ivory, 0.0081f);
            }

            board.Find("Label_QWERTY").GetComponent<TextMesh>().characterSize = 0.0027f;
            Transform nineKeySlab = driver.nineKeyModeVisualRoots[0].Find("NineKeyHousing");
            router.keyboardHousing = ApplyHousing(slab, "R24 Keyboard Housing", charcoal);
            router.nineKeyHousing = ApplyHousing(nineKeySlab, "R24 Nine Key Housing", charcoal);
            router.RebuildTargetRoutes();
            driver.SetMode(DexterousInputLabMode.Keyboard);
        }

        private static void EnsureNineKey(IntegratedDexterousInputLabDriver driver)
        {
            if (driver.nineKeyModeVisualRoots.Length > 0) return;

            HostContactBatchRouter router = driver.contactRouter;
            var root = new GameObject("NineKeyKeyboard").transform;
            root.SetParent(router.board, false);
            var slab = new GameObject("NineKeyHousing", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            slab.SetParent(root, false);
            slab.localPosition = KeypadCenter + Vector3.down * 0.019f;
            slab.localScale = new Vector3(0.150f, 0.018f, 0.150f);

            driver.nineKeyModeVisualRoots = new[] { root };
            driver.nineKeyVisuals = new KeyboardVisualKey[9];
            router.nineKeyTargetDescriptors = new KeyboardTargetDescriptor[9];
            var targets = router.targets;
            int originalCount = targets.Length;
            Array.Resize(ref targets, originalCount + 9);
            for (int index = 0; index < 9; index++)
            {
                string label = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                int id = FirstDigitObjectId + index;
                // The first-person camera stands at negative board Z. The 1–3 row is farthest away.
                Vector3 center = KeypadCenter + new Vector3(
                    (index % 3 - 1) * DigitPitchM, -0.005f, (1 - index / 3) * DigitPitchM);
                targets[originalCount + index] = UnifiedDexterousInputLabBuilder.CreateTarget(root,
                    "Digit_" + label, id, "keyboard-digit-" + label,
                    new Vector3(DigitWidthM, 0.012f, DigitWidthM), center,
                    Color.white, label, out Renderer renderer);
                router.nineKeyTargetDescriptors[index] = new KeyboardTargetDescriptor
                {
                    ObjectId = id,
                    Label = label,
                    Kind = KeyboardTargetKind.Digit,
                };
                driver.nineKeyVisuals[index] = new KeyboardVisualKey { ObjectId = id, KeyRenderer = renderer };
            }
            router.targets = targets;
        }

        private static void LayoutQwerty(IntegratedDexterousInputLabDriver driver, Transform labels, Transform slab)
        {
            HostContactBatchRouter router = driver.contactRouter;
            Transform board = router.board;
            Vector2 pivot = KeyboardLab.KeyCenterMeters('F');
            driver.keyboard.letterLayoutScale = LayoutScale;
            driver.keyboard.letterLayoutPivot = pivot;
            driver.keyboard.reverseLetterRows = true;

            GraspGeometryTarget anchor = Array.Find(router.targets, target => target.objectId == 1006);
            float resize = (OriginalLetterWidthM * LayoutScale) / anchor.boxSizeM.x;
            var boardScale = new Vector3(resize, 1f, resize);
            var keyTargets = new GraspGeometryTarget[driver.keyboardVisuals.Length];
            for (int i = 0; i < driver.keyboardVisuals.Length; i++)
            {
                KeyboardVisualKey visual = driver.keyboardVisuals[i];
                KeyboardTargetDescriptor descriptor = Array.Find(router.keyboardTargetDescriptors,
                    item => item.ObjectId == visual.ObjectId);
                GraspGeometryTarget target = Array.Find(router.targets, item => item.objectId == visual.ObjectId);
                keyTargets[i] = target;
                target.boxSizeM = Vector3.Scale(target.boxSizeM, boardScale);
                Vector2 center = QwertyKeyCenter(descriptor, target.boxSizeM.x, pivot);
                Transform cap = visual.KeyRenderer.transform;
                Transform legend = FindLegend(labels, cap, descriptor);
                AlignOnBoard(target.transform, board, center);
                AlignOnBoard(cap, board, center);
                AlignOnBoard(legend, board, center);
                cap.localScale = Vector3.Scale(cap.localScale, descriptor.Kind == KeyboardTargetKind.Letter
                    ? new Vector3(resize, resize, 1f) : boardScale);
            }

            UnifiedDexterousInputLabBuilder.GetKeyboardTargetBounds(board, keyTargets,
                out float minX, out float maxX, out float minZ, out float maxZ);
            float centerX = (minX + maxX) * 0.5f;
            slab.localPosition = new Vector3(centerX, slab.localPosition.y, (minZ + maxZ) * 0.5f);
            slab.localScale = new Vector3(maxX - minX + CaseMarginM * 2f, slab.localScale.y,
                maxZ - minZ + CaseMarginM * 2f);
            Transform header = board.Find("Label_QWERTY");
            header.localPosition = new Vector3(centerX, header.localPosition.y, minZ - 0.006f);
        }

        private static Vector2 QwertyKeyCenter(KeyboardTargetDescriptor key, float widthM, Vector2 pivot)
        {
            if (key.Kind == KeyboardTargetKind.Letter)
                return LetterCenter(key.Letter, pivot);

            float stride = (OriginalLetterWidthM * LayoutScale + widthM) * 0.5f + KeyGapM;
            switch (key.Label)
            {
                case "Shift": return LetterCenter('Z', pivot) - Vector2.right * stride;
                case "Right Shift": return LetterCenter('M', pivot) + Vector2.right * stride;
                case "Enter": return LetterCenter('L', pivot) + Vector2.right * stride;
                case "Backspace": return LetterCenter('P', pivot) + Vector2.right * stride;
                case "Space":
                    float centerX = (LetterCenter('Q', pivot).x + LetterCenter('P', pivot).x) * 0.5f;
                    return new Vector2(centerX, pivot.y - LetterPitchM * 2f);
                default: throw new InvalidOperationException($"Unknown R24 key {key.Label}.");
            }
        }

        private static Vector2 LetterCenter(char letter, Vector2 pivot)
        {
            Vector2 offset = KeyboardLab.KeyCenterMeters(letter) - pivot;
            // The canonical table numbers rows upward from Q, while the user faces positive Z.
            return pivot + new Vector2(offset.x, -offset.y) * LayoutScale;
        }

        private static void AlignOnBoard(Transform item, Transform board, Vector2 center)
        {
            float height = board.InverseTransformPoint(item.position).y;
            item.position = board.TransformPoint(new Vector3(center.x, height, center.y));
        }

        private static Transform FindLegend(Transform labels, Transform cap, KeyboardTargetDescriptor descriptor)
        {
            return descriptor.Kind == KeyboardTargetKind.Letter
                ? labels.Find("KeyLabel_" + descriptor.Label)
                : cap.parent.Find("Label_" + descriptor.Label);
        }

        private static KeyboardVisualKey ApplyKey(KeyboardVisualKey key, Transform board,
            Transform legend, Mesh mesh, Material material, float legendSize)
        {
            MeshFilter filter = key.KeyRenderer.GetComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            key.KeyRenderer.sharedMaterial = material;

            var text = legend.GetComponent<TextMesh>();
            text.color = new Color32(29, 29, 28, 255);
            text.characterSize = legendSize;
            Vector3 capSize = key.KeyRenderer.bounds.size;
            Vector3 printedSize = text.GetComponent<MeshRenderer>().bounds.size;
            text.characterSize *= Mathf.Min(1f, Mathf.Min(capSize.x * 0.70f / printedSize.x,
                capSize.z * 0.57f / printedSize.z));

            Vector3 labelOnBoard = board.InverseTransformPoint(legend.position);
            float capCenterHeight = board.InverseTransformPoint(filter.transform.position).y;
            labelOnBoard.y = capCenterHeight + 0.00506f;
            legend.position = board.TransformPoint(labelOnBoard);

            var visual = filter.GetComponent<KeyboardKeycapVisual>();
            if (visual == null) visual = filter.gameObject.AddComponent<KeyboardKeycapVisual>();
            visual.board = board;
            visual.legend = legend;
            key.Keycap = visual;
            return key;
        }

        private static Mesh SaveDish(string name, Vector2 size, bool turnForLetters, float cornerM)
        {
            return SaveMesh(name, size, turnForLetters,
                new Ring(0.471f, 0.471f, -0.50f, cornerM * 0.65f),
                new Ring(0.500f, 0.500f, -0.40f, cornerM * 0.86f),
                new Ring(0.447f, 0.460f,  0.30f, cornerM * 0.89f),
                new Ring(0.428f, 0.438f,  0.44f, cornerM),
                new Ring(0.413f, 0.423f,  0.50f, cornerM),
                new Ring(0.302f, 0.317f,  0.479f, cornerM * 0.78f),
                new Ring(0.189f, 0.199f,  0.467f, cornerM * 0.64f));
        }

        private static Mesh SaveWideCap(string name, Vector2 size)
        {
            return SaveMesh(name, size, false,
                new Ring(0.485f, 0.473f, -0.50f, 0.0021f),
                new Ring(0.500f, 0.500f, -0.40f, 0.0026f),
                new Ring(0.478f, 0.455f,  0.31f, 0.0026f),
                new Ring(0.465f, 0.403f,  0.46f, 0.0026f),
                new Ring(0.426f, 0.306f,  0.50f, 0.0021f));
        }

        private static MeshRenderer ApplyHousing(Transform slab, string assetName, Material material)
        {
            Vector3 dimensions = slab.localScale;
            Mesh mesh = SaveMesh(assetName, new Vector2(dimensions.x, dimensions.z), false,
                new Ring(0.481f, 0.457f, -0.50f, 0.0058f),
                new Ring(0.496f, 0.477f, -0.37f, 0.0071f),
                new Ring(0.496f, 0.477f, -0.14f, 0.0071f),
                new Ring(0.500f, 0.500f, -0.08f, 0.0080f),
                new Ring(0.500f, 0.500f,  0.23f, 0.0080f),
                new Ring(0.493f, 0.477f,  0.44f, 0.0077f),
                new Ring(0.487f, 0.460f,  0.50f, 0.0068f));
            slab.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = slab.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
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
