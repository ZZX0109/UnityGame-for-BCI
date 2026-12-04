// GLM-H10-110 targeted EditMode tests: the three frozen validation gates
// for articulated interaction profiles. Deterministic, synthetic.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H10;

namespace Neuralife.VirtualHand.Tests
{
    public class ArticulatedInteractionProfileTests
    {
        static Collider BoxCollider()
        {
            var go = new GameObject("c");
            go.AddComponent<BoxCollider>();
            return go.GetComponent<BoxCollider>();
        }

        static InteractionAxisConstraint Hinge(double min, double max)
        {
            return new InteractionAxisConstraint
            {
                Name = "door-hinge",
                Kind = GLMH10110AxisKind.Hinge,
                LocalAxis = new Vector3(0f, 1f, 0f),
                LocalAnchor = Vector3.zero,
                LimitMin = min,
                LimitMax = max,
            };
        }

        [Test]
        public void CompositeColliders_RejectsMissingNullAndDuplicateBindings()
        {
            var colliders = new[] { BoxCollider(), BoxCollider() };
            var roles = new Dictionary<int, GLMH10110Role>
            {
                { 0, GLMH10110Role.Handle }, { 1, GLMH10110Role.Body },
            };
            Assert.IsTrue(InteractionProfileValidator.ValidateCompositeColliders(colliders, roles));

            // Index out of range.
            roles[5] = GLMH10110Role.Body;
            Assert.IsFalse(InteractionProfileValidator.ValidateCompositeColliders(colliders, roles),
                "an index outside the host collider array is refused");
            roles.Remove(5);

            // Null host / null roles refused by the gate.
            Assert.IsFalse(InteractionProfileValidator.ValidateCompositeColliders(null, roles));
            Assert.IsFalse(InteractionProfileValidator.ValidateCompositeColliders(colliders, null));

            // Empty roles: nothing drives the object, still a valid composite.
            var empty = new Dictionary<int, GLMH10110Role>();
            Assert.IsFalse(InteractionProfileValidator.ValidateCompositeColliders(
                null, empty), "a null host is refused even with empty roles");
            // r2 (review): the original assertion here was `... == false || true`
            // — always true, it tested nothing. The real intent: a non-null
            // host with empty roles is a valid (un-driven) composite.
            Assert.IsTrue(InteractionProfileValidator.ValidateCompositeColliders(
                new[] { BoxCollider() }, empty), "shape preserved");

            // Null collider reference refused.
            var withNull = new Collider[] { colliders[0], null };
            var two = new Dictionary<int, GLMH10110Role>
            {
                { 0, GLMH10110Role.Handle }, { 1, GLMH10110Role.Body },
            };
            Assert.IsFalse(InteractionProfileValidator.ValidateCompositeColliders(withNull, two));
        }

        [Test]
        public void HingeSliderLimits_OrderedFinite_Normalised()
        {
            var hinge = Hinge(0.0, Math.PI / 2.0);
            var slider = new InteractionAxisConstraint
            {
                Name = "drawer-slide",
                Kind = GLMH10110AxisKind.Slider,
                LocalAxis = new Vector3(2f, 0f, 0f), // un-normalised on purpose
                LimitMin = 0.0,
                LimitMax = 0.3,
            };
            Assert.IsTrue(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[] { hinge, slider }));
            // r2 (review): the gate no longer rewrites the caller's object —
            // the un-normalised declared axis stays as authored; the
            // normalised value is available on the returned copies.
            Assert.AreEqual(2f, slider.LocalAxis.x, 1e-5f,
                "the caller's declared axis is not rewritten by the gate");
            Assert.IsTrue(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[] { hinge, slider }, out var validated));
            Assert.AreEqual(1f, validated[1].LocalAxis.x, 1e-5f,
                "the validated copy carries the normalised axis");

