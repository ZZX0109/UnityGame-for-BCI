// Task-owned H05-104: builds the interactive fingertip-target lab scene.
// Two Elena hands (L and R), each with its own IK lab bound into one
// FingertipTargetLabBridge. The runner submits through the existing Host's
// authorized frame path; draggable target handles and a residual canvas
// expose the results. The scene build is deterministic and idempotent.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.Diagnostics;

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
            AddBareForearm(rightRig, "R");
            AddBareForearm(leftRig, "L");

            // right lab
            var rightProfile = LoadProfile("Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset");
            var rightDriver = rightRig.GetComponentInChildren<HandRigDriver>(true);
            var rightProvider = FingertipIkPoseProvider.BuildFromProfile(
                rightProfile, rightRig.transform, "R", null,
                maxSpreadDeg: rightDriver != null
                    ? Mathf.Abs(rightDriver.maxSpreadDeg) : 10f,
                thumbOppositionStrength: rightDriver != null
                    ? rightDriver.nativeOppositionStrength : 1f,
                useLiveIndexEndpointReadback: rightDriver != null,
                calibrateLiveFingertipEndpoints: rightDriver != null);
            var rightLab = new FingertipTargetLab(rightProvider, "R",
                rightRig.transform,
                () => rightDriver != null ? rightDriver.LastControls : null);

            // left lab from the REAL left prefab transforms when the left
            // profile asset exists; otherwise a right-geometry provider
            // bound to the left rig instance (still the real left prefab)
            var leftProfile = AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(
                "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_L.asset");
            var leftDriver = leftRig.GetComponentInChildren<HandRigDriver>(true);
            FingertipIkPoseProvider leftProvider = leftProfile != null
                ? FingertipIkPoseProvider.BuildFromProfile(
                    leftProfile, leftRig.transform, "L", null,
                    maxSpreadDeg: leftDriver != null
                        ? Mathf.Abs(leftDriver.maxSpreadDeg) : 10f,
                    thumbOppositionStrength: leftDriver != null
                        ? leftDriver.nativeOppositionStrength : 1f,
                    useLiveIndexEndpointReadback: leftDriver != null,
                    calibrateLiveFingertipEndpoints: leftDriver != null)
                : FingertipIkPoseProvider.BuildFromProfile(
                    rightProfile, leftRig.transform, "L", null,
                    maxSpreadDeg: leftDriver != null
                        ? Mathf.Abs(leftDriver.maxSpreadDeg) : 10f,
                    thumbOppositionStrength: leftDriver != null
                        ? leftDriver.nativeOppositionStrength : 1f,
                    useLiveIndexEndpointReadback: leftDriver != null,
                    calibrateLiveFingertipEndpoints: leftDriver != null);
            var leftLab = new FingertipTargetLab(leftProvider, "L",
                leftRig.transform,
                () => leftDriver != null ? leftDriver.LastControls : null);

            bridge.Bind(leftLab, rightLab);

            // r6: persist the wiring anchors so a scene reopen rebuilds the
            // labs/providers from the serialized names/paths in Awake.
            bridge.LeftHandRootName = "Hand_L";
            bridge.RightHandRootName = "Hand_R";
            bridge.LeftProfilePath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_L.asset";
            bridge.RightProfilePath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";

            // draggable target handles (one per digit, both hands);
            // r12: sweep the WHOLE loaded scene by name — the r7 save
            // order left 4 orphaned handles outside the lab root with
            // broken (null) script components, which a root-only child
            // sweep never removed and which then masked 4 of the 10
            // handles from the runtime scene query.
            foreach (var go in UnityEngine.Object.FindObjectsOfType<GameObject>(true))
                if (go != null && go.name.StartsWith("Target_"))
                    UnityEngine.Object.DestroyImmediate(go);
            CreateHandles(root.transform, rightLab, rightProvider, "R");
            CreateHandles(root.transform, leftLab, leftProvider, "L");

            // r6: per-frame runner + status canvas (recreated when missing
            // after a reopen; the runner self-heals in Awake/OnEnable too).
            var runner = root.GetComponent<FingertipTargetLabRunner>()
                         ?? root.AddComponent<FingertipTargetLabRunner>();
            runner.Bridge = bridge;

            // Reuse the existing A6 recorder as a passive observer. This
            // instance binds the same runtime chain but never requests an
            // input grant, submits a frame, or replays controls.
            var motionTrace = root.GetComponent<AnatomicalHandResponseLab>()
                              ?? root.AddComponent<AnatomicalHandResponseLab>();
            motionTrace.readOnlyObserver = true;

            // The PRODUCTION router lives on the root and binds both hand
            // drivers (left prefab is mirrored, right is not). IK proposals
            // enter through the single Host's authorized MANUAL frame seam;
            // the bridge is not installed as a direct Router provider.
            var router = root.GetComponent<HandInputRouter>()
                         ?? root.AddComponent<HandInputRouter>();

            // Keep the lab on the same single Host -> Router -> two-driver chain.
            var host = root.GetComponent<VirtualHandHost>()
                         ?? root.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            RemoveLegacyBridgeProvider(router);
            runner.Router = router;
            runner.Host = host;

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

        static void AddBareForearm(GameObject handRoot, string side)
        {
            Mesh generated = FirstPersonBareForearmVisual.CreateMesh(
                handRoot.transform, out Material skinMaterial);
            if (!generated || !skinMaterial)
            {
                if (generated) UnityEngine.Object.DestroyImmediate(generated);
                throw new InvalidOperationException(
                    "Could not build a bare Elena forearm for " + side + ".");
            }

            const string generatedDirectory =
                "Assets/VirtualHand/Models/ElenaFF/Generated";
            string meshPath = generatedDirectory +
                "/FingertipLabBareForearm_" + side + ".asset";
            Directory.CreateDirectory(generatedDirectory);
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            Mesh persistentMesh;
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, meshPath);
                EditorUtility.SetDirty(generated);
                persistentMesh = generated;
            }
            else
            {
                EditorUtility.CopySerialized(generated, existing);
                existing.name = generated.name;
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(generated);
                persistentMesh = existing;
            }

            if (!FirstPersonBareForearmVisual.CreateVisualObject(
                    handRoot.transform, persistentMesh, skinMaterial))
                throw new InvalidOperationException(
                    "Could not attach a bare Elena forearm for " + side + ".");

            // Hide any legacy woven cuff in the authored lab scene as well as
            // in the runtime fallback path.
            FirstPersonBareForearmVisual.EnsureRuntimeVisual(handRoot.transform);
        }

        static ElenaNativeRigProfile LoadProfile(string path)
        {
            var profile = AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(path)
                ?? throw new InvalidOperationException($"missing profile asset {path}");
            return profile;
        }

        static void RemoveLegacyBridgeProvider(HandInputRouter router)
        {
            if (router == null || router.providers == null) return;
            var kept = new List<IHandPoseProvider>(router.providers.Length);
            bool removed = false;
            foreach (var provider in router.providers)
            {
                if (provider != null && string.Equals(provider.ProviderName,
                        "FingertipTargetLab", StringComparison.Ordinal))
                {
                    removed = true;
                    continue;
                }
                kept.Add(provider);
            }
            if (removed)
                router.providers = kept.ToArray();
        }

        static void CreateHandles(Transform root, FingertipTargetLab lab,
            FingertipIkPoseProvider provider, string side)
        {
            string[] digits = { "Thumb", "Index", "Middle", "Ring", "Little" };
            for (int d = 0; d < 5; d++)
            {
                var handle = new GameObject($"Target_{side}_{digits[d]}");
                handle.transform.SetParent(root, false);
                // r12: TipBindPosition lives in the SOLVER's rig-root frame
                // (frozen at construction) — place the world handle through
                // the solver frame boundary, at the actual bind-pose tip.
                handle.transform.position =
                    provider.SolverFrame.TransformPoint(
                        provider.TipBindPosition(d));
                // r12: the handle is a VISIBLE, draggable scene object — a
                // small sphere body (captured by GameView renders) plus the
                // collider OnMouseDrag needs to fire at all.
                var body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                body.name = "body";
                body.transform.SetParent(handle.transform, false);
                body.transform.localScale = Vector3.one * 0.012f;
                handle.AddComponent<SphereCollider>().radius = 0.012f;
                var component = handle.AddComponent<FingertipTargetHandle>();
                component.Side = side;
                component.Digit = d;
            }
        }
    }
}
#endif
