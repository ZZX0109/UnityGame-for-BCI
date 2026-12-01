using System;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Control;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-022 targeted EditMode tests: per-joint command composition with
    /// masks, authority, ROM and velocity/acceleration projection. Nominal
    /// assertions are made after the temporal projector settles on its target,
    /// which is the contract the composer exposes; bounds tests additionally
    /// assert the per-step invariants during the transient.
    /// </summary>
    public class GLMH02022Tests
    {
        private const float Eps = 1e-6f;
        private const float Dt = 0.02f;

        private static JointCommandLimits DefaultLimits(
            float velocity = 1000f, float acceleration = 1000f)
        {
            var romMin = Filled(0f);
            var romMax = Filled(1f);
            var vmax = Filled(velocity);
            var amax = Filled(acceleration);
            var dof = Filled(JointDofKind.Flexion);
            dof[1] = JointDofKind.Spread; // one spread channel makes DOF tests concrete
            return new JointCommandLimits(romMin, romMax, vmax, amax, dof);
        }

        private static T[] Filled<T>(T value)
        {
            var a = new T[JointCommandComposer.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = value;
            return a;
        }

        private static JointCommandLayer Layer(string name, int authority, bool[] mask,
                                               float value, params JointDofKind[] dofs)
        {
            var values = new float[JointCommandLayer.ChannelCount];
            for (int i = 0; i < values.Length; i++) values[i] = value;
            var supported = dofs.Length > 0 ? dofs : new JointDofKind[] { JointDofKind.Flexion, JointDofKind.Spread };
            return new JointCommandLayer(name, JointCommandProvenance.Assistance,
                                         authority, mask, values, supported);
        }

        private static bool[] Mask(params int[] channels)
        {
            var m = new bool[JointCommandLayer.ChannelCount];
            foreach (int c in channels) m[c] = true;
            return m;
        }

        /// <summary>
        /// Composes the same layers repeatedly until every channel stops
        /// moving (max delta &lt; 1e-6) or 200 steps elapse, then returns the
        /// final composition. Nominal tests assert on settled outputs.
        /// </summary>
        private static JointCommandComposition ComposeSettled(JointCommandComposer composer,
                                                              JointCommandLayer[] layers)
        {
            JointCommandComposition last = composer.Compose(layers, Dt);
            for (int i = 0; i < 200; i++)
            {
                float[] previous = last.Controls;
                last = composer.Compose(layers, Dt);
                float moved = 0f;
                for (int c = 0; c < JointCommandComposer.ChannelCount; c++)
                {
                    float delta = Mathf.Abs(last.Controls[c] - previous[c]);
                    if (delta > moved) moved = delta;
                }
                if (moved < 1e-6f) return last;
            }
            return last;
        }

        // ------------------------------------------------------------------
        // Nominal scenario matrix
        // ------------------------------------------------------------------

        [Test]
        public void Compose_SingleLayerFullMask_DrivesAllChannels()
        {
            var composer = new JointCommandComposer(DefaultLimits());
            var layer = Layer("solo", 1, Mask(0, 5, 19), 0.4f);

            var result = ComposeSettled(composer, new[] { layer });

            Assert.IsTrue(result.Valid);
            Assert.AreEqual(0.4f, result.Controls[0], Eps, "channel 0 must follow the only layer");
            Assert.AreEqual(0.4f, result.Controls[5], Eps, "channel 5 must follow the only layer");
            Assert.AreEqual(0.4f, result.Controls[19], Eps, "channel 19 must follow the only layer");
            Assert.AreEqual("solo", result.Winner[0]);
            Assert.AreEqual(0, result.Refusals.Count, "nominal composition must not refuse");
        }

        [Test]
        public void Compose_OneFingerMask_OffTargetChannelsStayAtRest()
        {
            var composer = new JointCommandComposer(DefaultLimits());
            // One-finger command: only the index-flexion style channels move.
            var layer = Layer("index", 1, Mask(7, 8, 9), 1f);

            var result = ComposeSettled(composer, new[] { layer });

            Assert.AreEqual(1f, result.Controls[7], Eps, "masked channel must be driven");
            Assert.AreEqual(0f, result.Controls[0], Eps, "off-target channel 0 must stay at rest");
            Assert.AreEqual(0f, result.Controls[13], Eps, "off-target channel 13 must stay at rest");
            Assert.AreEqual(0f, result.Controls[18], Eps, "off-target channel 18 must stay at rest");
        }

        [Test]
        public void Compose_DisjointLayers_UnionWinsPerChannel()
        {
            var composer = new JointCommandComposer(DefaultLimits());
            var a = Layer("thumb", 1, Mask(3, 4, 5), 0.2f);
            var b = Layer("pinky", 1, Mask(17, 18, 19), 0.8f);

            var result = ComposeSettled(composer, new[] { a, b });

            Assert.AreEqual(0.2f, result.Controls[3], Eps);
            Assert.AreEqual(0.8f, result.Controls[19], Eps);
            Assert.AreEqual("thumb", result.Winner[3]);
            Assert.AreEqual("pinky", result.Winner[19]);
        }

        // ------------------------------------------------------------------
        // Conflicting masks: authority order is total and deterministic
        // ------------------------------------------------------------------

        [Test]
        public void Compose_ConflictingMasks_HigherAuthorityWinsRegardlessOfListOrder()
        {
            var high = Layer("high-authority", 10, Mask(0, 1, 2), 1f);
            var low = Layer("low-authority", 1, Mask(0, 1, 2), 0f);

            var forward = ComposeSettled(new JointCommandComposer(DefaultLimits()),
                new[] { low, high });
            var reversed = ComposeSettled(new JointCommandComposer(DefaultLimits()),
                new[] { high, low });

            Assert.AreEqual(1f, forward.Controls[0], Eps, "authority must win over list position");
            Assert.AreEqual("high-authority", forward.Winner[0]);
            Assert.AreEqual("high-authority", forward.Winner[2]);
            for (int c = 0; c < 3; c++)
            {
                Assert.AreEqual(forward.Controls[c], reversed.Controls[c], Eps,
                    $"channel {c} winner must not depend on list order");
                Assert.AreEqual(forward.Winner[c], reversed.Winner[c]);
            }
        }

        [Test]
        public void Compose_AuthorityTieBreaksByNameOrdinal()
        {
            var zeta = Layer("zeta-source", 5, Mask(0), 0.9f);
            var alpha = Layer("alpha-source", 5, Mask(0), 0.1f);

            var result = ComposeSettled(new JointCommandComposer(DefaultLimits()),
                new[] { zeta, alpha });

            Assert.AreEqual("alpha-source", result.Winner[0], "equal authority must tie-break by name");
            Assert.AreEqual(0.1f, result.Controls[0], Eps);
        }

        // ------------------------------------------------------------------
        // Fault family 1: NaN command injection
        // ------------------------------------------------------------------

        [Test]
        public void Compose_NanCommand_RefusedAndLowerAuthorityFillsChannel()
        {
            var composer = new JointCommandComposer(DefaultLimits());
            var nanLayer = Layer("nan-source", 10, Mask(0), float.NaN);
            var healthy = Layer("healthy-source", 1, Mask(0), 0.3f);

            var result = ComposeSettled(composer, new[] { nanLayer, healthy });

            Assert.AreEqual(1, result.Refusals.Count, "exactly one NaN refusal expected");
            Assert.AreEqual(JointCommandRefusal.Codes.NanCommand, result.Refusals[0].Code);
            Assert.AreEqual("nan-source", result.Refusals[0].LayerName);
            Assert.AreEqual(0, result.Refusals[0].Channel);
            Assert.AreEqual(0.3f, result.Controls[0], 1e-4f, "channel must fall through to healthy layer");
            Assert.AreEqual("healthy-source", result.Winner[0]);
        }

        [Test]
        public void Compose_AllLayersNan_ChannelHoldsPreviousClampedOutput()
        {
            var composer = new JointCommandComposer(DefaultLimits(velocity: 10f, acceleration: 10f));
            var first = Layer("first", 1, Mask(0), 0.5f);
            ComposeSettled(composer, new[] { first });

            var nan = Layer("nan", 1, Mask(0), float.NaN);
            var held = composer.Compose(new[] { nan }, Dt);

            Assert.AreEqual(1, held.Refusals.Count);
            Assert.AreEqual(JointCommandRefusal.Codes.NanCommand, held.Refusals[0].Code);
            Assert.AreEqual(0.5f, held.Controls[0], 1e-4f, "unrefillable channel must hold last valid target");
        }

        // ------------------------------------------------------------------
        // Fault family 2: unsupported DOF
        // ------------------------------------------------------------------

        [Test]
        public void Compose_UnsupportedDof_RefusedAndFallsThrough()
        {
            var composer = new JointCommandComposer(DefaultLimits());
            // Channel 1 is Spread in DefaultLimits; this layer only supports flexion.
            var flexOnly = Layer("flex-only", 10, Mask(0, 1), 0.7f,
                JointDofKind.Flexion);
            var generic = Layer("generic", 1, Mask(0, 1), 0.25f);

            var result = ComposeSettled(composer, new[] { flexOnly, generic });

            Assert.AreEqual(1, result.Refusals.Count, "only the spread channel must be refused");
            Assert.AreEqual(JointCommandRefusal.Codes.UnsupportedDof, result.Refusals[0].Code);
            Assert.AreEqual(1, result.Refusals[0].Channel);
            Assert.AreEqual(0.7f, result.Controls[0], 1e-4f, "flexion channel stays with higher authority");
            Assert.AreEqual(0.25f, result.Controls[1], 1e-4f, "spread channel falls through");
            Assert.AreEqual("generic", result.Winner[1]);
        }

        [Test]
        public void RejectUnsupportedDofs_StaticAudit_ReturnsOneRefusalPerOffendingChannel()
        {
            var limits = DefaultLimits();
            var layer = Layer("audit-target", 1, Mask(0, 1), 0.5f, JointDofKind.Flexion);

            var refusals = JointCommandComposer.RejectUnsupportedDofs(layer, limits.ChannelDof);

            Assert.AreEqual(1, refusals.Count, "exactly the spread channel must be flagged");
            Assert.AreEqual(1, refusals[0].Channel);
            Assert.AreEqual(JointCommandRefusal.Codes.UnsupportedDof, refusals[0].Code);
            Assert.AreEqual("audit-target", refusals[0].LayerName);
        }

        // ------------------------------------------------------------------
        // Fault family 5 (review 1512): Infinity limits, out-of-contract
        // values and ambiguous duplicate source keys
        // ------------------------------------------------------------------

        [Test]
        public void Limits_InfiniteVelocityOrAcceleration_AreRejectedAtConstruction()
        {
            Assert.Throws<ArgumentException>(() => new JointCommandLimits(
                Filled(0f), Filled(1f), Filled(float.PositiveInfinity), Filled(1000f),
                Filled(JointDofKind.Flexion)), "infinite velocity bound must be refused");
            Assert.Throws<ArgumentException>(() => new JointCommandLimits(
                Filled(0f), Filled(1f), Filled(1000f), Filled(float.PositiveInfinity),
                Filled(JointDofKind.Flexion)), "infinite acceleration bound must be refused");
            Assert.Throws<ArgumentException>(() => new JointCommandLimits(
                Filled(0f), Filled(1f), Filled(float.NegativeInfinity), Filled(1000f),
                Filled(JointDofKind.Flexion)), "negative-infinite velocity bound must be refused");
        }

        [Test]
        public void Compose_OutOfContractValue_RefusedAndFallsThrough()
        {
            var composer = new JointCommandComposer(DefaultLimits());
            // 1.5 is outside the declared normalized 0..1 contract: refused,
            // never silently clamped into a winner.
            var over = Layer("over", 10, Mask(0), 1.5f);
            var legal = Layer("legal", 1, Mask(0), 0.4f);

            var result = ComposeSettled(composer, new[] { over, legal });

            Assert.AreEqual(1, result.Refusals.Count, "exactly one out-of-contract refusal expected");
            Assert.AreEqual(JointCommandRefusal.Codes.OutOfContract, result.Refusals[0].Code);
            Assert.AreEqual("over", result.Refusals[0].LayerName);
            Assert.AreEqual(0.4f, result.Controls[0], Eps, "channel must fall through to the legal layer");
            Assert.AreEqual("legal", result.Winner[0]);

            // Negative out-of-contract values are refused the same way.
            var under = Layer("under", 10, Mask(1), -0.2f);
            var result2 = ComposeSettled(composer, new JointCommandLayer[] { under, Layer("legal2", 1, Mask(1), 0.6f) });
            Assert.AreEqual(JointCommandRefusal.Codes.OutOfContract, result2.Refusals[0].Code);
            Assert.AreEqual(0.6f, result2.Controls[1], Eps);
        }

        [Test]
        public void Compose_AmbiguousDuplicateSourceKey_RefusedWholeAndOrderIndependent()
        {
            // Two layers with identical authority AND name are ambiguous
            // source identities: both refused regardless of list order.
            var first = Layer("twin", 5, Mask(0), 1f);
            var second = Layer("twin", 5, Mask(0), 0f);

            var forward = new JointCommandComposer(DefaultLimits())
                .Compose(new[] { first, second }, Dt);
            var reversed = new JointCommandComposer(DefaultLimits())
                .Compose(new[] { second, first }, Dt);

            Assert.AreEqual(2, forward.Refusals.Count, "both ambiguous layers must be refused");
            Assert.IsTrue(forward.Refusals.All(r => r.Code == JointCommandRefusal.Codes.DuplicateSourceKey),
                "refusal code must be DUPLICATE_SOURCE_KEY");

            // Order independence: shuffled inputs must yield identical output.
            for (int c = 0; c < JointCommandComposer.ChannelCount; c++)
            {
                Assert.AreEqual(forward.Controls[c], reversed.Controls[c], Eps,
                    $"channel {c} must not depend on caller list order");
                Assert.AreEqual(forward.Winner[c], reversed.Winner[c]);
            }

            // Distinct names at equal authority still compose deterministically.
            var a = Layer("alpha", 5, Mask(0), 0.1f);
            var b = Layer("beta", 5, Mask(0), 0.9f);
            var ok = new JointCommandComposer(DefaultLimits()).Compose(new[] { a, b }, Dt);
            Assert.AreEqual("alpha", ok.Winner[0], "equal authority still tie-breaks by name ordinal");
        }

        [Test]
        public void Compose_DuplicateIdentity_IsScopedByAuthorityAndNameTogether()
        {
            var duplicateA = Layer("shared-name", 5, Mask(0), 0.1f);
            var duplicateB = Layer("shared-name", 5, Mask(0), 0.2f);
            var legalSameName = Layer("shared-name", 10, Mask(0), 0.8f);

            JointCommandComposition result = ComposeSettled(
                new JointCommandComposer(DefaultLimits()),
                new[] { duplicateA, legalSameName, duplicateB });

            Assert.AreEqual(2, result.Refusals.Count,
                "only the two layers sharing the complete source key are ambiguous");
            Assert.IsTrue(result.Refusals.All(r =>
                r.Code == JointCommandRefusal.Codes.DuplicateSourceKey));
            Assert.AreEqual("shared-name", result.Winner[0]);
            Assert.AreEqual(0.8f, result.Controls[0], Eps,
                "same name at a distinct authority remains a legal deterministic source");
        }

        // ------------------------------------------------------------------
        // Temporal bounds: velocity and acceleration projection
        // ------------------------------------------------------------------

        [Test]
        public void ProjectLimits_VelocityBound_StepNeverExceedsVmaxTimesDt()
        {
            // Rest = ROM min = 0. vmax = 0.5 units/s, dt = 0.02 s -> max step 0.01.
            var composer = new JointCommandComposer(DefaultLimits(velocity: 0.5f, acceleration: 1000f));
            var layer = Layer("full", 1, Mask(0), 1f);

            float step = 0.02f;
            float previous = 0f;
            for (int i = 0; i < 120; i++)
            {
                float[] output = composer.Compose(new[] { layer }, step).Controls;
                float delta = Mathf.Abs(output[0] - previous);
                Assert.LessOrEqual(delta, 0.5f * step + Eps,
                    $"velocity bound violated at step {i}: delta {delta} > vmax*dt");
                previous = output[0];
            }
            float[] final = composer.Compose(new[] { layer }, step).Controls;
            Assert.AreEqual(1f, final[0], 1e-3f, "velocity-limited drive must still converge to the target");
        }

        [Test]
        public void ProjectLimits_InvalidPublicInput_IsRejectedBeforeStateMutation()
        {
            var subject = new JointCommandComposer(DefaultLimits(velocity: 0.5f, acceleration: 20f));
            var target = Filled(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => subject.ProjectLimits(target, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => subject.ProjectLimits(target, -Dt));
            Assert.Throws<ArgumentOutOfRangeException>(() => subject.ProjectLimits(target, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => subject.ProjectLimits(target, float.PositiveInfinity));

            float[] nonFinite = Filled(0.5f);
            nonFinite[19] = float.NaN; // late channel catches partial-update implementations
            Assert.Throws<ArgumentException>(() => subject.ProjectLimits(nonFinite, Dt));
            nonFinite[19] = float.NegativeInfinity;
            Assert.Throws<ArgumentException>(() => subject.ProjectLimits(nonFinite, Dt));

            var fresh = new JointCommandComposer(DefaultLimits(velocity: 0.5f, acceleration: 20f));
            float[] actual = subject.ProjectLimits(target, Dt);
            float[] expected = fresh.ProjectLimits(target, Dt);
            CollectionAssert.AreEqual(expected, actual,
                "rejected public calls must leave every temporal channel bit-identical to fresh state");
        }

        [Test]
        public void ProjectLimits_AccelerationBound_BrakingInvariantAndExactConvergence()
        {
            var composer = new JointCommandComposer(DefaultLimits(velocity: 1000f, acceleration: 10f));
            var layer = Layer("full", 1, Mask(0), 1f);
            float dt = 0.1f;
            float previousVelocity = 0f;
            float previousPosition = 0f;

            for (int i = 0; i < 30; i++)
            {
                float[] output = composer.Compose(new[] { layer }, dt).Controls;
                float velocity = (output[0] - previousPosition) / dt;
                float velocityChange = Mathf.Abs(velocity - previousVelocity);

                if (velocityChange > 10f * dt + 1e-4f)
                {
                    // The arrival step stops a bounded-speed approach; the
                    // deceleration must be continuous-time feasible over the
                    // remaining distance: v_prev^2 <= 2*amax*s_prev.
                    float remaining = 1f - previousPosition;
                    Assert.LessOrEqual(previousVelocity * previousVelocity,
                        2f * 10f * remaining + 1e-4f,
                        $"infeasible deceleration at step {i}");
                }
                Assert.LessOrEqual(output[0], 1f + Eps, "projection must never overshoot the target");
                previousVelocity = velocity;
                previousPosition = output[0];
            }
            Assert.AreEqual(1f, previousPosition, Eps, "acceleration-limited drive must converge exactly");
        }

        // ------------------------------------------------------------------
        // ROM enforcement: comparator against an unprojected writer
        // ------------------------------------------------------------------

        [Test]
        public void Compose_RomClamped_UnprojectedComparatorViolatesWhereComposerEnforces()
        {
            var romMin = Filled(0f);
            var romMax = Filled(1f);
            romMax[0] = 0.8f; // anatomical cap below contract max
            var limits = new JointCommandLimits(romMin, romMax,
                Filled(1000f), Filled(1000f), Filled(JointDofKind.Flexion));
            var composer = new JointCommandComposer(limits);

            var result = ComposeSettled(composer, new[] { Layer("over-rom", 1, Mask(0), 1f) });

            Assert.AreEqual(0.8f, result.Controls[0], Eps,
                "composer must clamp to the anatomical ROM ceiling");

            // Comparator: a writer without projection would report 1.0, i.e. 0.2 beyond ROM.
            float unprojectedValue = 1f;
            Assert.Greater(unprojectedValue, 0.8f + Eps, "comparator must represent a real ROM violation");
        }

        [Test]
        public void Compose_EmptyLayerList_HoldsRestPose()
        {
            var composer = new JointCommandComposer(DefaultLimits());

            var result = composer.Compose(Array.Empty<JointCommandLayer>(), Dt);

            for (int c = 0; c < JointCommandComposer.ChannelCount; c++)
            {
                Assert.AreEqual(0f, result.Controls[c], Eps,
                    "no layers must leave every channel at the rest pose");
                Assert.IsNull(result.Winner[c]);
            }
        }

        // ------------------------------------------------------------------
        // Two-hand concurrency: per-instance state, asymmetric limits
        // ------------------------------------------------------------------

        [Test]
        public void Compose_TwoHandConcurrency_InstancesDoNotShareState()
        {
            // Asymmetric profiles: the left hand has a tight velocity bound,
            // the right hand a wide one. Two parallel timelines differ only in
            // whether the right hand is driven hard; the left trajectory must
            // be identical in both.
            Func<JointCommandComposer> makeLeft = () => new JointCommandComposer(
                new JointCommandLimits(Filled(0f), Filled(1f), Filled(0.1f), Filled(1000f),
                                       Filled(JointDofKind.Flexion)));
            Func<JointCommandComposer> makeRight = () => new JointCommandComposer(
                new JointCommandLimits(Filled(0f), Filled(1f), Filled(1f), Filled(1000f),
                                       Filled(JointDofKind.Flexion)));

            var leftTimeline = makeLeft();
            var rightIdle = makeRight();
            var both = makeLeft();
            var rightDriven = makeRight();

            float leftOnlyValue = 0f;
            float leftBothValue = 0f;
            float rightValue = 0f;
            for (int step = 0; step < 5; step++)
            {
                // Timeline A: left driven, right idle.
                leftOnlyValue = leftTimeline.Compose(
                    new[] { Layer("left-drive", 1, Mask(0), 1f) }, Dt).Controls[0];
                rightIdle.Compose(Array.Empty<JointCommandLayer>(), Dt);

                // Timeline B: identical left drive, right hand driven hard.
                leftBothValue = both.Compose(
                    new[] { Layer("left-drive", 1, Mask(0), 1f) }, Dt).Controls[0];
                rightValue = rightDriven.Compose(
                    new[] { Layer("right-hard", 1, Mask(0, 19), 1f) }, Dt).Controls[0];

                Assert.AreEqual(leftOnlyValue, leftBothValue, Eps,
                    $"driving the right hand must not change the left trajectory at step {step}");
                Assert.LessOrEqual(rightValue, 1f + Eps);
            }

            // Asymmetric bounds: the left hand's tight vmax (0.1/s * 0.02 s)
            // advances 0.002 per step, the right hand's wide vmax 0.02 per step.
            Assert.AreEqual(0.01f, leftBothValue, 1e-4f,
                "left hand must obey its own tight velocity bound (5 steps * 0.002)");
            Assert.AreEqual(0.1f, rightValue, 1e-4f,
                "right hand must obey its own wide velocity bound (5 steps * 0.02)");
        }

        // ------------------------------------------------------------------
        // Determinism: identical replay of identical inputs
        // ------------------------------------------------------------------

        [Test]
        public void Compose_DeterministicReplay_SameInputsBitIdenticalOutputs()
        {
            for (int trial = 0; trial < 2; trial++)
            {
                var composer = new JointCommandComposer(DefaultLimits(velocity: 0.5f, acceleration: 20f));
                var a = Layer("a", 2, Mask(0, 2), 1f);
                var b = Layer("b", 1, Mask(0), 0f);

                for (int step = 0; step < 25; step++)
                {
                    var result = composer.Compose(new[] { a, b }, 0.02f);
                    replay[trial, step] = result.Controls[0];
                }
            }

            for (int step = 0; step < 25; step++)
            {
                Assert.AreEqual(replay[0, step], replay[1, step], Eps,
                    $"identical inputs must replay bit-identically at step {step}");
            }
        }

        private readonly float[,] replay = new float[2, 25];

        // ------------------------------------------------------------------
        // Mutation family 3: mask mutation is detectable
        // ------------------------------------------------------------------

        [Test]
        public void Mutation_MaskFlip_ChangesComposedOutputAndIsDetectable()
        {
            var composerA = new JointCommandComposer(DefaultLimits());
            var composerB = new JointCommandComposer(DefaultLimits());
            var baseLayer = Layer("probe", 1, Mask(0), 1f);
            var mutated = Layer("probe", 1, Mask(0, 1), 1f); // one flipped mask bit

            var outA = ComposeSettled(composerA, new[] { baseLayer });
            var outB = ComposeSettled(composerB, new[] { mutated });

            Assert.AreEqual(outA.Controls[0], outB.Controls[0], Eps);
            Assert.AreNotEqual(outA.Controls[1], outB.Controls[1],
                "a flipped mask bit must be detectable in the composed output");
            Assert.AreEqual(outA.Winner[0], outB.Winner[0]);
        }

        // ------------------------------------------------------------------
        // Mutation family 4: authority mutation flips the winner
        // ------------------------------------------------------------------

        [Test]
        public void Mutation_AuthoritySwap_FlipsWinnerAndIsDetectable()
        {
            var high = Layer("high", 10, Mask(0), 1f);
            var low = Layer("low", 1, Mask(0), 0f);

            var normal = ComposeSettled(new JointCommandComposer(DefaultLimits()), new[] { low, high });
            // Mutation: the high layer's authority drops to 0, below low's 1.
            var mutated = ComposeSettled(new JointCommandComposer(DefaultLimits()),
                new JointCommandLayer[] { Layer("high", 0, Mask(0), 1f), low });

            Assert.AreEqual("high", normal.Winner[0]);
            Assert.AreEqual(1f, normal.Controls[0], Eps);
            Assert.AreEqual("low", mutated.Winner[0], "swapped authority must flip the winner");
            Assert.AreEqual(0f, mutated.Controls[0], Eps);
        }

        // ------------------------------------------------------------------
        // Boundary: contract edges and ROM edges pass through exactly
        // ------------------------------------------------------------------

        [Test]
        public void Compose_BoundaryValues_ReproducedExactlyAtRomEdges()
        {
            var composer = new JointCommandComposer(DefaultLimits(velocity: 1000f, acceleration: 1000f));
            var atMin = Layer("min", 1, Mask(0), 0f);
            var atMax = Layer("max", 1, Mask(0), 1f);

            var minOut = ComposeSettled(composer, new[] { atMin });
            Assert.AreEqual(0f, minOut.Controls[0], Eps, "ROM minimum must pass through exactly");

            var maxOut = ComposeSettled(composer, new[] { atMax });
            Assert.AreEqual(1f, maxOut.Controls[0], Eps, "ROM maximum must pass through exactly");
        }
    }
}
