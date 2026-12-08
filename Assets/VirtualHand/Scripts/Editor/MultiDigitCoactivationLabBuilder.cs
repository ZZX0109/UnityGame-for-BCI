// GLM-H17-139: builds the saved MultiDigitCoactivationLab scene — both
// Elena hands on the accepted HandJointLab, the coactivation observer,
// the r4 OPERATOR (side + unseen 2-3 finger selection → authorized
// route → per-digit display → trace), a readable camera, the approved
// authorized ingress (router + host + an EMPTY ControllerHandPair — the
// scored Elena drivers are wired to the pair at RUNTIME, so the router
// claims them lazily at the first admitted frame) and a static
// provenance label. Batchmode entry point.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class MultiDigitCoactivationLabBuilder
    {
        public const string RootName = "MultiDigitCoactivationLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/MultiDigitCoactivationLab.unity";

        [MenuItem("Neuralife/Build MultiDigitCoactivationLab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject(RootName);

            var labGo = new GameObject("HandJointLab");
            labGo.transform.SetParent(root.transform, false);
            var lab = labGo.AddComponent<HandJointLab>();

            // r3: the Elena rigs live under the lab root, NOT under the
            // ingress node — the causal chain runs through the
            // ControllerHandPair wiring, not through node hierarchy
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

            var co = root.AddComponent<MultiDigitCoactivationLab>();
            co.lab = lab;

            // the ingress node: host + EMPTY ControllerHandPair + router.
            // The pair's hand references stay NULL in the saved scene —
            // the router's Awake EnsureDrivers sees the pair, finds no
            // drivers, and claims NOTHING; the lab (bound below) can
            // still CacheBones + calibrate. The scored drivers are
            // claimed lazily when the first authorized frame is admitted
            // (production wires the pair from XR boot the same way).
            var ingressGo = new GameObject("AuthorizedIngress");
            ingressGo.transform.SetParent(root.transform, false);
            ingressGo.AddComponent<ControllerHandPair>();
            var authRouter = ingressGo.AddComponent<HandInputRouter>();
            var authHost = ingressGo.AddComponent<VirtualHandHost>();
            authHost.inputRouter = authRouter;
            co.authorizedRouter = authRouter;
            lab.Bind();

            // r4/r5: the live per-digit result readout — large enough to
            // read in a 1280x720 Game-view capture (the r4 review found
            // the r4 text tiny); sits close to the camera plane
            var statusGo = new GameObject("StatusDisplay");
            statusGo.transform.SetParent(root.transform, false);
            statusGo.transform.position = new Vector3(0f, -0.24f, 0.45f);
            // identity: readable from the evidence camera at -z
            var status = statusGo.AddComponent<TextMesh>();
            status.fontSize = 60;
            status.characterSize = 0.006f;
            status.anchor = TextAnchor.UpperCenter;
            status.color = Color.white;
            status.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            status.GetComponent<MeshRenderer>().sharedMaterial =
                status.font.material;
            status.text = "COACTIVATION - awaiting operator trial";

            // r4: the operator wires the whole exercise at runtime
            var opGo = new GameObject("MultiDigitCoactivationOperator");
            opGo.transform.SetParent(root.transform, false);
            var op = opGo.AddComponent<MultiDigitCoactivationOperator>();
            op.lab = lab;
            op.observer = co;
            op.host = authHost;
            op.router = authRouter;
            op.pair = ingressGo.GetComponent<ControllerHandPair>();
            op.statusText = status;

            // r3/r4: a readable capture needs an actual camera (solid
            // background, both hands + readout in frame)
            var camGo = new GameObject("EvidenceCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.25f, -0.75f);
            camGo.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.09f, 0.14f);
            cam.orthographic = false;
            cam.fieldOfView = 55f;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
            // r5: lower + smaller so the capture never clips it; sits
            // BELOW the StatusDisplay block (no overlap in the capture)
            labelGo.transform.position = new Vector3(0f, -0.62f, 0.45f);
            // identity: readable from the evidence camera at -z
            var label = labelGo.AddComponent<TextMesh>();
            label.fontSize = 40;
            label.characterSize = 0.0045f;
            label.anchor = TextAnchor.LowerCenter;
            label.color = Color.white;
            label.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial =
                label.font.material;
            label.text = "MULTI-DIGIT COACTIVATION - actual bone dwell\n" +
                "authorized MANUAL actual-bone (software only, no " +
                "patient measurement)\n" +
                "non-target leakage is measured and penalized";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-139] built " + ScenePath);
        }
    }
}
