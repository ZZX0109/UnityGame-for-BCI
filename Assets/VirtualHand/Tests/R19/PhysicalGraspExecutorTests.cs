using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests.R19
{
    /// <summary>
    /// R19 command-boundary tests. Reflection is intentional while the R19
    /// runtime lands in parallel: it lets the existing test assembly compile,
    /// while still making a missing or renamed production API a hard failure.
    /// These tests do not invent a second physics implementation.
    /// </summary>
    public sealed class PhysicalGraspExecutorTests
    {
        const string ExecutorTypeName =
            "Neuralife.VirtualHand.Interaction.Grasp.Physics.PhysicalGraspExecutor, Neuralife.VirtualHand.Runtime";
        const string BodyTypeName =
            "Neuralife.VirtualHand.Interaction.Grasp.Physics.PhysicalGraspBody, Neuralife.VirtualHand.Runtime";

        readonly List<GameObject> _objects = new List<GameObject>();
        Type _executorType;
        Type _bodyType;
        Component _executor;

        [SetUp]
        public void SetUp()
        {
            _executorType = RequireType(ExecutorTypeName);
            _bodyType = RequireType(BodyTypeName);
            var host = Track(new GameObject("R19-Executor"));
            _executor = host.AddComponent(_executorType);
            Invoke(_executor, "Initialize", Array.CreateInstance(_bodyType, 0));
        }

        [TearDown]
        public void TearDown()
        {
            if (_executor != null)
                TryInvoke(_executor, "ReleaseAll");

            for (var i = _objects.Count - 1; i >= 0; i--)
            {
                if (_objects[i] != null)
                    UnityEngine.Object.DestroyImmediate(_objects[i]);
            }
            _objects.Clear();
        }

        [Test]
        public void Register_RequiresUniquePositiveIdRigidbodyAndCollider()
        {
            var valid = CreateBody(101, Vector3.zero);
            AssertAccepted(Register(valid), "first valid body must register");

            var duplicate = CreateBody(101, Vector3.right);
            AssertRefused(Register(duplicate), "DuplicateObjectId");

            var invalidId = CreateBody(0, Vector3.left);
            AssertRefused(Register(invalidId), "InvalidObjectId");

            var missingBody = CreateBody(102, Vector3.forward);
            SetMember(missingBody, null, "body", "rigidbody", "targetBody");
            AssertRefused(Register(missingBody), "MissingRigidbody");

            var missingCollider = CreateBody(103, Vector3.back);
            SetMember(missingCollider, Array.Empty<Collider>(), "colliders", "contactColliders");
            AssertRefused(Register(missingCollider), "MissingCollider");
        }

        [Test]
        public void Attach_CreatesExactlyOneJointAndNeverReparentsObject()
        {
            var parent = Track(new GameObject("OriginalParent"));
            var body = CreateBody(201, Vector3.zero);
            body.transform.SetParent(parent.transform, true);
            RegisterOrFail(body);

            var objectPose = PoseOf(body.transform);
            var anchorPose = new Pose(new Vector3(0.08f, 0.03f, -0.02f), Quaternion.Euler(8f, 16f, 4f));
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 201,
                FingerContactHand.Left, null, objectPose, anchorPose, 1, 1, 1)));

            var binding = BindingOrFail(201);
            Assert.That(ReadMember<ConfigurableJoint>(binding, "Joint", "joint"), Is.Not.Null);
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            Assert.That(body.transform.parent, Is.SameAs(parent.transform),
                "physics ownership must not rewrite the authored hierarchy");
        }

        [Test]
        public void Attach_RejectsMissingPosesAndObjectPoseMismatch()
        {
            var body = CreateBody(202, Vector3.zero);
            RegisterOrFail(body);

            var missingPose = Command(GraspPreviewCommandType.Attach, 202,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity, 1, 1, 1);
            missingPose.HasPoses = false;
            AssertRefused(Execute(missingPose), "InvalidCommand");

            var wrongPose = Command(GraspPreviewCommandType.Attach, 202,
                FingerContactHand.Left, null,
                new Pose(new Vector3(4f, 0f, 0f), Quaternion.identity), Pose.identity, 2, 2, 2);
            AssertRefused(Execute(wrongPose), "ObjectPoseMismatch");
            Assert.That(TryGetBinding(202, out _), Is.False);
        }

        [Test]
        public void Update_RequiresStrictSequenceOwnerAndFreshObservation()
        {
            var body = CreateBody(203, Vector3.zero);
            RegisterOrFail(body);
            var pose = PoseOf(body.transform);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 203,
                FingerContactHand.Left, null, pose, Pose.identity, 10, 1, 5)));

            AssertRefused(Execute(Command(GraspPreviewCommandType.Update, 203,
                FingerContactHand.Left, null, pose, Pose.identity, 10, 2, 6)),
                "DuplicateOrOutOfOrderCommand");

            AssertRefused(Execute(Command(GraspPreviewCommandType.Update, 203,
                FingerContactHand.Right, null, pose, Pose.identity, 11, 3, 6)),
                "OwnerMismatch");

            AssertRefused(Execute(Command(GraspPreviewCommandType.Update, 203,
                FingerContactHand.Left, null, pose, Pose.identity, 12, 4, 5)),
                "StaleObservation");

            AssertAccepted(Execute(Command(GraspPreviewCommandType.Update, 203,
                FingerContactHand.Left, null, pose,
                new Pose(Vector3.right * 0.04f, Quaternion.identity), 13, 1, 6)));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void ObservationEpochCannotRegressOrSwitchInsideOneBinding()
        {
            var body = CreateBody(204, Vector3.zero);
            RegisterOrFail(body);
            var pose = PoseOf(body.transform);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 204,
                FingerContactHand.Left, null, pose, Pose.identity, 1, 2, 2)));

            AssertRefused(Execute(Command(GraspPreviewCommandType.Update, 204,
                FingerContactHand.Left, null, pose, Pose.identity, 2, 1, 99)),
                "StaleObservation");
            AssertRefused(Execute(Command(GraspPreviewCommandType.Update, 204,
                FingerContactHand.Left, null, pose, Pose.identity, 3, 3, 1)),
                "StaleObservation");
        }

        [Test]
        public void Transfer_RequiresPreviousOwnerAndKeepsTheOriginalSingleJoint()
        {
            var body = CreateBody(205, Vector3.zero);
            RegisterOrFail(body);
            var pose = PoseOf(body.transform);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 205,
                FingerContactHand.Left, null, pose, Pose.identity, 1, 1, 1)));
            var originalJoint = ReadMember<ConfigurableJoint>(BindingOrFail(205), "Joint", "joint");

            AssertRefused(Execute(Command(GraspPreviewCommandType.Transfer, 205,
                FingerContactHand.Right, FingerContactHand.Right, pose, Pose.identity, 2, 2, 1)),
                "PreviousOwnerMismatch");

            AssertAccepted(Execute(Command(GraspPreviewCommandType.Transfer, 205,
                FingerContactHand.Right, FingerContactHand.Left, pose,
                new Pose(Vector3.right * 0.1f, Quaternion.identity), 3, 2, 1)));

            var binding = BindingOrFail(205);
            Assert.That(ReadMember<object>(binding, "OwnerHand", "ownerHand").ToString(),
                Is.EqualTo(FingerContactHand.Right.ToString()));
            Assert.That(ReadMember<ConfigurableJoint>(binding, "Joint", "joint"), Is.SameAs(originalJoint));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void DiscontinuousOwnerAnchor_IsRefusedWithoutDroppingPendingTransfer()
        {
            var body = CreateBody(206, Vector3.zero);
            RegisterOrFail(body);
            var pose = PoseOf(body.transform);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 206,
                FingerContactHand.Left, null, pose, Pose.identity, 1, 1, 1)));
            var originalJoint = ReadMember<ConfigurableJoint>(
                BindingOrFail(206), "Joint", "joint");

            AssertRefused(UpdateAnchor(new GraspObservationIdentity(
                    FingerContactHand.Left, 1, 2),
                new Pose(Vector3.one * 4f, Quaternion.identity), 0.02d),
                "SlipExceeded");
            Assert.That(ReadMember<ConfigurableJoint>(BindingOrFail(206),
                "Joint", "joint"), Is.SameAs(originalJoint));

            AssertAccepted(Execute(Command(GraspPreviewCommandType.Transfer, 206,
                FingerContactHand.Right, FingerContactHand.Left, pose,
                Pose.identity, 2, 1, 1)));
            Assert.That(ReadMember<object>(BindingOrFail(206),
                "OwnerHand", "ownerHand").ToString(),
                Is.EqualTo(FingerContactHand.Right.ToString()));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [TestCase(0f, false)]
        [TestCase(.01927f, false)]
        [TestCase(.01927f, true)]
        [TestCase(-.005f, false)]
        [TestCase(.125f, false)]
        [TestCase(45f, true)]
        [TestCase(179.98f, false)]
        public void PhysicsStep_ReportsActualAngularErrorWithoutRoundingSmallTurnsToZero(float degrees, bool antipode)
        {
            var body = CreateBody(230, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 230,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity, 1, 1, 1)));
            var initial = BindingOrFail(230);
            var q = Quaternion.AngleAxis(degrees, new Vector3(1f, -2f, .5f).normalized);
            if (antipode) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            AssertAccepted(UpdateAnchor(new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                new Pose(Vector3.zero, q), .02d));
            Assert.That(StepPhysics(1, .02f), Is.True);
            var snapshot = BindingOrFail(230);
            Assert.That(ReadMember<float>(snapshot, "AngularErrorDeg", "angularErrorDeg"),
                Is.EqualTo(Mathf.Abs(degrees)).Within(.00005f), "error before the solver advances");
            Assert.That(ReadMember<ulong>(snapshot, "BindingGeneration", "bindingGeneration"),
                Is.EqualTo(ReadMember<ulong>(initial, "BindingGeneration", "bindingGeneration")));
            Assert.That(ReadMember<float>(snapshot, "SlipM", "slipM"), Is.Zero);
        }

        [Test]
        public void TwentyNewerTargetsBeforeOnePhysicsStep_CommitOnceAndClampOnce()
        {
            var body = CreateBody(207, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 207,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            var originalJoint = ReadMember<ConfigurableJoint>(
                BindingOrFail(207), "Joint", "joint");

            Pose request = new Pose(Vector3.right * 0.03f,
                Quaternion.AngleAxis(45f, Vector3.up));
            Pose latestRequest = new Pose(Vector3.left * 0.03f,
                Quaternion.AngleAxis(-45f, Vector3.up));
            for (int i = 0; i < 20; i++)
            {
                Pose absolute = i == 0 ? request : latestRequest;
                object[] queued = UpdateRelativeTarget(207,
                    new GraspObservationIdentity(FingerContactHand.Left, 1, 2 + i),
                    Pose.identity, absolute, 0.02d + i * 0.01d);
                AssertAccepted(new[] { queued[0], queued[1] });
            }

            object snapshot = BindingOrFail(207);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM"),
                Is.EqualTo(Vector3.zero),
                "queued revisions must not mutate the committed target before a real physics step");
            Assert.That(ReadMember<bool>(snapshot,
                "HasPendingRelativeTarget", "hasPendingRelativeTarget"), Is.True);
            Assert.That(ReadMember<ulong>(snapshot,
                "RelativeTargetCommitCount", "relativeTargetCommitCount"), Is.Zero);

            var latestIdentity = new GraspObservationIdentity(
                FingerContactHand.Left, 1, 21);
            Quaternion q = latestRequest.rotation;
            Pose equivalentRequest = new Pose(latestRequest.position,
                new Quaternion(-q.x, -q.y, -q.z, -q.w));
            object[] duplicate = UpdateRelativeTarget(207, latestIdentity,
                Pose.identity, equivalentRequest, 0.21d);
            AssertAccepted(new[] { duplicate[0], duplicate[1] });
            AssertRelativeTargetRefused(UpdateRelativeTarget(207, latestIdentity,
                Pose.identity, new Pose(Vector3.left, Quaternion.identity), 0.21d),
                "ConflictingObservation");

            Assert.That(StepPhysics(1, 0.02f), Is.True);
            snapshot = BindingOrFail(207);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM").x,
                Is.EqualTo(-0.003f).Within(1e-6f),
                "newer absolute requests replace pending work instead of ratcheting A+B");
            Assert.That(Quaternion.Angle(Quaternion.identity,
                    ReadMember<Quaternion>(snapshot,
                        "PalmRelativeRotationXyzw", "palmRelativeRotationXyzw")),
                Is.EqualTo(3f).Within(0.02f));
            Assert.That(ReadMember<ulong>(snapshot,
                "RelativeTargetCommitCount", "relativeTargetCommitCount"), Is.EqualTo(1));
            Assert.That(ReadMember<ulong>(snapshot,
                "LastRelativeTargetCommitStep", "lastRelativeTargetCommitStep"), Is.EqualTo(1));
            Assert.That(ReadMember<bool>(snapshot,
                "HasPendingRelativeTarget", "hasPendingRelativeTarget"), Is.False);

            int recordsAfterFirstStep = NdjsonLineCount();
            Assert.That(StepPhysics(1, 0.02f), Is.False,
                "duplicate Host step identity must be an exact no-op");
            Assert.That(NdjsonLineCount(), Is.EqualTo(recordsAfterFirstStep));
            object[] committedReplay = UpdateRelativeTarget(207, latestIdentity,
                Pose.identity, equivalentRequest, 0.21d);
            AssertAccepted(new[] { committedReplay[0], committedReplay[1] });
            Assert.That(StepPhysics(2, 0.02f), Is.True);
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.EqualTo(1),
                "replaying an already committed identity must not queue a second commit");
            Assert.That(ReadMember<ConfigurableJoint>(snapshot, "Joint", "joint"),
                Is.SameAs(originalJoint));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void PalmRelativeTarget_RejectsWrongOwnerStaleTimeAndNonFinitePose()
        {
            var body = CreateBody(208, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 208,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 5, 10)));

            AssertRelativeTargetRefused(UpdateRelativeTarget(208,
                new GraspObservationIdentity(FingerContactHand.Right, 5, 11),
                Pose.identity, Pose.identity, 0.01d), "OwnerMismatch");
            AssertRelativeTargetRefused(UpdateRelativeTarget(208,
                new GraspObservationIdentity(FingerContactHand.Left, 6, 11),
                Pose.identity, Pose.identity, 0.01d), "StaleObservation");
            AssertRelativeTargetRefused(UpdateRelativeTarget(208,
                new GraspObservationIdentity(FingerContactHand.Left, 5, 11),
                Pose.identity,
                new Pose(new Vector3(float.NaN, 0f, 0f), Quaternion.identity),
                0.01d), "InvalidPose");

            object[] accepted = UpdateRelativeTarget(208,
                new GraspObservationIdentity(FingerContactHand.Left, 5, 11),
                Pose.identity, new Pose(Vector3.right * 0.001f, Quaternion.identity),
                0.02d);
            AssertAccepted(new[] { accepted[0], accepted[1] });
            Vector3 beforeRegression = ReadMember<Vector3>(BindingOrFail(208),
                "PalmRelativePositionM", "palmRelativePositionM");

            AssertRelativeTargetRefused(UpdateRelativeTarget(208,
                new GraspObservationIdentity(FingerContactHand.Left, 5, 12),
                Pose.identity, new Pose(Vector3.right * 0.002f, Quaternion.identity),
                0.01d), "StaleObservation");
            Assert.That(ReadMember<Vector3>(BindingOrFail(208),
                    "PalmRelativePositionM", "palmRelativePositionM"),
                Is.EqualTo(beforeRegression),
                "a refused target update must not mutate the live binding");
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void ActualPhysicsStepDt_ScalesTheSingleCommitClamp()
        {
            var body = CreateBody(220, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 220,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(UpdateRelativeTarget(220,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.AngleAxis(20f, Vector3.up)), 0.02d));

            Assert.That(StepPhysics(1, 0.01f), Is.True);
            object snapshot = BindingOrFail(220);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM").x,
                Is.EqualTo(0.0015f).Within(1e-6f));
            Assert.That(Quaternion.Angle(Quaternion.identity,
                    ReadMember<Quaternion>(snapshot,
                        "PalmRelativeRotationXyzw",
                        "palmRelativeRotationXyzw")),
                Is.EqualTo(1.5f).Within(0.02f));
            string ndjson = (string)Invoke(_executor, "BuildNdjson");
            // JsonUtility serializes the float 0.01f as 0.009999999776482582.
            Assert.That(ndjson,
                Does.Contain("\"physics_step_dt_s\":0.00999"));
            Assert.That(ndjson,
                Does.Contain("\"relative_target_clamped\":true"));
        }

        [Test]
        public void TwoObjects_CommitIndependentlyInOneHostPhysicsStep()
        {
            var leftBody = CreateBody(211, Vector3.zero);
            var rightBody = CreateBody(212, Vector3.forward * 0.1f);
            RegisterOrFail(leftBody);
            RegisterOrFail(rightBody);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 211,
                FingerContactHand.Left, null, PoseOf(leftBody.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 212,
                FingerContactHand.Right, null, PoseOf(rightBody.transform), Pose.identity,
                2, 1, 1)));

            AssertAccepted(UpdateRelativeTarget(211,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.02d));
            AssertAccepted(UpdateRelativeTarget(212,
                new GraspObservationIdentity(FingerContactHand.Right, 1, 2),
                Pose.identity, new Pose(Vector3.forward * 0.12f,
                    Quaternion.identity), 0.02d));

            Assert.That(StepPhysics(1, 0.02f), Is.True);
            Assert.That(ReadMember<ulong>(BindingOrFail(211),
                "RelativeTargetCommitCount", "relativeTargetCommitCount"), Is.EqualTo(1));
            Assert.That(ReadMember<ulong>(BindingOrFail(212),
                "RelativeTargetCommitCount", "relativeTargetCommitCount"), Is.EqualTo(1));
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.EqualTo(2));
        }

        [Test]
        public void ReleaseBeforePhysicsStep_ExpiresPendingWithoutCommit()
        {
            var body = CreateBody(213, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 213,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(UpdateRelativeTarget(213,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.02d));
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Release, 213,
                FingerContactHand.Left, null, Pose.identity, Pose.identity,
                2, 1, 3, hasPoses: false,
                reason: GraspTransitionReason.OwnerReleased)));

            Assert.That(StepPhysics(1, 0.02f), Is.True);
            Assert.That(TryGetBinding(213, out _), Is.False);
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero);
            Assert.That((string)Invoke(_executor, "BuildNdjson"),
                Does.Contain("\"terminal\":\"Released\""));
        }

        [Test]
        public void ReleaseAfterPhysicsStep_HasOneCommitAndOneTerminal()
        {
            var body = CreateBody(214, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 214,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(UpdateRelativeTarget(214,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.02d));
            Assert.That(StepPhysics(1, 0.02f), Is.True);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Release, 214,
                FingerContactHand.Left, null, Pose.identity, Pose.identity,
                2, 1, 3, hasPoses: false,
                reason: GraspTransitionReason.OwnerReleased)));

            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.EqualTo(1));
            Assert.That(CountNdjsonValue("\"terminal\":\"Released\""), Is.EqualTo(1));
        }

        [Test]
        public void CompositionUpdateBeforePhysicsStep_ExpiresPendingWithoutCommit()
        {
            var body = CreateBody(217, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 217,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(UpdateRelativeTarget(217,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.02d));

            AssertAccepted(Execute(Command(GraspPreviewCommandType.Update, 217,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                2, 1, 3, reason: GraspTransitionReason.GraspCompositionChanged)));
            Assert.That(ReadMember<bool>(BindingOrFail(217),
                "HasPendingRelativeTarget", "hasPendingRelativeTarget"), Is.False,
                "a contact-composition update must expire the old pending target");

            Assert.That(StepPhysics(1, 0.02f), Is.True);
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero);
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void NewerAnchorBeforePhysicsStep_ExpiresPendingWithoutRollback()
        {
            var body = CreateBody(218, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 218,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(UpdateRelativeTarget(218,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                new Pose(Vector3.right * 0.1f, Quaternion.identity),
                new Pose(Vector3.right * 0.02f, Quaternion.identity), 0.02d));

            AssertAccepted(UpdateAnchor(
                new GraspObservationIdentity(FingerContactHand.Left, 1, 3),
                new Pose(Vector3.right * 0.2f, Quaternion.identity), 0.03d));
            Assert.That(ReadMember<bool>(BindingOrFail(218),
                "HasPendingRelativeTarget", "hasPendingRelativeTarget"), Is.False);
            Assert.That(StepPhysics(1, 0.02f), Is.True);

            object snapshot = BindingOrFail(218);
            Assert.That(ReadMember<long>(snapshot,
                "SourceRevision", "sourceRevision"), Is.EqualTo(3));
            Assert.That(ReadMember<Vector3>(snapshot,
                    "DesiredWorldPositionM", "desiredWorldPositionM").x,
                Is.EqualTo(0.2f).Within(1e-6f),
                "an older pending target must not roll back a newer palm anchor");
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero);
            Assert.That(CountNdjsonEvent("relative_target_expired"), Is.EqualTo(1));
        }

        [Test]
        public void ConflictingEqualIdentityAnchor_DoesNotReplacePendingPayload()
        {
            var body = CreateBody(219, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 219,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            var identity = new GraspObservationIdentity(
                FingerContactHand.Left, 1, 2);
            AssertAccepted(UpdateRelativeTarget(219, identity,
                new Pose(Vector3.right * 0.1f, Quaternion.identity),
                new Pose(Vector3.right * 0.02f, Quaternion.identity), 0.02d));
            AssertRefused(UpdateAnchor(identity,
                new Pose(Vector3.right * 0.2f, Quaternion.identity), 0.02d),
                "ConflictingObservation");

            Assert.That(StepPhysics(1, 0.02f), Is.True);
            object snapshot = BindingOrFail(219);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "DesiredWorldPositionM", "desiredWorldPositionM").x,
                Is.EqualTo(0.103f).Within(1e-6f));
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.EqualTo(1));
        }

        [Test]
        public void TransferAndRebase_ExpireOldGenerationAndKeepOneJoint()
        {
            var body = CreateBody(215, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 215,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            object initial = BindingOrFail(215);
            ulong initialGeneration = ReadMember<ulong>(initial,
                "BindingGeneration", "bindingGeneration");
            ConfigurableJoint originalJoint = ReadMember<ConfigurableJoint>(
                initial, "Joint", "joint");

            AssertAccepted(UpdateRelativeTarget(215,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.02d));
            AssertAccepted(RebaseRelativeTarget(215,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 3),
                Pose.identity, 0.03d));
            Assert.That(StepPhysics(1, 0.02f), Is.True);
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero);

            AssertAccepted(UpdateRelativeTarget(215,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 4),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.04d));
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Transfer, 215,
                FingerContactHand.Right, FingerContactHand.Left,
                PoseOf(body.transform), Pose.identity, 2, 1, 1)));
            object afterTransfer = BindingOrFail(215);
            Assert.That(ReadMember<ulong>(afterTransfer,
                "BindingGeneration", "bindingGeneration"), Is.GreaterThan(initialGeneration));
            Assert.That(ReadMember<ConfigurableJoint>(afterTransfer, "Joint", "joint"),
                Is.SameAs(originalJoint));
            Assert.That(ReadMember<bool>(afterTransfer,
                "HasPendingRelativeTarget", "hasPendingRelativeTarget"), Is.False);
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero);

            AssertAccepted(UpdateRelativeTarget(215,
                new GraspObservationIdentity(FingerContactHand.Right, 1, 2),
                Pose.identity, new Pose(Vector3.forward * 0.02f,
                    Quaternion.identity), 0.05d));
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero,
                "the new owner must also wait for a fresh Host physics step");
            Assert.That(StepPhysics(2, 0.02f), Is.True);

            object transferred = BindingOrFail(215);
            Assert.That(ReadMember<ulong>(transferred,
                "BindingGeneration", "bindingGeneration"),
                Is.EqualTo(ReadMember<ulong>(afterTransfer,
                    "BindingGeneration", "bindingGeneration")));
            Assert.That(ReadMember<ConfigurableJoint>(transferred, "Joint", "joint"),
                Is.SameAs(originalJoint));
            Assert.That(ReadMember<bool>(transferred,
                "HasPendingRelativeTarget", "hasPendingRelativeTarget"), Is.False);
            Assert.That(ReadMember<ulong>(transferred,
                "LastRelativeTargetCommitStep", "lastRelativeTargetCommitStep"),
                Is.EqualTo(2));
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.EqualTo(1));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void SlipAtConsumption_RefusesPendingWithoutApplyingIt()
        {
            var body = CreateBody(216, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 216,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            AssertAccepted(UpdateRelativeTarget(216,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity, new Pose(Vector3.right * 0.02f,
                    Quaternion.identity), 0.02d));
            body.GetComponent<Rigidbody>().position = Vector3.right * 2f;

            Assert.That(StepPhysics(1, 0.02f), Is.True);
            Assert.That(CountNdjsonEvent("relative_target_commit"), Is.Zero);
            Assert.That(CountNdjsonEvent("relative_target_commit_refused"), Is.EqualTo(1));
        }

        [Test]
        public void PalmRelativeRebase_DerivesLiveBodyPoseAndKeepsOriginalJoint()
        {
            var body = CreateBody(209, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 209,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 3, 1)));
            ConfigurableJoint original = ReadMember<ConfigurableJoint>(
                BindingOrFail(209), "Joint", "joint");

            Rigidbody rigidbody = body.GetComponent<Rigidbody>();
            rigidbody.position = new Vector3(0.08f, 0.02f, -0.01f);
            rigidbody.rotation = Quaternion.Euler(0f, 25f, 0f);
            AssertAccepted(RebaseRelativeTarget(209,
                new GraspObservationIdentity(FingerContactHand.Left, 3, 2),
                Pose.identity, 0.02d));

            object snapshot = BindingOrFail(209);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM"),
                Is.EqualTo(rigidbody.position));
            Assert.That(Quaternion.Angle(ReadMember<Quaternion>(snapshot,
                        "PalmRelativeRotationXyzw", "palmRelativeRotationXyzw"),
                    rigidbody.rotation), Is.LessThan(0.001f));
            Assert.That(ReadMember<ConfigurableJoint>(snapshot, "Joint", "joint"),
                Is.SameAs(original));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));

            Vector3 rebasedPosition = ReadMember<Vector3>(snapshot,
                "PalmRelativePositionM", "palmRelativePositionM");
            AssertRefused(RebaseRelativeTarget(209,
                new GraspObservationIdentity(FingerContactHand.Left, 3, 2),
                Pose.identity, 0.02d), "DuplicateOrOutOfOrderCommand");
            Assert.That(ReadMember<Vector3>(BindingOrFail(209),
                    "PalmRelativePositionM", "palmRelativePositionM"),
                Is.EqualTo(rebasedPosition),
                "replaying one observation must not rebase a second time");

            AssertRefused(RebaseRelativeTarget(209,
                new GraspObservationIdentity(FingerContactHand.Right, 3, 3),
                Pose.identity, 0.03d), "OwnerMismatch");
            AssertRefused(RebaseRelativeTarget(209,
                new GraspObservationIdentity(FingerContactHand.Left, 3, 3),
                Pose.identity, 0.01d), "StaleObservation");
            AssertRefused(RebaseRelativeTarget(209,
                new GraspObservationIdentity(FingerContactHand.Left, 3, 3),
                new Pose(new Vector3(float.NaN, 0f, 0f), Quaternion.identity),
                0.03d), "InvalidPose");
            rigidbody.position = Vector3.right * 2f;
            AssertRefused(RebaseRelativeTarget(209,
                new GraspObservationIdentity(FingerContactHand.Left, 3, 3),
                Pose.identity, 0.03d), "SlipExceeded");
            Assert.That(ReadMember<Vector3>(BindingOrFail(209),
                    "PalmRelativePositionM", "palmRelativePositionM"),
                Is.EqualTo(new Vector3(0.08f, 0.02f, -0.01f)),
                "an excessive-slip rebase must not hide or mutate the binding");
            Assert.That((string)Invoke(_executor, "BuildNdjson"),
                Does.Contain("\"event_type\":\"relative_rebase\""));
        }

        [Test]
        public void PalmRelativeSeams_RejectInvalidLivePhysicsImmediately()
        {
            var body = CreateBody(210, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 210,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 4, 1)));

            UnityEngine.Object.DestroyImmediate(ReadMember<ConfigurableJoint>(
                BindingOrFail(210), "Joint", "joint"));
            var identity = new GraspObservationIdentity(
                FingerContactHand.Left, 4, 2);
            AssertRelativeTargetRefused(UpdateRelativeTarget(210, identity,
                Pose.identity, Pose.identity, 0.02d), "PhysicsStateInvalid");
            AssertRefused(RebaseRelativeTarget(210, identity,
                Pose.identity, 0.02d), "PhysicsStateInvalid");
        }

        [TestCase(GraspTransitionReason.OwnerReleased)]
        [TestCase(GraspTransitionReason.OwnerCancelled)]
        [TestCase(GraspTransitionReason.HandReset)]
        public void ReleaseAndCancelReasons_DestroyBindingAndJoint(GraspTransitionReason reason)
        {
            var id = 300 + (int)reason;
            var body = CreateBody(id, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, id,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity, 1, 1, 1)));

            AssertAccepted(Execute(Command(GraspPreviewCommandType.Release, id,
                FingerContactHand.Left, null, Pose.identity, Pose.identity, 2, 1, 2,
                hasPoses: false, reason: reason)));
            Assert.That(TryGetBinding(id, out _), Is.False);
            Assert.That(body.transform.parent, Is.Null);

            AssertRefused(Execute(Command(GraspPreviewCommandType.Release, id,
                FingerContactHand.Left, null, Pose.identity, Pose.identity, 3, 1, 3,
                hasPoses: false, reason: reason)), "MissingBinding");
        }

        GraspPreviewCommand Command(GraspPreviewCommandType type, int objectId,
            FingerContactHand owner, FingerContactHand? previousOwner,
            Pose objectPose, Pose anchorPose, ulong commandSequence,
            long epoch, long revision, bool hasPoses = true,
            GraspTransitionReason reason = GraspTransitionReason.GraspSatisfied)
        {
            return new GraspPreviewCommand(type, objectId, owner, previousOwner,
                GraspMode.Pinch, reason,
                new GraspObservationIdentity(owner, epoch, revision),
                objectPose, anchorPose, hasPoses, commandSequence,
                commandSequence, commandSequence);
        }

        Component CreateBody(int objectId, Vector3 position)
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.name = "R19-Body-" + objectId;
            go.transform.position = position;
            var rigidbody = go.AddComponent<Rigidbody>();
            rigidbody.useGravity = true;
            var body = go.AddComponent(_bodyType);
            SetMember(body, objectId, "objectId", "ObjectId");
            SetMember(body, rigidbody, "body", "rigidbody", "targetBody");
            SetMember(body, new[] { go.GetComponent<Collider>() }, "colliders", "contactColliders");
            SetOptional(body, 1f, "massKg", "mass");
            SetOptional(body, 12, "solverIterations");
            SetOptional(body, 4, "solverVelocityIterations");
            SetOptional(body, 1f, "maxSlipM", "maxSlipDistance");
            return body;
        }

        object[] Register(Component body)
        {
            return InvokeWithOut(_executor, "Register", body);
        }

        void RegisterOrFail(Component body)
        {
            AssertAccepted(Register(body));
        }

        object[] Execute(GraspPreviewCommand command)
        {
            return InvokeWithOut(_executor, "TryExecute", command);
        }

        object[] UpdateAnchor(GraspObservationIdentity identity, Pose pose,
                              double timestampS)
        {
            MethodInfo method = _executorType.GetMethods(
                    BindingFlags.Instance | BindingFlags.Public)
                .Single(candidate => candidate.Name == "UpdateAuthorizedAnchor" &&
                    candidate.GetParameters().Length == 4 &&
                    candidate.GetParameters()[0].ParameterType ==
                        typeof(GraspObservationIdentity));
            Type outType = method.GetParameters()[3].ParameterType.GetElementType();
            var arguments = new object[]
            {
                identity, pose, timestampS, Activator.CreateInstance(outType),
            };
            object accepted = method.Invoke(_executor, arguments);
            return new[] { accepted, arguments[3] };
        }

        object[] UpdateRelativeTarget(int objectId,
            GraspObservationIdentity identity, Pose palmPose,
            Pose requestedPalmRelativePose, double timestampS)
        {
            MethodInfo method = _executorType.GetMethod(
                "TryUpdateAuthorizedPalmRelativeTarget",
                BindingFlags.Instance | BindingFlags.Public);
            Assert.That(method, Is.Not.Null,
                "Stage 2 requires the existing executor's authorized relative-target seam");
            ParameterInfo[] parameters = method.GetParameters();
            Assert.That(parameters, Has.Length.EqualTo(7));
            var arguments = new object[]
            {
                objectId, identity, palmPose, requestedPalmRelativePose, timestampS,
                Activator.CreateInstance(parameters[5].ParameterType.GetElementType()),
                false,
            };
            object accepted = method.Invoke(_executor, arguments);
            return new[] { accepted, arguments[5], arguments[6] };
        }

        bool StepPhysics(ulong hostPhysicsStep, float fixedDeltaTime)
        {
            MethodInfo method = _executorType.GetMethod("PhysicsStep",
                BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(ulong), typeof(float) }, null);
            Assert.That(method, Is.Not.Null,
                "R19 Stage 2 v4 requires an explicit Host physics-step identity");
            return (bool)method.Invoke(_executor,
                new object[] { hostPhysicsStep, fixedDeltaTime });
        }

        int NdjsonLineCount()
        {
            string value = (string)Invoke(_executor, "BuildNdjson");
            return string.IsNullOrEmpty(value) ? 0 : value.Split('\n').Length;
        }

        int CountNdjsonEvent(string eventType)
        {
            return CountNdjsonValue("\"event_type\":\"" + eventType + "\"");
        }

        int CountNdjsonValue(string needle)
        {
            string value = (string)Invoke(_executor, "BuildNdjson");
            int count = 0;
            int index = 0;
            while (!string.IsNullOrEmpty(value) &&
                   (index = value.IndexOf(needle, index,
                       StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        object[] RebaseRelativeTarget(int objectId,
            GraspObservationIdentity identity, Pose palmPose, double timestampS)
        {
            MethodInfo method = _executorType.GetMethod(
                "TryRebaseAuthorizedPalmRelativeTarget",
                BindingFlags.Instance | BindingFlags.Public);
            Assert.That(method, Is.Not.Null,
                "Stage 2 requires an authorized live-Rigidbody rebase seam");
            ParameterInfo[] parameters = method.GetParameters();
            Assert.That(parameters, Has.Length.EqualTo(5));
            var arguments = new object[]
            {
                objectId, identity, palmPose, timestampS,
                Activator.CreateInstance(parameters[4].ParameterType.GetElementType()),
            };
            object accepted = method.Invoke(_executor, arguments);
            return new[] { accepted, arguments[4] };
        }

        static void AssertRelativeTargetRefused(object[] invocation, string expected)
        {
            Assert.That((bool)invocation[0], Is.False);
            Assert.That(invocation[1].ToString(), Is.EqualTo(expected));
            Assert.That((bool)invocation[2], Is.False);
        }

        bool TryGetBinding(int objectId, out object binding)
        {
            var result = InvokeWithOut(_executor, "TryGetBinding", objectId);
            binding = result[1];
            return (bool)result[0];
        }

        object BindingOrFail(int objectId)
        {
            Assert.That(TryGetBinding(objectId, out var binding), Is.True,
                "expected a live physical binding for object " + objectId);
            return binding;
        }

        static Pose PoseOf(Transform transform) => new Pose(transform.position, transform.rotation);

        GameObject Track(GameObject go)
        {
            _objects.Add(go);
            return go;
        }

        static Type RequireType(string assemblyQualifiedName)
        {
            var type = Type.GetType(assemblyQualifiedName, false);
            Assert.That(type, Is.Not.Null,
                "R19 runtime type is missing: " + assemblyQualifiedName);
            return type;
        }

        static object Invoke(object target, string name, params object[] args)
        {
            var method = FindMethod(target.GetType(), name, args.Length);
            return method.Invoke(target, args);
        }

        static bool TryInvoke(object target, string name)
        {
            var method = target.GetType().GetMethod(name,
                BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (method == null)
                return false;
            method.Invoke(target, null);
            return true;
        }

        static object[] InvokeWithOut(object target, string name, object first)
        {
            var method = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(candidate => candidate.Name == name &&
                                     candidate.GetParameters().Length == 2 &&
                                     candidate.GetParameters()[1].ParameterType.IsByRef);
            var outType = method.GetParameters()[1].ParameterType.GetElementType();
            var args = new[] { first, Activator.CreateInstance(outType) };
            var accepted = method.Invoke(target, args);
            return new[] { accepted, args[1] };
        }

        static MethodInfo FindMethod(Type type, string name, int argumentCount)
        {
            var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(method => method.Name == name && method.GetParameters().Length == argumentCount)
                .ToArray();
            Assert.That(methods, Has.Length.EqualTo(1),
                $"expected one public {type.Name}.{name} overload with {argumentCount} parameters");
            return methods[0];
        }

        static void AssertAccepted(object[] invocation, string message = null)
        {
            Assert.That((bool)invocation[0], Is.True,
                message ?? ("unexpected refusal: " + invocation[1]));
            Assert.That(invocation[1].ToString(), Is.EqualTo("None"));
        }

        static void AssertRefused(object[] invocation, string expected)
        {
            Assert.That((bool)invocation[0], Is.False);
            Assert.That(invocation[1].ToString(), Is.EqualTo(expected));
        }

        static void SetOptional(object target, object value, params string[] names)
        {
            var member = FindMember(target.GetType(), names);
            if (member != null)
                Write(member, target, value);
        }

        static void SetMember(object target, object value, params string[] names)
        {
            var member = FindMember(target.GetType(), names);
            Assert.That(member, Is.Not.Null,
                $"{target.GetType().Name} must expose one of: {string.Join(", ", names)}");
            Write(member, target, value);
        }

        static T ReadMember<T>(object target, params string[] names)
        {
            var member = FindMember(target.GetType(), names);
            Assert.That(member, Is.Not.Null,
                $"{target.GetType().Name} must expose one of: {string.Join(", ", names)}");
            return (T)Read(member, target);
        }

        static MemberInfo FindMember(Type type, IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                var field = type.GetField(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
                if (field != null)
                    return field;
                var property = type.GetProperty(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
                if (property != null)
                    return property;
            }
            return null;
        }

        static void Write(MemberInfo member, object target, object value)
        {
            if (member is FieldInfo field)
                field.SetValue(target, value);
            else
                ((PropertyInfo)member).SetValue(target, value);
        }

        static object Read(MemberInfo member, object target)
        {
            return member is FieldInfo field
                ? field.GetValue(target)
                : ((PropertyInfo)member).GetValue(target);
        }
    }
}
