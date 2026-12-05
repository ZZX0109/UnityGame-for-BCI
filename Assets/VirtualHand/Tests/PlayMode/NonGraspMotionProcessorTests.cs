// GLM-H08-111: bounded non-grasp motion (push/slide/constrained pull).
// Spec-mandated coverage: degenerate/reversed normals, kinematic and
// missing rigidbodies, contact loss within one physics step, object
// reset, off-axis pull refusal, force caps, and the ownership contract
// (IsOwner stays FALSE through every path — no grasp is established).
// Run as EditMode: the processor is deterministic math + gating; no
// physics stepping is required to prove the bounded-command contract.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.NonGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class NonGraspMotionProcessorTests
    {
        static ulong _seq;

        static FingerContactEvent Ev(FingerContactEventType type,
            FingerContactHand hand, FingerContactFinger finger, int objectId,
            Vector3 normal, double t, Vector3 point = default)
        {
            _seq++;
            return new FingerContactEvent
            {
                Type = type, Hand = hand, Finger = finger, ObjectId = objectId,
                Point = point, Normal = normal, Time = t,
                Sequence = _seq, TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = FingerContactCancelReason.None,
            };
        }

        static NonGraspMotionProcessor ProcessorWithContact(
            NonGraspMotionTargetProfile profile, out Vector3 normal)
        {
            normal = Vector3.up;
            var p = new NonGraspMotionProcessor(profile);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, profile.ObjectId, normal, 1.0),
            });
            return p;
        }

        // ---- unit: normal degeneracy / reversal --------------------------

        [Test]
        public void Push_DegenerateNormal_IsRefused()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out _);
            // overwrite the active normal with a degenerate one
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.zero, 2.0),
            });
            p.SetUserDisplacement(new Vector3(0f, 0.01f, 0f));
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Refusal, Is.EqualTo(NonGraspMotionRefusal.DegenerateNormal));
            Assert.That(cmd.Force, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void Push_AgainstNormal_IsRefusedAndCapped_WhenAlong()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal);
            // displacement AGAINST the normal: refused
            p.SetUserDisplacement(-normal * 0.01f);
            var refused = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(refused.Refusal, Is.EqualTo(NonGraspMotionRefusal.ReversedNormal));
            Assert.That(refused.Force, Is.EqualTo(Vector3.zero));

            // displacement ALONG the normal: bounded by MaxForceN
            p.SetUserDisplacement(normal * 100f); // 400 N unbounded; cap 10
            var capped = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(capped.Force.magnitude,
                Is.EqualTo(profile.MaxForceN).Within(1e-4f),
                "the force cap bounds the push regardless of displacement");
            Assert.That(Vector3.Dot(capped.Force, normal), Is.GreaterThan(0f));
        }

        // ---- unit: slide strips the normal component ---------------------

        [Test]
        public void Slide_NeverPushesThroughTheNormal()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal);
            // displacement ALONG the normal only: the tangent projection is
            // zero, so the slide command carries no force
            p.SetUserDisplacement(normal * 0.05f);
            var cmd = p.Step(NonGraspMotionKind.Slide, null);
            Assert.That(cmd.Force.magnitude, Is.LessThan(1e-6f),
                "a purely normal displacement must not slide");
        }

        // ---- unit: constrained pull axis gating --------------------------

        [Test]
        public void Pull_OffAxis_IsRefused()
        {
            var profile = new NonGraspMotionTargetProfile(1)
            { LocalPullAxis = new Vector3(0f, 0f, 1f) };
            var p = ProcessorWithContact(profile, out _);
            var go = new GameObject("drawer");
            go.transform.rotation = Quaternion.identity;
            try
            {
                // mostly sideways along world X: off the declared Z axis
                p.SetUserDisplacement(new Vector3(0.2f, 0f, 0.01f));
                var cmd = p.Step(NonGraspMotionKind.ConstrainedPull, go.transform);
                Assert.That(cmd.Refusal, Is.EqualTo(NonGraspMotionRefusal.OffAxis));
                Assert.That(cmd.Force, Is.EqualTo(Vector3.zero));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void Pull_AlongAxis_FollowsSignedAxis_AndCapped()
        {
            var profile = new NonGraspMotionTargetProfile(1)
            { LocalPullAxis = new Vector3(0f, 0f, 1f) };
            var p = ProcessorWithContact(profile, out _);
            var go = new GameObject("drawer");
            try
            {
                p.SetUserDisplacement(new Vector3(0f, 0f, 100f)); // cap 15 N
                var pull = p.Step(NonGraspMotionKind.ConstrainedPull, go.transform);
                Assert.That(pull.Refusal, Is.EqualTo(NonGraspMotionRefusal.None));
                Assert.That(pull.Force.magnitude,
                    Is.EqualTo(profile.MaxPullForceN).Within(1e-4f));
                Assert.That(Vector3.Dot(pull.Force, Vector3.forward), Is.GreaterThan(0f));

                // pushing back: the sign follows the displacement
                p.SetUserDisplacement(new Vector3(0f, 0f, -100f));
                var pushBack = p.Step(NonGraspMotionKind.ConstrainedPull, go.transform);
                Assert.That(Vector3.Dot(pushBack.Force, Vector3.forward), Is.LessThan(0f));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void Pull_WithoutAxis_IsRefused()
        {
            var profile = new NonGraspMotionTargetProfile(1); // no LocalPullAxis
            var p = ProcessorWithContact(profile, out _);
            p.SetUserDisplacement(Vector3.forward * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.ConstrainedPull, null);
            Assert.That(cmd.Refusal, Is.EqualTo(NonGraspMotionRefusal.NoPullAxis));
        }

        // ---- unit: rigidbody gating ---------------------------------------

        [Test]
        public void KinematicOrMissingRigidbody_IsNotApplicable()
        {
            var go = new GameObject("kinematic body");
            try
            {
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                Assert.That(NonGraspMotionProcessor.CanApplyTo(rb), Is.False,
                    "kinematic bodies refuse forces");

                Assert.That(NonGraspMotionProcessor.CanApplyTo(null), Is.False,
                    "a missing body refuses forces");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }

            // separate GameObject: AddComponent<Rigidbody> returns null when
            // the component already exists on the same object
            var go2 = new GameObject("dynamic body");
            try
            {
                var dynamic = go2.AddComponent<Rigidbody>();
                dynamic.isKinematic = false;
                Assert.That(NonGraspMotionProcessor.CanApplyTo(dynamic), Is.True,
                    "dynamic bodies accept the bounded force");
            }
            finally { UnityEngine.Object.DestroyImmediate(go2); }
        }

        // ---- unit: contact loss stops within ONE step ---------------------

        [Test]
        public void ContactLoss_NextStepIsTerminatingZero()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal);
            p.SetUserDisplacement(normal * 0.01f);
            var active = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(active.Force.magnitude, Is.GreaterThan(0f),
                "precondition: an active episode produces force");

            // Up: the episode ends; the NEXT step terminates with zero force
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, normal, 2.0),
            });
            p.SetUserDisplacement(normal * 0.01f);
            var stopped = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(stopped.Terminates, Is.True,
                "after contact loss the step terminates");
            Assert.That(stopped.Force, Is.EqualTo(Vector3.zero),
                "a terminating step applies zero force (one-step stop)");
            Assert.That(stopped.Refusal, Is.EqualTo(NonGraspMotionRefusal.NoContact));
        }

        [Test]
        public void Cancel_StopsWithinOneStep()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Cancel, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, normal, 2.0),
            });
            p.SetUserDisplacement(normal * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Slide, null);
            Assert.That(cmd.Terminates, Is.True);
            Assert.That(cmd.Force, Is.EqualTo(Vector3.zero));
            Assert.That(p.HasActiveContact, Is.False);
        }

        // ---- unit: object reset / out-of-band cancel -----------------------

        [Test]
        public void CancelOnLoss_ClearsAndStops()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal);
            Assert.That(p.HasActiveContact, Is.True);

            p.CancelOnLoss(); // e.g. the object was reset/teleported
            Assert.That(p.HasActiveContact, Is.False);
            p.SetUserDisplacement(normal * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Terminates, Is.True);
            Assert.That(cmd.Force, Is.EqualTo(Vector3.zero));
        }

        // ---- unit: non-finite input refused --------------------------------

        // ---- r4 (review): the contact point drives the command -------------

        [Test]
        public void Command_CarriesTheConfirmedContactPoint_NotTheOrigin()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var contactPoint = new Vector3(0.3f, -0.12f, 0.44f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, contactPoint),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            var push = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(push.Position, Is.EqualTo(contactPoint),
                "the command acts at the CONFIRMED contact point, not the origin");

            // a confirmed Held refreshes the contact point too
            var heldPoint = new Vector3(0.31f, -0.11f, 0.45f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 2.0, heldPoint),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            var slide = p.Step(NonGraspMotionKind.Slide, null);
            Assert.That(slide.Position, Is.EqualTo(heldPoint),
                "a confirmed Held refreshes the applied contact point");

            // unconfirmed Contact must NOT move the point
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Contact, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 1, Vector3.up, 3.0,
                    new Vector3(99f, 99f, 99f)),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            var pull = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(pull.Position, Is.EqualTo(heldPoint),
                "a raw pre-debounce Contact never repositions the command");
        }

        [Test]
        public void AddForceAtPositionSeam_AppliesAtTheContactPoint()
        {
            // The spec physics seam: AddForceAtPosition(force, position) —
            // the applied force must ACT at the confirmed contact point so
            // the torque is physical. This proves the trace is positional.
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var contactPoint = new Vector3(0.25f, 0.05f, -0.1f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, contactPoint),
            });

            var go = new GameObject("pushed body");
            go.transform.position = new Vector3(0f, 0f, 0f);
            try
            {
                var rb = go.AddComponent<Rigidbody>();
                p.SetUserDisplacement(Vector3.up * 0.01f);
                var cmd = p.Step(NonGraspMotionKind.Push, go.transform);
                Assert.That(cmd.Force.magnitude, Is.GreaterThan(0f));
                Assert.That(NonGraspMotionProcessor.CanApplyTo(rb), Is.True);

                // THE SEAM (the only caller-side application):
                rb.AddForceAtPosition(cmd.Force, cmd.Position);
                // the contact point was NOT the origin and NOT the body
                // centre: the force acts with a real offset arm
                Assert.That(cmd.Position, Is.Not.EqualTo(Vector3.zero),
                    "the command must not fall back to the world origin");
                Assert.That(cmd.Position, Is.EqualTo(contactPoint));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        // ---- r2 (review): Contact is raw pre-debounce ----------------------

        [Test]
        public void ContactTypeAlone_NeverQualifiesForForce()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            // a raw Contact event (debounce pending) is NOT a Down
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Contact, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0),
            });
            Assert.That(p.HasActiveContact, Is.False,
                "raw pre-debounce Contact must not establish contact");
            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Terminates, Is.True,
                "without a Down the episode never started");
            Assert.That(cmd.Force, Is.EqualTo(Vector3.zero),
                "no force may be issued before the confirmed Down");
        }

        // ---- r3 (review): per-finger CONFIRMED membership gates the normal -

        [Test]
        public void UnconfirmedFingerContact_CannotOverwriteConfirmedNormal()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal); // Index Down: up
            // a DIFFERENT, unconfirmed finger reports raw Contact with a
            // hijacked diagonal normal - it must not steer the forces
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Contact, FingerContactHand.Right,
                    FingerContactFinger.Middle, 1,
                    new Vector3(1f, 1f, 0f).normalized, 2.0),
            });
            p.SetUserDisplacement(normal * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            // drive*gain = 0.01 * 400, under the 10 N cap
            Assert.That(cmd.Force, Is.EqualTo(normal * 4f).Within(1e-3f),
                "the confirmed Index normal must drive the push untouched");
        }

        [Test]
        public void HeldFromUnknownFinger_CannotRefreshNormal()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal); // Index Down: up
            // a Held from a finger that NEVER confirmed Down (not in
            // _contacts) must not refresh the active normal
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Right,
                    FingerContactFinger.Middle, 1,
                    new Vector3(1f, 1f, 0f).normalized, 2.0),
            });
            p.SetUserDisplacement(normal * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Force, Is.EqualTo(normal * 4f).Within(1e-3f),
                "a non-member finger's Held must not change force direction");
        }

        [Test]
        public void HeldFromConfirmedMember_StillRefreshesNormal()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal); // Index Down: up
            var moved = new Vector3(1f, 1f, 0f).normalized;
            // the CONFIRMED finger itself moving on the surface: legit refresh
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, moved, 2.0),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            float drive = 0.01f * Vector3.Dot(Vector3.up, moved);
            Assert.That(cmd.Force, Is.EqualTo(moved * Mathf.Min(drive * 400f, 10f))
                .Within(1e-3f),
                "the member finger's Held refreshes the normal normally");
        }

        // ---- r2 (review): displacement is consumed -------------------------

        [Test]
        public void Displacement_IsConsumedByStep_NoRepeatedFreeForce()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out var normal);
            p.SetUserDisplacement(normal * 0.01f);
            var first = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(first.Force.magnitude, Is.GreaterThan(0f),
                "precondition: the first step applies the bounded force");

            // NO new displacement: the stale delta must not drive again
            var second = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(second.Force, Is.EqualTo(Vector3.zero),
                "one user delta drives at most one command");
            Assert.That(second.Terminates, Is.False,
                "the episode is still alive, just not fed");

            // fresh displacement re-arms exactly one more command
            p.SetUserDisplacement(normal * 0.01f);
            var third = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(third.Force.magnitude, Is.GreaterThan(0f),
                "fresh user motion produces force again");
        }

        [Test]
        public void NonFiniteDisplacement_IsRefused()
        {
            var profile = new NonGraspMotionTargetProfile(1);
            var p = ProcessorWithContact(profile, out _);
            Assert.Throws<ArgumentException>(() =>
                p.SetUserDisplacement(new Vector3(float.NaN, 0f, 0f)));
            Assert.Throws<ArgumentException>(() =>
                p.SetUserDisplacement(new Vector3(0f, float.PositiveInfinity, 0f)));
        }

        // ---- integration: the ownership contract ---------------------------

        [Test]
        public void NoPathEverClaimsOwnership()
        {
            var profile = new NonGraspMotionTargetProfile(1)
            { LocalPullAxis = Vector3.forward };
            var p = new NonGraspMotionProcessor(profile);
            Assert.That(p.IsOwner, Is.False, "a fresh processor owns nothing");

            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 1, Vector3.up, 1.0),
            });
            Assert.That(p.IsOwner, Is.False, "contact does NOT establish ownership");

            p.SetUserDisplacement(Vector3.up * 0.01f);
            p.Step(NonGraspMotionKind.Push, null);
            p.Step(NonGraspMotionKind.Slide, null);
            Assert.That(p.IsOwner, Is.False, "motion does NOT establish ownership");

            p.CancelOnLoss();
            Assert.That(p.IsOwner, Is.False, "even after cancel, no ownership");
        }

        [Test]
        public void UncontrolledObject_ThreeKindsStayDistinct()
        {
            // same object, three kinds: the commands must differ in KIND and
            // direction — no hidden coupling between the control paths.
            var profile = new NonGraspMotionTargetProfile(1)
            { LocalPullAxis = new Vector3(0f, 0f, 1f) };
            var p = ProcessorWithContact(profile, out var normal);
            var go = new GameObject("obj");
            try
            {
                // r2: each physics step needs its own fresh displacement
                // (a delta is consumed by the step that uses it)
                p.SetUserDisplacement(normal * 0.02f + Vector3.forward * 0.02f);
                var push = p.Step(NonGraspMotionKind.Push, go.transform);
                p.SetUserDisplacement(normal * 0.02f + Vector3.forward * 0.02f);
                var slide = p.Step(NonGraspMotionKind.Slide, go.transform);
                p.SetUserDisplacement(normal * 0.02f + Vector3.forward * 0.02f);
                var pull = p.Step(NonGraspMotionKind.ConstrainedPull, go.transform);

                Assert.That(push.Kind, Is.EqualTo(NonGraspMotionKind.Push));
                Assert.That(slide.Kind, Is.EqualTo(NonGraspMotionKind.Slide));
                Assert.That(pull.Kind, Is.EqualTo(NonGraspMotionKind.ConstrainedPull));

                // push acts on the normal, slide is tangent, pull is axial
                Assert.That(Vector3.Dot(push.Force, normal), Is.GreaterThan(0f));
                Assert.That(Mathf.Approximately(
                    Vector3.Dot(slide.Force, normal), 0f), Is.True,
                    "slide force is purely tangent");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        // ---- r5 (review): per-member contact point selection ------------

        [Test]
        public void MultiContact_SecondFingerLifts_FirstFingersPointSteers()
        {
            // THE review scenario: Down Index @A, Down Middle @B, Up Middle.
            // Index is still confirmed — the command must act at A (index's
            // own point), NOT at the lifted middle's B. r4 applied B.
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var pointA = new Vector3(1f, 0f, 0f);
            var pointB = new Vector3(2f, 0f, 0f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, pointA),
            });
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Middle, 1, Vector3.up, 2.0, pointB),
            });
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Middle, 1, Vector3.up, 3.0, pointB),
            });

            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Refusal, Is.EqualTo(NonGraspMotionRefusal.None));
            Assert.That(cmd.Position, Is.EqualTo(pointA),
                "the surviving index member's OWN point steers, not the "
                + "lifted middle's stale position");
        }

        [Test]
        public void MultiContact_LatestConfirmedMemberSteers()
        {
            // Both fingers confirmed: the LATEST confirmed touch (Middle @B,
            // later sequence) steers the command.
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var pointA = new Vector3(1f, 0f, 0f);
            var pointB = new Vector3(2f, 0f, 0f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, pointA),
            });
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Middle, 1, Vector3.up, 2.0, pointB),
            });

            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Position, Is.EqualTo(pointB),
                "the freshest confirmed member steers the application point");
        }

        [Test]
        public void BimanualContacts_PointsNeverSpliced()
        {
            // Left and right index both confirmed: each stores its OWN
            // point; the right (later sequence) steers, and after the right
            // lifts the left's own point takes over.
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var pointR = new Vector3(1f, 0f, 0f);
            var pointL = new Vector3(-1f, 0f, 0f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, pointL),
            });
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 2.0, pointR),
            });

            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Position, Is.EqualTo(pointR),
                "the later (right) member steers while both are confirmed");

            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 3.0, pointR),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Position, Is.EqualTo(pointL),
                "after the right lifts, the left member's own point takes over");
        }

        [Test]
        public void HeldFromConfirmedMember_RefreshesOnlyItsOwnPoint()
        {
            // Held from the confirmed index refreshes index's point; the
            // other confirmed finger's entry stays untouched, and the
            // latest-sequence member (index) steers.
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var pointA = new Vector3(1f, 0f, 0f);
            var pointB = new Vector3(2f, 0f, 0f);
            var pointB2 = new Vector3(2f, 1f, 0f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, pointA),
            });
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Middle, 1, Vector3.up, 2.0, pointB),
            });
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 3.0, pointB2),
            });

            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Position, Is.EqualTo(pointB2),
                "the Held refresh moved ONLY the index member's own point, "
                + "which now steers by sequence");
        }

        [Test]
        public void LastMemberLifts_EpisodeTerminates_AtOwnPoint()
        {
            // Single member: its own point steers, and after its Up the
            // next step terminates with zero force.
            var profile = new NonGraspMotionTargetProfile(1);
            var p = new NonGraspMotionProcessor(profile);
            var pointA = new Vector3(1f, 0f, 0f);
            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 1.0, pointA),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            var cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Position, Is.EqualTo(pointA));

            p.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Index, 1, Vector3.up, 2.0, pointA),
            });
            p.SetUserDisplacement(Vector3.up * 0.01f);
            cmd = p.Step(NonGraspMotionKind.Push, null);
            Assert.That(cmd.Terminates, Is.True,
                "the episode ends within one step of the last Up");
            Assert.That(cmd.Force, Is.EqualTo(Vector3.zero));
        }
    }
}
