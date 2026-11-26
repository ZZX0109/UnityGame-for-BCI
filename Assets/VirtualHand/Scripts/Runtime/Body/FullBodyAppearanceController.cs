using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>Whole-avatar appearance used by the realistic/blue-mode switch in the games.</summary>
    public enum FullBodyAppearanceMode
    {
        Realistic = 0,
        Blue = 1
    }

    /// <summary>
    /// Applies the whole-avatar appearance mode.  Only the visual representation changes:
    /// no motion, collision or pose side effects, mirroring
    /// <c>GameIntegrationAdapter.SetAppearanceMode</c>.  Blue mode delegates to the shared
    /// <c>AvatarVisualStyle</c> mechanism, which fills one cached translucent blue material
    /// (Fresnel rim + translucent interior from the AvatarBlueOutline shader) into every
    /// material slot of every body renderer; Realistic mode restores the snapshot
    /// shared-material arrays exactly.
    ///
    /// Blue also owns the continuous-body handover. The delivered Body mesh is a triangle
    /// partition of the source avatar with the hands replaced by Elena, so hiding the
    /// garments alone leaves an open forearm cross-section at the cuff. When
    /// <see cref="ContinuousBlueBody"/> can validate the generated continuous mesh for this
    /// avatar, Blue puts the avatar's own restored hands on the hidden side and the component
    /// swaps the Body mesh and hides the two Elena meshes; without a Body part renderer or
    /// without the generated asset the legacy whole-avatar classification is kept, so generic
    /// and test models behave exactly as before.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Body/Full Body Appearance Controller")]
    [DisallowMultipleComponent]
    public sealed class FullBodyAppearanceController : MonoBehaviour
    {
        [Tooltip("Explicit body renderers driven by the appearance mode. Descendant renderers, including nested Elena hands, are also included automatically.")]
        public Renderer[] BodyRenderers = new Renderer[0];

        [Tooltip("Optional renderers force-hidden during Blue in addition to the automatic garment/hair classification. They keep their original materials; only forceRenderingOff toggles, so FirstPersonVisibility enabled-state handling is unaffected.")]
        public Renderer[] BlueExcludedRenderers = new Renderer[0];

        [Tooltip("Blue hands the avatar over to ContinuousBlueBody (generated continuous mesh + native finger follow) whenever the resource validates for this rig. Turn off to keep the legacy whole-avatar blue classification.")]
        public bool useContinuousBodyInBlue = true;

        AvatarVisualStyle style;
        bool blueApplied;
        InputAction vrToggleAppearance;

        ContinuousBlueBody continuousBody;

        Renderer[] _blueSkinRenderers;
        Renderer[] _blueHiddenRenderers;
        bool[] _blueHiddenOriginalForceOff;
        Renderer[] _continuousHiddenRenderers;

        /// <summary>Currently applied appearance mode.</summary>
        public FullBodyAppearanceMode Mode { get; private set; }

        /// <summary>Renderers the last successful Blue application colorized with the silhouette material (body skin, head skin, and the Elena hands whenever the continuous body is not active).</summary>
        public Renderer[] BlueSkinRenderers => _blueSkinRenderers ?? new Renderer[0];

        /// <summary>
        /// Renderers hidden during the last successful Blue application: garments, shoes, hair,
        /// eyebrows, explicit exclusions, plus the Elena hand meshes when
        /// <see cref="ContinuousBlueBody"/> owns them (that component writes and restores their
        /// forceRenderingOff itself, so exactly one component owns each renderer).
        /// </summary>
        public Renderer[] BlueHiddenRenderers
        {
            get
            {
                if (_continuousHiddenRenderers == null || _continuousHiddenRenderers.Length == 0)
                    return _blueHiddenRenderers ?? new Renderer[0];
                if (_blueHiddenRenderers == null || _blueHiddenRenderers.Length == 0)
                    return _continuousHiddenRenderers;

                var combined = new Renderer[_blueHiddenRenderers.Length + _continuousHiddenRenderers.Length];
                _blueHiddenRenderers.CopyTo(combined, 0);
                _continuousHiddenRenderers.CopyTo(combined, _blueHiddenRenderers.Length);
                return combined;
            }
        }

        /// <summary>The continuous-body component driving Blue for this avatar; null before the first Blue request.</summary>
        public ContinuousBlueBody ContinuousBody => continuousBody;

        void OnEnable()
        {
            BodyRenderers = ResolveAppearanceRenderers();
            if (vrToggleAppearance == null)
            {
                // PICO's shared input contract maps the left controller's Y button
                // to SecondaryButton. Keep that binding here with the appearance
                // mode so each host does not need its own VR key handler.
                vrToggleAppearance = new InputAction("Toggle full-body appearance", InputActionType.Button);
                vrToggleAppearance.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");
            }
            vrToggleAppearance.Enable();
        }

        void OnDisable()
        {
            vrToggleAppearance?.Disable();
            // Garments and the continuous body must reappear if the controller is disabled
            // mid-Blue; the material restore itself stays with AvatarVisualStyle's lifecycle.
            ReleaseContinuousBody();
            if (blueApplied)
            {
                RestoreGarmentsVisible();
                if (style) style.SetBlueMode(false);
                blueApplied = false;
                Mode = FullBodyAppearanceMode.Realistic;
            }
        }

        /// <summary>
        /// Hands the avatar back to its delivered meshes. Ownership is disjoint (the
        /// continuous body is the only writer of the Elena renderers' forceRenderingOff and
        /// of the Body mesh), so this is independent of the garment restore order.
        /// </summary>
        void ReleaseContinuousBody()
        {
            if (continuousBody != null && continuousBody.IsActive)
                continuousBody.TrySetActive(false);
            _continuousHiddenRenderers = null;
        }

        void Update()
        {
            if (XRSettings.isDeviceActive)
            {
                if (vrToggleAppearance != null && vrToggleAppearance.WasPressedThisFrame())
                    ToggleMode();
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.bKey.wasPressedThisFrame || keyboard.vKey.wasPressedThisFrame))
                ToggleMode();
        }

        /// <summary>Cycles Realistic ↔ Blue using the current mode as the source of truth.</summary>
        public void ToggleMode()
        {
            SetMode(Mode == FullBodyAppearanceMode.Blue
                ? FullBodyAppearanceMode.Realistic
                : FullBodyAppearanceMode.Blue);
        }

        /// <summary>
        /// Applies an appearance mode. Blue is only remembered (<see cref="Mode"/>,
        /// <c>blueApplied</c>) when the style actually applied its material: an
        /// unavailable shader or a target set with no renderable material slots
        /// reports Realistic, so the UI does not claim a failed Blue application.
        /// </summary>
        public void SetMode(FullBodyAppearanceMode mode)
        {
            if (mode == FullBodyAppearanceMode.Blue)
            {
                EnsureStyle();
                EnsureContinuousBody();
                // Reclassify original materials and recapture original visibility,
                // never the generated Blue material or already-hidden garments.
                if (blueApplied)
                {
                    RestoreGarmentsVisible();
                    style.SetBlueMode(false);
                    blueApplied = false;
                }
                BodyRenderers = ResolveAppearanceRenderers();

                // Transparent human silhouette: only skin-classed renderers (body,
                // head skin, nested Elena hands) receive the blue material; garments,
                // shoes and hair are force-hidden instead. Garment materials are
                // never colorized and never replaced.
                //
                // Continuous body first: it is only PREPARED here (validated against the
                // live skeleton, nothing applied yet) so the classification below can move
                // the Elena meshes to the hidden side — with the restored Body mesh the
                // wearer already has hands, and leaving Elena visible would double them.
                bool continuous = useContinuousBodyInBlue && continuousBody != null && continuousBody.Prepare();
                List<Renderer> skin, garments, continuousHidden;
                ClassifyForBlue(continuous, out skin, out garments, out continuousHidden);

                // rigs without recognisable skin materials (tests, foreign models)
                // fall back to the legacy whole-avatar blue so the mode stays usable.
                if (skin.Count == 0)
                {
                    continuous = false;
                    ClassifyForBlue(false, out skin, out garments, out continuousHidden);
                }
                else if (continuous && !continuousBody.TrySetActive(true))
                {
                    // The resource passed validation but the avatar refused the swap: keep the
                    // legacy classification rather than leaving a half-converted hand.
                    continuous = false;
                    ClassifyForBlue(false, out skin, out garments, out continuousHidden);
                }

                style.targets = skin.ToArray();
                bool applied = style.TrySetBlueMode(true);
                if (!applied)
                {
                    // An unavailable shader must also release the continuous body: nothing may
                    // stay hidden while the controller honestly reports Realistic.
                    if (continuous) continuousBody.TrySetActive(false);
                    _continuousHiddenRenderers = null;
                    _blueSkinRenderers = null;
                    Mode = FullBodyAppearanceMode.Realistic;
                    return;
                }
                _blueSkinRenderers = skin.ToArray();
                ApplyGarmentHidden(garments);
                _continuousHiddenRenderers = continuous ? continuousHidden.ToArray() : null;
                blueApplied = true;
                Mode = mode;
            }
            else if (blueApplied)
            {
                // Restore the snapshot exactly.  Without a prior Blue application this
                // branch is skipped, so redundant Realistic calls never touch the slots.
                RestoreGarmentsVisible();
                if (continuousBody != null) continuousBody.TrySetActive(false);
                _continuousHiddenRenderers = null;
                style.SetBlueMode(false);
                blueApplied = false;
                Mode = mode;
            }
            else
            {
                // The continuous body is the only stateful extra Blue owns; release it even if
                // the material side had nothing to restore.
                ReleaseContinuousBody();
                Mode = mode;
            }
        }

        void EnsureContinuousBody()
        {
            if (continuousBody == null)
                continuousBody = GetComponent<ContinuousBlueBody>();
            if (continuousBody == null && useContinuousBodyInBlue)
                continuousBody = gameObject.AddComponent<ContinuousBlueBody>();
        }

        /// <summary>
        /// Splits the live renderer set for Blue. <paramref name="continuous"/> moves the Elena
        /// hand renderers into their own list: <see cref="ContinuousBlueBody"/> writes and
        /// restores their forceRenderingOff, so this controller only reports them as hidden.
        /// The legacy whole-avatar fallback lives in the caller, which retries with
        /// <c>continuous = false</c> when no skin-classed renderer exists.
        /// </summary>
        void ClassifyForBlue(bool continuous, out List<Renderer> skin, out List<Renderer> garments,
            out List<Renderer> continuousHidden)
        {
            skin = new List<Renderer>();
            garments = new List<Renderer>();
            continuousHidden = new List<Renderer>();

            foreach (Renderer renderer in BodyRenderers)
            {
                if (!renderer)
                    continue;

                if (continuous && continuousBody != null && continuousBody.OwnsRenderer(renderer))
                {
                    continuousHidden.Add(renderer);
                    continue;
                }

                if (BlueBodyClassifier.Classify(renderer) == BlueBodyClassifier.Decision.BlueSilhouette
                    && !ListContains(BlueExcludedRenderers, renderer))
                    skin.Add(renderer);
                else
                    garments.Add(renderer);
            }
        }

        static bool ListContains(Renderer[] list, Renderer renderer)
        {
            if (list == null)
                return false;
            foreach (Renderer candidate in list)
                if (candidate && candidate == renderer)
                    return true;
            return false;
        }

        /// <summary>
        /// Captures each garment renderer's forceRenderingOff and hides it. Called
        /// only after the blue material assignment succeeded, so a failed Blue never
        /// leaves hidden garments behind.
        /// </summary>
        void ApplyGarmentHidden(List<Renderer> garments)
        {
            _blueHiddenRenderers = garments.ToArray();
            _blueHiddenOriginalForceOff = new bool[_blueHiddenRenderers.Length];
            for (int i = 0; i < _blueHiddenRenderers.Length; i++)
            {
                _blueHiddenOriginalForceOff[i] = _blueHiddenRenderers[i].forceRenderingOff;
                _blueHiddenRenderers[i].forceRenderingOff = true;
            }
        }

        /// <summary>Restores the exact pre-Blue forceRenderingOff states.</summary>
        void RestoreGarmentsVisible()
        {
            if (_blueHiddenRenderers == null)
                return;
            for (int i = 0; i < _blueHiddenRenderers.Length; i++)
                if (_blueHiddenRenderers[i])
                    _blueHiddenRenderers[i].forceRenderingOff = _blueHiddenOriginalForceOff[i];
            _blueHiddenRenderers = null;
            _blueHiddenOriginalForceOff = null;
            _blueSkinRenderers = null;
        }

        void OnDestroy()
        {
            // Play-mode safety net: put the original materials, garment visibility and the
            // delivered Body mesh back when this controller is destroyed.  AvatarVisualStyle
            // and ContinuousBlueBody restore again through their own lifecycles; the double
            // restore is idempotent.
            if (blueApplied && style != null)
            {
                RestoreGarmentsVisible();
                style.SetBlueMode(false);
                blueApplied = false;
            }
            ReleaseContinuousBody();

            vrToggleAppearance?.Dispose();
            vrToggleAppearance = null;
        }

        void EnsureStyle()
        {
            if (style == null)
                style = GetComponent<AvatarVisualStyle>();
            if (style == null)
                style = gameObject.AddComponent<AvatarVisualStyle>();
        }

        Renderer[] ResolveAppearanceRenderers()
        {
            var renderers = new List<Renderer>();
            if (BodyRenderers != null)
            {
                foreach (Renderer renderer in BodyRenderers)
                    if (renderer && !renderers.Contains(renderer))
                        renderers.Add(renderer);
            }

            // The serialized list is authored by the full-body builder and contains
            // torso/clothing/head meshes. Elena hands are nested prefabs, so collect
            // descendants as well to make the whole-avatar mode cover both hands.
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
                if (renderer && !renderers.Contains(renderer))
                    renderers.Add(renderer);

            return renderers.ToArray();
        }
    }
}
