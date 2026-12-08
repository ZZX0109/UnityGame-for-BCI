// Task-owned H05-104 r6: interactive fingertip-target lab scene wiring.
// The bridge persists its wiring (serialized hand-root names + profile
// paths); the runner rebuilds the non-serialized labs after scene reopen. A
// per-frame runner submits proposals through VirtualHandHost's authorized
// software-frame API; this bridge is deliberately not an IHandPoseProvider,
// so the IK lab cannot enter the router's legacy provider polling path.
// No bone Transform writes anywhere.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Runtime bridge: holds the two side labs and their latest IK
    /// proposals. The runner forwards those proposals as authorized Host
    /// frames with MANUAL provenance; this class cannot be polled as a
    /// direct Router provider.
    /// The serialized hand-root names and profile paths let the scene
    /// runner rebuild the non-serialized labs after a scene reopen.
    /// </summary>
    public class FingertipTargetLabBridge : MonoBehaviour
    {
        [Tooltip("Names of the child GameObjects carrying each hand rig (reopened-scene rebind anchors).")]
        [SerializeField] public string LeftHandRootName = "Hand_L";
        [SerializeField] public string RightHandRootName = "Hand_R";
        [Tooltip("Profile asset paths used to rebuild the providers after a scene reopen.")]
        [SerializeField] public string LeftProfilePath =
            "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_L.asset";
        [SerializeField] public string RightProfilePath =
            "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        [Tooltip("Status canvas text (optional; recreated when missing after a reopen).")]
        [SerializeField] public string StatusCanvasName = "LabStatusCanvas";

        FingertipTargetLab _left;
        FingertipTargetLab _right;

        public FingertipTargetLab Left => _left;
        public FingertipTargetLab Right => _right;

        public void Bind(FingertipTargetLab left, FingertipTargetLab right)
        {
            _left = left;
            _right = right;
        }

        void OnDestroy()
        {
            FirstPersonBareForearmVisual.DestroyRuntimeVisual(
                FindChildByName(transform, LeftHandRootName));
            FirstPersonBareForearmVisual.DestroyRuntimeVisual(
                FindChildByName(transform, RightHandRootName));
        }

        internal FingertipTargetLab GetLab(string side)
        {
            if (side == "L") return Left;
            if (side == "R") return Right;
            return null;
        }

        /// <summary>Rebuilds both labs/providers from the serialized anchors.
        /// Public for tests.</summary>
        public void RebuildLabs()
        {
            Transform leftRoot = FindChildByName(transform, LeftHandRootName);
            Transform rightRoot = FindChildByName(transform, RightHandRootName);
            if (leftRoot == null || rightRoot == null)
                throw new InvalidOperationException(
                    "hand root(s) missing: " + LeftHandRootName + " / " + RightHandRootName);

            // Older serialized lab scenes may not contain the editor-built
            // forearm mesh yet. Reuse the existing skin-mesh visual helper;
            // this adds no pose writer and never adds a sleeve/cuff.
            FirstPersonBareForearmVisual.EnsureRuntimeVisual(leftRoot);
            FirstPersonBareForearmVisual.EnsureRuntimeVisual(rightRoot);

            var rightProfile = LoadProfileFromPath(RightProfilePath)
                ?? throw new InvalidOperationException(
                    "missing profile asset " + RightProfilePath);
            HandRigDriver rightDriver = FindHandRigDriver(rightRoot);
            var rightProvider = FingertipIkPoseProvider.BuildFromProfile(
                rightProfile, rightRoot, "R", null,
                maxSpreadDeg: rightDriver != null
                    ? Mathf.Abs(rightDriver.maxSpreadDeg) : 10f,
                thumbOppositionStrength: rightDriver != null
                    ? rightDriver.nativeOppositionStrength : 1f,
                useLiveIndexEndpointReadback: rightDriver != null,
                calibrateLiveFingertipEndpoints: rightDriver != null);
            _right = new FingertipTargetLab(rightProvider, "R", rightRoot,
                () => ReadCurrentControls(rightDriver));

            // The left profile asset may not exist in this baseline; the
            // builder already solved that by binding the right geometry to
            // the left rig instance (the real left prefab). Same rule here.
            var leftProfile = LoadProfileFromPath(LeftProfilePath);
            HandRigDriver leftDriver = FindHandRigDriver(leftRoot);
            var leftProvider = leftProfile != null
                ? FingertipIkPoseProvider.BuildFromProfile(leftProfile, leftRoot, "L", null,
                    maxSpreadDeg: leftDriver != null
                        ? Mathf.Abs(leftDriver.maxSpreadDeg) : 10f,
                    thumbOppositionStrength: leftDriver != null
                        ? leftDriver.nativeOppositionStrength : 1f,
                    useLiveIndexEndpointReadback: leftDriver != null,
                    calibrateLiveFingertipEndpoints: leftDriver != null)
                : FingertipIkPoseProvider.BuildFromProfile(rightProfile, leftRoot, "L", null,
                    maxSpreadDeg: leftDriver != null
                        ? Mathf.Abs(leftDriver.maxSpreadDeg) : 10f,
                    thumbOppositionStrength: leftDriver != null
                        ? leftDriver.nativeOppositionStrength : 1f,
                    useLiveIndexEndpointReadback: leftDriver != null,
                    calibrateLiveFingertipEndpoints: leftDriver != null);
            _left = new FingertipTargetLab(leftProvider, "L", leftRoot,
                () => ReadCurrentControls(leftDriver));
        }

        static HandRigDriver FindHandRigDriver(Transform handRoot)
        {
            if (handRoot == null) return null;
            HandRigDriver driver = handRoot.GetComponent<HandRigDriver>();
            return driver != null ? driver :
                handRoot.GetComponentInChildren<HandRigDriver>(true);
        }

        static float[] ReadCurrentControls(HandRigDriver driver)
        {
            if (driver == null || driver.LastControls == null ||
                driver.LastControls.Length != 20)
                return null;
            // The solver reads this view synchronously and never mutates it;
            // copying it here would allocate a second 20-channel frame per drag.
            return driver.LastControls;
        }

        static ElenaNativeRigProfile LoadProfileFromPath(string path)
        {
#if UNITY_EDITOR
            var fromAssetDatabase = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(path);
            if (fromAssetDatabase != null) return fromAssetDatabase;
#endif
            // Runtime fallback: profiles live under a Resources folder.
            const string resourcesPrefix = "Assets/VirtualHand/Resources/";
            if (path.StartsWith(resourcesPrefix, StringComparison.Ordinal))
            {
                string relative = path.Substring(resourcesPrefix.Length);
                relative = relative.Substring(0, relative.Length -
                    ".asset".Length);
                return Resources.Load<ElenaNativeRigProfile>(relative);
            }
            return null;
        }

        static Transform FindChildByName(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }
    }
}
