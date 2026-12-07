// GLM-H06-125: builds the saved wrist-finger decoupling scene — the
// ACCEPTED anatomical wrist lab (H06-122) plus the decoupling component,
// a visible status TextMesh, a capture-ready framing and (the accepted
// H06-123 r3 pattern) the ACCEPTED display chain (ControllerHandPair +
// FirstPersonWrist per side) through which the router's authorized Final
// lane actually renders wrist poses. The build-settings file is not this
// task's property and is left untouched; tools load the scene via
// EditorSceneManager.LoadSceneInPlayMode.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy.Editor
{
    public static class WristFingerDecouplingLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "WristFingerDecouplingLab.unity";

        /// <summary>
        /// Builds (or idempotently completes) the decoupling lab on top
        /// of the accepted anatomical lab hierarchy in the active scene.
        /// </summary>
        public static GameObject BuildInPlace()
        {
            // the ACCEPTED anatomical builder assembles the base: hands,
            // Host/Router/NeuralifeDemoController chain, mappers, display
            AnatomicalWristLabBuilder.BuildInPlace();

            var root = GameObject.Find(AnatomicalWristLabController.RootName);
            if (root == null)
            {
                root = new GameObject(AnatomicalWristLabController.RootName);
            }

            var lab = root.GetComponent<WristFingerDecouplingLab>()
                      ?? root.AddComponent<WristFingerDecouplingLab>();
            lab.anatomicalLab =
                root.GetComponent<AnatomicalWristLabController>();

            // r2 (review hour1915): lift both Elena hand roots ABOVE the
            // additive scene's table props and recenter the anatomical
            // display panel at the SCENE INSTANCE level (the accepted
            // builder source stays frozen), so both hands and a readable
            // UI are visible in the capture framing.
            var handL = root.transform.Find(
                AnatomicalWristLabController.LeftHandName);
            var handR = root.transform.Find(
                AnatomicalWristLabController.RightHandName);
            if (handL != null)
                handL.position = new Vector3(-0.16f, 0.38f, 0.35f);
            if (handR != null)
                handR.position = new Vector3(0.16f, 0.38f, 0.35f);
            var anatDisplay = root.transform.Find(
                AnatomicalWristLabController.DisplayRootName);
            if (anatDisplay != null)
                anatDisplay.localPosition = new Vector3(0f, 0.32f, 0f);

            EnsureDisplayChain(root, lab);

            var display = root.transform.Find("DecouplingDisplay");
            if (display == null)
            {
                display = new GameObject("DecouplingDisplay").transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(0f, 0.75f, 0f);
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperCenter;
                mesh.alignment = TextAlignment.Center;
                mesh.color = new Color(1f, 0.85f, 0.6f);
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
        /// decoupling lab reads the Elena bones for its measurements.
        /// </summary>
        static void EnsureDisplayChain(GameObject root,
            WristFingerDecouplingLab lab)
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

            EnsureWrist(pairGo, "LeftWristPoint",
                AnatomicalWristLabController.LeftHandName, pair, root);
            EnsureWrist(pairGo, "RightWristPoint",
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

        [MenuItem("Neuralife/VirtualHand/Build Wrist Finger Decoupling Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }

    /// <summary>batchmode entry: -executeMethod builds and saves the lab
    /// scene headlessly.</summary>
    public static class WristFingerDecouplingLabBuildCli
    {
        public static void Execute()
        {
            WristFingerDecouplingLabBuilder.BuildInPlace();
            WristFingerDecouplingLabBuilder.BuildAndSaveScene();
            UnityEngine.Debug.Log("[H06-125] decoupling scene saved: " +
                WristFingerDecouplingLabBuilder.ScenePath);
        }
    }
}
