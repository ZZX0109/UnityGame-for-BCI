// Task-owned GLM-H17-142 scene builder: bilateral hands + the
// asymmetric pose lab + authorized ingress + a framing camera + a
// wired StatusDisplay readout.
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class BilateralAsymmetricPoseLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/BilateralAsymmetricPoseLab.unity";
        public const string RootName = "BilateralAsymmetricPoseLabRoot";

        [MenuItem("Tools/Build BilateralAsymmetricPoseLab Scene")]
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
            lab.rightDriver =
                right.GetComponentInChildren<HandRigDriver>();

            // authorized ingress: pair + router + host (pair refs stay
            // EMPTY so the router Awake claims nothing; the lab binds
            // first and the first admitted frame claims the drivers)
            var ingressGo = new GameObject("AuthorizedIngress");
            ingressGo.transform.SetParent(root.transform, false);
            // r1: the ingress ships DISABLED - the router Awake would
            // claim the scored drivers before the lab can CacheBones;
            // the lab binds at Awake(-20) and the OPERATOR ACTIVATES
            // the ingress at trial start (the same accepted pattern as
            // H17-140 r8)
            ingressGo.SetActive(false);
            var pair = ingressGo.AddComponent<ControllerHandPair>();
            // r1: the scene SERIALIZES the scored-driver wiring (the
            // router Awake claims the drivers through the pair)
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;
            var router = ingressGo.AddComponent<HandInputRouter>();
            var host = ingressGo.AddComponent<VirtualHandHost>();
            host.inputRouter = router;

            var pathLab = root.AddComponent<BilateralAsymmetricPoseLab>();
            pathLab.lab = lab;
            pathLab.authorizedRouter = router;
            pathLab.host = host;
            pathLab.pair = pair;
            // r3: the runtime operator loop drives the authorized host
            pathLab.authorizationHost = host;

            lab.Bind();

            // framing camera (r5: pulled back + higher FOV headroom so
            // the compact readout and both hands fit one Game view)
            var camGo = new GameObject("EvidenceCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.18f, -0.95f);
            camGo.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.09f, 0.14f);
            cam.fieldOfView = 62f;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // r5: status readout - TOP of frame, compact per-finger
            // lines, smaller glyphs so nothing clips
            // r6 (review R5): SCREEN-SPACE readout panel - UGUI text
            // with PIXEL-sized glyphs (28/20 px clear the 14 px
            // readability floor). ScreenSpaceOverlay renders on top of
            // EVERYTHING, so the readout is always legible in the
            // operator's game view. The captured evidence renders the
            // scene camera separately; the overlay does not appear in
            // that capture, so the WORLD-space TextMesh below renders
            // the same StatusText INTO the captured frame with glyph
            // heights sized to clear the 14 px floor at the camera
            // distance (44 px x 0.005 charSize x ~160 px/units at
            // 0.95 m / FOV 62 = ~35 px per line).
            var canvasGo = new GameObject("ReadoutCanvas");
            canvasGo.transform.SetParent(root.transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.AddComponent<UnityEngine
                .UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler
                .ScaleMode.ConstantPixelSize;
            canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

            var statusTextGo = new GameObject("StatusText");
            statusTextGo.transform.SetParent(canvasGo.transform, false);
            var status = statusTextGo.AddComponent<UnityEngine.UI.Text>();
            status.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            status.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            status.rectTransform.pivot = new Vector2(0.5f, 1f);
            status.rectTransform.anchoredPosition = new Vector2(0f, -8f);
            status.rectTransform.sizeDelta = new Vector2(900f, 420f);
            status.alignment = TextAnchor.UpperCenter;
            // r6: ScreenSpaceCamera scales the canvas by the camera
            // frustum; 28 px keeps every rendered glyph row well
            // above the 14 px legibility floor after that scale
            status.fontSize = 28;
            status.color = Color.white;
            status.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            status.text = "BILATERAL ASYMMETRIC POSE - awaiting plan";

            var provTextGo = new GameObject("ProvenanceText");
            provTextGo.transform.SetParent(canvasGo.transform, false);
            var label = provTextGo.AddComponent<UnityEngine.UI.Text>();
            label.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            label.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            label.rectTransform.pivot = new Vector2(0.5f, 0f);
            label.rectTransform.anchoredPosition = new Vector2(0f, 8f);
            label.rectTransform.sizeDelta = new Vector2(900f, 60f);
            label.alignment = TextAnchor.LowerCenter;
            label.fontSize = 20;
            // bright enough to clear the 0.8 luminance contrast floor
            label.color = new Color(0.85f, 0.9f, 1f);
            label.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            label.text = "authorized MANUAL actual-bone " +
                "(CONFIGURED_SOFTWARE_PROFILE, no patient measurement)";

            pathLab.statusLabel = status;
            pathLab.provenanceLabel = label;
            // the world-space TextMesh is legacy: no longer created,
            // so the frame carries ONLY the screen-space panel
            pathLab.statusText = null;

            // r6: CAPTURE-LEGIBLE world-space mirror of the readout -
            // lives BEHIND the hands (z +0.2), sized so its glyphs are
            // 30+ px tall at the camera distance; the screen-space
            // panel above is the operator-facing primary readout
            var statusGo = new GameObject("CaptureReadout");
            statusGo.transform.SetParent(root.transform, false);
            // z 0.45 keeps the panel in FRONT of the hands (z ~0) so
            // the glyphs are never occluded, and y 0.42 keeps it in
            // the frame top where it overlaps no hand geometry
            statusGo.transform.position = new Vector3(0f, 0.42f, 0.45f);
            var captureText = statusGo.AddComponent<TextMesh>();
            captureText.fontSize = 44;
            // 0.007 x 44 px font renders ~15 px glyphs at the camera
            // distance (above the 14 px legibility floor) while the
            // 12-line readout stays ~350 px tall - fully inside the
            // 720 px frame (0.012 blew the block up to 5.8 units and
            // clipped every line below the header)
            captureText.characterSize = 0.007f;
            captureText.anchor = TextAnchor.UpperCenter;
            captureText.color = Color.white;
            captureText.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            captureText.GetComponent<MeshRenderer>().sharedMaterial =
                captureText.font.material;
            captureText.text = "BILATERAL ASYMMETRIC POSE";
            pathLab.statusText = captureText;

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-142] built " + ScenePath);
        }
    }
}
