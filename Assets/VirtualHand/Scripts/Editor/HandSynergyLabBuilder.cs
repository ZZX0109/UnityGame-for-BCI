// GLM-H15-103: builds the SAVED HandSynergyLab scene — an Elena hand on
// its Host/Router (the sole rig authority), the lab controller, and a
// visible intent readout. BuildInPlace assembles the hierarchy (the same
// runtime path the PlayMode tests exercise); the EDITOR-only Save/Menu
// helpers persist it as the scene asset + build-settings registration.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Experiments.Synergy
{
    /// <summary>Editor-assembly builder: in-place hierarchy + the saved
    /// scene asset path.</summary>
    public static class HandSynergyLabBuilder
    {
        public const string BasisResourcePath =
            "Assets/VirtualHand/Resources/Control/H15SyntheticBasis.json";

        /// <summary>
        /// Builds (or idempotently completes) the lab hierarchy in the
        /// active scene. Returns the lab root.
        /// </summary>
        public static GameObject BuildInPlace()
        {
            var root = GameObject.Find(HandSynergyLabController.RootName);
            if (root == null)
            {
                root = new GameObject(HandSynergyLabController.RootName);
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    var scene = UnityEditor.SceneManagement.
                        EditorSceneManager.GetActiveScene();
                    UnityEngine.SceneManagement.SceneManager
                        .MoveGameObjectToScene(root, scene);
                }
#endif
            }

            var host = root.GetComponent<VirtualHandHost>()
                       ?? root.AddComponent<VirtualHandHost>();
            // the router reference is created by the host's Awake in play
            // mode; in edit mode ensure the component exists so the saved
            // scene wires the pair explicitly
            EnsureRouterWired(host, root);

            var controller = root.GetComponent<HandSynergyLabController>()
                             ?? root.AddComponent<HandSynergyLabController>();
            controller.host = host;
            if (controller.frozenBasis == null)
                controller.frozenBasis =
                    Resources.Load<TextAsset>(
                        "Control/H15SyntheticBasis");

            // the REAL Elena hand: the routed 20-channel output must move
            // actual bones, so the lab instantiates the RIGHT hand prefab
            // (the acceptance tests look for it by name).
            if (root.transform.Find("Hand_R") == null)
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                    GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
                if (prefab != null)
                {
                    var hand = (GameObject)UnityEditor.PrefabUtility
                        .InstantiatePrefab(prefab,
                            root.transform.gameObject.scene);
                    hand.name = "Hand_R";
                    hand.transform.SetParent(root.transform, false);
                    hand.transform.localPosition = new Vector3(0f, 0f, 0f);
                }
            }

            // the visible intent readout (world-space TextMesh: captured
            // by RenderTexture cameras, unlike ScreenSpaceOverlay)
            var display = root.transform.Find(HandSynergyLabController.IntentDisplayName);
            if (display == null)
            {
                display = new GameObject(HandSynergyLabController.IntentDisplayName).transform;
                display.SetParent(root.transform, false);
                // r3 (review hour09): the display must NOT overlap the
                // hand — it sits above and to the left of the rig root so
                // the capture camera frames text and hand separately
                // (the r2 screenshot put the text across the palm).
                display.localPosition = new Vector3(-0.12f, 0.30f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = Color.white;
                // r2 (review hour08): the TextMesh readable face is its
                // local -Z; the capture camera sits at +Z, so the display
                // is yawed 180 (the SAME mirrored-text rejection H12-022
                // received). Persisted into the saved scene.
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font.material;
            }
            else
            {
                // r3 self-heal: a committed r2 scene keeps the old
                // on-the-hand pose — heal it idempotently.
                display.localPosition = new Vector3(-0.12f, 0.30f, 0f);
            }

            return root;
        }

        static void EnsureRouterWired(VirtualHandHost host, GameObject root)
        {
            // inputRouter is a PUBLIC serialized field: a direct assignment
            // here is what the saved scene persists, and the controller
            // additionally self-heals at run time.
            if (host.inputRouter != null) return;
            var router = root.GetComponent<HandInputRouter>()
                         ?? root.AddComponent<HandInputRouter>();
            host.inputRouter = router;
        }

        /// <summary>
        /// Builds in place then SAVES the lab scene asset at
        /// LabScenePath, registering it in the build settings (the
        /// PlayMode LoadScene path needs the registration).
        /// </summary>
        public static void BuildAndSaveScene()
        {
            BuildInPlace();
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, HandSynergyLabController.LabScenePath);
            EnsureInSceneBuildSettings();
        }

        /// <summary>Idempotent build-settings registration
        /// (delegates to the runtime controller's shared logic).</summary>
        public static void EnsureInSceneBuildSettings() =>
            HandSynergyLabController.EnsureInSceneBuildSettings();

        [MenuItem("Neuralife/VirtualHand/Build Hand Synergy Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
