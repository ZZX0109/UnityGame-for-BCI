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
                display.localPosition = new Vector3(0f, 0.75f, 0f);
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperCenter;
                mesh.alignment = TextAlignment.Center;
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

            // r4 (review hour1915): re-center the anatomical display
            // panel at the SCENE INSTANCE level (the accepted builder
            // source file is frozen; this only moves the object here so
            // both status panels read centered and unclipped).
            var anatDisplay = root.transform.Find(
                AnatomicalWristLabController.DisplayRootName);
            if (anatDisplay != null)
                anatDisplay.localPosition = new Vector3(0f, 0.32f, 0f);

            // r4 (review hour1915): lift both hands ABOVE the additive
            // scene's table props so both wrists are visible in the saved
            // scene's capture framing; the anatomical controller reads
            // the bones through their Transforms, which move with them.
            var handL = root.transform.Find(
                AnatomicalWristLabController.LeftHandName);
            var handR = root.transform.Find(
                AnatomicalWristLabController.RightHandName);
            if (handL != null)
                handL.position = new Vector3(-0.16f, 0.38f, 0.35f);
            if (handR != null)
                handR.position = new Vector3(0.16f, 0.38f, 0.35f);

            lab.rigWristActual = new Transform[2];
            lab.rigWristActual[0] = EnsureWrist(pairGo, "LeftWristPoint",
                AnatomicalWristLabController.LeftHandName, pair);
            lab.rigWristActual[1] = EnsureWrist(pairGo, "RightWristPoint",
                AnatomicalWristLabController.RightHandName, pair);

            // r4 (review hour1915): visible wrist markers near the scene
            // center so the operator can SEE the actual wrist output —
            // read-only mirrors of the Elena wrist bones.
            lab.wristMarkers = new Transform[2];
            lab.wristMarkers[0] = EnsureMarker(root, "WristMarker_L",
                new Vector3(-0.16f, 0.06f, 0.35f),
                new Color(0.2f, 0.75f, 1f));
            lab.wristMarkers[1] = EnsureMarker(root, "WristMarker_R",
                new Vector3(0.16f, 0.06f, 0.35f),
                new Color(1f, 0.6f, 0.2f));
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

        static Transform EnsureMarker(GameObject root, string name,
            Vector3 localPos, Color color)
        {
            var marker = root.transform.Find(name);
            if (marker == null)
            {
                marker = GameObject.CreatePrimitive(
                    PrimitiveType.Sphere).transform;
                marker.name = name;
                marker.SetParent(root.transform, false);
                marker.localPosition = localPos;
                marker.localScale = new Vector3(0.045f, 0.045f, 0.045f);
                var r = marker.GetComponent<MeshRenderer>();
                r.sharedMaterial = new Material(Shader.Find(
                    "Standard"));
                r.sharedMaterial.color = color;
            }
            return marker;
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
