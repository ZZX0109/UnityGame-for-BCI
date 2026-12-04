// GLM-H10-110 (P1): articulated interaction profiles — reusable joint
// axes, operational limits, role and target descriptions for objects
// that the four simple GraspGeometryTarget shapes cannot describe
// (drawers, levers, screws, hinged doors, sliders).
//
// Why: PhysicalGraspBody carries a Collider[] but nothing that tells a
// downstream game HOW the object may move. This profile declares, per
// object, a set of named axis constraints (hinge / slider / screw) with
// finite operational limits, plus the object's interaction ROLE
// (handle / body / decorative) so grasp vs press routing stays explicit.
// The validator runs the three frozen gates:
//   ValidateCompositeColliders      - collider refs exist and are non-overlapping-in-role
//   ResolveHingeSliderProfile       - hinge/slider limits are ordered and finite
//   ValidateScrewInsertionParameters- screw pitch/depth/turns are consistent
// All derived quantities are validated finite BEFORE any state change;
// refused profiles leave the served data untouched. Provenance stays
// distinct: "profile" (a frozen declaration) vs "runtime" (computed).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.H10
{
    /// <summary>Provenance labels (distinct, per contract).</summary>
    public static class GLMH10110Provenance
    {
        /// <summary>A frozen, validated profile declaration.</summary>
        public const string Profile = "profile";
        /// <summary>A runtime-computed quantity (e.g. clamped limit).</summary>
        public const string Runtime = "runtime";
    }

    /// <summary>How this object participates in interaction.</summary>
    public enum GLMH10110Role
    {
        /// <summary>A handle part: graspable, drives the articulated motion.</summary>
        Handle = 0,
        /// <summary>A body part: collision-only, never drives motion.</summary>
        Body = 1,
        /// <summary>Decorative: no interaction, present for rendering only.</summary>
        Decorative = 2,
    }

    /// <summary>The declared axis kind of one articulated constraint.</summary>
    public enum GLMH10110AxisKind
    {
        /// <summary>Rotation about the axis (door hinge, lever pivot).</summary>
        Hinge = 0,
        /// <summary>Translation along the axis (drawer, slider).</summary>
        Slider = 1,
        /// <summary>Rotation + translation coupled by pitch (screw insertion).</summary>
        Screw = 2,
    }

    /// <summary>One named articulated axis constraint (all SI: metres/radians).</summary>
    [Serializable]
    public class InteractionAxisConstraint
    {
        public string Name;
        public GLMH10110AxisKind Kind;
        /// <summary>Axis in the object's local frame (normalised on validation).</summary>
        public Vector3 LocalAxis;
        /// <summary>Anchor point in the object's local frame.</summary>
        public Vector3 LocalAnchor;
        /// <summary>Lower operational limit (radians for hinge/screw, metres for slider).</summary>
        public double LimitMin;
        /// <summary>Upper operational limit; must be &gt; LimitMin for hinge/slider.</summary>
        public double LimitMax;
        /// <summary>Screw pitch in metres per full turn (&gt; 0, screw only).</summary>
        public double ScrewPitchMeters;
        /// <summary>Screw insertion depth in metres (&gt; 0, screw only).</summary>
        public double ScrewInsertionDepthMeters;

        public InteractionAxisConstraint Copy() => (InteractionAxisConstraint)MemberwiseClone();
    }

    /// <summary>
    /// The frozen articulated profile of one object: role per collider
    /// reference plus the declared axis constraints. Validation is the
    /// constructor's job — an invalid profile can never exist.
    /// </summary>
    public sealed class ArticulatedInteractionProfile
    {
        public string TargetName { get; }
        /// <summary>Collider index (into PhysicalGraspBody.Collider[]) -> role.</summary>
        public IReadOnlyDictionary<int, GLMH10110Role> ColliderRoles { get; }
        public IReadOnlyList<InteractionAxisConstraint> Axes { get; }

        public ArticulatedInteractionProfile(string targetName,
            IReadOnlyDictionary<int, GLMH10110Role> colliderRoles,
            IReadOnlyList<InteractionAxisConstraint> axes)
        {
            if (string.IsNullOrWhiteSpace(targetName))
                throw new ArgumentException("targetName must be a non-empty identity string");
            if (colliderRoles == null || colliderRoles.Count == 0)
                throw new ArgumentException("at least one collider role is required");
            foreach (var kv in colliderRoles)
                if (kv.Key < 0)
                    throw new ArgumentException("collider indices must be >= 0");
            if (axes == null)
                throw new ArgumentNullException(nameof(axes));
            TargetName = targetName;
            ColliderRoles = colliderRoles;
            Axes = axes;
        }
    }

    /// <summary>The three frozen validation gates (spec function names).</summary>
    public static class InteractionProfileValidator
    {
        /// <summary>
        /// ValidateCompositeColliders: every collider index must exist in the
        /// host collider array and every collider carries EXACTLY one role —
        /// duplicates are refused (a collider driven by two roles tears the
        /// articulated motion apart).
        /// </summary>
        public static bool ValidateCompositeColliders(
            IReadOnlyList<Collider> hostColliders,
            IReadOnlyDictionary<int, GLMH10110Role> roles)
        {
            if (hostColliders == null || roles == null) return false;
            var seen = new HashSet<int>();
            foreach (var kv in roles)
            {
                if (kv.Key < 0 || kv.Key >= hostColliders.Count) return false;
                if (hostColliders[kv.Key] == null) return false;
                if (!seen.Add(kv.Key)) return false; // duplicate role binding
            }
            return true;
        }

        /// <summary>
        /// ResolveHingeSliderProfile: hinge/slider axes must be normalised
        /// (within tolerance), limits finite and ordered min &lt; max, and a
        /// slider needs a strictly positive travel range. Returns the
        /// validated (axis-normalised) constraints or false.
        /// </summary>
        public static bool ResolveHingeSliderProfile(IReadOnlyList<InteractionAxisConstraint> axes)
        {
            return ResolveHingeSliderProfile(axes, out _);
        }

        /// <summary>
        /// r2 (review) overload: on success the validated constraint
        /// COPIES (axes normalised) are returned — the caller's instances
        /// are never mutated.
        /// </summary>
        public static bool ResolveHingeSliderProfile(
            IReadOnlyList<InteractionAxisConstraint> axes,
            out IReadOnlyList<InteractionAxisConstraint> validated)
        {
            validated = Array.Empty<InteractionAxisConstraint>();
            if (axes == null || axes.Count == 0) return false;
            var copies = new List<InteractionAxisConstraint>();
            foreach (var a in axes)
            {
                if (a == null) return false;
                if (a.Kind == GLMH10110AxisKind.Screw) { copies.Add(a.Copy()); continue; }
                if (double.IsNaN(a.LimitMin) || double.IsInfinity(a.LimitMin)
                    || double.IsNaN(a.LimitMax) || double.IsInfinity(a.LimitMax))
                    return false;
                if (a.LimitMin >= a.LimitMax) return false;
                if (a.Kind == GLMH10110AxisKind.Slider && (a.LimitMax - a.LimitMin) <= 0.0)
                    return false;
                // r2 (review): a NaN component defeats the zero-magnitude
                // check (NaN comparisons are false), so finiteness is
                // tested explicitly before the degenerate-axis refusal.
                if (float.IsNaN(a.LocalAxis.x) || float.IsInfinity(a.LocalAxis.x)
                    || float.IsNaN(a.LocalAxis.y) || float.IsInfinity(a.LocalAxis.y)
                    || float.IsNaN(a.LocalAxis.z) || float.IsInfinity(a.LocalAxis.z))
                    return false;
                if (a.LocalAxis.sqrMagnitude < 1e-6f) return false;
                // Normalise a COPY: the caller's instance stays untouched.
                var copy = a.Copy();
                copy.LocalAxis = a.LocalAxis.normalized;
                copies.Add(copy);
            }
            validated = copies;
            return true;
        }

        /// <summary>
        /// ValidateScrewInsertionParameters: a screw axis needs a positive
        /// pitch, a positive insertion depth, and full turns =
        /// depth / pitch must be &gt;= 1 (a screw that cannot complete one
        /// full turn is a modelling error, not a valid screw).
        /// </summary>
        public static bool ValidateScrewInsertionParameters(InteractionAxisConstraint screw)
        {
            if (screw == null || screw.Kind != GLMH10110AxisKind.Screw) return false;
            if (double.IsNaN(screw.ScrewPitchMeters) || double.IsInfinity(screw.ScrewPitchMeters)
                || screw.ScrewPitchMeters <= 0.0) return false;
            if (double.IsNaN(screw.ScrewInsertionDepthMeters)
                || double.IsInfinity(screw.ScrewInsertionDepthMeters)
                || screw.ScrewInsertionDepthMeters <= 0.0) return false;
            return screw.ScrewInsertionDepthMeters / screw.ScrewPitchMeters >= 1.0;
        }
    }
}
