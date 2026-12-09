#if UNITY_EDITOR
using System;
using Neuralife.VirtualHand;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Small editor-only fixture assembler for testing the sleeve in an isolated host.
    /// It instantiates the saved hand prefab and uses the test's material.
    /// </summary>
    public static class ContinuousArmSleeveStreetHostAssembler
    {
        public sealed class Host
        {
            public GameObject root;
            public GameObject leftHandVisual;
            public GameObject rightHandVisual;
            public SeatedArmPreview preview;
            public ContinuousArmSleeve sleeve;
            public Transform leftShoulder;
            public Transform leftElbow;
            public Transform leftWrist;
            public Transform rightShoulder;
            public Transform rightElbow;
            public Transform rightWrist;
        }

        public static GameObject FindActualHandPrefab()
            => AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab");

        public static Host CreateIsolatedStreetHost(GameObject handPrefab, Material weaveMaterial,
            Transform streetHostRoot = null)
        {
            if (!handPrefab) throw new ArgumentNullException("handPrefab");
            if (!weaveMaterial) throw new ArgumentNullException(nameof(weaveMaterial));

            Host host = new Host();
            host.root = new GameObject("Continuous Arm Sleeve Street Host");
            if (streetHostRoot) host.root.transform.SetParent(streetHostRoot, false);

            Transform body = CreateNode(host.root.transform, "Body Origin");
            Transform leftRoot = CreateNode(host.root.transform, "Left Sleeve Outputs");
            Transform rightRoot = CreateNode(host.root.transform, "Right Sleeve Outputs");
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

            host.sleeve = host.root.AddComponent<ContinuousArmSleeve>();
            host.sleeve.preview = host.preview;
            host.sleeve.mountRoot = host.root.transform;
            host.sleeve.weaveMaterial = weaveMaterial;
            host.sleeve.Refresh();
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

    }
}
#endif
