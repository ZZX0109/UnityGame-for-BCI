// GLM-H06-123: builds the saved functional trajectory scene — the
// ACCEPTED anatomical wrist lab (H06-122) plus the functional trajectory
// component wired to it, a visible status TextMesh, a capture-ready
// framing, and (r3, review hour1745) the ACCEPTED display chain
// (ControllerHandPair + FirstPersonWrist per side) through which the
// router's authorized Final lane actually renders wrist poses — the
// real rig output the functional lab scores against. The build-settings
// file is not this task's property and is left untouched.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.WristAnatomy;
using Neuralife.VirtualHand.Experiments.WristFunctional;

namespace Neuralife.VirtualHand.Experiments.WristFunctional.Editor
{
    public static class WristFunctionalTrajectoryLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "WristFunctionalTrajectoryLab.unity";

        /// <summary>
        /// Builds (or idempotently completes) the functional lab on top of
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

            var lab = root.GetComponent<WristFunctionalTrajectoryLab>()
                      ?? root.AddComponent<WristFunctionalTrajectoryLab>();
            lab.anatomicalLab =
                root.GetComponent<AnatomicalWristLabController>();

            EnsureDisplayChain(root, lab);

            var display = root.transform.Find("FunctionalDisplay");
            if (display == null)
            {
                display = new GameObject("FunctionalDisplay").transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(-0.12f, 0.62f, 0f);
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = new Color(0.7f, 0.95f, 1f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                display.gameObject.GetComponent<MeshRenderer>()
                    .sharedMaterial = font.material;
            }
            return root;
        }

        /// <summary>
        /// r3 (review hour1745): wires the ACCEPTED display chain so the
        /// router's authorized Final-lane wrist rotation reaches a real
        /// Transform. ControllerHandPair + FirstPersonWrist are the
        /// production consumers of the router's TryGetTrackedWrist; the
        /// router stays the sole writer (no second rig writer). The
        /// functional lab then samples those wrist Transforms as the
        /// rig-actual layer.
        /// </summary>
        static void EnsureDisplayChain(GameObject root,
            WristFunctionalTrajectoryLab lab)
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
            // Router.Awake ran before this builder added the pair, so
            // EnsureDrivers early-returned with the drivers bound but the
            // pair reference unset — set it explicitly (public field) or
            // RenderMeasured's tracked branch never fires.
            router.controllerPair = pair;
            // display-layer hand references (the router already bound its
            // own control writers in Awake; this is the pair's own field)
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
                AnatomicalWristLabController.LeftHandName, pair);
            lab.rigWristActual[1] = EnsureWrist(pairGo, "RightWristPoint",
                AnatomicalWristLabController.RightHandName, pair);
        }

        static Transform EnsureWrist(Transform pairGo, string pointName,
            string handName, ControllerHandPair pair)
        {
            var point = pairGo.Find(pointName);
            if (point == null)
            {
                point = new GameObject(pointName).transform;
                point.SetParent(pairGo, false);
            }
            var fpw = point.GetComponent<FirstPersonWrist>()
                      ?? point.gameObject.AddComponent<FirstPersonWrist>();
            // ApplyCalibratedWristPose requires a trackingSpace OUTSIDE the
            // wrist transform and a visualRoot CHILD of it. The lab root is
            // the scene's world anchor; the visual root is an empty child
            // that merely rides the wrist pose (no renderer in it).
            var labRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            if (fpw.trackingSpace == null)
                fpw.trackingSpace = labRoot != null
                    ? labRoot.transform : pairGo.root;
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

        /// <summary>Saves the lab scene asset. r3 (review hour1745): the
        /// build-settings file is NOT this task's property and is left
        /// untouched; tests and tools load the scene via
        /// EditorSceneManager.LoadSceneInPlayMode, which does not consult
        /// build registration.</summary>
        public static void BuildAndSaveScene()
        {
            BuildInPlace();
            var scene = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Wrist Functional Trajectory Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }

    /// <summary>batchmode entry: -executeMethod builds and saves the lab
    /// scene headlessly.</summary>
    public static class WristFunctionalTrajectoryLabBuildCli
    {
        public static void Execute()
        {
            WristFunctionalTrajectoryLabBuilder.BuildInPlace();
            WristFunctionalTrajectoryLabBuilder.BuildAndSaveScene();
            UnityEngine.Debug.Log("[H06-123] functional scene saved: " +
                WristFunctionalTrajectoryLabBuilder.ScenePath);
        }
    }
}
