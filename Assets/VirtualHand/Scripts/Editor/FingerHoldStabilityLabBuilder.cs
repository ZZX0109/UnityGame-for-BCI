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
    /// observer, a directional light, and a readable provenance label.
    /// Batchmode entry point (fully-qualified in -executeMethod).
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
            lab.Bind();

            // r2 (review 2026-12-08-1115): the approved authorized ingress
            // lives on the lab root — router + host + two minimal child
            // rigs (EnsureDrivers binds from the router's own children;
            // an empty HandRigDriver is safe: missing bones only warn).
            // ORDER MATTERS: the dummy rigs MUST exist before the router
            // component is added — router Awake runs EnsureDrivers
            // immediately, and without dummies it would claim the ELENA
            // rig drivers, silently dead-ending HandJointLab's
            // SetControls writes (the last mirrored/unmirrored children
            // win, so the dummies added last take the bind).
            var ingressGo = new GameObject("AuthorizedIngressDrivers");
            ingressGo.transform.SetParent(root.transform, false);
            ingressGo.AddComponent<HandRigDriver>().SetMirrored(true);
            ingressGo.AddComponent<HandRigDriver>();
            var router = root.GetComponent<HandInputRouter>()
                         ?? root.AddComponent<HandInputRouter>();
            var host = root.GetComponent<VirtualHandHost>()
                       ?? root.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            hold.authorizedRouter = router;
            hold.authorizationHost = host;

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
            label.text = "FINGER HOLD STABILITY - actual bone dwell\n" +
                "authorized MANUAL actual-bone (software only, no patient " +
                "measurement)\n" +
                "HOLD Space to observe - Tab switch side - R reset";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-138] built " + ScenePath);
        }
    }
}
