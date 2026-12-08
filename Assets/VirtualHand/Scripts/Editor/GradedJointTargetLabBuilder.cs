using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;
using UnityEngine.UI;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-140: builds the saved GradedJointTargetLab.unity — both
    /// Elena hands on the accepted HandJointLab, the graded per-joint
    /// target observer, the R4 operator panel (side/finger/goals with
    /// bounded input, apply/reset, live both-hands readout), a framing
    /// camera and a readable provenance label. Batchmode entry point
    /// (fully-qualified in -executeMethod).
    /// </summary>
    public static class GradedJointTargetLabBuilder
    {
        public const string RootName = "GradedJointTargetLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GradedJointTargetLab.unity";

        [MenuItem("Neuralife/Build GradedJointTargetLab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject(RootName);

            var labGo = new GameObject("HandJointLab");
            labGo.transform.SetParent(root.transform, false);
            var lab = labGo.AddComponent<HandJointLab>();

            var left = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.35f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            left.transform.SetParent(root.transform, false);
            var right = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.35f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";
            right.transform.SetParent(root.transform, false);
            lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();

            var graded = root.AddComponent<GradedJointTargetLab>();
            // r12 (review 2026-12-08-2215): the saved scene runs the
            // production runtime sampling loop — the lab consumes the
            // fresh routed frames the panel's continuous operator hold
            // submits, so the saved scene scores without any
            // test-driven scoring loop
            graded.runtimeSampling = true;
            graded.lab = lab;
            // Bind BEFORE the router claims a driver: CacheBones fails
            // under the exclusive control-writer claim, so the JointLab
            // binding (neutral capture + calibration) must happen while
            // both rigs are still unclaimed
            lab.Bind();

            // R4: the saved scene is OPERABLE — an authorized MANUAL lane
            // (host + router over the root subtree) feeds the graded lab,
            // so operator goals score against genuinely routed poses.
            // The router ships DISABLED: its Awake claims both drivers
            // exclusively (CacheBones then fails), so the operator flow
            // binds the JointLab FIRST and enables the router after.
            var routerGo = new GameObject("AuthorizedInputRouter");
            routerGo.transform.SetParent(root.transform, false);
            routerGo.SetActive(false);
            // r10: EnsureDrivers resolves the drivers through this pair
            // when the router awakes (the router node itself is empty)
            var pair = routerGo.AddComponent<ControllerHandPair>();
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;
            var router = routerGo.AddComponent<HandInputRouter>();
            var hostGo = new GameObject("VirtualHandHost");
            hostGo.transform.SetParent(root.transform, false);
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            graded.inputRouter = router;

            // R4: task-owned operator panel on the SAVED scene —
            // selectable side/finger, three bounded MCP/PIP/DIP goals,
            // tolerance/dwell, apply/reset and a live both-hands readout
            var panel = root.AddComponent<GradedJointTargetOperatorPanel>();
            panel.lab = graded;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            BuildFramingCamera();
            var ui = BuildOperatorCanvas(panel, root.transform);

            panel.routerObject = routerGo;
            panel.authorizationHost = host;
            panel.sideDropdown = ui.sideDropdown;
            panel.fingerDropdown = ui.fingerDropdown;
            panel.mcpField = ui.mcpField;
            panel.pipField = ui.pipField;
            panel.dipField = ui.dipField;
            panel.toleranceField = ui.toleranceField;
            panel.dwellField = ui.dwellField;
            panel.applyButton = ui.applyButton;
            panel.resetButton = ui.resetButton;
            panel.liveText = ui.liveText;

            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.position = new Vector3(0f, -0.72f, 0f);
            labelGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var label = labelGo.AddComponent<TextMesh>();
            label.fontSize = 48;
            label.characterSize = 0.012f;
            label.anchor = TextAnchor.LowerCenter;
            label.color = Color.white;
            label.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial =
                label.font.material;
            label.text = "MANUAL software - virtual-hand simulation, " +
                "no patient measurement or clinical claim";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-140] built " + ScenePath);
        }

        static void BuildFramingCamera()
        {
            // R4: legible framing — both hands AND the banner visible
            var camGo = new GameObject("FramingCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.orthographicSize = 0.75f;
            cam.transform.position = new Vector3(0f, 0f, 1.2f);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f);

            // r7 (review R6): the hands must be DISTINGUISHABLE — a
            // front key light through the camera plus a cool rim light
            // so the silhouettes get shape, and a tinted ground panel
            // under each hand (blue = left, orange = right)
            var frontGo = new GameObject("FrontLight");
            frontGo.transform.SetParent(camGo.transform, false);
            var front = frontGo.AddComponent<Light>();
            front.type = LightType.Directional;
            front.intensity = 1.6f;
            front.color = new Color(1f, 0.97f, 0.9f);
            frontGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            var rimGo = new GameObject("RimLight");
            rimGo.transform.SetParent(camGo.transform, false);
            var rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.intensity = 1.1f;
            rim.color = new Color(0.5f, 0.75f, 1f);
            rimGo.transform.rotation = Quaternion.Euler(20f, 140f, 0f);

            MakeHandPanel("LeftHandPanel", new Vector3(-0.35f, -0.13f, 0f),
                new Color(0.25f, 0.4f, 0.65f));
            MakeHandPanel("RightHandPanel", new Vector3(0.35f, -0.13f, 0f),
                new Color(0.65f, 0.4f, 0.25f));
        }

        static void MakeHandPanel(string name, Vector3 pos, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            go.transform.localScale = new Vector3(0.3f, 0.22f, 1f);
            var renderer = go.GetComponent<Renderer>();
            var material = new Material(Shader.Find("Unlit/Color"));
            material.color = color;
            renderer.sharedMaterial = material;
        }

        static (Dropdown sideDropdown, Dropdown fingerDropdown,
            InputField mcpField, InputField pipField, InputField dipField,
            InputField toleranceField, InputField dwellField,
            Button applyButton, Button resetButton, Text liveText)
        BuildOperatorCanvas(GradedJointTargetOperatorPanel panel,
            Transform root)
        {
            var canvasGo = new GameObject("OperatorCanvas");
            canvasGo.transform.SetParent(root, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = Camera.main;
            canvas.planeDistance = 2f;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();

            var font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");

            Text MakeText(string name, string text, int size,
                TextAnchor anchor, Color color)
            {
                var go = new GameObject(name);
                go.transform.SetParent(canvasGo.transform, false);
                var rect = RectTransformExtensions.Ensure(go);
                rect.Stretch();
                var t = go.AddComponent<Text>();
                t.font = font;
                t.fontSize = size;
                t.alignment = anchor;
                t.color = color;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                return t;
            }

            // live readout — large banner across the top
            var liveGo = new GameObject("LiveReadout");
            liveGo.transform.SetParent(canvasGo.transform, false);
            var liveRect = RectTransformExtensions
                .Ensure(liveGo);
            liveRect.Stretch();
            // r9 (review R8): taller banner + smaller glyphs so the
            // trailing source/refusal lines never clip in 960x540
            liveRect.offsetMin = new Vector2(20f, -420f);
            liveRect.offsetMax = new Vector2(-20f, -14f);
            var outline = liveGo.AddComponent<Outline>();
            outline.effectColor = Color.black;
            var liveText = MakeText("LiveText", "", 24,
                TextAnchor.UpperLeft, Color.white);
            liveText.transform.SetParent(liveGo.transform, false);

            // r6 (review R5): normalized 0..1 anchors + anchoredPosition
            // inside a 960x540 reference view — raw pixel anchors put the
            // whole control row OFF the visible canvas
            void Place(GameObject go, float nx, float ny)
            {
                var rect = RectTransformExtensions.Ensure(go);
                rect.anchorMin = new Vector2(nx, ny);
                rect.anchorMax = new Vector2(nx, ny);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
            }

            InputField MakeField(string name, Vector2 anchor, string label)
            {
                var go = new GameObject(name);
                go.transform.SetParent(canvasGo.transform, false);
                var rect = RectTransformExtensions.Ensure(go);
                Place(go, anchor.x, anchor.y);
                rect.sizeDelta = new Vector2(110f, 44f);
                var img = go.AddComponent<Image>();
                img.color = new Color(0.15f, 0.17f, 0.2f);
                var textGo = new GameObject("Text");
                textGo.transform.SetParent(go.transform, false);
                var textRect = RectTransformExtensions.Ensure(textGo);
                textRect.Stretch();
                textRect.offsetMin = new Vector2(8f, 0f);
                textRect.offsetMax = new Vector2(-8f, 0f);
                var text = textGo.AddComponent<Text>();
                text.font = font;
                text.fontSize = 26;
                text.alignment = TextAnchor.MiddleLeft;
                text.color = Color.white;
                var phGo = new GameObject("Placeholder");
                phGo.transform.SetParent(go.transform, false);
                var phRect = RectTransformExtensions.Ensure(phGo);
                phRect.Stretch();
                phRect.offsetMin = new Vector2(8f, 0f);
                phRect.offsetMax = new Vector2(-8f, 0f);
                var ph = phGo.AddComponent<Text>();
                ph.font = font;
                ph.fontSize = 24;
                ph.alignment = TextAnchor.MiddleLeft;
                ph.color = new Color(1f, 1f, 1f, 0.4f);
                ph.text = label;
                var field = go.AddComponent<InputField>();
                field.textComponent = text;
                field.placeholder = ph;
                field.text = "";
                return field;
            }

            Dropdown MakeDropdown(string name, Vector2 anchor,
                string[] options)
            {
                var go = new GameObject(name);
                go.transform.SetParent(canvasGo.transform, false);
                var rect = RectTransformExtensions.Ensure(go);
                Place(go, anchor.x, anchor.y);
                rect.sizeDelta = new Vector2(150f, 44f);
                var img = go.AddComponent<Image>();
                img.color = new Color(0.2f, 0.24f, 0.3f);
                var captionGo = new GameObject("Label");
                captionGo.transform.SetParent(go.transform, false);
                var captionRect = RectTransformExtensions.Ensure(captionGo);
                captionRect.Stretch();
                captionRect.offsetMin = new Vector2(10f, 0f);
                captionRect.offsetMax = new Vector2(-10f, 0f);
                var caption = captionGo.AddComponent<Text>();
                caption.font = font;
                caption.fontSize = 26;
                caption.alignment = TextAnchor.MiddleLeft;
                caption.color = Color.white;
                var dropdown = go.AddComponent<Dropdown>();
                dropdown.captionText = caption;
                dropdown.options.Clear();
                foreach (var o in options)
                    dropdown.options.Add(new Dropdown.OptionData(o));
                dropdown.value = 0;
                dropdown.RefreshShownValue();
                return dropdown;
            }

            Button MakeButton(string name, Vector2 anchor, string text,
                Color color)
            {
                var go = new GameObject(name);
                go.transform.SetParent(canvasGo.transform, false);
                var rect = RectTransformExtensions.Ensure(go);
                Place(go, anchor.x, anchor.y);
                rect.sizeDelta = new Vector2(130f, 48f);
                var img = go.AddComponent<Image>();
                img.color = color;
                var textGo = new GameObject("Text");
                textGo.transform.SetParent(go.transform, false);
                var textRect = RectTransformExtensions.Ensure(textGo);
                textRect.Stretch();
                var t = textGo.AddComponent<Text>();
                t.font = font;
                t.fontSize = 28;
                t.alignment = TextAnchor.MiddleCenter;
                t.text = text;
                t.color = Color.white;
                return go.AddComponent<Button>();
            }

            // r6: two NORMALIZED rows inside the visible view —
            // row 1 the selectors, row 2 the goal fields and actions
            var sideDropdown = MakeDropdown("SideDropdown",
                new Vector2(0.03f, 0.30f), new[] { "left", "right" });
            var fingerDropdown = MakeDropdown("FingerDropdown",
                new Vector2(0.24f, 0.30f),
                new[] { "thumb", "index", "middle", "ring", "little" });
            var mcpField = MakeField("McpField", new Vector2(0.03f, 0.12f),
                "45");
            var pipField = MakeField("PipField", new Vector2(0.16f, 0.12f),
                "45");
            var dipField = MakeField("DipField", new Vector2(0.29f, 0.12f),
                "45");
            var toleranceField = MakeField("TolField",
                new Vector2(0.42f, 0.12f), "8");
            var dwellField = MakeField("DwellField",
                new Vector2(0.55f, 0.12f), "1");
            var applyButton = MakeButton("ApplyButton",
                new Vector2(0.68f, 0.12f), "APPLY",
                new Color(0.15f, 0.45f, 0.25f));
            var resetButton = MakeButton("ResetButton",
                new Vector2(0.85f, 0.12f), "RESET",
                new Color(0.45f, 0.2f, 0.15f));

            // r6: RUNTIME listeners do not survive a scene save/load —
            // persist the calls so the saved scene is operable in the
            // editor too (Button Invoke -> panel methods)
            UnityEditor.Events.UnityEventTools.AddPersistentListener(
                applyButton.onClick, panel.ApplyFromUi);
            UnityEditor.Events.UnityEventTools.AddPersistentListener(
                resetButton.onClick, panel.ResetOperator);

            return (sideDropdown, fingerDropdown, mcpField, pipField,
                dipField, toleranceField, dwellField, applyButton,
                resetButton, liveText);
        }
    }

    static class RectTransformExtensions
    {
        public static RectTransform Ensure(GameObject go)
        {
            var rect = go.GetComponent<RectTransform>();
            if (rect == null) rect = go.AddComponent<RectTransform>();
            return rect;
        }

        public static void Stretch(this RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
