// Task-owned H05-104 r6: interactive fingertip-target lab scene wiring.
// The bridge persists its wiring (serialized hand-root names + provider
// scene paths) and REBUILDS the non-serialized labs/providers in
// Awake/OnEnable, so a reopened FingertipTargetLab.unity self-heals. A
// per-frame runner serves the latest IK proposals to the production
// HandInputRouter through the authorized IHandPoseProvider contract, and a
// status canvas shows residual/refusal/reached per target. No bone
// Transform writes anywhere.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Runtime bridge: holds the two side labs and serves the latest IK
    /// proposals to the production Router as an IHandPoseProvider.
    /// TargetInputSourceCategory is "manual" for the operator's handle
    /// targets. SourceCategory is "inferred" because the 20-channel pose
    /// exposed to the Router is produced by inverse kinematics, not entered
    /// directly by the operator and not measured by a device.
    /// r6: the wiring survives a scene reopen. The serialized hand-root
    /// names are enough to rebuild everything non-serialized lazily in
    /// EnsureLabs(); nothing depends on editor-time state.
    /// </summary>
    public class FingertipTargetLabBridge : MonoBehaviour, IHandPoseProvider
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
        bool _rebuildFailed;

        public FingertipTargetLab Left => _left;
        public FingertipTargetLab Right => _right;

        public void Bind(FingertipTargetLab left, FingertipTargetLab right)
        {
            _left = left;
            _right = right;
        }

        public string ProviderName => "FingertipTargetLab";
        public bool IsActive => true;
        public string TargetInputSourceCategory => "manual";
        public string SourceCategory => "inferred";
        public string TargetInputAuthorizationScope => "scene-local-manual-control";
        public string InferenceAuthorizationScope => "router-registered-ik-proposal";

        public float[] GetPose(SeatedHandSide side)
        {
            // The production Router polls here every frame: this is the
            // lazy self-heal point for a reopened scene. r8: the heal is
            // only attempted when BOTH labs are missing — a caller that
            // explicitly Bind()s one side (tests, partial wiring) must not
            // have its binding clobbered by a failed anchor rebuild.
            if (_left == null && _right == null)
                EnsureLabs();
            var lab = side == SeatedHandSide.Left ? _left : _right;
            if (lab == null) return null;
            return lab.GetPoseProposal();
        }

        public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition,
            out Quaternion worldRotation)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false; // the lab does not drive the wrist
        }

        /// <summary>
        /// Lazy, idempotent rebuild: when a side lab is missing (first
        /// enable or a scene reopen), rebuild BOTH labs from the serialized
        /// hand root name and profile path — one attempt per side; a failed
        /// rebuild degrades to "no proposal" instead of throwing through
        /// the Router.
        /// </summary>
        void EnsureLabs()
        {
            if (_left != null && _right != null) return;
            if (_rebuildFailed) return; // a failed rebuild stays failed until explicitly reset
            try
            {
                RebuildLabs();
            }
            catch (Exception e)
            {
                // A half-built reopened scene must degrade to "no proposal"
                // rather than spam exceptions through the Router.
                _rebuildFailed = true;
                Debug.LogWarning("[FingertipTargetLabBridge] rebuild deferred-failed: " + e.Message);
            }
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

            var leftDriver = leftRoot.GetComponentInChildren<HandRigDriver>(true);
            var rightDriver = rightRoot.GetComponentInChildren<HandRigDriver>(true);
            if (!leftDriver || !rightDriver || !leftDriver.IsMirrored || rightDriver.IsMirrored)
                throw new InvalidOperationException(
                    "expected distinct real Elena left/right drivers with left mirrored and right native");
            Transform[] leftDistal = ResolveBones(leftRoot,
                new[] { "thumb_03", "index_03", "middle_03", "ring_03", "pinky_03" });
            Transform[] rightDistal = ResolveBones(rightRoot,
                new[] { "thumb_03", "index_03", "middle_03", "ring_03", "pinky_03" });
            Transform[] leftTips = ResolveBones(leftRoot,
                new[] { "thumb_03.R_end", "index_03.R_end", "middle_03.R_end", "ring_03.R_end", "pinky_03.R_end" });
            Transform[] rightTips = ResolveBones(rightRoot,
                new[] { "thumb_03.R_end", "index_03.R_end", "middle_03.R_end", "ring_03.R_end", "pinky_03.R_end" });

            var rightProfile = LoadProfileFromPath(RightProfilePath)
                ?? throw new InvalidOperationException(
                    "missing profile asset " + RightProfilePath);
            var rightProvider = FingertipIkPoseProvider.BuildFromProfile(
                rightProfile, rightRoot, "R", null,
                useNativeProfileControlSpace: true);
            _right = new FingertipTargetLab(rightProvider, "R", rightRoot,
                rightDriver, rightDistal, rightTips);

            // The left profile asset may not exist in this baseline; the
            // builder already solved that by binding the right geometry to
            // the left rig instance. Search only that hand, but calculate in
            // its unscaled outer frame so mirrored points and axes agree.
            var leftProfile = LoadProfileFromPath(LeftProfilePath);
            var leftProvider = leftProfile != null
                ? FingertipIkPoseProvider.BuildFromProfile(leftProfile, leftRoot, "L", null,
                    useNativeProfileControlSpace: true,
                    solverFrameOverride: leftRoot.parent,
                    mirrorAxesInSolverFrame: true)
                : FingertipIkPoseProvider.BuildFromProfile(rightProfile, leftRoot, "L", null,
                    useNativeProfileControlSpace: true,
                    solverFrameOverride: leftRoot.parent,
                    mirrorAxesInSolverFrame: true);
            _left = new FingertipTargetLab(leftProvider, "L", leftRoot,
                leftDriver, leftDistal, leftTips);
        }

        public void RefreshObservedStatus()
        {
            _left?.RefreshObservedStatus();
            _right?.RefreshObservedStatus();
        }

        static Transform[] ResolveBones(Transform root, string[] segments)
        {
            var found = new Transform[segments.Length];
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < segments.Length; i++)
            {
                foreach (var bone in all)
                    if (ElenaNativeRigProfile.MatchesBone(bone.name, segments[i]))
                    {
                        found[i] = bone;
                        break;
                    }
                if (found[i] == null)
                    throw new InvalidOperationException(
                        "missing actual Elena fingertip chain transform " + segments[i]);
            }
            return found;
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
