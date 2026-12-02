using System;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H09-102 targeted EditMode tests: deterministic synthetic simulation
    /// of grasp constraint, friction, inertia, slip and drop. All values are
    /// labelled simulation observations; no real-force claims.
    /// </summary>
    public class GLMH09102Tests
    {
        private static GraspPhysicsConfig Cfg(float mass = 0.2f, float friction = 0.8f, float maxSlip = 0.01f) =>
            new GraspPhysicsConfig
            {
                FrictionCoefficient = friction,
                MassKg = mass,
                GravityMetresPerS2 = 9.81f,
                MaxSlipMetres = maxSlip,
                SizeMetres = 0.05f,
            };

        [Test]
        public void Acquire_RequiresRegisteredConfig()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            Assert.IsFalse(rt.BeginSyntheticHold(7, FingerContactHand.Left, 1.0, 1f),
                "unregistered fixture cannot be held");

            rt.Register(7, Cfg());
            Assert.IsTrue(rt.BeginSyntheticHold(7, FingerContactHand.Left, 1.0, 1f));
            Assert.IsTrue(rt.IsHeld(7));
            Assert.AreEqual(GraspLossKind.None, rt.Step(7, Vector3.zero, 0.016f, 1.1));
        }

        [Test]
        public void StrongFrictionHold_NoSlip_NoLoss()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(1, Cfg(mass: 0.2f, friction: 0.8f)); // grip = 30*0.8 = 24N >> 1.96N demand
            rt.BeginSyntheticHold(1, FingerContactHand.Right, 1.0, 1f);

            double t = 1.0;
            for (int i = 0; i < 60; i++)
            {
                t += 0.016;
                Assert.AreEqual(GraspLossKind.None, rt.Step(1, Vector3.zero, 0.016f, t),
                    "a well-matched grip never slips");
            }
            var d = rt.Diagnostics(1);
            Assert.AreEqual(0f, d.SlipMetres, 1e-6f);
            Assert.AreEqual(0.2f * 9.81f, d.HoldForceDemandN, 1e-3f, "demand is mass x gravity");
            Assert.AreEqual(30f * 0.8f, d.GripForceAvailableN, 1e-3f, "available is squeeze x friction");
        }

        [Test]
        public void WeakGrip_SlipsAndDrops()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(2, Cfg(mass: 0.5f, friction: 0.05f, maxSlip: 0.005f)); // grip = 30*0.05 = 1.5N < 4.9N demand
            Assert.IsTrue(rt.BeginSyntheticHold(2, FingerContactHand.Left, 1.0, 1f), "hold must establish");
            Assert.IsTrue(rt.IsHeld(2), "episode must exist after BeginHold");

            double t = 1.0;
            GraspLossKind loss = GraspLossKind.None;
            for (int i = 0; i < 200 && loss == GraspLossKind.None; i++)
            {
                t += 0.016;
                loss = rt.Step(2, Vector3.zero, 0.016f, t);
            }

            // Loss kind is the primary assertion; diagnostics become default
            // once the episode is removed, so they are read conditionally.
            Assert.AreEqual(GraspLossKind.SlipOut, loss, $"log: [{string.Join(" | ", rt.Log)}]");
            Assert.IsFalse(rt.IsHeld(2));
            StringAssert.Contains("slip", rt.Log[rt.Log.Count - 1]);
        }

        [Test]
        public void InertialMotion_IncreasesDemandAndSlip()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            // grip = 30*0.08 = 2.4N: above the 1.96N gravity demand at rest,
            // below the inertial demand once the object moves at 5 m/s.
            rt.Register(3, Cfg(mass: 0.2f, friction: 0.08f));
            rt.BeginSyntheticHold(3, FingerContactHand.Left, 1.0, 1f);

            var still = rt.Diagnostics(3).HoldForceDemandN;
            Assert.AreEqual(GraspLossKind.None, rt.Step(3, Vector3.zero, 0.016f, 1.05),
                "at rest the grip holds");

            rt.Step(3, new Vector3(5f, 0, 0), 0.016f, 1.1);
            var moving = rt.Diagnostics(3).HoldForceDemandN;

            Assert.Greater(moving, still, "simulated inertial motion raises the demand");
            Assert.Greater(rt.Diagnostics(3).SlipMetres, 0f, "excess demand shears the object (slip proxy)");
        }

        [Test]
        public void Cancel_IsDrop_Up_IsRelease()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(4, Cfg());
            rt.Register(5, Cfg());
            rt.BeginSyntheticHold(4, FingerContactHand.Left, 1.0, 1f);
            rt.BeginSyntheticHold(5, FingerContactHand.Right, 1.0, 1f);

            Assert.AreEqual(GraspLossKind.Cancelled, rt.EndHold(4, FingerContactEventType.Cancel, 1.5));
            Assert.AreEqual(GraspLossKind.Released, rt.EndHold(5, FingerContactEventType.Up, 1.5));
            StringAssert.Contains("drop", rt.Log[rt.Log.Count - 2], "cancel is labelled a drop");
            StringAssert.Contains("released", rt.Log[rt.Log.Count - 1]);
            Assert.IsFalse(rt.IsHeld(4));
            Assert.IsFalse(rt.IsHeld(5));
        }

        [Test]
        public void Step_Validation_AndEndHoldOnFreeObject()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            Assert.AreEqual(GraspLossKind.None, rt.Step(99, Vector3.zero, 0.016f, 1.0),
                "stepping a free object is a no-op None");
            Assert.AreEqual(GraspLossKind.None, rt.EndHold(99, FingerContactEventType.Up, 1.0),
                "ending a free object is a no-op");
            rt.Register(6, Cfg());
            rt.BeginSyntheticHold(6, FingerContactHand.Left, 1.0, 1f);
            Assert.Throws<ArgumentException>(() => rt.Step(6, Vector3.zero, 0f, 1.1),
                "dt must be positive");
            Assert.Throws<ArgumentException>(() => rt.Step(6, Vector3.zero, float.NaN, 1.1),
                "dt must be finite");
            Assert.Throws<ArgumentException>(() => rt.EndHold(6, FingerContactEventType.Held, 1.2),
                "only Up/Cancel are terminals");
        }
        // ------------------------------------------------------------------
        // Rework r2: finite-only registration + owner-transition authority
        // ------------------------------------------------------------------

        [Test]
        public void R2_Register_RejectsNonFiniteValues()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            Assert.Throws<ArgumentException>(() => rt.Register(1, Cfg(mass: float.NaN)));
            Assert.Throws<ArgumentException>(() => rt.Register(1, Cfg(mass: float.PositiveInfinity)));
            Assert.Throws<ArgumentException>(() => rt.Register(1, Cfg(friction: float.NaN)));
            Assert.Throws<ArgumentException>(() => rt.Register(1, Cfg(friction: float.NegativeInfinity)));
            Assert.Throws<ArgumentException>(() => rt.Register(1, Cfg(maxSlip: float.NaN)));
            Assert.Throws<ArgumentException>(() => rt.Register(1, Cfg(mass: 0.2f, friction: float.PositiveInfinity)));
            // A valid config registers after all refusals.
            rt.Register(1, Cfg());
            Assert.IsTrue(rt.BeginSyntheticHold(1, FingerContactHand.Left, 1.0, 1f));
        }

        [Test]
        public void R2_BeginHold_DoesNotOverwriteAnOpenEpisode()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(2, Cfg());
            Assert.IsTrue(rt.BeginSyntheticHold(2, FingerContactHand.Left, 1.0, 1f));
            Assert.IsFalse(rt.BeginSyntheticHold(2, FingerContactHand.Right, 1.5, 1f),
                "a second acquire without a confirmed terminal must not overwrite the episode");
            Assert.IsTrue(rt.IsHeld(2));
        }

        [Test]
        public void R2_OwnerTransitions_DriveTheSimulatorEpisodes()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(3, Cfg(mass: 0.2f, friction: 0.8f));

            ulong seq = 0;
            GraspTransition Acquire() => new GraspTransition
            {
                Type = GraspTransitionType.GraspAcquired, ObjectId = 3,
                OwnerHand = FingerContactHand.Left, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Thumb, FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = 1.0, TransitionSequence = ++seq,
            };
            GraspTransition Release() => new GraspTransition
            {
                Type = GraspTransitionType.GraspReleased, ObjectId = 3,
                OwnerHand = FingerContactHand.Left, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Thumb, FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = 2.0, TransitionSequence = ++seq,
            };

            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { Acquire() }, 1f));
            Assert.IsTrue(rt.IsHeld(3));

            // A duplicate acquire changes nothing (episode already open).
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { Acquire() }, 1f));
            Assert.IsTrue(rt.IsHeld(3));

            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { Release() }, 1f));
            Assert.IsFalse(rt.IsHeld(3));
        }

        [Test]
        public void R2_OwnerCancel_MarksTheDrop()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(4, Cfg());
            rt.ConsumeOwnerTransitions(new[]
            {
                new GraspTransition { Type = GraspTransitionType.GraspAcquired, ObjectId = 4,
                    OwnerHand = FingerContactHand.Right, HasOwner = true,
                    ParticipatingFingers = new[] { FingerContactFinger.Index },
                    Mode = GraspMode.Pinch, Time = 1.0, TransitionSequence = 1 },
            }, 1f);
            rt.ConsumeOwnerTransitions(new[]
            {
                new GraspTransition { Type = GraspTransitionType.GraspCancelled, ObjectId = 4,
                    OwnerHand = FingerContactHand.Right, HasOwner = true,
                    ParticipatingFingers = System.Array.Empty<FingerContactFinger>(),
                    Mode = GraspMode.Pinch, Time = 1.5, TransitionSequence = 2 },
            }, 1f);
            Assert.IsFalse(rt.IsHeld(4));
            StringAssert.Contains("drop", rt.Log[rt.Log.Count - 1]);
        }

        [Test]
        public void R3_DefaultRuntime_ForbidsRawSyntheticStarts()
        {
            var rt = new GLMH09102Runtime(); // production: owner stream only
            rt.Register(9, Cfg());
            Assert.Throws<InvalidOperationException>(() =>
                rt.BeginSyntheticHold(9, FingerContactHand.Left, 1.0, 1f),
                "raw starts must be forbidden on the default (production) runtime");
            Assert.IsFalse(rt.IsHeld(9), "no episode may open outside the owner path");
        }

        [Test]
        public void R3_ExplicitSyntheticRuntime_OpensAndLabels()
        {
            var rt = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            rt.Register(9, Cfg());
            Assert.IsTrue(rt.BeginSyntheticHold(9, FingerContactHand.Left, 1.0, 1f));
            Assert.IsTrue(rt.IsHeld(9));
            StringAssert.Contains("[SYNTHETIC]", rt.Log[rt.Log.Count - 1],
                "synthetic starts must be labelled for ownership separation");
        }

        [Test]
        public void R3_ReplayIdentity_SyntheticMatchesOwnerPath()
        {
            // Same fixture, same aperture, same step profile: the isolated
            // synthetic path and the authorized owner path must produce
            // IDENTICAL diagnostics and loss outcomes.
            var synthetic = new GLMH09102Runtime(allowRawSyntheticStarts: true);
            var owner = new GLMH09102Runtime();
            synthetic.Register(11, Cfg(mass: 0.3f, friction: 0.05f)); // grip 1.2N < demand 2.94N: guaranteed SlipOut branch
            owner.Register(11, Cfg(mass: 0.3f, friction: 0.05f));

            Assert.IsTrue(synthetic.BeginSyntheticHold(11, FingerContactHand.Left, 1.0, 0.8f));
            owner.ConsumeOwnerTransitions(new[]
            {
                new GraspTransition { Type = GraspTransitionType.GraspAcquired, ObjectId = 11,
                    OwnerHand = FingerContactHand.Left, HasOwner = true,
                    ParticipatingFingers = new[] { FingerContactFinger.Index },
                    Mode = GraspMode.Pinch, Time = 1.0, TransitionSequence = 1 },
            }, 0.8f);

            double t = 1.0;
            var lastLoss = GraspLossKind.None;
            for (int i = 0; i < 90; i++)
            {
                t += 0.016;
                var v = new Vector3(0f, 0f, -0.35f); // dragging: both must slip out
                var kS = synthetic.Step(11, v, 0.016f, t);
                var kO = owner.Step(11, v, 0.016f, t);
                Assert.AreEqual(kO, kS, "loss kind must match frame-by-frame");
                if (kO != GraspLossKind.None) lastLoss = kO;
            }
            var ds = synthetic.Diagnostics(11);
            var dO = owner.Diagnostics(11);
            Assert.AreEqual(dO.HoldForceDemandN, ds.HoldForceDemandN, 1e-5f);
            Assert.AreEqual(dO.GripForceAvailableN, ds.GripForceAvailableN, 1e-5f);
            Assert.AreEqual(dO.SlipMetres, ds.SlipMetres, 1e-5f);
            Assert.AreEqual(GraspLossKind.SlipOut, lastLoss,
                "owner path must have slipped out during the drag profile");
            Assert.IsFalse(owner.IsHeld(11));
            Assert.IsFalse(synthetic.IsHeld(11));
        }

        [Test]
        public void R4_StaleTerminalAfterReacquisition_DoesNotCloseNewEpisode()
        {
            var rt = new GLMH09102Runtime(); // owner path only
            rt.Register(20, Cfg(mass: 0.2f, friction: 0.8f));
            GraspTransition T(GraspTransitionType type, ulong seq, double t) => new GraspTransition
            {
                Type = type, ObjectId = 20, OwnerHand = FingerContactHand.Left, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = t, TransitionSequence = seq,
            };

            // Episode A: acquire (seq 1) then release (seq 2) closes it.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 1, 1.0) }, 1f));
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 2, 1.5) }, 1f));
            Assert.IsFalse(rt.IsHeld(20));

            // Episode B: reacquire (seq 4).
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 4, 3.0) }, 1f));
            Assert.IsTrue(rt.IsHeld(20));

            // Stale re-delivery of the OLD release (seq 2/3 <= acquire 4) must be refused.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 2, 3.1) }, 1f),
                "a re-delivered terminal from a previous episode must not close the reacquired episode");
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspCancelled, 3, 3.2) }, 1f),
                "a stale cancel must not drop the reacquired episode either");
            Assert.IsTrue(rt.IsHeld(20), "the new episode survives stale terminals");
            StringAssert.Contains("stale sequence", rt.Log[rt.Log.Count - 1]);

            // A genuinely newer terminal still closes it (Host authority unchanged).
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 5, 3.5) }, 1f));
            Assert.IsFalse(rt.IsHeld(20));
        }

        [Test]
        public void R4_TerminalForUnheldObject_IsStillSilentlyIgnored()
        {
            var rt = new GLMH09102Runtime();
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[]
            {
                new GraspTransition { Type = GraspTransitionType.GraspReleased, ObjectId = 30,
                    OwnerHand = FingerContactHand.Left, HasOwner = true,
                    ParticipatingFingers = System.Array.Empty<FingerContactFinger>(),
                    Mode = GraspMode.Pinch, Time = 1.0, TransitionSequence = 9 },
            }, 1f));
            Assert.IsFalse(rt.IsHeld(30));
        }

        [Test]
        public void R5_RedeliveredAcquireAfterTerminal_DoesNotReopenConsumedEpisode()
        {
            var rt = new GLMH09102Runtime(); // owner path only
            rt.Register(21, Cfg(mass: 0.2f, friction: 0.8f));
            GraspTransition T(GraspTransitionType type, ulong seq, double t) => new GraspTransition
            {
                Type = type, ObjectId = 21, OwnerHand = FingerContactHand.Left, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = t, TransitionSequence = seq,
            };

            // Episode consumed: acquire(1) → release(2). The downstream
            // watermark must retain the consumed sequences.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 1, 1.0) }, 1f));
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 2, 1.5) }, 1f));
            Assert.IsFalse(rt.IsHeld(21));

            // Codex r5 defect: re-delivery of the SAME acquire(1) — _held is
            // empty and the consumed episode must NOT reopen.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 1, 2.0) }, 1f),
                "a re-delivered acquire for an already-consumed episode must not reopen it");
            Assert.IsFalse(rt.IsHeld(21));
            StringAssert.Contains("duplicate/out-of-order", rt.Log[rt.Log.Count - 1]);

            // Out-of-order (older than watermark) acquires are refused too.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 0, 2.1) }, 1f));
            Assert.IsFalse(rt.IsHeld(21));

            // A genuinely newer acquire (3 > 2) opens a fresh episode normally.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 3, 2.5) }, 1f));
            Assert.IsTrue(rt.IsHeld(21));

            // And its own terminal still closes it.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 4, 3.0) }, 1f));
            Assert.IsFalse(rt.IsHeld(21));

            // Replay of the fresh acquire(3) after its release(4): refused.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 3, 3.1) }, 1f),
                "the second episode's acquire is also consumed exactly once");
            Assert.IsFalse(rt.IsHeld(21));
        }

        [Test]
        public void R5_TerminalsAdvanceWatermarkAgainstLateAcquireReplays()
        {
            var rt = new GLMH09102Runtime();
            rt.Register(22, Cfg(mass: 0.2f, friction: 0.8f));
            GraspTransition T(GraspTransitionType type, ulong seq, double t) => new GraspTransition
            {
                Type = type, ObjectId = 22, OwnerHand = FingerContactHand.Right, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = t, TransitionSequence = seq,
            };

            // acquire(5) → cancel(6): both consumed, watermark = 6.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 5, 1.0) }, 1f));
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspCancelled, 6, 1.5) }, 1f));
            Assert.IsFalse(rt.IsHeld(22));

            // A late acquire(6) (equal to watermark) must NOT pass the
            // strictly-newer gate.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 6, 2.0) }, 1f));
            Assert.IsFalse(rt.IsHeld(22));
        }

        [Test]
        public void R6_TerminalForUnheldObject_RecordsOrderingWithoutEpisodeChange()
        {
            var rt = new GLMH09102Runtime();
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[]
            {
                new GraspTransition { Type = GraspTransitionType.GraspReleased, ObjectId = 30,
                    OwnerHand = FingerContactHand.Left, HasOwner = true,
                    ParticipatingFingers = System.Array.Empty<FingerContactFinger>(),
                    Mode = GraspMode.Pinch, Time = 1.0, TransitionSequence = 9 },
            }, 1f));
            Assert.IsFalse(rt.IsHeld(30), "a terminal for an unheld object closes nothing");
            StringAssert.Contains("terminal ordering recorded", rt.Log[rt.Log.Count - 1],
                "r6: the observed ordering is recorded even though no hold closed");

            // Re-delivery of the same terminal: no double record, no change.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[]
            {
                new GraspTransition { Type = GraspTransitionType.GraspReleased, ObjectId = 30,
                    OwnerHand = FingerContactHand.Left, HasOwner = true,
                    ParticipatingFingers = System.Array.Empty<FingerContactFinger>(),
                    Mode = GraspMode.Pinch, Time = 1.2, TransitionSequence = 9 },
            }, 1f));
            Assert.IsFalse(rt.IsHeld(30));
            StringAssert.Contains("already consumed", rt.Log[rt.Log.Count - 1]);
        }

        [Test]
        public void R6_TerminalBeforeAcquire_RecordsOrderingAndBlocksGhostEpisode()
        {
            var rt = new GLMH09102Runtime(); // owner path only
            rt.Register(23, Cfg(mass: 0.2f, friction: 0.8f));
            GraspTransition T(GraspTransitionType type, ulong seq, double t) => new GraspTransition
            {
                Type = type, ObjectId = 23, OwnerHand = FingerContactHand.Left, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = t, TransitionSequence = seq,
            };

            // Codex r6 defect scenario: the terminal(2) arrives FIRST while
            // the object is registered but unheld. The ordering must be
            // recorded independently of whether a hold can close.
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 2, 1.0) }, 1f));
            Assert.IsFalse(rt.IsHeld(23));
            StringAssert.Contains("terminal ordering recorded", rt.Log[rt.Log.Count - 1]);

            // The late-first OLD acquire(1) must NOT open a ghost episode:
            // its ordering is already superseded by the observed terminal(2).
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 1, 1.5) }, 1f),
                "a late-first acquire older than the observed terminal ordering must not open a ghost episode");
            Assert.IsFalse(rt.IsHeld(23));
            StringAssert.Contains("duplicate/out-of-order", rt.Log[rt.Log.Count - 1]);

            // A valid NEXT acquire (strictly newer than everything observed)
            // opens a fresh episode normally.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 3, 2.0) }, 1f));
            Assert.IsTrue(rt.IsHeld(23));

            // Ownership authority unchanged: re-consuming the identical
            // acquire changes nothing (read-only consumption of the stream).
            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 3, 2.0) }, 1f),
                "re-consuming the same acquire is an idempotent no-op");
            Assert.IsTrue(rt.IsHeld(23), "the open episode survives the idempotent re-consume");

            // And the episode's own newer terminal still closes it.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspReleased, 4, 2.5) }, 1f));
            Assert.IsFalse(rt.IsHeld(23));
        }

        [Test]
        public void R6_ZeroSequenceTransitions_AreRefusedAsUntrusted()
        {
            var rt = new GLMH09102Runtime();
            rt.Register(24, Cfg(mass: 0.2f, friction: 0.8f));
            GraspTransition T(GraspTransitionType type, ulong seq, double t) => new GraspTransition
            {
                Type = type, ObjectId = 24, OwnerHand = FingerContactHand.Right, HasOwner = true,
                ParticipatingFingers = new[] { FingerContactFinger.Index },
                Mode = GraspMode.Pinch, Time = t, TransitionSequence = seq,
            };

            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 0, 1.0) }, 1f),
                "a zero sequence is not a trusted owner transition");
            Assert.IsFalse(rt.IsHeld(24));
            StringAssert.Contains("untrusted zero sequence", rt.Log[rt.Log.Count - 1]);

            Assert.AreEqual(0, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspCancelled, 0, 1.5) }, 1f),
                "a zero-sequence terminal is equally untrusted");
            StringAssert.Contains("untrusted zero sequence", rt.Log[rt.Log.Count - 1]);

            // After the refusals a genuine nonzero acquire still opens.
            Assert.AreEqual(1, rt.ConsumeOwnerTransitions(new[] { T(GraspTransitionType.GraspAcquired, 1, 2.0) }, 1f));
            Assert.IsTrue(rt.IsHeld(24));
        }
    }
}
