// GLM-H06-124: builds the saved bimanual wrist coordination scene — the
// ACCEPTED anatomical wrist lab (H06-122) plus the bimanual coordination
// component, a visible status TextMesh, a capture-ready framing and (as
// in accepted H06-123 r3) the ACCEPTED display chain (ControllerHandPair
// + FirstPersonWrist per side) through which the router's authorized
// Final lane actually renders wrist poses — the real rig output the
// coordination lab measures. The build-settings file is not this task's
// property and is left untouched; tools load the scene via
// EditorSceneManager.LoadSceneInPlayMode.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy.Editor
{
    public static class BimanualWristCoordinationLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "BimanualWristCoordinationLab.unity";

        /// <summary>
        /// Builds (or idempotently completes) the bimanual lab on top of
        /// the accepted anatomical lab hierarchy in the active scene.
        /// </summary>
        public static GameObject BuildInPlace()
        {
            // the ACCEPTED anatomical builder assembles the base: hands,
            // Host/Router/NeuralifeDemoController chain, mappers, display
            AnatomicalWristLabBuilder.BuildInPlace();

            var root = GameObject.Find(AnatomicalWristLabController.RootName);
            if (root == null)
            {
                // BuildInPlace always creates the root; defensive only
                root = new GameObject(AnatomicalWristLabController.RootName);
            }

            var lab = root.GetComponent<BimanualWristCoordinationLab>()
                      ?? root.AddComponent<BimanualWristCoordinationLab>();
            lab.anatomicalLab =
                root.GetComponent<AnatomicalWristLabController>();

            EnsureDisplayChain(root, lab);

            var display = root.transform.Find("BimanualDisplay");
            if (display == null)
            {
                display = new GameObject("BimanualDisplay").transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(-0.12f, 0.62f, 0f);
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = new Color(0.75f, 1f, 0.8f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                display.gameObject.GetComponent<MeshRenderer>()
                    .sharedMaterial = font.material;
            }
            return root;
        }

        /// <summary>
        /// Wires the ACCEPTED display chain (the H06-123 r3 pattern) so
        /// the router's authorized Final-lane wrist pose reaches a real
        /// Transform per side. The router stays the sole writer; the
        /// coordination lab reads those Transforms as the rig-actual
        /// layer.
        /// </summary>
        static void EnsureDisplayChain(GameObject root,
            BimanualWristCoordinationLab lab)
        {
            var router = root.GetComponent<HandInputRouter>();
            if (router == null) return; // defensive: anatomical base adds it

            var pairGo = root.transform.Find("DisplayChain");
            if (pairGo == null)
            {
                pairGo = new GameObject("DisplayChain").transform;
                pairGo.SetParent(root.transform, false);
            }
            var pair = pairGo.GetComponent<ControllerHandPair>()
                       ?? pairGo.gameObject.AddComponent<ControllerHandPair>();
            pair.inputRouter = router;
            // Router.Awake ran before this builder added the pair, so set
            // the public pair reference explicitly or RenderMeasured's
            // tracked branch never fires.
            router.controllerPair = pair;

            var leftHandGo = root.transform.Find(
                AnatomicalWristLabController.LeftHandName);
            var rightHandGo = root.transform.Find(
                AnatomicalWristLabController.RightHandName);
            if (leftHandGo != null)
                pair.leftHand = leftHandGo.GetComponent<HandRigDriver>()
                                ?? leftHandGo.gameObject.AddComponent<
                                    HandRigDriver>();
            if (rightHandGo != null)
                pair.rightHand = rightHandGo.GetComponent<HandRigDriver>()
                                 ?? rightHandGo.gameObject.AddComponent<
                                     HandRigDriver>();

            lab.rigWristActual = new Transform[2];
            lab.rigWristActual[0] = EnsureWrist(pairGo, "LeftWristPoint",
                AnatomicalWristLabController.LeftHandName, pair, root);
            lab.rigWristActual[1] = EnsureWrist(pairGo, "RightWristPoint",
                AnatomicalWristLabController.RightHandName, pair, root);
        }

        static Transform EnsureWrist(Transform pairGo, string pointName,
            string handName, ControllerHandPair pair, GameObject root)
        {
            var point = pairGo.Find(pointName);
            if (point == null)
            {
                point = new GameObject(pointName).transform;
                point.SetParent(pairGo, false);
            }
            var fpw = point.GetComponent<FirstPersonWrist>()
                      ?? point.gameObject.AddComponent<FirstPersonWrist>();
            // ApplyCalibratedWristPose requires a trackingSpace OUTSIDE
            // the wrist transform and a visualRoot CHILD of it.
            if (fpw.trackingSpace == null)
                fpw.trackingSpace = root.transform;
            if (fpw.visualRoot == null)
            {
                var v = point.Find("VisualRoot");
                if (v == null)
                {
                    v = new GameObject("VisualRoot").transform;
                    v.SetParent(point, false);
                }
                fpw.visualRoot = v;
            }
            if (handName == AnatomicalWristLabController.LeftHandName)
                pair.leftWrist = fpw;
            else
                pair.rightWrist = fpw;
            return point;
        }

        /// <summary>Saves the lab scene asset (no build-settings writes).</summary>
        public static void BuildAndSaveScene()
        {
            BuildInPlace();
            var scene = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Bimanual Wrist Coordination Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }

    /// <summary>batchmode entry: -executeMethod builds and saves the lab
    /// scene headlessly.</summary>
    public static class BimanualWristCoordinationLabBuildCli
    {
        public static void Execute()
        {
            BimanualWristCoordinationLabBuilder.BuildInPlace();
            BimanualWristCoordinationLabBuilder.BuildAndSaveScene();
            UnityEngine.Debug.Log("[H06-124] bimanual scene saved: " +
                                  BimanualWristCoordinationLabBuilder
                                      .ScenePath);
        }
    }
}