            // Inverted limits refused.
            Assert.IsFalse(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[] { Hinge(1.0, 0.5) }));
            // Zero-travel slider refused.
            Assert.IsFalse(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[]
                {
                    new InteractionAxisConstraint
                    {
                        Name = "stuck", Kind = GLMH10110AxisKind.Slider,
                        LocalAxis = Vector3.right, LimitMin = 0.1, LimitMax = 0.1,
                    },
                }));
            // Degenerate axis refused.
            Assert.IsFalse(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[]
                {
                    new InteractionAxisConstraint
                    {
                        Name = "zero-axis", Kind = GLMH10110AxisKind.Hinge,
                        LocalAxis = Vector3.zero, LimitMin = 0.0, LimitMax = 1.0,
                    },
                }));
        }

        [Test]
        public void ScrewInsertion_PitchDepthConsistency()
        {
            var good = new InteractionAxisConstraint
            {
                Name = "screw", Kind = GLMH10110AxisKind.Screw,
                LocalAxis = Vector3.forward,
                ScrewPitchMeters = 0.002, ScrewInsertionDepthMeters = 0.02,
            };
            Assert.IsTrue(InteractionProfileValidator.ValidateScrewInsertionParameters(good),
                "10 full turns: depth/pitch = 10 >= 1");

            // A screw that cannot complete one full turn is a modelling error.
            Assert.IsFalse(InteractionProfileValidator.ValidateScrewInsertionParameters(
                new InteractionAxisConstraint
                {
                    Name = "micro-screw", Kind = GLMH10110AxisKind.Screw,
                    ScrewPitchMeters = 0.05, ScrewInsertionDepthMeters = 0.02,
                }));
            Assert.IsFalse(InteractionProfileValidator.ValidateScrewInsertionParameters(
                new InteractionAxisConstraint
                {
                    Name = "zero-pitch", Kind = GLMH10110AxisKind.Screw,
                    ScrewPitchMeters = 0.0, ScrewInsertionDepthMeters = 0.02,
                }));
        }

        // ---- r2 (review): immutability, NaN axis, real assertions ---------

        [Test]
        public void Resolve_DoesNotMutateTheCallerConstraint()
        {
            var constraint = new InteractionAxisConstraint
            {
                Name = "hinge", Kind = GLMH10110AxisKind.Hinge,
                LocalAxis = new Vector3(0f, 10f, 0f), // deliberately un-normalised
                LimitMin = 0.0, LimitMax = 1.0,
            };
            Assert.IsTrue(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[] { constraint }));
            // The caller's instance must be untouched (still un-normalised).
            Assert.AreEqual(10f, constraint.LocalAxis.y, 1e-5f,
                "validation must not rewrite the caller's axis");
        }

        [Test]
        public void Resolve_ReturnsNormalisedCopies()
        {
            var constraint = new InteractionAxisConstraint
            {
                Name = "hinge", Kind = GLMH10110AxisKind.Hinge,
                LocalAxis = new Vector3(0f, 10f, 0f),
                LimitMin = 0.0, LimitMax = 1.0,
            };
            Assert.IsTrue(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[] { constraint }, out var validated));
            Assert.AreEqual(1, validated.Count);
            Assert.AreEqual(1f, validated[0].LocalAxis.y, 1e-5f,
                "the returned copy carries the normalised axis");
            Assert.AreNotSame(constraint, validated[0],
                "the returned constraint must be a copy, not the caller's instance");
        }

        [Test]
        public void Resolve_RefusesNaNAxis()
        {
            // A NaN component defeats the sqrMagnitude zero-check (NaN
            // comparisons are false) and must be refused explicitly.
            var constraint = new InteractionAxisConstraint
            {
                Name = "hinge", Kind = GLMH10110AxisKind.Hinge,
                LocalAxis = new Vector3(float.NaN, 1f, 0f),
                LimitMin = 0.0, LimitMax = 1.0,
            };
            Assert.IsFalse(InteractionProfileValidator.ResolveHingeSliderProfile(
                new[] { constraint }), "a NaN axis component is refused");
        }
    }
}
