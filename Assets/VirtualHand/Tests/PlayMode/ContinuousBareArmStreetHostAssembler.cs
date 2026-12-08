#if UNITY_EDITOR
using System;
using Neuralife.VirtualHand;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Small editor-only fixture assembler for testing the bare-arm preview in an isolated host.
    /// It locates and instantiates the project's real FirstPersonWrist prefab without calling
    /// an editor asset builder or changing the imported hand assets.
    /// </summary>
    public static class ContinuousBareArmStreetHostAssembler
    {
        public sealed class Host
        {
            public GameObject root;
            public GameObject leftHandVisual;
            public GameObject rightHandVisual;
            public SeatedArmPreview preview;
            public ContinuousBareArmVisual arm;
            public Transform leftShoulder;
            public Transform leftElbow;
            public Transform leftWrist;
            public Transform rightShoulder;
            public Transform rightElbow;
            public Transform rightWrist;
        }

        public static GameObject FindActualHandPrefab()
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab");
            GameObject best = null;
            int bestScore = int.MinValue;
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                GameObject candidate = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!candidate || !candidate.GetComponentInChildren<FirstPersonWrist>(true))
                    continue;

                int score = 0;
                if (candidate.name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0) score += 10;
                if (candidate.GetComponent<FirstPersonWrist>()) score += 4;
                if (candidate.GetComponentInChildren<SkinnedMeshRenderer>(true)) score += 2;
                if (FindSkinMaterial(candidate)) score += 6;
                if (score > bestScore)
                {
                    best = candidate;
                    bestScore = score;
                }
            }
            return best;
        }

        public static Material FindSkinMaterial(GameObject handPrefab = null)
        {
            Material fromPrefab = FindPrefabSkinMaterial(handPrefab);
            if (fromPrefab) return fromPrefab;

            string[] guids = AssetDatabase.FindAssets("t:Material");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (IsSkinMaterial(material)) return material;
            }
            return null;
        }

        public static Host CreateIsolatedStreetHost(GameObject handPrefab, Material skinMaterial,
            Transform streetHostRoot = null)
        {
            if (!handPrefab) throw new ArgumentNullException("handPrefab");
            if (!skinMaterial) skinMaterial = FindSkinMaterial(handPrefab);
            if (!skinMaterial) throw new InvalidOperationException("The Elena skin material was not found.");

            Host host = new Host();
            host.root = new GameObject("Continuous Bare Arm Preview Host");
            if (streetHostRoot) host.root.transform.SetParent(streetHostRoot, false);

            Transform body = CreateNode(host.root.transform, "Body Origin");
            Transform leftRoot = CreateNode(host.root.transform, "Left Arm Outputs");
            Transform rightRoot = CreateNode(host.root.transform, "Right Arm Outputs");
            host.leftShoulder = CreateNode(leftRoot, "Shoulder");
            host.leftElbow = CreateNode(leftRoot, "Elbow");
            host.leftWrist = CreateNode(leftRoot, "Wrist");
            host.rightShoulder = CreateNode(rightRoot, "Shoulder");
            host.rightElbow = CreateNode(rightRoot, "Elbow");
            host.rightWrist = CreateNode(rightRoot, "Wrist");

            host.leftHandVisual = InstantiateHand(handPrefab, host.root.transform, "Actual Left Hand Prefab");
            host.rightHandVisual = InstantiateHand(handPrefab, host.root.transform, "Actual Right Hand Prefab");
            host.leftHandVisual.transform.localPosition = new Vector3(-0.55f, 0f, 0f);
            host.rightHandVisual.transform.localPosition = new Vector3(0.55f, 0f, 0f);
            DisablePrefabBehaviours(host.leftHandVisual);
            DisablePrefabBehaviours(host.rightHandVisual);

            host.preview = host.root.AddComponent<SeatedArmPreview>();
            host.preview.pair = null;
            host.preview.bodyOrigin = body;
            host.preview.leftOutputRoot = leftRoot.gameObject;
            host.preview.rightOutputRoot = rightRoot.gameObject;
            host.preview.leftShoulderPoint = host.leftShoulder;
            host.preview.leftElbowPoint = host.leftElbow;
            host.preview.leftWristPoint = host.leftWrist;
            host.preview.rightShoulderPoint = host.rightShoulder;
            host.preview.rightElbowPoint = host.rightElbow;
            host.preview.rightWristPoint = host.rightWrist;
            host.preview.enabled = false;
            leftRoot.gameObject.SetActive(true);
            rightRoot.gameObject.SetActive(true);

            host.arm = host.root.AddComponent<ContinuousBareArmVisual>();
            host.arm.preview = host.preview;
            host.arm.mountRoot = host.root.transform;
            host.arm.skinMaterial = skinMaterial;
            host.arm.Refresh();
            return host;
        }

        private static GameObject InstantiateHand(GameObject prefab, Transform parent, string instanceName)
        {
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (!instance) instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = instanceName;
            instance.transform.SetParent(parent, false);
            return instance;
        }

        private static void DisablePrefabBehaviours(GameObject instance)
        {
            Behaviour[] behaviours = instance.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
                if (behaviours[i]) behaviours[i].enabled = false;
        }

        private static Transform CreateNode(Transform parent, string nodeName)
        {
            GameObject node = new GameObject(nodeName);
            node.transform.SetParent(parent, false);
            return node.transform;
        }

        private static Material FindPrefabSkinMaterial(GameObject root)
        {
            if (!root) return null;
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i]) continue;
                Material[] materials = renderers[i].sharedMaterials;
                for (int j = 0; j < materials.Length; j++)
                    if (IsSkinMaterial(materials[j])) return materials[j];
            }
            return null;
        }

        private static bool IsSkinMaterial(Material material)
        {
            return material && material.name.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
#endif
