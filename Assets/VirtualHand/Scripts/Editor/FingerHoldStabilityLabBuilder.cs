using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-138: builds the saved FingerHoldStabilityLab.unity — both
    /// Elena hands on the accepted HandJointLab, the hold-stability
    /// observer with its keyboard operator layer, an evidence camera and
    /// a readable provenance label. r6 (review 2026-12-08-1645): the two
    /// Dummy HandRigDriver targets under the ingress are GONE — the
    /// scored Elena drivers are claimed by the router through the
    /// production ControllerHandPair wiring at the first admitted frame
    /// (the pair's references are NULL in the saved scene, production
    /// wires them from XR boot the same way), so authorization and scored
    /// motion are one causal chain. Batchmode entry point.
    /// </summary>
    public static class FingerHoldStabilityLabBuilder
    {
        public const string RootName = "FingerHoldStabilityLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerHoldStabilityLab.unity";

        [MenuItem("Neuralife/Build FingerHoldStabilityLab")]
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

            var hold = root.AddComponent<FingerHoldStabilityLab>();
            hold.lab = lab;

            // r6: the ingress node carries host + an EMPTY
            // ControllerHandPair + the router. The pair's hand references
            // stay NULL in the saved scene: the router's Awake
            // EnsureDrivers finds no drivers in its subtree and claims
            // NOTHING, so the lab (bound below) can still CacheBones +
            // calibrate. The SCORED drivers are claimed lazily at the
            // first admitted authorized frame.
            var ingressGo = new GameObject("AuthorizedIngress");
            ingressGo.transform.SetParent(root.transform, false);
            var pair = ingressGo.AddComponent<ControllerHandPair>();
            var router = ingressGo.AddComponent<HandInputRouter>();
            var host = ingressGo.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            hold.authorizedRouter = router;
            hold.authorizationHost = host;
            hold.pair = pair;

            // wire the scored drivers through the production pair wiring
            // and admit the neutral claim frame so the causal chain is
            // live in the saved scene; the lab binds BEFORE the claim
            // (CacheBones refuses claimed writers)
            lab.Bind();
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // r6: a real evidence camera (solid background, both hands +
            // readout in frame) — the screenshot is Game-view output, not
            // a test-created ad-hoc camera
            var camGo = new GameObject("EvidenceCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.25f, -0.75f);
            camGo.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.09f, 0.14f);
            cam.orthographic = false;
            cam.fieldOfView = 55f;

            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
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
            label.text = "FINGER HOLD STABILITY - actual bone dwell\n" +
                "authorized MANUAL actual-bone (software only, no patient " +
                "measurement)\n" +
                "HOLD Space to observe - Tab switch side - R reset";

            // r7 (review 2026-12-08-1919): the pair references are
            // SERIALIZED in the saved scene — the runtime wires the
            // scored drivers before the operator trial without any
            // dummy writer, and the review explicitly rejected the
            // test-side manual rewiring of r6.
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-138] built " + ScenePath);
        }
    }
}
