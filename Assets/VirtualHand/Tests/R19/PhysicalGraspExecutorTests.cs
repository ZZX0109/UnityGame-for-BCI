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

        [Test]
        public void PalmRelativeTarget_IsIdentityBoundClampedAndKeepsSingleJoint()
        {
            var body = CreateBody(207, Vector3.zero);
            RegisterOrFail(body);
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, 207,
                FingerContactHand.Left, null, PoseOf(body.transform), Pose.identity,
                1, 1, 1)));
            var originalJoint = ReadMember<ConfigurableJoint>(
                BindingOrFail(207), "Joint", "joint");

            object[] first = UpdateRelativeTarget(207,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity,
                new Pose(Vector3.right * 0.02f,
                    Quaternion.AngleAxis(20f, Vector3.up)), 0.02d);
            AssertAccepted(new[] { first[0], first[1] });
            Assert.That((bool)first[2], Is.True);

            object snapshot = BindingOrFail(207);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM").x,
                Is.EqualTo(0.003f).Within(1e-6f));
            Assert.That(Quaternion.Angle(Quaternion.identity,
                    ReadMember<Quaternion>(snapshot,
                        "PalmRelativeRotationXyzw", "palmRelativeRotationXyzw")),
                Is.EqualTo(3f).Within(0.02f));

            Vector3 afterFirstPosition = ReadMember<Vector3>(snapshot,
                "PalmRelativePositionM", "palmRelativePositionM");
            Quaternion afterFirstRotation = ReadMember<Quaternion>(snapshot,
                "PalmRelativeRotationXyzw", "palmRelativeRotationXyzw");
            AssertRelativeTargetRefused(UpdateRelativeTarget(207,
                new GraspObservationIdentity(FingerContactHand.Left, 1, 2),
                Pose.identity,
                new Pose(Vector3.right,
                    Quaternion.AngleAxis(90f, Vector3.up)), 0.02d),
                "DuplicateOrOutOfOrderCommand");
            snapshot = BindingOrFail(207);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM"),
                Is.EqualTo(afterFirstPosition),
                "replaying one observation must not ratchet the target");
            Assert.That(Quaternion.Angle(afterFirstRotation,
                    ReadMember<Quaternion>(snapshot,
                        "PalmRelativeRotationXyzw", "palmRelativeRotationXyzw")),
                Is.LessThan(0.001f));

            for (int i = 0; i < 20; i++)
            {
                object[] step = UpdateRelativeTarget(207,
                    new GraspObservationIdentity(FingerContactHand.Left, 1, 3 + i),
                    Pose.identity,
                    new Pose(Vector3.right,
                        Quaternion.AngleAxis(90f, Vector3.up)), 0.03d + i * 0.01d);
                AssertAccepted(new[] { step[0], step[1] });
            }

            snapshot = BindingOrFail(207);
            Assert.That(ReadMember<Vector3>(snapshot,
                    "PalmRelativePositionM", "palmRelativePositionM").x,
                Is.EqualTo(0.03f).Within(1e-5f),
                "the Attach-relative translation envelope must cap cumulative motion");
            Assert.That(Quaternion.Angle(Quaternion.identity,
                    ReadMember<Quaternion>(snapshot,
                        "PalmRelativeRotationXyzw", "palmRelativeRotationXyzw")),
                Is.EqualTo(45f).Within(0.02f),
                "the Attach-relative angular envelope must cap cumulative rotation");
            Assert.That(ReadMember<ConfigurableJoint>(snapshot, "Joint", "joint"),
                Is.SameAs(originalJoint));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            Assert.That((string)Invoke(_executor, "BuildNdjson"),
                Does.Contain("\"event_type\":\"relative_target\""));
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
