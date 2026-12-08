// GLM-H17-143: builds the saved GoNoGoFingerLab.unity — both Elena
// hands on the accepted HandJointLab, the Go/No-Go cueing observer,
// the authorized ingress (router + host + ControllerHandPair, the
// H17-140 r10 pattern: the router ships DISABLED so the JointLab
// bind precedes the exclusive claim), a framing camera and the
// provenance label. Batchmode entry point.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class GoNoGoFingerLabBuilder
    {
        public const string RootName = "GoNoGoFingerLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GoNoGoFingerLab.unity";

        [MenuItem("Neuralife/Build GoNoGoFingerLab")]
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
            // the bind precedes the router claim (CacheBones gate)
            lab.Bind();

            var goNoGo = root.AddComponent<GoNoGoFingerLab>();
            goNoGo.lab = lab;

            // the accepted authorized chain: router ships DISABLED with
            // the pair wiring serialized; the host enables it after
            // the bind (the H17-140 r10 pattern)
            var routerGo = new GameObject("AuthorizedInputRouter");
            routerGo.transform.SetParent(root.transform, false);
            routerGo.SetActive(false);
            var pair = routerGo.AddComponent<ControllerHandPair>();
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;
            var router = routerGo.AddComponent<HandInputRouter>();
            var hostGo = new GameObject("VirtualHandHost");
            hostGo.transform.SetParent(root.transform, false);
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            goNoGo.inputRouter = router;
            goNoGo.host = host;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // r4 (review R3): the hands rendered almost black in the
            // capture — the Elena glTF PBR shader needs environment
            // light batchmode lacks. Override the hand renderers with
            // a plain lit Standard material (embedded in the saved
            // scene; the prefab and its .mat assets stay untouched)
            // and add a camera-side fill light.
            var skin = new Material(Shader.Find("Standard"));
            skin.color = new Color(0.86f, 0.70f, 0.58f);
            skin.SetFloat("_Metallic", 0f);
            skin.SetFloat("_Glossiness", 0.35f);
            foreach (var r in left.GetComponentsInChildren<Renderer>(true))
                r.sharedMaterial = skin;
            foreach (var r in right.GetComponentsInChildren<Renderer>(true))
                r.sharedMaterial = skin;
            var fillGo = new GameObject("FillLight");
            fillGo.transform.SetParent(root.transform, false);
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.7f;
            fillGo.transform.rotation = Quaternion.Euler(40f, 180f, 0f);

            var camGo = new GameObject("FramingCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.orthographicSize = 0.75f;
            cam.transform.position = new Vector3(0f, 0f, 1.2f);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            // r3 (review): a lighter backdrop so the hand silhouettes
            // stay legible in captures (the near-black r2 frame read
            // as empty)
            cam.backgroundColor = new Color(0.35f, 0.38f, 0.45f);

            // r3 (review): the live operator screen - LIVE cue, target
            // finger, denominators and response source, refreshed by
            // the lab every frame
            var guidance = new GameObject("GuidanceScreen");
            guidance.transform.SetParent(root.transform, false);
            guidance.transform.position = new Vector3(0f, 0.55f, 0f);
            guidance.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var guidanceMesh = guidance.AddComponent<TextMesh>();
            guidanceMesh.fontSize = 48;
            guidanceMesh.characterSize = 0.012f;
            guidanceMesh.anchor = TextAnchor.UpperCenter;
            guidanceMesh.color = new Color(0.1f, 0.12f, 0.2f);
            guidanceMesh.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            guidanceMesh.GetComponent<MeshRenderer>().sharedMaterial =
                guidanceMesh.font.material;
            guidanceMesh.text = "GO / NO-GO";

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
            label.text = "GO/NO-GO MANUAL software - virtual-hand " +
                "simulation, no patient measurement or clinical claim";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-143] built " + ScenePath);
        }
    }
}
