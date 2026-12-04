// GLM-H10-110 targeted EditMode tests: the three frozen validation gates
// for articulated interaction profiles. Deterministic, synthetic.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H10;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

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

        // ---- r3 (review): constructor validation, five samples, proxy -----

        [Test]
        public void ProfileConstructor_RefusesDuplicatesAndNonFiniteLimits()
        {
            var roles = new Dictionary<int, GLMH10110Role> { { 0, GLMH10110Role.Handle } };
            Assert.Throws<ArgumentException>(() => new ArticulatedInteractionProfile(
                "p", roles, new[] { new InteractionAxisConstraint {
                    Name = "a", Kind = GLMH10110AxisKind.Hinge,
                    LocalAxis = Vector3.up, LimitMin = double.NaN, LimitMax = 1.0 } }),
                "NaN limit is refused");
            Assert.Throws<ArgumentException>(() => new ArticulatedInteractionProfile(
                "p", roles, new[] {
                    new InteractionAxisConstraint {
                        Name = "a", Kind = GLMH10110AxisKind.Hinge,
                        LocalAxis = Vector3.up, LimitMin = 0, LimitMax = 1 },
                    new InteractionAxisConstraint {
                        Name = "a", Kind = GLMH10110AxisKind.Slider,
                        LocalAxis = Vector3.right, LimitMin = 0, LimitMax = 1 } }),
                "duplicate axis names are refused");
            // The duplicate-key Dictionary itself throws at initialisation,
            // so it must be built INSIDE the assertion lambda.
            Assert.Throws<ArgumentException>(() =>
            {
                var dupRoles = new Dictionary<int, GLMH10110Role>
                {
                    { 0, GLMH10110Role.Handle }, { 0, GLMH10110Role.Body },
                };
                new ArticulatedInteractionProfile(
                    "p", dupRoles, new[] { new InteractionAxisConstraint {
                        Name = "a", Kind = GLMH10110AxisKind.Hinge,
                        LocalAxis = Vector3.up, LimitMin = 0, LimitMax = 1 } });
            }, "duplicate collider role bindings are refused");
        }

        [Test]
        public void FiveSampleProfiles_AreConfiguredAndValidate()
        {
            var samples = GLMH10110SampleProfiles.AllFive();
            Assert.AreEqual(5, samples.Count);
            foreach (var sample in samples)
            {
                Assert.IsTrue(InteractionProfileValidator.ResolveHingeSliderProfile(
                    sample.Axes), sample.TargetName + " must pass the validator gates");
                foreach (var axis in sample.Axes)
                    if (axis.Kind == GLMH10110AxisKind.Screw)
                        Assert.IsTrue(InteractionProfileValidator.
                            ValidateScrewInsertionParameters(axis),
                            sample.TargetName + " screw must complete one full turn");
            }
        }

        // ---- r4 (hour20): the proxy consumes the accepted PhysicalGraspBody
        // quantities or reports typed UNAVAILABLE; equal commanded positions
        // under different physical contact must not read as equal effort.

        static PhysicalGraspBody GraspBody(float staticFriction)
        {
            var go = new GameObject("grasp-body");
            var body = go.AddComponent<PhysicalGraspBody>();
            body.maxForceN = 80f;
            body.maxTorqueNm = 12f;
            body.maxSlipM = 0.08f;
            body.staticFriction = staticFriction;
            return body;
        }

        [Test]
        public void GripEffortProxy_IsBoundedAndTraceableToPhysicalInputs()
        {
            var pull = GLMH10110SampleProfiles.Drawer().Axes[0]; // slider 0..0.25
            var body = GraspBody(0.8f);
            try
            {
                var mid = GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                    pull, 0.125, body, 3, out double effort, out string reason);
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Available, mid);
                Assert.IsNull(reason, "an available result carries no refusal reason");
                // Traceable math: fraction 0.5 x contact factor 3/3 x
                // friction factor 0.5 + 0.5*0.8 — the declared body values.
                Assert.AreEqual(0.5 * (0.5 + 0.5 * body.StaticFriction), effort, 1e-9,
                    "effort is the declared product of position, contact and friction");

                GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                    pull, 0.0, body, 3, out double rest, out _);
                Assert.AreEqual(0.0, rest, 1e-9, "rest pose yields zero effort");
                GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                    pull, 99.0, body, 3, out double beyond, out _);
                Assert.AreEqual(0.5 + 0.5 * body.StaticFriction, beyond, 1e-9,
                    "commands past declared travel saturate at the friction gate");
                Assert.That(beyond, Is.LessThanOrEqualTo(1.0),
                    "the effort stays inside the bounded 0..1 band");

                GLMH10110GripEffortProxy.TrySimulatedSlipProxy(
                    pull, 0.125, body, 3, out double slip, out _);
                Assert.AreEqual(1.0 - effort, slip, 1e-9,
                    "the slip proxy is the complement of grip effort");
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }

        [Test]
        public void GripEffortProxy_SameCommandDifferentContactIsNotEqualEffort()
        {
            // hour20: equal commanded position but different physical contact
            // cannot be reported as equal measured effort.
            var pull = GLMH10110SampleProfiles.Drawer().Axes[0];
            var strong = GraspBody(0.8f); // three-finger precision grasp
            var weak = GraspBody(0.2f);  // single-contact fingertip pinch
            try
            {
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, 0.125, strong, 3, out double strongEffort, out _));
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, 0.125, weak, 1, out double weakEffort, out _));
                Assert.AreNotEqual(strongEffort, weakEffort,
                    "the same command under different contact must not read equal");
                Assert.Greater(strongEffort, weakEffort,
                    "more contacts and friction hold harder, in that direction");
                Assert.AreEqual(0.5 * (0.5 + 0.5 * strong.StaticFriction),
                    strongEffort, 1e-9);
                Assert.AreEqual(0.5 * (1.0 / 3.0) * (0.5 + 0.5 * weak.StaticFriction),
                    weakEffort, 1e-9);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(strong.gameObject);
                UnityEngine.Object.DestroyImmediate(weak.gameObject);
            }
        }

        [Test]
        public void GripEffortProxy_TypedUnavailableWhenPhysicalInputsMissing()
        {
            var pull = GLMH10110SampleProfiles.Drawer().Axes[0];
            var body = GraspBody(0.8f);
            try
            {
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, 0.1, null, 2, out _, out string bodyReason),
                    "a missing physical body is UNAVAILABLE, never a fabricated number");
                Assert.AreEqual("physical-body-missing", bodyReason);

                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, 0.1, body, 0, out _, out string contactReason),
                    "zero observed contacts is UNAVAILABLE");
                Assert.AreEqual("no-contacts", contactReason);

                var stuck = new InteractionAxisConstraint
                {
                    Name = "stuck", Kind = GLMH10110AxisKind.Slider,
                    LocalAxis = Vector3.right, LimitMin = 0.2, LimitMax = 0.2,
                };
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        stuck, 0.2, body, 2, out _, out string spanReason),
                    "a zero-travel axis is UNAVAILABLE");
                Assert.AreEqual("axis-span-invalid", spanReason);

                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, double.NaN, body, 2, out _, out string nanReason),
                    "a non-finite command is UNAVAILABLE, not clamped");
                Assert.AreEqual("commanded-non-finite", nanReason);

                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        null, 0.1, body, 2, out _, out string axisReason));
                Assert.AreEqual("axis-missing", axisReason);

                // The slip proxy shares the same typed availability contract.
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TrySimulatedSlipProxy(
                        pull, 0.1, null, 2, out double slip, out _));
                Assert.AreEqual(0.0, slip,
                    "an unavailable slip result carries no number");
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }

        [Test]
        public void GripEffortProxy_EffortInvariantUnderDeclaredForceSlipLimits()
        {
            // hour21: the simulated index reads only StaticFriction, the
            // contact count and the commanded fraction. Changing the
            // declared force/torque/slip ceilings must NOT change it —
            // the narrowed claim, verified as an invariance.
            var pull = GLMH10110SampleProfiles.Drawer().Axes[0];
            var a = GraspBody(0.8f);
            var b = GraspBody(0.8f);
            try
            {
                a.maxForceN = 80f; a.maxTorqueNm = 12f; a.maxSlipM = 0.08f;
                b.maxForceN = 5f; b.maxTorqueNm = 1f; b.maxSlipM = 0.01f;
                Assert.AreEqual(
                    GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, 0.125, a, 3, out double ea, out _));
                Assert.AreEqual(
                    GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110GripEffortProxy.TrySimulatedGripEffort(
                        pull, 0.125, b, 3, out double eb, out _));
                Assert.AreEqual(ea, eb, 1e-12,
                    "declared force/torque/slip ceilings must not move the simulated index");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(a.gameObject);
                UnityEngine.Object.DestroyImmediate(b.gameObject);
            }
        }

        [Test]
        public void ObservedGripForce_ConsumesNewtonsAgainstDeclaredCeiling()
        {
            var body = GraspBody(0.8f); // maxForceN stays the declared 80 N
            try
            {
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110GripEffortProxy.TryObservedGripForce(
                        body, 40.0, out double half, out _));
                Assert.AreEqual(0.5, half, 1e-9,
                    "40 N against the declared 80 N ceiling is effort 0.5");

                GLMH10110GripEffortProxy.TryObservedGripForce(
                    body, 120.0, out double saturated, out _);
                Assert.AreEqual(1.0, saturated, 1e-9,
                    "at or past the ceiling the hold cannot be reported harder");

                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TryObservedGripForce(
                        body, -1.0, out _, out string negative));
                Assert.AreEqual("observation-invalid", negative);
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TryObservedGripForce(
                        null, 40.0, out _, out string noBody));
                Assert.AreEqual("physical-body-missing", noBody);
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }

        [Test]
        public void ObservedSlipProxy_ConsumesMetresAgainstDeclaredCeiling()
        {
            var body = GraspBody(0.8f); // maxSlipM stays the declared 0.08 m
            try
            {
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110GripEffortProxy.TryObservedSlipProxy(
                        body, 0.04, out double half, out _));
                // The ceiling is a float field (0.08f is not exactly 0.08
                // in double), so the tolerance matches float source precision.
                Assert.AreEqual(0.5, half, 1e-6,
                    "0.04 m against the declared 0.08 m ceiling is slip 0.5");

                GLMH10110GripEffortProxy.TryObservedSlipProxy(
                    body, 0.0, out double rest, out _);
                Assert.AreEqual(0.0, rest, 1e-9,
                    "no observed slip means the hold is solid");

                GLMH10110GripEffortProxy.TryObservedSlipProxy(
                    body, 0.08, out double full, out _);
                Assert.AreEqual(1.0, full, 1e-9,
                    "at the declared slip ceiling the hold is lost");

                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TryObservedSlipProxy(
                        body, double.NaN, out _, out string nan));
                Assert.AreEqual("observation-invalid", nan);
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110GripEffortProxy.TryObservedSlipProxy(
                        null, 0.04, out _, out string noBody));
                Assert.AreEqual("physical-body-missing", noBody);
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }

        // ---- r6 (hour22): consumption interface on the accepted
        // PhysicalGraspExecutor execution records, with provenance ----

        static PhysicalGraspBindingSnapshot ValidSnapshot()
        {
            return new PhysicalGraspBindingSnapshot
            {
                Valid = true,
                ObjectId = 7,
                LastCommandSequence = 4242,
                AnchorTimestampS = 123.5,
                SlipM = 0.02f,
            };
        }

        [Test]
        public void ExecutionObservation_ForceIsAlwaysUnavailableWithProvenance()
        {
            // The executor produces configuration limits only, never a
            // measured contact force — a grip-force observation from
            // execution records must be typed UNAVAILABLE, every time.
            Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                GLMH10110ExecutionObservation.TryGripForce(
                    ValidSnapshot(), out double effort, out string reason,
                    out var provenance));
            Assert.AreEqual(0.0, effort, "an unavailable force carries no number");
            Assert.That(reason, Does.Contain("no-force-observation-in-execution-records"),
                "the reason names the missing observation source explicitly");
            Assert.That(reason, Does.Contain("configured joint ceiling"),
                "the reason prevents mistaking the config limit for a measurement");
            Assert.AreEqual("PhysicalGraspExecutor.binding-snapshot", provenance.Source);
            Assert.AreEqual(4242UL, provenance.RecordSequence,
                "provenance carries the record sequence");
            Assert.AreEqual(123.5, provenance.AnchorTimestampS, 1e-9,
                "provenance carries the anchor timestamp");
            Assert.AreEqual("N (config limit only)", provenance.Unit,
                "the unit label states the limit-only semantics");
        }

        [Test]
        public void ExecutionObservation_ConstraintSlipConsumedWithProvenance()
        {
            var body = GraspBody(0.8f); // maxSlipM stays the declared 0.08 m
            try
            {
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Available,
                    GLMH10110ExecutionObservation.TryConstraintSlipObservation(
                        ValidSnapshot(), body, out double slip, out string reason,
                        out var provenance));
                Assert.AreEqual(0.25, slip, 1e-9,
                    "0.02 m constraint error against the 0.08 m ceiling is 0.25");
                Assert.IsNull(reason);
                Assert.AreEqual("PhysicalGraspExecutor.binding-snapshot", provenance.Source);
                Assert.AreEqual(4242UL, provenance.RecordSequence);
                Assert.AreEqual(123.5, provenance.AnchorTimestampS, 1e-9);
                Assert.AreEqual("m (constraint target-position error proxy)",
                    provenance.Unit,
                    "the unit label must NOT claim skin slip — it is the "
                    + "constraint target-position error proxy");
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }

        [Test]
        public void ExecutionObservation_RefusesInvalidSnapshotsAndBodies()
        {
            var body = GraspBody(0.8f);
            try
            {
                var invalid = new PhysicalGraspBindingSnapshot { Valid = false };
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110ExecutionObservation.TryConstraintSlipObservation(
                        invalid, body, out _, out string invalidReason, out _));
                Assert.AreEqual("snapshot-invalid", invalidReason);

                var badSlip = ValidSnapshot();
                badSlip.SlipM = float.NaN;
                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110ExecutionObservation.TryConstraintSlipObservation(
                        badSlip, body, out _, out string nanReason, out _));
                Assert.AreEqual("observation-invalid", nanReason);

                Assert.AreEqual(GLMH10110GripEffortProxy.ProxyAvailability.Unavailable,
                    GLMH10110ExecutionObservation.TryConstraintSlipObservation(
                        ValidSnapshot(), null, out _, out string noBody, out _));
                Assert.AreEqual("physical-body-missing", noBody);
            }
            finally { UnityEngine.Object.DestroyImmediate(body.gameObject); }
        }
    }
}
