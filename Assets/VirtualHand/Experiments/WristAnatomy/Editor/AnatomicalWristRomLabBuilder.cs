// GLM-H06-126: builds the SAVED AnatomicalWristRomLab scene — the accepted
// H06-122 lab content (Host/Router/demo/controller/hands) PLUS the passive
// ROM observer with its own readable display and capture camera. Editor-only
// persistence; the runtime path (BuildInPlace) is idempotent for tests.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public static class AnatomicalWristRomLabBuilder
    {
        public const string ScenePath = AnatomicalWristRomLab.ScenePath;
        public const string CameraName = AnatomicalWristRomLab.CaptureCameraName;

        /// <summary>Builds (or idempotently completes) the ROM observer
        /// hierarchy in the active scene. Returns the lab component.</summary>
        public static AnatomicalWristRomLab BuildInPlace()
        {
            var root = GameObject.Find(AnatomicalWristRomLab.RootName);
            if (root == null)
            {
                root = new GameObject(AnatomicalWristRomLab.RootName);
                if (Application.isPlaying)
                    DontDestroyOnLoadDoNothing(root);
            }

            var lab = root.GetComponent<AnatomicalWristRomLab>()
                      ?? root.AddComponent<AnatomicalWristRomLab>();
            var accepted = GameObject.FindObjectOfType<
                AnatomicalWristLabController>();
            if (accepted != null) lab.route = accepted;

            // bind the actual bones now (best effort) — the lab ALSO
            // auto-resolves at CaptureNeutral, so a fresh PlayMode load
            // works even without serialized references
            BindSide(lab, SeatedHandSide.Left, "ElenaHand_L");
            BindSide(lab, SeatedHandSide.Right, "ElenaHand_R");

            // readable display (world-space TextMesh)
            var display = root.transform.Find(
                AnatomicalWristRomLab.DisplayRootName);
            if (display == null)
            {
                display = new GameObject(
                    AnatomicalWristRomLab.DisplayRootName).transform;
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

        static void DontDestroyOnLoadDoNothing(GameObject root) { }

        static void BindSide(AnatomicalWristRomLab lab, SeatedHandSide side,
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
                        t.name, AnatomicalWristRomLab.WristBoneSegment))
                {
                    lab.BindBones(side, t, t.parent);
                    return;
                }
            }
        }

        /// <summary>Builds the accepted H06-122 content into a fresh scene,
        /// adds the ROM observer and SAVES the scene asset.</summary>
        public static void BuildAndSaveScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AnatomicalWristLabBuilder.BuildInPlace();
            BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            // build-settings registration: the ROM scene itself plus the
            // accepted PhysicalGraspLab the demo additively loads in Start()
            var bs = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!bs.Exists(x => x.path == ScenePath))
                bs.Add(new UnityEditor.EditorBuildSettingsScene(
                    ScenePath, true));
            const string graspLab =
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
            if (!bs.Exists(x => x.path == graspLab))
                bs.Add(new UnityEditor.EditorBuildSettingsScene(graspLab, true));
            UnityEditor.EditorBuildSettings.scenes = bs.ToArray();
        }

        [MenuItem("Neuralife/VirtualHand/Build Anatomical Wrist ROM Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
