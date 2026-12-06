// GLM-H08-115: builds and saves the ConstrainedObjectLab scene — a
// HINGED door (HingeJoint, distinct object id) and a constrained DRAWER
// (ConfigurableJoint limited to the declared local axis), each driven by
// the ACCEPTED NonGraspMotionProcessor through the thin task-owned
// adapter. The lab inherits the H08-113 pattern: the scene carries its
// own Host/provider/router chain, the processors are rebuilt
// deterministically after load, and PlayMode exercises the exact saved
// asset. No second authority, no grasp ownership, no prescribed path.
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Scene = UnityEngine.SceneManagement.Scene;
using SceneManager = UnityEngine.SceneManagement.SceneManager;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    public static class ConstrainedObjectLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/ConstrainedObjectLab.unity";
        public const string RootName = "ConstrainedObjectLabRoot";
        public const int HingeObjectId = 301;
        public const int DrawerObjectId = 302;

        public static GameObject Build()
        {
            Scene scene =
                SceneManager.GetActiveScene();
            if (!Application.isPlaying)
            {
                scene = EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene,
                    NewSceneMode.Single);
            }

            var root = new GameObject(RootName);

            // ---- the HINGED object: a door slab on a HingeJoint (0..75 deg)
            var doorGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            doorGo.name = "HingeDoor";
            doorGo.transform.SetParent(root.transform, false);
            doorGo.transform.position = new Vector3(-0.5f, 0.5f, 0f);
            doorGo.transform.localScale = new Vector3(0.4f, 0.6f, 0.05f);
            var doorBody = doorGo.AddComponent<Rigidbody>();
            doorBody.useGravity = false;
            doorBody.mass = 2f;
            // the hinge anchor is 20 cm from the door centre (the frame edge)
            var hinge = doorGo.AddComponent<HingeJoint>();
            hinge.connectedBody = null; // anchored to the world
            hinge.axis = Vector3.up;
            hinge.anchor = new Vector3(0.2f, 0f, 0f);
            hinge.useLimits = true;
            hinge.limits = new JointLimits { min = 0f, max = 75f };

            var hingeProfile =
                new NonGraspMotionTargetProfile(HingeObjectId) { MaxForceN = 12f };
            var hingeProcessor = new NonGraspMotionProcessor(hingeProfile);

            // ---- the DRAWER: a box on a ConfigurableJoint limited to +X
            var drawerGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            drawerGo.name = "Drawer";
            drawerGo.transform.SetParent(root.transform, false);
            drawerGo.transform.position = new Vector3(0.5f, 0.5f, 0f);
            drawerGo.transform.localScale = new Vector3(0.3f, 0.15f, 0.2f);
            var drawerBody = drawerGo.AddComponent<Rigidbody>();
            drawerBody.useGravity = false;
            drawerBody.mass = 1.5f;
            var drawer = drawerGo.AddComponent<ConfigurableJoint>();
            drawer.axis = Vector3.right; // slide along the local X axis
            drawer.xMotion = ConfigurableJointMotion.Limited;
            drawer.linearLimit = new SoftJointLimit { limit = 0.25f };
            drawer.yMotion = ConfigurableJointMotion.Locked;
            drawer.zMotion = ConfigurableJointMotion.Locked;
            drawer.angularXMotion = ConfigurableJointMotion.Locked;
            drawer.angularYMotion = ConfigurableJointMotion.Locked;
            drawer.angularZMotion = ConfigurableJointMotion.Locked;

            var drawerProfile =
                new NonGraspMotionTargetProfile(DrawerObjectId)
                {
                    MaxPullForceN = 15f,
                    LocalPullAxis = Vector3.right,
                    PullAxisTolerance = 0.5f,
                };
            var drawerProcessor = new NonGraspMotionProcessor(drawerProfile);

            // ---- the adapter wiring
            var adapter = root.AddComponent<ConstrainedObjectLabAdapter>();
            adapter.hingeProcessor = hingeProcessor;
            adapter.drawerProcessor = drawerProcessor;
            adapter.hingeBody = doorBody;
            adapter.drawerBody = drawerBody;
            adapter.hingeTransform = doorGo.transform;
            adapter.drawerTransform = drawerGo.transform;

            // r2 (review hour17): the scene carries its OWN contact
            // authority chain (Host + router + provider + Elena rigs,
        // all production seams) so the saved scene is operable from
            // authorized contact alone - no test injection.
            var hostGo = new GameObject("Host");
            hostGo.transform.SetParent(root.transform, false);
            var host = hostGo.AddComponent<VirtualHandHost>();
            var router = root.GetComponent<HandInputRouter>()
                         ?? root.AddComponent<HandInputRouter>();
            host.inputRouter = router;
            var providerGo = root.transform.Find("TrackedProvider")?.gameObject;
            if (providerGo == null)
            {
                providerGo = new GameObject("TrackedProvider");
                providerGo.transform.SetParent(root.transform, false);
            }
            var provider = providerGo.GetComponent<XRHandsPoseProvider>()
                           ?? providerGo.AddComponent<XRHandsPoseProvider>();
            HandRigDriver rigLeft = null, rigRight = null;
            foreach (var driver in root.GetComponentsInChildren<HandRigDriver>(true))
            {
                if (driver.IsMirrored) rigLeft = driver;
                else rigRight = driver;
            }
            if (rigLeft == null || rigRight == null)
            {
                foreach (var prefabName in new[] { "ElenaHand_L", "ElenaHand_R" })
                {
                    var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/VirtualHand/Prefabs/ElenaFF/" + prefabName + ".prefab");
                    if (prefab == null) continue;
                    var rig = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(
                        prefab, root.transform.gameObject.scene);
                    rig.name = prefabName;
                    rig.transform.SetParent(root.transform, false);
                }
                foreach (var driver in root.GetComponentsInChildren<HandRigDriver>(true))
                {
                    if (driver.IsMirrored) rigLeft = driver;
                    else rigRight = driver;
                }
            }
            if (rigLeft != null && rigRight != null)
                router.ConfigureTrackedReplay(provider, rigLeft, rigRight);
            adapter.host = host;

            // ---- capture camera + light (scene legibility)
            var camGo = new GameObject("MainCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 1.4f, 1.6f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.5f, 0f) - camGo.transform.position);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";
            var lightGo = new GameObject("KeyLight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;

            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
                var enabled = new System.Collections.Generic.List<
                    EditorBuildSettingsScene>(EditorBuildSettings.scenes);
                if (!enabled.Exists(s => s.path == ScenePath))
                {
                    enabled.Add(new EditorBuildSettingsScene(ScenePath, true));
                    EditorBuildSettings.scenes = enabled.ToArray();
                }
            }
            return root;
        }
    /// <summary>GLM-H08-115: the spec artifact scene.png — opens the
        /// SAVED lab scene and captures its camera view (editor batch).</summary>
        public static void CaptureScenePng()
        {
        var scene = EditorSceneManager.OpenScene(ScenePath,
            OpenSceneMode.Single);
        var root = GameObject.Find(RootName);
        if (root == null) { UnityEngine.Debug.LogError("no lab root"); return; }
        var cam = root.GetComponentInChildren<Camera>();
        var tex = RenderTexture.GetTemporary(800, 600, 24);
        cam.targetTexture = tex;
        cam.Render();
        RenderTexture.active = tex;
        var png = new Texture2D(800, 600, TextureFormat.RGB24, false);
        png.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
        png.Apply();
        RenderTexture.active = null;
        var bytes = png.EncodeToPNG();
        System.IO.File.WriteAllText(
            "Assets/VirtualHand/evidence/GLM-H08-115/scene.png", "x");
        System.IO.File.WriteAllBytes(
            "Assets/VirtualHand/evidence/GLM-H08-115/scene.png", bytes);
        UnityEngine.Debug.Log("[H08-115] scene.png written (" +
            bytes.Length + " bytes)");
        }
    }
}
