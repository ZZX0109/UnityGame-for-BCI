// GLM-H17-144: builds the saved FingerSpreadRangeLab.unity — the
// accepted H17-132 splay geometry scene pattern (both Elena hands,
// HandJointLab, the geometry lab) plus the new range-training layer,
// framing camera and provenance label. Batchmode entry point.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class FingerSpreadRangeLabBuilder
    {
        public const string RootName = "FingerSpreadRangeLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerSpreadRangeLab.unity";

        [MenuItem("Neuralife/Build FingerSpreadRangeLab")]
        public static void BuildScene()
        {
            // r1: base the saved range scene on the ACCEPTED H17-132
            // splay scene (identical rig bind/scene wiring that already
            // demonstrably drives the spread controls), then add the
            // range-training layer and re-save under the new path
            var splayScene = EditorSceneManager.OpenScene(
                "Assets/VirtualHand/Scenes/Diagnostics/" +
                "FingerSplayGeometryLab.unity",
                OpenSceneMode.Single);
            var root = GameObject.Find("FingerSplayGeometryLabRoot");
            var geometry = root.GetComponent<FingerSplayGeometryLab>();
            var lab = root.GetComponent<HandJointLab>();

            // the new range-training layer on top (remove any stale
            // duplicate from an earlier build first — AddComponent
            // would stack a second one on an already-saved scene)
            foreach (var stale in
                     root.GetComponents<FingerSpreadRangeLab>())
                Object.DestroyImmediate(stale);
            var rangeLab = root.AddComponent<FingerSpreadRangeLab>();
            rangeLab.geometryLab = geometry;

            // r2 (review 2026-12-09-0052): the authorized route the
            // runtime operator posture rides (router ships DISABLED;
            // the first operator response enables it — the accepted
            // bind-before-claim pattern)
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
            rangeLab.inputRouter = router;
            rangeLab.host = host;

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var camGo = new GameObject("FramingCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.orthographicSize = 0.75f;
            cam.transform.position = new Vector3(0f, 0f, 1.2f);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f);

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
            label.text = "SPREAD RANGE MANUAL software - virtual-hand " +
                "simulation, no patient measurement or clinical claim";

            // r2: the live readout panel — the lab publishes its
            // BuildReadout() text here after every accepted sample, so
            // the scored capture is human-readable
            var readoutGo = new GameObject("ReadoutPanel");
            readoutGo.transform.SetParent(root.transform, false);
            readoutGo.transform.position = new Vector3(0f, 0.62f, 0f);
            readoutGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var readout = readoutGo.AddComponent<TextMesh>();
            readout.fontSize = 32;
            readout.characterSize = 0.008f;
            readout.anchor = TextAnchor.UpperCenter;
            readout.color = new Color(0.7f, 1f, 0.7f);
            readout.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            readout.GetComponent<MeshRenderer>().sharedMaterial =
                readout.font.material;
            readout.text = "SPREAD RANGE - operator training";
            rangeLab.readoutLabel = readout;

            EditorSceneManager.SaveScene(splayScene, ScenePath);
            Debug.Log("[H17-144] built " + ScenePath);
        }
    }
}
