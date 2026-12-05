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
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            }

            var root = GameObject.Find(RootName);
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
            var rightLab = new FingertipTargetLab(rightProvider, "R");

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
            var leftLab = new FingertipTargetLab(leftProvider, "L");

            bridge.Bind(leftLab, rightLab);

            // r6: persist the wiring anchors so a scene reopen rebuilds the
            // labs/providers from the serialized names/paths in Awake.
            bridge.LeftHandRootName = "Hand_L";
            bridge.RightHandRootName = "Hand_R";
            bridge.LeftProfilePath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_L.asset";
            bridge.RightProfilePath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";

            // draggable target handles (one per digit, both hands);
            // previous handles are removed first so a rebuild is idempotent
            for (int i = root.transform.childCount - 1; i >= 0; i--)
            {
                var child = root.transform.GetChild(i);
                if (child.name.StartsWith("Target_"))
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
            CreateHandles(root.transform, rightLab, rightProvider, "R");
            CreateHandles(root.transform, leftLab, leftProvider, "L");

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
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);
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
                var handle = new GameObject($"Target_{side}_{digits[d]}");
                handle.transform.SetParent(root, false);
                handle.transform.position = provider.TipBindPosition(d);
                var component = handle.AddComponent<FingertipTargetHandle>();
                component.Side = side;
                component.Digit = d;
            }
        }
    }
}
#endif
