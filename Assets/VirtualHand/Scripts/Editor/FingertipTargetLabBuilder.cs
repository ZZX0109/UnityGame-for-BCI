// Task-owned H05-104: builds the interactive fingertip-target lab scene.
// Two Elena hands (L and R), each with its own provider/lab bound into one
// FingertipTargetLabBridge served to the production Router; draggable
// target handles; a status canvas wired to the lab residuals. The scene
// build is deterministic and idempotent — running it twice rebuilds the
// same hierarchy.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.EditorTools
{
    public static class FingertipTargetLabBuilder
    {
        public const string ScenePath = "Assets/VirtualHand/Scenes/FingertipTargetLab.unity";
        public const string RootName = "FingertipTargetLabRoot";

        [MenuItem("Neuralife/VirtualHand/Build Fingertip Target Lab Scene")]
        public static void BuildFromMenu() => Build();

        public static GameObject Build(bool leftGripped = false, bool rightGripped = false)
        {
            Scene scene;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                // first build: create the scene asset. Reuse an untitled
                // unsaved active scene (batch EditMode runs hand one out)
                // by saving it to the lab path; otherwise open a fresh
                // ADDITIVE scene — a Single new scene would close the
                // caller's active scene.
                scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (string.IsNullOrEmpty(scene.path))
                    EditorSceneManager.SaveScene(scene, ScenePath);
                else
                {
                    scene = EditorSceneManager.NewScene(
                        NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    EditorSceneManager.SaveScene(scene, ScenePath);
                }
            }
            else
            {
                scene = SceneManager.GetSceneByPath(ScenePath);
                if (!scene.IsValid() || !scene.isLoaded)
                    scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            }

            var root = FindRoot(scene, RootName);
            if (root == null)
            {
                root = new GameObject(RootName);
                SceneManager.MoveGameObjectToScene(root, scene);
            }

            // the merged baseline carries both prefabs at known paths
            var rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            var leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
            if (rightPrefab == null || leftPrefab == null)
                throw new InvalidOperationException(
                    "the merged baseline must carry both Elena prefabs");

            var bridge = root.GetComponent<FingertipTargetLabBridge>()
                         ?? root.AddComponent<FingertipTargetLabBridge>();

            var rightRig = InstantiateHand(rightPrefab, "Hand_R", root.transform,
                new Vector3(-0.25f, 1.0f, 0.35f));
            var leftRig = InstantiateHand(leftPrefab, "Hand_L", root.transform,
                new Vector3(0.25f, 1.0f, 0.35f));

            // right lab
            var rightProfile = LoadProfile("Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset");
            var rightProvider = FingertipIkPoseProvider.BuildFromProfile(
                rightProfile, rightRig.transform, "R", null);
            var rightLab = new FingertipTargetLab(rightProvider, "R",
                rightRig.transform);

            // left lab from the REAL left prefab transforms when the left
            // profile asset exists; otherwise a right-geometry provider
            // bound to the left rig instance (still the real left prefab)
            var leftProfile = AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(
                "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_L.asset");
            FingertipIkPoseProvider leftProvider = leftProfile != null
                ? FingertipIkPoseProvider.BuildFromProfile(
                    leftProfile, leftRig.transform, "L", null)
                : FingertipIkPoseProvider.BuildFromProfile(
                    rightProfile, leftRig.transform, "L", null);
            var leftLab = new FingertipTargetLab(leftProvider, "L",
                leftRig.transform);

            bridge.Bind(leftLab, rightLab);

            // r6: persist the wiring anchors so a scene reopen rebuilds the
            // labs/providers from the serialized names/paths in Awake.
            bridge.LeftHandRootName = "Hand_L";
            bridge.RightHandRootName = "Hand_R";
            bridge.LeftProfilePath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_L.asset";
            bridge.RightProfilePath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";

            // draggable target handles (one per digit, both hands);
            // Update the existing objects in place. Replacing the prefab
            // instances and all ten handles on every build changed every
            // scene file ID and made review diffs noisy.
            CreateHandles(root.transform, rightLab, rightProvider, "R");
            CreateHandles(root.transform, leftLab, leftProvider, "L");
            RemoveOrphanHandles(scene, root.transform);

            ConfigureLabCamera(scene);

            // r6: per-frame runner + status canvas (recreated when missing
            // after a reopen; the runner self-heals in Awake/OnEnable too).
            var runner = root.GetComponent<FingertipTargetLabRunner>()
                         ?? root.AddComponent<FingertipTargetLabRunner>();
            runner.Bridge = bridge;

            // r7: the PRODUCTION router lives on the root, binds both hand
            // drivers (left prefab is mirrored, right is not) and polls the
            // bridge as a registered provider. The runner drives it every
            // frame — no second control writer is created anywhere.
            var router = root.GetComponent<HandInputRouter>()
                         ?? root.AddComponent<HandInputRouter>();
            var registered = new System.Collections.Generic.List<IHandPoseProvider>();
            if (router.providers != null) registered.AddRange(router.providers);
            if (!registered.Contains(bridge)) registered.Add(bridge);
            router.providers = registered.ToArray();
            runner.Router = router;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return root;
        }

        static GameObject InstantiateHand(GameObject prefab, string name,
            Transform parent, Vector3 localPosition)
        {
            var existing = parent.Find(name);
            if (existing != null)
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(
                    existing.gameObject);
                if (source == prefab)
                {
                    existing.localPosition = localPosition;
                    existing.localRotation = Quaternion.identity;
                    existing.localScale = Vector3.one;
                    return existing.gameObject;
                }
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            }
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = localPosition;
            return instance;
        }

        static ElenaNativeRigProfile LoadProfile(string path)
        {
            var profile = AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(path)
                ?? throw new InvalidOperationException($"missing profile asset {path}");
            return profile;
        }

        static void CreateHandles(Transform root, FingertipTargetLab lab,
            FingertipIkPoseProvider provider, string side)
        {
            string[] digits = { "Thumb", "Index", "Middle", "Ring", "Little" };
            for (int d = 0; d < 5; d++)
            {
                string name = $"Target_{side}_{digits[d]}";
                var handle = root.Find(name)?.gameObject;
                if (handle == null)
                {
                    handle = new GameObject(name);
                    handle.transform.SetParent(root, false);
                }
                // r12: TipBindPosition lives in the SOLVER's rig-root frame
                // (frozen at construction) — place the world handle through
                // the solver frame boundary, at the actual bind-pose tip.
                handle.transform.position =
                    provider.SolverFrame.TransformPoint(
                        provider.TipBindPosition(d));
                var body = handle.transform.Find("body")?.gameObject;
                if (body == null)
                {
                    body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    body.name = "body";
                    body.transform.SetParent(handle.transform, false);
                }
                // CreatePrimitive adds a child SphereCollider by default.
                // Unity routes OnMouseDrag to the object whose Collider was
                // hit, so that child collider intercepted pointer hits while
                // the drag handler lived on the parent. Keep only the parent
                // collider, which is also the collider positioned beside the
                // true solver target for visibility and finger separation.
                var bodyCollider = body.GetComponent<SphereCollider>();
                if (bodyCollider != null)
                    UnityEngine.Object.DestroyImmediate(bodyCollider);
                if (handle.GetComponent<SphereCollider>() == null)
                    handle.AddComponent<SphereCollider>();
                var component = handle.GetComponent<FingertipTargetHandle>()
                    ?? handle.AddComponent<FingertipTargetHandle>();
                component.Side = side;
                component.Digit = d;
                component.ConfigureMarker();
            }
        }

        static GameObject FindRoot(Scene scene, string name)
        {
            foreach (var candidate in scene.GetRootGameObjects())
                if (candidate.name == name) return candidate;
            return null;
        }

        static void RemoveOrphanHandles(Scene scene, Transform root)
        {
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go == root.gameObject) continue;
                var descendants = go.GetComponentsInChildren<Transform>(true);
                foreach (var child in descendants)
                    if (child != root && child.name.StartsWith("Target_"))
                        UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
        }

        static void ConfigureLabCamera(Scene scene)
        {
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go.name != "Main Camera") continue;
                go.transform.position = new Vector3(0f, 1.15f, -1.7f);
                var camera = go.GetComponent<Camera>();
                if (camera != null) camera.fieldOfView = 45f;
                return;
            }
        }
    }
}
#endif
