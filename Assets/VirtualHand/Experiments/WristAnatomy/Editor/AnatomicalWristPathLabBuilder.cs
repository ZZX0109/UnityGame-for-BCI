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

            BindSide(lab, SeatedHandSide.Left, "ElenaHand_L");
            BindSide(lab, SeatedHandSide.Right, "ElenaHand_R");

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
        /// scene, adds the path observer and SAVES the scene asset.</summary>
        public static void BuildAndSaveScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AnatomicalWristLabBuilder.BuildInPlace();
            BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            // build-settings registration IN THE BUILD PROCESS (the
            // EditorBuildSettings.scenes setter does not take effect for
            // SceneManager within the same process that calls it later)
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

        [MenuItem("Neuralife/VirtualHand/Build Anatomical Wrist Path Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
