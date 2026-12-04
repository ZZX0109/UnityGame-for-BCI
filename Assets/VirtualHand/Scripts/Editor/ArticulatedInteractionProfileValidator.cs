// GLM-H10-110: editor-side validator MonoBehaviour wrapper so the three
// frozen validation gates are reachable from an inspector workflow and
// from tests without constructing a full scene.
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.H10
{
    /// <summary>
    /// Editor/validator front-end for the articulated profile gates
    /// (ValidateCompositeColliders / ResolveHingeSliderProfile /
    /// ValidateScrewInsertionParameters). Holds no state: every call
    /// validates fresh and the served profile is unchanged on refusal.
    /// </summary>
    public sealed class ArticulatedInteractionProfileValidator : MonoBehaviour
    {
        /// <summary>
        /// Validates the whole profile: collider roles against the host
        /// collider list, hinge/slider limits, and every screw axis. The
        /// profile object is NOT mutated on refusal (axes are normalised on
        /// a CLONE inside ResolveHingeSliderProfile's contract only).
        /// </summary>
        public bool ValidateProfile(ArticulatedInteractionProfile profile,
            IReadOnlyList<Collider> hostColliders, out string reason)
        {
            reason = "ok";
            if (profile == null) { reason = "profile-null"; return false; }
            if (!InteractionProfileValidator.ValidateCompositeColliders(hostColliders, profile.ColliderRoles))
            { reason = "composite-colliders-invalid"; return false; }
            if (!InteractionProfileValidator.ResolveHingeSliderProfile(profile.Axes))
            { reason = "hinge-slider-limits-invalid"; return false; }
            foreach (var a in profile.Axes)
            {
                if (a.Kind == GLMH10110AxisKind.Screw
                    && !InteractionProfileValidator.ValidateScrewInsertionParameters(a))
                { reason = $"screw-parameters-invalid:{a.Name}"; return false; }
            }
            return true;
        }
    }
}
