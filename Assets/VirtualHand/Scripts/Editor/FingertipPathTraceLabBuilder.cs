// GLM-H17-141: builds the saved FingertipPathTraceLab scene — both
// Elena hands on the accepted HandJointLab with the contact samplers,
// the fingertip-path observer, the movable waypoint marker, the
// authorized ingress (router + host + ControllerHandPair whose scored
// references are SERIALIZED — the router claims them lazily at the
// first admitted frame), an evidence camera and the provenance label.
// Batchmode entry point.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class FingertipPathTraceLabBuilder
    {
        public const string RootName = "FingertipPathTraceLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingertipPathTraceLab.unity";

        [MenuItem("Neuralife/Build FingertipPathTraceLab")]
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

            // the contact samplers are standalone per-side nodes wired
            // to their hand drivers (the accepted H17-135 pattern)
            var leftSamplerGo = new GameObject("LeftSampler");
            leftSamplerGo.transform.SetParent(root.transform, false);
            var samplerLeft = leftSamplerGo.AddComponent<ElenaSkinContactSampler>();
            samplerLeft.hand = FingerContactHand.Left;
            samplerLeft.handDriver = lab.leftDriver;
            var rightSamplerGo = new GameObject("RightSampler");
            rightSamplerGo.transform.SetParent(root.transform, false);
            var samplerRight = rightSamplerGo.AddComponent<ElenaSkinContactSampler>();
            samplerRight.hand = FingerContactHand.Right;
            samplerRight.handDriver = lab.rightDriver;

            var pathLab = root.AddComponent<FingertipPathTraceLab>();
            pathLab.lab = lab;
            pathLab.leftSampler = samplerLeft;
            pathLab.rightSampler = samplerRight;

            // the movable waypoint marker (a small sphere)
            var markerGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            markerGo.name = "WaypointMarker";
            markerGo.transform.SetParent(root.transform, false);
            markerGo.transform.position = new Vector3(0.3f, 0.1f, 0f);
            markerGo.transform.localScale = 0.02f * Vector3.one;

            // the authorized ingress: host + pair (scored refs
            // SERIALIZED) + router — the causal chain of r7 lineage
            var ingressGo = new GameObject("AuthorizedIngress");
            ingressGo.transform.SetParent(root.transform, false);
            var pair = ingressGo.AddComponent<ControllerHandPair>();
            var router = ingressGo.AddComponent<HandInputRouter>();
            var host = ingressGo.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            pathLab.authorizedRouter = router;
            pathLab.host = host;
            lab.Bind();
            pair.leftHand = lab.leftDriver;
            pair.rightHand = lab.rightDriver;

            // r7 pattern: the lab auto-binds before the router claim
            // (execution order -20 < -5), so calibration precedes it.

            var camGo = new GameObject("EvidenceCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.25f, -0.75f);
            camGo.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.09f, 0.14f);
            cam.fieldOfView = 55f;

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
            status.text = "FINGERTIP PATH - awaiting operator trial";
            // r2: wire the live readout + marker into the lab
            pathLab.statusText = status;
            pathLab.targetMarker = markerGo.transform;

            // r3 (review 2026-12-08-2150): the operator sees the ARMED
            // target path and the ACTUAL traced tip trail — two
            // task-owned polylines rendered in the Game view
            var pathLineGo = new GameObject("TargetPathLine");
            pathLineGo.transform.SetParent(root.transform, false);
            var pathLine = pathLineGo.AddComponent<LineRenderer>();
            pathLine.widthMultiplier = 0.004f;
            pathLine.material = new Material(Shader.Find(
                "Sprites/Default")) { color = new Color(1f, 0.6f, 0.1f) };
            pathLine.positionCount = 0;
            pathLab.pathLine = pathLine;

            var tipLineGo = new GameObject("TipTraceLine");
            tipLineGo.transform.SetParent(root.transform, false);
            var tipLine = tipLineGo.AddComponent<LineRenderer>();
            tipLine.widthMultiplier = 0.002f;
            tipLine.material = new Material(Shader.Find(
                "Sprites/Default")) { color = new Color(0.2f, 1f, 0.4f) };
            tipLine.positionCount = 0;
            pathLab.tipLine = tipLine;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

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
            label.text = "FINGERTIP PATH TRACE - actual bone dwell\n" +
                "authorized MANUAL actual-tip (software only, no " +
                "patient measurement)\n" +
                "corridor deviation and sustained tracking are scored";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-141] built " + ScenePath);
        }
    }
}
