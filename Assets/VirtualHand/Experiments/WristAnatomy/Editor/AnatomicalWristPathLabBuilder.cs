// GLM-H06-127: builds the SAVED AnatomicalWristPathLab scene — the accepted
// H06-122 lab content (Host/Router/demo/controller/hands) plus the passive
// path observer with its readable display and capture camera. Editor-only
// persistence; BuildInPlace is idempotent for tests.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public static class AnatomicalWristPathLabBuilder
    {
        public const string ScenePath = AnatomicalWristPathLab.ScenePath;
        public const string CameraName = AnatomicalWristPathLab.CaptureCameraName;
        /// <summary>The Codex-owned approved wrist presenter prefab: the
        /// ONLY component that writes the actual Elena bones from the
        /// routed MANUAL wrist pose (ControllerHandPair renders the
        /// router's final wrist lane through FirstPersonWrist).</summary>
        public const string PresenterPrefab =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        /// <summary>Builds (or idempotently completes) the path observer
        /// hierarchy in the active scene. Returns the lab component.</summary>
        public static AnatomicalWristPathLab BuildInPlace()
        {
            var root = GameObject.Find(AnatomicalWristPathLab.RootName);
            if (root == null)
                root = new GameObject(AnatomicalWristPathLab.RootName);

            var lab = root.GetComponent<AnatomicalWristPathLab>()
                      ?? root.AddComponent<AnatomicalWristPathLab>();
            var accepted = GameObject.FindObjectOfType<
                AnatomicalWristLabController>();
            if (accepted != null) lab.route = accepted;

            // the approved presenter (review 2026-12-08-0915): the UNIQUE
            // bone writer. A ControllerHandPair is added to the accepted
            // lab root and wired to the DEMO's router (the router whose
            // final lane carries the accepted MANUAL wrist poses); each
            // side's actual Elena WRIST BONE gets a FirstPersonWrist
            // (visualRoot = the wrist bone itself, trackingSpace = the
            // lab root at identity, so the routed world pose maps 1:1).
            // RenderMeasured then writes the routed pose onto the actual
            // wrist bone every frame — the test never touches a Transform.
            var pairRoot = accepted != null ? accepted.gameObject : root;
            var pair = pairRoot.GetComponent<ControllerHandPair>()
                       ?? pairRoot.AddComponent<ControllerHandPair>();
            var demoRouter = accepted != null
                ? accepted.demo.GetComponent<HandInputRouter>()
                : null;
            if (pair.inputRouter != demoRouter)
            {
                pair.inputRouter = demoRouter;
                demoRouter.controllerPair = pair;
            }
            pair.trackingOrigin = root.transform;
            WireSidePresenter(pair, accepted, SeatedHandSide.Left);
            WireSidePresenter(pair, accepted, SeatedHandSide.Right);

            // readable display (world-space TextMesh)
            var display = root.transform.Find(
                AnatomicalWristPathLab.DisplayRootName);
            if (display == null)
            {
                display = new GameObject(
                    AnatomicalWristPathLab.DisplayRootName).transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(-0.14f, 0.34f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0042f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = Color.white;
                // TextMesh readable face is local -Z; camera sits at +Z
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font.material;
            }

            // capture camera
            var cameraGo = root.transform.Find(CameraName);
            if (cameraGo == null)
            {
                cameraGo = new GameObject(CameraName).transform;
                cameraGo.SetParent(root.transform, false);
                cameraGo.position = new Vector3(0f, 0.32f, 1.15f);
                cameraGo.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.18f, 0f) - cameraGo.position);
                var camera = cameraGo.gameObject.AddComponent<Camera>();
                camera.fieldOfView = 44f;
                camera.nearClipPlane = 0.02f;
                camera.farClipPlane = 20f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor =
                    new Color(0.035f, 0.045f, 0.07f, 1f);
            }
            return lab;
        }


        /// <summary>Wires one side's approved presenter onto the actual
        /// Elena wrist bone (visualRoot = the bone itself so the routed
        /// pose lands on the bone the lab samples).</summary>
        static void WireSidePresenter(ControllerHandPair pair,
            AnatomicalWristLabController accepted, SeatedHandSide side)
        {
            var handName = side == SeatedHandSide.Left
                ? AnatomicalWristLabController.LeftHandName
                : AnatomicalWristLabController.RightHandName;
            var acceptedRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            if (acceptedRoot == null) return;
            var hand = acceptedRoot.transform.Find(handName);
            if (hand == null) return;
            Transform wrist = null;
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, AnatomicalWristPathLab.WristBoneSegment))
                {
                    wrist = t;
                    break;
                }
            }
            if (wrist == null) return;
            var fpw = wrist.GetComponent<FirstPersonWrist>()
                      ?? wrist.gameObject.AddComponent<FirstPersonWrist>();
            fpw.trackingSpace = pair.trackingOrigin;
            // HasValidConfiguration requires a visualRoot that is a CHILD
            // of the wrist transform (not the transform itself): use the
            // first finger bone under the wrist — the routed pose lands on
            // the wrist TRANSFORM either way (ApplyPose calls
            // SetPositionAndRotation on it), the visualRoot only controls
            // the show/hide bookkeeping of the rendered hand.
            Transform visual = wrist.childCount > 0
                ? wrist.GetChild(0) : wrist;
            fpw.visualRoot = visual;
            if (side == SeatedHandSide.Left)
            {
                pair.leftWrist = fpw;
                pair.leftHand = hand.GetComponentInChildren<HandRigDriver>(
                    true);
            }
            else
            {
                pair.rightWrist = fpw;
                pair.rightHand = hand.GetComponentInChildren<HandRigDriver>(
                    true);
            }
        }

        static void BindSide(AnatomicalWristPathLab lab, SeatedHandSide side,
            string handName)
        {
            var acceptedRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            if (acceptedRoot == null) return;
            var hand = acceptedRoot.transform.Find(handName);
            if (hand == null) return;
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, AnatomicalWristPathLab.WristBoneSegment))
                {
                    lab.BindBones(side, t, t.parent);
                    return;
                }
            }
        }

        /// <summary>Builds the accepted H06-122 content into a fresh
        /// scene, adds the path observer and SAVES the scene asset.
        /// NO build-settings registration (review 2026-12-08-0915): the
        /// tests load the task scene directly via
        /// EditorSceneManager.LoadSceneInPlayMode, so global
        /// ProjectSettings stay untouched.</summary>
        public static void BuildAndSaveScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AnatomicalWristLabBuilder.BuildInPlace();
            BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Anatomical Wrist Path Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
