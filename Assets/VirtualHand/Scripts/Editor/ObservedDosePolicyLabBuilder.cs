// GLM-H17-136: builds the SAVED ObservedDosePolicyLab scene — a dose
// session (accepted RehabExerciseProfile + RehabSessionRecorder) wired to
// the source-aware policy observer, with a readable display and a capture
// camera. Editor-only persistence; BuildInPlace is idempotent for tests.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Rehabilitation;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class ObservedDosePolicyLabBuilder
    {
        public const string ScenePath = ObservedDosePolicyLab.ScenePath;
        public const string CameraName = ObservedDosePolicyLab.CaptureCameraName;

        /// <summary>Builds (or idempotently completes) the dose-policy
        /// hierarchy in the active scene. Returns the lab component.</summary>
        public static ObservedDosePolicyLab BuildInPlace()
        {
            var root = GameObject.Find(ObservedDosePolicyLab.RootName);
            if (root == null)
                root = new GameObject(ObservedDosePolicyLab.RootName);

            var lab = root.GetComponent<ObservedDosePolicyLab>()
                      ?? root.AddComponent<ObservedDosePolicyLab>();
            // r3: wire the approved authorized ingress (Host+Router on the
            // same root) so ReportObservedRep consumes the router's own
            // snapshot Source/Epoch instead of a caller string
            lab.authorizedRouter = root.GetComponent<HandInputRouter>()
                                   ?? root.AddComponent<HandInputRouter>();
            var host = root.GetComponent<VirtualHandHost>()
                       ?? root.AddComponent<VirtualHandHost>();
            host.inputRouter = lab.authorizedRouter;

            // r2 (review hour0950): the ACTUAL Elena hands + the accepted
            // HandJointLab — the rep outcome is derived from the real
            // bone readback through the authorized ReadDrivenJoint seam
            var jointLab = root.GetComponent<HandJointLab>()
                           ?? root.AddComponent<HandJointLab>();
            lab.jointLab = jointLab;

            // readable display (world-space TextMesh)
            var display = root.transform.Find(
                ObservedDosePolicyLab.DisplayRootName);
            if (display == null)
            {
                display = new GameObject(
                    ObservedDosePolicyLab.DisplayRootName).transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(0f, 0.25f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperCenter;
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
                cameraGo.position = new Vector3(0f, 0.2f, 1.1f);
                cameraGo.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.1f, 0f) - cameraGo.position);
                var camera = cameraGo.gameObject.AddComponent<Camera>();
                camera.fieldOfView = 42f;
                camera.nearClipPlane = 0.02f;
                camera.farClipPlane = 20f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor =
                    new Color(0.035f, 0.045f, 0.07f, 1f);
            }

            // a light so the reference geometry is actually lit in
            // batchmode (no environment lighting in an empty scene)
            if (root.transform.Find("DoseLight") == null)
            {
                var lightGo = new GameObject("DoseLight");
                lightGo.transform.SetParent(root.transform, false);
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                lightGo.AddComponent<Light>();
                var light = lightGo.GetComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.1f;
            }

            // r2: BOTH real Elena hands so the saved scene shows the
            // actual bones the policy observes (the review demanded a
            // real hand instead of cubes)
            var leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
            var rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            if (leftPrefab != null && rightPrefab != null &&
                root.transform.Find("ElenaHand_L") == null)
            {
                var l = (GameObject)PrefabUtility.InstantiatePrefab(leftPrefab);
                l.name = "ElenaHand_L";
                l.transform.SetPositionAndRotation(
                    new Vector3(-0.25f, 0.06f, 0.05f), Quaternion.identity);
                var r = (GameObject)PrefabUtility.InstantiatePrefab(rightPrefab);
                r.name = "ElenaHand_R";
                r.transform.SetPositionAndRotation(
                    new Vector3(0.25f, 0.06f, 0.05f), Quaternion.identity);
                jointLab.leftDriver =
                    l.GetComponentInChildren<HandRigDriver>();
                jointLab.rightDriver =
                    r.GetComponentInChildren<HandRigDriver>();
            }

            // scene reference geometry: three colored cubes flanking the
            // display, so a capture shows real rendered content (the lab
            // is pure software state — without geometry the frame is a
            // single background color)
            if (root.transform.Find("DoseStands") == null)
            {
                var stands = new GameObject("DoseStands").transform;
                stands.SetParent(root.transform, false);
                stands.localPosition = new Vector3(0f, 0.1f, 0f);
                var colors = new[]
                {
                    new Color(0.85f, 0.32f, 0.28f),
                    new Color(0.30f, 0.62f, 0.85f),
                    new Color(0.36f, 0.75f, 0.40f),
                };
                for (int i = 0; i < 3; i++)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = "Stand" + i;
                    cube.transform.SetParent(stands, false);
                    cube.transform.localPosition =
                        new Vector3(-0.35f + 0.35f * i, 0f, 0.1f);
                    cube.transform.localScale = new Vector3(0.16f, 0.16f, 0.16f);
                    var mr = cube.GetComponent<MeshRenderer>();
                    // unlit: the color survives with or without lights
                    var unlit = Shader.Find("Unlit/Color")
                                ?? Shader.Find("Universal Render Pipeline/Unlit");
                    var mat = new Material(unlit);
                    mat.color = colors[i];
                    mr.sharedMaterial = mat;
                }
            }
            return lab;
        }

        /// <summary>Builds a fresh scene with the dose lab and SAVES it.
        /// NO global mutation: the scene is NOT registered in the build
        /// settings — consumers load it by path (the task-owned
        /// LoadSceneInPlayMode fixture), the review-approved pattern.</summary>
        public static void BuildAndSaveScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Observed Dose Policy Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
