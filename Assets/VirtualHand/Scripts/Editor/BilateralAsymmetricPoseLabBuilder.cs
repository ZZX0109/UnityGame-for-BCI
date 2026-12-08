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

            // framing camera
            var camGo = new GameObject("EvidenceCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.25f, -0.75f);
            camGo.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.09f, 0.14f);
            cam.fieldOfView = 55f;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var statusGo = new GameObject("StatusDisplay");
            statusGo.transform.SetParent(root.transform, false);
            statusGo.transform.position = new Vector3(0f, -0.24f, 0.45f);
            var status = statusGo.AddComponent<TextMesh>();
            status.fontSize = 60;
            status.characterSize = 0.006f;
            status.anchor = TextAnchor.UpperCenter;
            status.color = Color.white;
            status.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            status.GetComponent<MeshRenderer>().sharedMaterial =
                status.font.material;
            status.text = "BILATERAL ASYMMETRIC POSE - awaiting plan";
            pathLab.statusText = status;
            pathLab.statusText.text = pathLab.StatusText;

            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.position = new Vector3(0f, -0.62f, 0.45f);
            var label = labelGo.AddComponent<TextMesh>();
            label.fontSize = 40;
            label.characterSize = 0.0045f;
            label.anchor = TextAnchor.LowerCenter;
            label.color = Color.white;
            label.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial =
                label.font.material;
            label.text = "BILATERAL ASYMMETRIC POSE - actual bone dwell\n" +
                "authorized MANUAL actual-bone (software only, no " +
                "patient measurement)\n" +
                "independent per-side plans; mirroring is refused";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-142] built " + ScenePath);
        }
    }
}
