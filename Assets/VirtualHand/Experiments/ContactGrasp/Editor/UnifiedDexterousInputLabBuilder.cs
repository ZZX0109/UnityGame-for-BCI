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
        private const int RightShiftObjectId = 1034;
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
            boardVisual.transform.localPosition = Vector3.zero;
            boardVisual.transform.localScale = Vector3.one;
            var meshBuilder = boardVisual.AddComponent<KeyboardBoardMeshBuilder>();
            meshBuilder.keyHeightMeters = KeyboardKeyHeight;
            meshBuilder.boardThicknessMeters = BoardThickness;
            meshBuilder.keyMaterial = MakeMaterial("KeyboardKeyCaps", new Color(0.92f, 0.94f, 0.96f));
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
            }

            Transform letterLabelsRoot = new GameObject("KeyboardLetterLabels").transform;
            letterLabelsRoot.SetParent(boardVisual.transform, false);
            foreach (char letter in KeyboardLab.ExpectedLetters)
            {
                Transform key = meshBuilder.KeysRoot.Find("Key_" + letter);
                if (key == null)
                    throw new InvalidOperationException("Keyboard mesh is missing key " + letter + ".");
                key.localScale = new Vector3(
                    VirtualKeyboardGeometry.KeyExtentUM * 1e-6f,
                    VirtualKeyboardGeometry.KeyExtentUM * 1e-6f,
                    KeyboardKeyHeight);
                for (int labelIndex = key.childCount - 1; labelIndex >= 0; labelIndex--)
                {
                    Transform oldLabel = key.GetChild(labelIndex);
                    if (oldLabel.name.StartsWith("KeyLabel_", StringComparison.Ordinal))
                        UnityEngine.Object.DestroyImmediate(oldLabel.gameObject);
                }
                Renderer renderer = key.GetComponent<Renderer>();
                letterVisuals.Add(letter, renderer);
                AddKeyLabel(letterLabelsRoot, letter.ToString(), key.localPosition);
            }
            UnityEngine.Object.DestroyImmediate(meshBuilder);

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
                    new Color(0.92f, 0.94f, 0.96f), string.Empty,
                    out _, 0f, false);
                targets.Add(target);
                descriptors.Add(new KeyboardTargetDescriptor
                {
                    ObjectId = id,
                    Label = letter.ToString(),
                    Kind = KeyboardTargetKind.Letter,
                    Letter = letter,
                });
                if (!letterVisuals.TryGetValue(letter, out Renderer letterRenderer) ||
                    letterRenderer == null)
                    throw new InvalidOperationException("Keyboard mesh has no renderer for " + letter + ".");
                keyboardVisualFeedback.Add(new KeyboardVisualKey
                {
                    ObjectId = id,
                    KeyRenderer = letterRenderer,
                    IsHomeRow = "ASDFGHJKL".IndexOf(letter) >= 0,
                    RestLocalPosition = letterRenderer.transform.localPosition,
                    LocalPressAxis = Vector3.back,
                });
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
            AddFunctionTarget(targetRoot.transform, targets, descriptors, keyboardVisualFeedback,
                RightShiftObjectId, "Right Shift", KeyboardTargetKind.Function, FunctionKey.Shift,
                new Vector3(0.251f, -KeyboardKeyHeight * 0.5f, 0.080f),
                new Vector3(0.047f, ContactTargetHeight, 0.018f));

            CreateSlab(boardObject.transform, targets);
            Transform keyboardHeaderVisual = CreateKeyboardBorders(boardObject.transform, targets);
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
            HideWovenWristCuffs(hands);
            AddBareForearms(hands);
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
                // The R24 keyboard lab evaluates independently tracked finger
                // motion. Keep thumb opposition tied to its bind-pose axis so
                // flexing the index cannot pull the thumb toward its endpoint.
                driver.useFixedThumbOppositionReference = true;
                // The previous 10-degree spread range could not put each
                // finger over its own home-row column in the rendered Elena rig.
                driver.maxSpreadDeg = 20f;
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
            // Keep the replay frame's joint-derived spread model calibrated to
            // the native rig. Its explicit 20-channel pose override below feeds
            // those same normalized rig channels without round-tripping.
            poseSource.spreadAngleDegrees = 20f;
            provider.retargetingMode = HandJointRetargetingMode.IndependentJointAngles;
            provider.allowDirectControlPoseFromSource = true;
            // Seed both hands over their home-row spans. The coordinates were
            // calibrated from the rendered Elena fingertip bones, not the
            // synthetic input-joint endpoints.
            poseSource.left.wristLocalPosition = new Vector3(0.065f, 0.141f, -0.140f);
            poseSource.right.wristLocalPosition = new Vector3(0.125f, 0.141f, -0.140f);
            poseSource.left.wristLocalEuler = new Vector3(25f, 0f, 0f);
            poseSource.right.wristLocalEuler = new Vector3(25f, 0f, 0f);
            for (int finger = 0; finger < 5; finger++)
            {
                for (int joint = 0; joint < 3; joint++)
                {
                    poseSource.left.SetJointCurl(finger, joint, 0.20f);
                    poseSource.right.SetJointCurl(finger, joint, 0.20f);
                }
            }
            for (int joint = 0; joint < 3; joint++)
            {
                poseSource.left.SetJointCurl(0, joint, 0.60f);
                poseSource.right.SetJointCurl(0, joint, 0.60f);
            }
            poseSource.showPoseControls = false;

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
            visuals.Add(new KeyboardVisualKey
            {
                ObjectId = objectId,
                KeyRenderer = renderer,
                RestLocalPosition = renderer.transform.localPosition,
                LocalPressAxis = Vector3.down,
            });
        }

        private static GraspGeometryTarget CreateTarget(Transform parent, string objectName,
            int objectId, string targetId, Vector3 dimensions, Vector3 localPosition,
            Color color, string label, out Renderer visualRenderer, float visualOffsetY = 0f,
            bool createVisual = true)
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

            visualRenderer = null;
            if (!createVisual) return target;

            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "Visual";
            UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, visualOffsetY, 0f);
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = new Vector3(dimensions.x, KeyboardKeyHeight, dimensions.z);
            visualRenderer = visual.GetComponent<Renderer>();
            visualRenderer.sharedMaterial = MakeMaterial("Material_" + targetId, color);
            if (!string.IsNullOrEmpty(label))
                AddSurfaceLabel(root.transform, dimensions, visualOffsetY, label, color);
            return target;
        }

        private static void AddSurfaceLabel(Transform parent, Vector3 dimensions,
            float visualOffsetY, string text, Color color)
        {
            var labelObject = new GameObject("Label_" + text.Replace("#", "Sharp"));
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.localPosition = new Vector3(0f,
                visualOffsetY + KeyboardKeyHeight * 0.5f + 0.0006f, 0f);
            labelObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            labelObject.transform.localScale = new Vector3(1f, -1f, 1f);
            var label = labelObject.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 48;
            float fitSize = dimensions.x / Mathf.Max(5f, text.Length * 1.35f);
            label.characterSize = Mathf.Clamp(Mathf.Min(0.006f, fitSize), 0.002f, 0.006f);
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.fontStyle = FontStyle.Bold;
            label.color = color.maxColorComponent > 0.55f ? Color.black : Color.white;
        }

        private static void AddKeyLabel(Transform labelsRoot, string text,
            Vector3 keyCenter)
        {
            var labelObject = new GameObject("KeyLabel_" + text);
            labelObject.transform.SetParent(labelsRoot, false);
            labelObject.transform.localPosition = new Vector3(keyCenter.x, keyCenter.y,
                -0.0006f);
            labelObject.transform.localRotation = Quaternion.Euler(180f, 0f, 0f);
            labelObject.transform.localScale = new Vector3(1f, -1f, 1f);
            var label = labelObject.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 48;
            label.characterSize = 0.0065f;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.fontStyle = FontStyle.Bold;
            label.color = Color.black;
        }

        private static void CreateSlab(Transform board,
            IReadOnlyList<GraspGeometryTarget> keyboardTargets)
        {
            GetKeyboardTargetBounds(board, keyboardTargets,
                out float minX, out float maxX, out float minZ, out float maxZ);
            const float margin = 0.012f;
            var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = "LogicalKeyboardBoardSlab";
            UnityEngine.Object.DestroyImmediate(slab.GetComponent<Collider>());
            slab.transform.SetParent(board, false);
            slab.transform.localPosition = new Vector3((minX + maxX) * 0.5f,
                -KeyboardKeyHeight - BoardThickness * 0.5f, (minZ + maxZ) * 0.5f);
            slab.transform.localScale = new Vector3(maxX - minX + margin * 2f,
                BoardThickness, maxZ - minZ + margin * 2f);
            slab.GetComponent<Renderer>().sharedMaterial = MakeMaterial("KeyboardBoard", new Color(0.15f, 0.19f, 0.23f));
        }

        private static void GetKeyboardTargetBounds(Transform board,
            IReadOnlyList<GraspGeometryTarget> keyboardTargets,
            out float minX, out float maxX, out float minZ, out float maxZ)
        {
            minX = float.PositiveInfinity;
            maxX = float.NegativeInfinity;
            minZ = float.PositiveInfinity;
            maxZ = float.NegativeInfinity;
            for (int i = 0; i < keyboardTargets.Count; i++)
            {
                GraspGeometryTarget target = keyboardTargets[i];
                Vector3 center = board.InverseTransformPoint(target.transform.position);
                Vector3 half = target.boxSizeM * 0.5f;
                minX = Mathf.Min(minX, center.x - half.x);
                maxX = Mathf.Max(maxX, center.x + half.x);
                minZ = Mathf.Min(minZ, center.z - half.z);
                maxZ = Mathf.Max(maxZ, center.z + half.z);
            }
        }

        private static Transform CreateKeyboardBorders(Transform board,
            IReadOnlyList<GraspGeometryTarget> keyboardTargets)
        {
            GetKeyboardTargetBounds(board, keyboardTargets,
                out float minX, out float maxX, out float minZ, out _);
            return AddWorldLabel(board, "QWERTY",
                new Vector3((minX + maxX) * 0.5f, 0.003f, minZ - 0.010f),
                0.004f, new Color(0.93f, 0.95f, 0.97f));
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
            label.fontStyle = FontStyle.Bold;
            label.color = color;
            return labelObject.transform;
        }

        private static Camera[] CreateCameras(Transform parent, Transform board)
        {
            var first = new GameObject("FirstPersonViewCamera");
            first.transform.SetParent(parent, false);
            first.transform.position = board.position + new Vector3(0f, 0.55f, -0.50f);
            first.transform.LookAt(board.position + new Vector3(0f, 0.005f, 0.040f));
            Camera firstCamera = first.AddComponent<Camera>();
            firstCamera.fieldOfView = 48f;
            firstCamera.nearClipPlane = 0.01f;

            var external = new GameObject("ExternalObserverCamera");
            external.transform.SetParent(parent, false);
            // Observe the key faces from the far edge so the two hands do not
            // cover the home-row labels in the default external view.
            external.transform.position = board.position + new Vector3(0f, 0.78f, 0.28f);
            external.transform.LookAt(board.position + new Vector3(0f, 0.015f, 0.045f));
            Camera externalCamera = external.AddComponent<Camera>();
            externalCamera.fieldOfView = 48f;
            externalCamera.nearClipPlane = 0.01f;
            externalCamera.enabled = false;
            return new[] { firstCamera, externalCamera };
        }

        private static void HideWovenWristCuffs(GameObject hands)
        {
            if (hands == null) return;
            int hidden = 0;
            foreach (Transform child in hands.GetComponentsInChildren<Transform>(true))
            {
                if (!string.Equals(child.name, "Woven wrist cuff", StringComparison.Ordinal))
                    continue;
                foreach (Renderer renderer in child.GetComponents<Renderer>())
                    renderer.enabled = false;
                hidden++;
            }
            Debug.Log("[DexterousInputLab] Hidden obstructive wrist cuffs: " + hidden);
        }

        private static void AddBareForearms(GameObject hands)
        {
            FirstPersonWrist[] wrists = hands != null
                ? hands.GetComponentsInChildren<FirstPersonWrist>(true)
                : Array.Empty<FirstPersonWrist>();
            if (wrists.Length != 2)
                throw new InvalidOperationException(
                    "The Elena hands prefab must provide exactly two tracked wrists for bare forearms.");

            Mesh forearmMesh = BuildBareForearmMesh();
            Material skinMaterial = BuildBareForearmMaterial();
            for (int i = 0; i < wrists.Length; i++)
            {
                FirstPersonWrist wrist = wrists[i];
                if (wrist.visualRoot == null || wrist.visualRoot == wrist.transform ||
                    !wrist.visualRoot.IsChildOf(wrist.transform))
                    throw new InvalidOperationException(
                        "A tracked Elena wrist is missing its authorized hand visual root.");

                var visual = new GameObject("BareForearmVisual_" +
                    (wrist.transform.name.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0
                        ? "Left" : "Right"));
                visual.transform.SetParent(wrist.visualRoot, false);
                visual.transform.SetPositionAndRotation(wrist.transform.position,
                    wrist.transform.rotation);
                // The imported Elena hand prefab is scaled below world scale. Keep
                // the measured mesh dimensions in metres when it follows that root.
                Vector3 parentScale = wrist.visualRoot.lossyScale;
                visual.transform.localScale = new Vector3(
                    Mathf.Abs(parentScale.x) > 0.0001f ? 1f / parentScale.x : 1f,
                    Mathf.Abs(parentScale.y) > 0.0001f ? 1f / parentScale.y : 1f,
                    Mathf.Abs(parentScale.z) > 0.0001f ? 1f / parentScale.z : 1f);
                var filter = visual.AddComponent<MeshFilter>();
                filter.sharedMesh = forearmMesh;
                var renderer = visual.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = skinMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            Debug.Log("[DexterousInputLab] Added two bare Elena forearms; no sleeve renderers are active.");
        }

        private static Mesh BuildBareForearmMesh()
        {
            const int ringCount = 18;
            const int radialSegments = 24;
            const float wristOverlapM = 0.020f;
            const float forearmLengthM = 0.245f;
            var vertices = new Vector3[ringCount * radialSegments + 2];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[(ringCount - 1) * radialSegments * 6 +
                radialSegments * 6];

            for (int ring = 0; ring < ringCount; ring++)
            {
                float t = ring / (float)(ringCount - 1);
                float z = Mathf.Lerp(wristOverlapM, -forearmLengthM, t);
                float radius = Mathf.Lerp(0.035f, 0.047f, t) +
                    0.002f * Mathf.Sin(Mathf.PI * t);
                for (int segment = 0; segment < radialSegments; segment++)
                {
                    float angle = segment * Mathf.PI * 2f / radialSegments;
                    int vertex = ring * radialSegments + segment;
                    vertices[vertex] = new Vector3(
                        Mathf.Cos(angle) * radius,
                        Mathf.Sin(angle) * radius * 0.84f,
                        z);
                    uvs[vertex] = new Vector2(segment / (float)radialSegments, t);
                }
            }

            int triangle = 0;
            for (int ring = 0; ring < ringCount - 1; ring++)
            for (int segment = 0; segment < radialSegments; segment++)
            {
                int nextSegment = (segment + 1) % radialSegments;
                int current = ring * radialSegments + segment;
                int around = ring * radialSegments + nextSegment;
                int next = (ring + 1) * radialSegments + segment;
                int nextAround = (ring + 1) * radialSegments + nextSegment;
                triangles[triangle++] = current;
                triangles[triangle++] = next;
                triangles[triangle++] = around;
                triangles[triangle++] = around;
                triangles[triangle++] = next;
                triangles[triangle++] = nextAround;
            }

            int wristCenter = ringCount * radialSegments;
            int elbowCenter = wristCenter + 1;
            vertices[wristCenter] = new Vector3(0f, 0f, wristOverlapM);
            vertices[elbowCenter] = new Vector3(0f, 0f, -forearmLengthM);
            uvs[wristCenter] = new Vector2(0.5f, 0f);
            uvs[elbowCenter] = new Vector2(0.5f, 1f);
            int wristRing = 0;
            int elbowRing = (ringCount - 1) * radialSegments;
            for (int segment = 0; segment < radialSegments; segment++)
            {
                int next = (segment + 1) % radialSegments;
                triangles[triangle++] = wristCenter;
                triangles[triangle++] = wristRing + segment;
                triangles[triangle++] = wristRing + next;
                triangles[triangle++] = elbowCenter;
                triangles[triangle++] = elbowRing + next;
                triangles[triangle++] = elbowRing + segment;
            }

            var mesh = new Mesh { name = "DexterousInputLab_BareForearm" };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material BuildBareForearmMaterial()
        {
            return MakeMaterial("DexterousInputLab_BareElenaSkin",
                new Color(0.73f, 0.49f, 0.37f, 1f));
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
