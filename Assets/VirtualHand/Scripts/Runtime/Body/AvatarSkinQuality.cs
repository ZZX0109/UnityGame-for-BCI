using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Pins every avatar SkinnedMeshRenderer to an explicit <see cref="SkinQuality.Bone4"/>
    /// so the avatar's skinning quality never depends on the platform's default
    /// QualitySettings level (an empty m_PerPlatformDefaultQuality can resolve Android
    /// to VeryLow/OneBone, which renders multi-bone limbs rigid and torn while the
    /// editor's Ultra level looks smooth).
    ///
    /// The narrow, local contract: only descendant SMRs of this component's target
    /// subtree are changed, the original per-renderer quality is captured once and
    /// restored on disable/destroy, and global QualitySettings are never touched.
    /// Imported avatar meshes clamp at four weights per vertex, so Bone4 is the
    /// exact data maximum — GPU cost stays bounded.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Neuralife/Virtual Hand/Body/Avatar Skin Quality")]
    public sealed class AvatarSkinQuality : MonoBehaviour
    {
        [Tooltip("Root whose descendant SkinnedMeshRenderers are pinned. Defaults to this component's transform.")]
        public Transform avatarRoot;

        [Tooltip("Explicit skin quality applied to every descendant SkinnedMeshRenderer.")]
        public SkinQuality skinQuality = SkinQuality.Bone4;

        struct PinnedRenderer
        {
            public SkinnedMeshRenderer Renderer;
            public SkinQuality OriginalQuality;
        }

        PinnedRenderer[] _pinned;
        bool _applied;

        void OnEnable()
        {
            Apply();
        }

        void OnDisable()
        {
            Restore();
        }

        void OnDestroy()
        {
            Restore();
        }

        /// <summary>
        /// Pins all descendant SMRs and returns how many were changed. Safe to call
        /// repeatedly; a second call re-captures only after a restore.
        /// </summary>
        public int Apply()
        {
            Transform root = avatarRoot ? avatarRoot : transform;
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            // Capture (fresh capture when nothing is pinned yet; re-apply over an
            // existing pin list must not overwrite the originals with pinned values).
            if (!_applied)
            {
                _pinned = new PinnedRenderer[renderers.Length];
                for (int i = 0; i < renderers.Length; i++)
                {
                    _pinned[i] = new PinnedRenderer
                    {
                        Renderer = renderers[i],
                        OriginalQuality = renderers[i].quality
                    };
                }
            }

            int changed = 0;
            for (int i = 0; i < _pinned.Length; i++)
            {
                if (!_pinned[i].Renderer)
                    continue;
                if (_pinned[i].Renderer.quality != skinQuality)
                {
                    _pinned[i].Renderer.quality = skinQuality;
                    changed++;
                }
            }

            if (!_applied && changed > 0)
            {
                int level = QualitySettings.GetQualityLevel();
                Debug.Log("[AvatarSkinQuality] Pinned " + changed + " SkinnedMeshRenderer(s) to " +
                          skinQuality + "; global default skinWeights=" + QualitySettings.skinWeights +
                          " at quality level " + level + " ('" + QualitySettings.names[level] +
                          "'). Global settings untouched.", this);
            }
            _applied = true;
            return changed;
        }

        /// <summary>Restores every pinned renderer to its captured per-renderer quality.</summary>
        public void Restore()
        {
            if (!_applied)
                return;

            for (int i = 0; i < _pinned.Length; i++)
            {
                if (_pinned[i].Renderer)
                    _pinned[i].Renderer.quality = _pinned[i].OriginalQuality;
            }
            _pinned = null;
            _applied = false;
        }
    }
}
