using System;
using System.Collections.Generic;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Builds the one integrated, user-operated ten-finger lab scene.</summary>
    public static class UnifiedDexterousInputLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        private const int FirstKeyboardObjectId = 1001;
        private const int SpaceObjectId = 1030;
        private const int BackspaceObjectId = 1031;
        private const int EnterObjectId = 1032;
        private const int ShiftObjectId = 1033;
        private const int FirstPianoObjectId = 2000;
        private const int NeutralObjectId = 2999;
        private const float BoardHeight = 0.79f;
        private const float KeyboardKeyHeight = 0.010f;
        // Keep the contact face just above the visible 10 mm keycap. This
        // preserves a top-face approach for centered presses while leaving
        // the shared Host enter threshold reachable.
        private const float ContactTargetHeight = 0.012f;
        private const float TargetSwitchPenetrationM = 0.006f;
        private const float PianoVisualCenterOffset = 0.001f;
        private const float BoardThickness = 0.018f;

        [MenuItem("Neuralife/Experiments/Build Dexterous Input Lab")]
        public static void BuildScene()
        {
            BuildScene(24, 60);
        }

        public static void BuildScene(int pianoKeyCount, int firstMidiNote)
        {
            ValidatePianoLayout(pianoKeyCount, firstMidiNote);
            EnsureFolders();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "DexterousInputLab";
            BuildContents(scene, pianoKeyCount, firstMidiNote);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[CODEX-H12-005] Built " + ScenePath);
        }

        public static void BuildSceneFromCommandLine() => BuildScene();

        public static void BuildContents(Scene scene) => BuildContents(scene, 24, 60);

        public static void BuildContents(Scene scene, int pianoKeyCount, int firstMidiNote)
        {
            ValidatePianoLayout(pianoKeyCount, firstMidiNote);
            GameObject handsAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            if (handsAsset == null)
                throw new InvalidOperationException("Missing authorized FirstPersonHands prefab: " + HandsPrefabPath);

            GameObject root = new GameObject("DexterousInputLab");
            root.transform.position = Vector3.zero;
            AddLighting(root.transform);
            AddTable(root.transform);

            var boardObject = new GameObject("KeyboardLogicalBoard_uX_vZ_nY");
            boardObject.transform.SetParent(root.transform, false);
            boardObject.transform.SetPositionAndRotation(new Vector3(-0.113f, BoardHeight, -0.08f),
                Quaternion.identity);

            var boardVisual = new GameObject("KeyboardKeyVisuals_KeyboardBoardMeshBuilder");
            boardVisual.transform.SetParent(boardObject.transform, false);
            boardVisual.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            boardVisual.transform.localPosition = new Vector3(0f, -KeyboardKeyHeight, 0f);
            boardVisual.transform.localScale = new Vector3(1f, 1f, -1f);
            var meshBuilder = boardVisual.AddComponent<KeyboardBoardMeshBuilder>();
            meshBuilder.keyHeightMeters = KeyboardKeyHeight;
            meshBuilder.boardThicknessMeters = BoardThickness;
            meshBuilder.keyMaterial = MakeMaterial("KeyboardKeyCaps", new Color(0.74f, 0.79f, 0.83f));
            meshBuilder.EnsureBuilt();
            var letterVisuals = new Dictionary<char, Renderer>();
            for (int childIndex = boardVisual.transform.childCount - 1; childIndex >= 0; childIndex--)
            {
                Transform child = boardVisual.transform.GetChild(childIndex);
                if (child.name == "BoardSlab")
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                    continue;
                }
                RemoveColliders(child.gameObject);
                if (child.name.StartsWith("Key_", StringComparison.Ordinal) && child.name.Length == 5)
                {
                    char letter = child.name[4];
                    Renderer renderer = child.GetComponent<Renderer>();
                    if (renderer != null) letterVisuals[letter] = renderer;
                    AddKeyLabel(child, letter.ToString(), KeyboardKeyHeight);
                }
            }
            UnityEngine.Object.DestroyImmediate(meshBuilder);

            CreateSlab(boardObject.transform);
            Transform keyboardHeaderVisual = CreateKeyboardBorders(boardObject.transform);

            var targets = new List<GraspGeometryTarget>();
            var descriptors = new List<KeyboardTargetDescriptor>();
            var keyboardVisualFeedback = new List<KeyboardVisualKey>();
            var targetRoot = new GameObject("KeyboardAnalyticContactTargets");
            targetRoot.transform.SetParent(boardObject.transform, false);

            foreach (char letter in KeyboardLab.ExpectedLetters)
            {
                Vector2 center = KeyboardLab.KeyCenterMeters(letter);
                int id = FirstKeyboardObjectId + letter - 'A';
                GraspGeometryTarget target = CreateTarget(targetRoot.transform,
                    "Keyboard_" + letter, id, "keyboard-letter-" + letter,
                    new Vector3(0.017f, ContactTargetHeight, 0.017f),
                    new Vector3(center.x, -KeyboardKeyHeight * 0.5f, center.y),
                    new Color(0.78f, 0.82f, 0.86f), letter.ToString(),
                    out Renderer hitRenderer);
                targets.Add(target);
                descriptors.Add(new KeyboardTargetDescriptor
                {
                    ObjectId = id,
                    Label = letter.ToString(),
                    Kind = KeyboardTargetKind.Letter,
                    Letter = letter,
                });
                if (letterVisuals.TryGetValue(letter, out Renderer letterRenderer))
                    keyboardVisualFeedback.Add(new KeyboardVisualKey
                    {
                        ObjectId = id,
                        KeyRenderer = letterRenderer,
                    });
                else if (hitRenderer != null)
                    keyboardVisualFeedback.Add(new KeyboardVisualKey { ObjectId = id, KeyRenderer = hitRenderer });
            }

            AddFunctionTarget(targetRoot.transform, targets, descriptors, keyboardVisualFeedback,
                SpaceObjectId, "Space", KeyboardTargetKind.Space, FunctionKey.Space,
                new Vector3(0.113f, -KeyboardKeyHeight * 0.5f, 0.080f),
                new Vector3(0.105f, ContactTargetHeight, 0.018f));
            AddFunctionTarget(targetRoot.transform, targets, descriptors, keyboardVisualFeedback,
                BackspaceObjectId, "Backspace", KeyboardTargetKind.Function, FunctionKey.Backspace,
                new Vector3(0.251f, -KeyboardKeyHeight * 0.5f, 0.003f),
                new Vector3(0.044f, ContactTargetHeight, 0.018f));
            AddFunctionTarget(targetRoot.transform, targets, descriptors, keyboardVisualFeedback,
                EnterObjectId, "Enter", KeyboardTargetKind.Function, FunctionKey.Enter,
                new Vector3(0.251f, -KeyboardKeyHeight * 0.5f, 0.027f),
                new Vector3(0.044f, ContactTargetHeight, 0.018f));
            AddFunctionTarget(targetRoot.transform, targets, descriptors, keyboardVisualFeedback,
                ShiftObjectId, "Shift", KeyboardTargetKind.Function, FunctionKey.Shift,
                new Vector3(-0.055f, -KeyboardKeyHeight * 0.5f, 0.080f),
                new Vector3(0.047f, ContactTargetHeight, 0.018f));

            var pianoRoot = new GameObject("PianoAnalyticContactTargets");
            pianoRoot.transform.SetParent(root.transform, false);
            pianoRoot.transform.SetPositionAndRotation(
                boardObject.transform.position + boardObject.transform.forward * 0.205f,
                boardObject.transform.rotation);
            Dictionary<int, string> pianoMap =
                VirtualPianoLabDriver.DefaultKeyMap(pianoKeyCount, firstMidiNote);
            float pianoPitch = Mathf.Min(0.022f, 0.84f / Mathf.Max(1, pianoKeyCount - 1));
            foreach (KeyValuePair<int, string> entry in pianoMap)
            {
                int index = entry.Key - FirstPianoObjectId;
                bool sharp = entry.Value.Contains("#");
                float x = (index - (pianoKeyCount - 1) * 0.5f) * pianoPitch;
                float depth = sharp ? 0.072f : 0.108f;
                float width = sharp ? Mathf.Min(0.013f, pianoPitch * 0.62f)
                    : pianoPitch * 0.91f;
                float z = sharp ? 0.018f : 0f;
                Color color = sharp ? new Color(0.13f, 0.15f, 0.18f)
                    : new Color(0.84f, 0.86f, 0.88f);
                targets.Add(CreateTarget(pianoRoot.transform, "Key_" + entry.Value + "_" + entry.Key,
                    entry.Key, "piano-key-" + entry.Value,
                    new Vector3(width, ContactTargetHeight, depth),
                    new Vector3(x, -ContactTargetHeight * 0.5f, z), color,
                    entry.Value, out _, PianoVisualCenterOffset));
            }
            AddPianoHeader(pianoRoot.transform,
                pianoMap[FirstPianoObjectId],
                pianoMap[FirstPianoObjectId + pianoKeyCount - 1], pianoKeyCount);

            GraspGeometryTarget neutral = CreateTarget(root.transform,
                "NeutralContactPlane", NeutralObjectId, "neutral-sample-plane",
                new Vector3(2f, 0.02f, 2f),
                new Vector3(0f, BoardHeight - 0.11f, 0f),
                new Color(0.24f, 0.26f, 0.29f, 0.2f), string.Empty, out _);
            neutral.shape = GraspGeometryTarget.SurfaceShape.Plane;
            neutral.planeSizeM = new Vector2(2f, 2f);
            Renderer neutralVisual = neutral.GetComponentInChildren<Renderer>();
            if (neutralVisual != null) neutralVisual.enabled = false;

            GameObject hands = (GameObject)PrefabUtility.InstantiatePrefab(handsAsset, scene);
            if (hands == null)
                throw new InvalidOperationException("Could not instantiate the authorized Elena hands prefab.");
            PrefabUtility.UnpackPrefabInstance(hands, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            hands.name = "FirstPersonHands_AuthorizedR20Prefab";
            hands.transform.SetParent(root.transform, false);
            VirtualHandHost host = hands.GetComponent<VirtualHandHost>();
            HandInputRouter router = hands.GetComponent<HandInputRouter>();
            XRHandsPoseProvider provider = hands.GetComponent<XRHandsPoseProvider>();
            if (host == null || router == null || provider == null ||
                hands.GetComponent<ControllerHandPair>() == null)
                throw new InvalidOperationException("FirstPersonHands prefab lost its Host/Router/Provider chain.");

            var samplers = new ElenaSkinContactSampler[2];
            SkinnedMeshRenderer[] skinRenderers =
                hands.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var samplerRoot = new GameObject("SceneOwnedElenaContactSamplers");
            samplerRoot.transform.SetParent(root.transform, false);
            foreach (HandRigDriver driver in hands.GetComponentsInChildren<HandRigDriver>(true))
            {
                FingerContactHand hand = driver.IsMirrored
                    ? FingerContactHand.Left : FingerContactHand.Right;
                if (samplers[(int)hand] != null)
                    throw new InvalidOperationException("Multiple Elena hand rigs resolve as " + hand + ".");

                var samplerObject = new GameObject("ElenaSkinContactSampler_" + hand);
                samplerObject.transform.SetParent(samplerRoot.transform, false);
                var sampler = samplerObject.AddComponent<ElenaSkinContactSampler>();
                sampler.hand = hand;
                sampler.handDriver = driver;
                sampler.skinRenderer = FindSkinRendererForRig(driver, skinRenderers);
                if (!sampler.TryResolve(out string reason))
                    throw new InvalidOperationException(hand + " Elena skin sampler failed: " + reason);
                samplers[(int)hand] = sampler;
            }
            if (samplers[0] == null || samplers[1] == null)
                throw new InvalidOperationException("Both existing Elena hands are required.");

            var poseSource = hands.AddComponent<InteractiveHandPoseController>();
            poseSource.poseProvider = provider;
            poseSource.boardFrame = boardObject.transform;
            poseSource.left.wristLocalPosition = new Vector3(-0.205f, 0.12f, -0.055f);
            poseSource.right.wristLocalPosition = new Vector3(0.205f, 0.12f, -0.055f);
            poseSource.left.wristLocalEuler = new Vector3(-15f, 0f, 0f);
            poseSource.right.wristLocalEuler = new Vector3(-15f, 0f, 0f);

            var keyboardObject = new GameObject("DexterousInputTextConsumer_H12-022");
            keyboardObject.transform.SetParent(root.transform, false);
            var frameIngress = keyboardObject.AddComponent<FingertipFrameIngress>();
            frameIngress.board = boardObject.transform;
            var textBridge = keyboardObject.AddComponent<DexterousInputLabBridge>();
            textBridge.frameIngress = frameIngress;
            textBridge.board = boardObject.transform;

            var pianoDriverObject = new GameObject("DexterousInputPianoConsumer");
            pianoDriverObject.transform.SetParent(root.transform, false);
            var pianoDriver = pianoDriverObject.AddComponent<PianoLabSceneDriver>();
            pianoDriver.keysRoot = pianoRoot.transform;
            pianoDriver.Initialize();

            var contactObject = new GameObject("SingleHostContactBatchRouter");
            contactObject.transform.SetParent(root.transform, false);
            var contactRouter = contactObject.AddComponent<HostContactBatchRouter>();
            contactRouter.host = host;
            contactRouter.inputRouter = router;
            contactRouter.handSamplers = samplers;
            contactRouter.keyboard = textBridge;
            contactRouter.piano = pianoDriver;
            contactRouter.softwarePoseSource = poseSource;
            contactRouter.board = boardObject.transform;
            contactRouter.targets = targets.ToArray();
            contactRouter.neutralTarget = neutral;
            contactRouter.keyboardTargetDescriptors = descriptors.ToArray();
            contactRouter.targetSwitchPenetrationM = TargetSwitchPenetrationM;
            contactRouter.RebuildTargetRoutes();

            var cameras = CreateCameras(root.transform, boardObject.transform);
            var integratedObject = new GameObject("IntegratedDexterousInputLabDriver");
            integratedObject.transform.SetParent(root.transform, false);
            var integrated = integratedObject.AddComponent<IntegratedDexterousInputLabDriver>();
            integrated.host = host;
            integrated.inputRouter = router;
            integrated.trackedProvider = provider;
            integrated.softwarePoseSource = poseSource;
            integrated.contactRouter = contactRouter;
            integrated.keyboard = textBridge;
            integrated.piano = pianoDriver;
            integrated.firstPersonCamera = cameras[0];
            integrated.externalCamera = cameras[1];
            integrated.keyboardVisuals = keyboardVisualFeedback.ToArray();
            integrated.keyboardModeVisualRoots = new[]
            {
                boardVisual.transform,
                targetRoot.transform,
                keyboardHeaderVisual,
            };
            integrated.pianoModeVisualRoots = new[] { pianoRoot.transform };

            var audioListener = integratedObject.AddComponent<AudioListener>();
            audioListener.transform.position = boardObject.transform.position;
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static SkinnedMeshRenderer FindSkinRendererForRig(
            HandRigDriver driver, SkinnedMeshRenderer[] renderers)
        {
            SkinnedMeshRenderer best = null;
            int bestScore = 0;
            bool ambiguous = false;
            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                if (renderer == null || renderer.sharedMesh == null) continue;
                int score = 0;
                Transform rootBone = renderer.rootBone;
                if (rootBone != null &&
                    (rootBone == driver.transform || rootBone.IsChildOf(driver.transform)))
                    score += 1000;

                Transform[] bones = renderer.bones;
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform bone = bones[i];
                    if (bone != null &&
                        (bone == driver.transform || bone.IsChildOf(driver.transform)))
                        score++;
                }

                if (score > bestScore)
                {
                    best = renderer;
                    bestScore = score;
                    ambiguous = false;
                }
                else if (score > 0 && score == bestScore)
                {
                    ambiguous = true;
                }
            }

            if (bestScore == 0 || ambiguous)
                throw new InvalidOperationException("Could not uniquely bind a skinned mesh to " +
                    driver.name + "; matching bones=" + bestScore +
                    ", renderers=" + renderers.Length + ".");
            return best;
        }

        private static void AddFunctionTarget(Transform parent, List<GraspGeometryTarget> targets,
            List<KeyboardTargetDescriptor> descriptors, List<KeyboardVisualKey> visuals,
            int objectId, string label, KeyboardTargetKind kind, FunctionKey function,
            Vector3 localPosition, Vector3 dimensions)
        {
            GraspGeometryTarget target = CreateTarget(parent, "Keyboard_" + label, objectId,
                "keyboard-function-" + label.ToLowerInvariant(), dimensions,
                localPosition, new Color(0.45f, 0.57f, 0.68f), label, out Renderer renderer);
            targets.Add(target);
            descriptors.Add(new KeyboardTargetDescriptor
            {
                ObjectId = objectId,
                Label = label,
                Kind = kind,
                Function = function,
            });
            visuals.Add(new KeyboardVisualKey { ObjectId = objectId, KeyRenderer = renderer });
        }

        private static GraspGeometryTarget CreateTarget(Transform parent, string objectName,
            int objectId, string targetId, Vector3 dimensions, Vector3 localPosition,
            Color color, string label, out Renderer visualRenderer, float visualOffsetY = 0f)
        {
            var root = new GameObject(objectName);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPosition;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            var target = root.AddComponent<GraspGeometryTarget>();
            target.objectId = objectId;
            target.targetId = targetId;
            target.shape = GraspGeometryTarget.SurfaceShape.Box;
            target.boxSizeM = dimensions;

            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "Visual";
            UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, visualOffsetY, 0f);
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = new Vector3(dimensions.x, KeyboardKeyHeight, dimensions.z);
            visualRenderer = visual.GetComponent<Renderer>();
            visualRenderer.sharedMaterial = MakeMaterial("Material_" + targetId, color);
            if (!string.IsNullOrEmpty(label)) AddSurfaceLabel(visual.transform, dimensions, label, color);
            return target;
        }

        private static void AddSurfaceLabel(Transform parent, Vector3 dimensions, string text, Color color)
        {
            var labelObject = new GameObject("Label_" + text.Replace("#", "Sharp"));
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.localPosition = new Vector3(0f, dimensions.y * 0.5f + 0.001f, 0f);
            labelObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var label = labelObject.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 42;
            label.characterSize = Mathf.Clamp(dimensions.x * 0.22f, 0.0015f, 0.010f);
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = color.maxColorComponent > 0.55f ? Color.black : Color.white;
        }

        private static void AddKeyLabel(Transform key, string text, float keyHeight)
        {
            var labelObject = new GameObject("KeyLabel_" + text);
            labelObject.transform.SetParent(key, false);
            labelObject.transform.localPosition = new Vector3(0f, 0f, keyHeight * 0.5f + 0.001f);
            labelObject.transform.localRotation = Quaternion.identity;
            var label = labelObject.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 44;
            label.characterSize = 0.0065f;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = Color.black;
        }

        private static void CreateSlab(Transform board)
        {
            var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = "LogicalKeyboardBoardSlab";
            UnityEngine.Object.DestroyImmediate(slab.GetComponent<Collider>());
            slab.transform.SetParent(board, false);
            slab.transform.localPosition = new Vector3(0.113f, -KeyboardKeyHeight - BoardThickness * 0.5f, 0.043f);
            slab.transform.localScale = new Vector3(0.57f, BoardThickness, 0.31f);
            slab.GetComponent<Renderer>().sharedMaterial = MakeMaterial("KeyboardBoard", new Color(0.15f, 0.19f, 0.23f));
        }

        private static Transform CreateKeyboardBorders(Transform board)
        {
            return AddWorldLabel(board, "A-Z  ·  Space  ·  Backspace  ·  Enter  ·  Shift",
                new Vector3(0.113f, 0.004f, -0.015f), 0.007f, new Color(0.07f, 0.12f, 0.17f));
        }

        private static void AddPianoHeader(Transform pianoRoot, string firstNote,
            string lastNote, int keyCount)
        {
            AddWorldLabel(pianoRoot,
                "SOFTWARE PIANO  ·  " + firstNote + "–" + lastNote + "  ·  " + keyCount + " KEYS",
                new Vector3(0f, 0.006f, -0.066f),
                0.010f, new Color(0.05f, 0.13f, 0.17f));
        }

        private static void ValidatePianoLayout(int keyCount, int firstMidiNote)
        {
            if (keyCount < 12 || keyCount > 88)
                throw new ArgumentOutOfRangeException(nameof(keyCount), keyCount,
                    "The lab piano layout must contain 12 through 88 keys.");
            if (firstMidiNote < 0 || firstMidiNote + keyCount > 128)
                throw new ArgumentOutOfRangeException(nameof(firstMidiNote), firstMidiNote,
                    "The configured piano range must stay within MIDI note numbers 0 through 127.");
        }

        [MenuItem("Neuralife/Experiments/Configure Dexterous Input Piano...")]
        private static void OpenPianoLayoutWindow()
        {
            PianoLayoutWindow window = EditorWindow.GetWindow<PianoLayoutWindow>(true,
                "Dexterous Input Piano", true);
            window.minSize = new Vector2(330f, 210f);
            window.Show();
        }

        private sealed class PianoLayoutWindow : EditorWindow
        {
            private int _keyCount = 24;
            private int _firstMidiNote = 60;

            private void OnGUI()
            {
                EditorGUILayout.HelpBox(
                    "Choose the authored piano range for the DexterousInputLab scene. " +
                    "The shared Host and contact consumers remain unchanged.",
                    MessageType.Info);
                _keyCount = EditorGUILayout.IntSlider("Semitone keys", _keyCount, 12, 88);
                int maxFirstMidiNote = 128 - _keyCount;
                _firstMidiNote = Mathf.Clamp(_firstMidiNote, 0, maxFirstMidiNote);
                _firstMidiNote = EditorGUILayout.IntSlider("First MIDI note", _firstMidiNote,
                    0, maxFirstMidiNote);
                string first = VirtualPianoLabDriver.NoteNameFromMidi(_firstMidiNote);
                string last = VirtualPianoLabDriver.NoteNameFromMidi(_firstMidiNote + _keyCount - 1);
                EditorGUILayout.LabelField("Range", first + " – " + last);
                EditorGUILayout.Space();
                if (!GUILayout.Button("Build lab with this piano layout")) return;
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                if (!EditorUtility.DisplayDialog("Rebuild Dexterous Input Lab",
                        "This replaces the saved DexterousInputLab scene with the selected piano range.",
                        "Rebuild", "Cancel")) return;
                BuildScene(_keyCount, _firstMidiNote);
                Close();
            }
        }

        private static Transform AddWorldLabel(Transform parent, string text, Vector3 position,
            float characterSize, Color color)
        {
            var labelObject = new GameObject("Label_" + text.Replace(" ", "_"));
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.localPosition = position;
            labelObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            // The practice user stands at negative board Z. Mirror the glyph
            // plane vertically while preserving its upward-facing normal so
            // captions read upright from the user's side of the board.
            labelObject.transform.localScale = new Vector3(1f, -1f, 1f);
            var label = labelObject.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 40;
            label.characterSize = characterSize;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = color;
            return labelObject.transform;
        }

        private static Camera[] CreateCameras(Transform parent, Transform board)
        {
            var first = new GameObject("FirstPersonViewCamera");
            first.transform.SetParent(parent, false);
            first.transform.position = board.position + new Vector3(0f, 0.50f, -0.64f);
            first.transform.LookAt(board.position + new Vector3(0f, 0.01f, 0.095f));
            Camera firstCamera = first.AddComponent<Camera>();
            firstCamera.fieldOfView = 54f;
            firstCamera.nearClipPlane = 0.01f;

            var external = new GameObject("ExternalObserverCamera");
            external.transform.SetParent(parent, false);
            external.transform.position = board.position + new Vector3(0f, 1.08f, -0.92f);
            external.transform.LookAt(board.position + new Vector3(0f, 0.015f, 0.095f));
            Camera externalCamera = external.AddComponent<Camera>();
            externalCamera.fieldOfView = 52f;
            externalCamera.nearClipPlane = 0.01f;
            externalCamera.enabled = false;
            return new[] { firstCamera, externalCamera };
        }

        private static void AddTable(Transform parent)
        {
            var table = GameObject.CreatePrimitive(PrimitiveType.Cube);
            table.name = "PracticeTable";
            table.transform.SetParent(parent, false);
            table.transform.position = new Vector3(0f, BoardHeight - 0.07f, 0.095f);
            table.transform.localScale = new Vector3(0.88f, 0.14f, 0.55f);
            table.GetComponent<Renderer>().sharedMaterial = MakeMaterial("TableTop", new Color(0.23f, 0.28f, 0.32f));

            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "RoomFloor";
            floor.transform.SetParent(parent, false);
            floor.transform.position = new Vector3(0f, 0.05f, 0.1f);
            floor.transform.localScale = new Vector3(1.4f, 1f, 1.4f);
            floor.GetComponent<Renderer>().sharedMaterial = MakeMaterial("RoomFloor", new Color(0.16f, 0.19f, 0.22f));
        }

        private static void AddLighting(Transform parent)
        {
            var lightObject = new GameObject("DexterousInputKeyLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(48f, -25f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
        }

        private static Material MakeMaterial(string name, Color color)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("No supported surface shader was found.");
            return new Material(shader) { name = name, color = color };
        }

        private static void RemoveColliders(GameObject root)
        {
            foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(collider);
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments"))
                AssetDatabase.CreateFolder("Assets/VirtualHand", "Experiments");
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments/DexterousInputLab"))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments", "DexterousInputLab");
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments/DexterousInputLab/Scenes"))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments/DexterousInputLab", "Scenes");
        }
    }
}
