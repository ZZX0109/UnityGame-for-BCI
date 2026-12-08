// GLM-H17-139: builds the saved MultiDigitCoactivationLab scene — both
// Elena hands on the accepted HandJointLab, the coactivation observer,
// the approved authorized ingress (router + host + an EMPTY
// ControllerHandPair — the scored Elena drivers are wired to the pair at
// RUNTIME, so the router claims them lazily at the first admitted frame;
// the r1/r2 dummy rigs are gone: they were the causal disconnect the
// review flagged), a directional light and a readable provenance label.
// Batchmode entry point.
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

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.position = new Vector3(0f, -0.42f, 0f);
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
            label.text = "MULTI-DIGIT COACTIVATION - actual bone dwell\n" +
                "authorized MANUAL actual-bone (software only, no " +
                "patient measurement)\n" +
                "non-target leakage is measured and penalized";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-139] built " + ScenePath);
        }
    }
}
