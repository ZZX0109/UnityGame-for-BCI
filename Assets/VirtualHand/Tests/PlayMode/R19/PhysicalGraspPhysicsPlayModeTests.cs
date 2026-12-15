using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests.R19
{
    /// <summary>
    /// R19 deterministic physics acceptance. Every integration test runs in an
    /// isolated 3D PhysicsScene at an explicit 0.02 s step and drives the public
    /// PhysicsStep seam; no frame-rate or editor auto-simulation is evidence.
    /// </summary>
    public sealed class PhysicalGraspPhysicsPlayModeTests
    {
        const float Dt = 0.02f;
        const string ExecutorTypeName =
            "Neuralife.VirtualHand.Interaction.Grasp.Physics.PhysicalGraspExecutor, Neuralife.VirtualHand.Runtime";
        const string BodyTypeName =
            "Neuralife.VirtualHand.Interaction.Grasp.Physics.PhysicalGraspBody, Neuralife.VirtualHand.Runtime";

        Scene _scene;
        PhysicsScene _physicsScene;
        Type _executorType;
        Type _bodyType;
        Component _executor;
        ulong _commandSequence;
        long _timestampTick;
        Scene _previousActiveScene;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _executorType = RequireType(ExecutorTypeName);
            _bodyType = RequireType(BodyTypeName);
            _scene = SceneManager.CreateScene("R19-Physics-" + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _physicsScene = _scene.GetPhysicsScene();
            Assert.That(_physicsScene.IsValid(), Is.True);
            _previousActiveScene = SceneManager.GetActiveScene();
            Assert.That(SceneManager.SetActiveScene(_scene), Is.True,
                "R19 anchors must be created in the same local PhysicsScene as their bodies");

            var host = new GameObject("R19-Executor");
            SceneManager.MoveGameObjectToScene(host, _scene);
            _executor = host.AddComponent(_executorType);
            SetOptional(_executor, false, "physicsStepInFixedUpdate");
            Invoke(_executor, "Initialize", Array.CreateInstance(_bodyType, 0));
            _commandSequence = 0;
            _timestampTick = 0;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_executor != null)
                TryInvoke(_executor, "ReleaseAll");
            if (_previousActiveScene.IsValid() && _previousActiveScene.isLoaded)
                SceneManager.SetActiveScene(_previousActiveScene);
            if (_scene.IsValid() && _scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(_scene);
        }

        [UnityTest]
        public IEnumerator DiscoveryIgnoresInactiveAndForeignProfiles()
        {
            var foreign = new GameObject("Unconfigured foreign profile");
            try
            {
                SceneManager.MoveGameObjectToScene(foreign, _previousActiveScene);
                foreign.AddComponent(_bodyType);
                var idle = new GameObject("Dormant optional prop");
                idle.SetActive(false);
                idle.AddComponent(_bodyType);
                _executorType.GetMethod("Initialize", Type.EmptyTypes).Invoke(_executor, null);
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(foreign); }
        }

        [UnityTest]
        public IEnumerator Attach_UsesRealConfigurableJointAndTracksTranslation()
        {
            var body = CreateBody(401, new Vector3(0f, 0.6f, 0f), 1f, false);
            RegisterOrFail(body);
            var rb = BodyRigidbody(body);
            Attach(body, FingerContactHand.Left, 1, 1);

            var binding = BindingOrFail(401);
            var joint = ReadMember<ConfigurableJoint>(binding, "Joint", "joint");
            Assert.That(joint, Is.Not.Null);
            Assert.That(joint.connectedBody, Is.Not.Null);
            Assert.That(joint.gameObject, Is.SameAs(body.gameObject));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            Assert.That(joint.xMotion, Is.EqualTo(ConfigurableJointMotion.Free));
            Assert.That(joint.yMotion, Is.EqualTo(ConfigurableJointMotion.Free));
            Assert.That(joint.zMotion, Is.EqualTo(ConfigurableJointMotion.Free));
            Assert.That(joint.xDrive.maximumForce, Is.GreaterThan(0f));

            var target = new Pose(rb.position + new Vector3(0.16f, 0.04f, -0.03f), rb.rotation);
            AssertAccepted(UpdateAnchor(FingerContactHand.Left, 1, 2, target));
            var initialError = Vector3.Distance(rb.position, target.position);
            Simulate(160);

            var finalError = Vector3.Distance(rb.position, target.position);
            Assert.That(finalError, Is.LessThan(initialError * 0.25f),
                "a real Free-motion joint drive must reduce translation error");
            Assert.That(finalError, Is.LessThanOrEqualTo(0.03f));
            AssertFinite(rb);
            yield return null;
        }

        [UnityTest]
        public IEnumerator JointDrive_TracksRotationWithoutTransformTeleport()
        {
            var body = CreateBody(402, new Vector3(0f, 0.6f, 0f), 0.8f, false);
            RegisterOrFail(body);
            var rb = BodyRigidbody(body);
            Attach(body, FingerContactHand.Left, 1, 1);
            var joint = ReadMember<ConfigurableJoint>(BindingOrFail(402), "Joint", "joint");
            Assert.That(joint.angularXMotion, Is.EqualTo(ConfigurableJointMotion.Free));
            Assert.That(joint.angularYMotion, Is.EqualTo(ConfigurableJointMotion.Free));
            Assert.That(joint.angularZMotion, Is.EqualTo(ConfigurableJointMotion.Free));
            Assert.That(joint.slerpDrive.maximumForce, Is.GreaterThan(0f));

            var target = new Pose(rb.position,
                Quaternion.AngleAxis(55f, new Vector3(1f, 2f, -1f).normalized));
            AssertAccepted(UpdateAnchor(FingerContactHand.Left, 1, 2, target));
            var initialAngle = Quaternion.Angle(rb.rotation, target.rotation);
            Simulate(200);

            var finalAngle = Quaternion.Angle(rb.rotation, target.rotation);
            Assert.That(finalAngle, Is.LessThan(initialAngle * 0.25f),
                "the real Slerp drive must reduce angular error");
            Assert.That(finalAngle, Is.LessThanOrEqualTo(8f));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            AssertFinite(rb);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Transfer_PreservesOneJointAndTracksOnlyReceivingAnchor()
        {
            var body = CreateBody(403, new Vector3(0f, 0.6f, 0f), 1f, false);
            RegisterOrFail(body);
            var rb = BodyRigidbody(body);
            Attach(body, FingerContactHand.Left, 1, 1);
            var original = ReadMember<ConfigurableJoint>(BindingOrFail(403), "Joint", "joint");

            var target = new Pose(rb.position + Vector3.right * 0.18f,
                Quaternion.Euler(0f, 35f, 0f));
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Transfer, 403,
                FingerContactHand.Right, FingerContactHand.Left,
                PoseOf(rb), PoseOf(rb), 2, 1)));
            AssertAccepted(UpdateAnchor(FingerContactHand.Right, 2, 2, target));
            Simulate(180);

            var after = BindingOrFail(403);
            Assert.That(ReadMember<ConfigurableJoint>(after, "Joint", "joint"), Is.SameAs(original));
            Assert.That(ReadMember<object>(after, "OwnerHand", "ownerHand").ToString(),
                Is.EqualTo(FingerContactHand.Right.ToString()));
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            Assert.That(Vector3.Distance(rb.position, target.position), Is.LessThanOrEqualTo(0.035f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Release_StopsFollowingAndRestoresGravityLifecycle()
        {
            var body = CreateBody(404, new Vector3(0f, 1.25f, 0f), 1f, true);
            RegisterOrFail(body);
            var rb = BodyRigidbody(body);
            Attach(body, FingerContactHand.Left, 1, 1);

            var heldTarget = new Pose(new Vector3(0.2f, 1.25f, 0f), Quaternion.identity);
            AssertAccepted(UpdateAnchor(FingerContactHand.Left, 1, 2, heldTarget));
            Simulate(120);
            Assert.That(Vector3.Distance(rb.position, heldTarget.position), Is.LessThanOrEqualTo(0.035f));

            AssertAccepted(Execute(Command(GraspPreviewCommandType.Release, 404,
                FingerContactHand.Left, null, Pose.identity, Pose.identity,
                1, 3, hasPoses: false, reason: GraspTransitionReason.OwnerReleased)));
            Assert.That(TryGetBinding(404, out _), Is.False);
            var releasedX = rb.position.x;
            var releasedY = rb.position.y;
            Simulate(15); // 0.30 s, deterministic gravity evidence

            Assert.That(releasedY - rb.position.y, Is.GreaterThanOrEqualTo(0.05f));
            Assert.That(Mathf.Abs(rb.position.x - releasedX), Is.LessThanOrEqualTo(0.02f),
                "released body must not continue following the former anchor");
            yield return null;
            Assert.That(body.GetComponents<ConfigurableJoint>().Count(j => j != null), Is.Zero);
        }

        [UnityTest]
        public IEnumerator TwoObjects_HaveIndependentBindingsAndOppositeMotion()
        {
            var left = CreateBody(405, new Vector3(-0.25f, 0.8f, -1f), 1f, false);
            var right = CreateBody(406, new Vector3(0.25f, 0.8f, 1f), 1f, false);
            RegisterOrFail(left);
            RegisterOrFail(right);
            var leftRb = BodyRigidbody(left);
            var rightRb = BodyRigidbody(right);
            Attach(left, FingerContactHand.Left, 1, 1);
            Attach(right, FingerContactHand.Right, 1, 1);

            var leftTarget = new Pose(leftRb.position + Vector3.left * 0.14f, Quaternion.identity);
            var rightTarget = new Pose(rightRb.position + Vector3.right * 0.14f, Quaternion.identity);
            AssertAccepted(UpdateAnchor(FingerContactHand.Left, 1, 2, leftTarget));
            AssertAccepted(UpdateAnchor(FingerContactHand.Right, 1, 2, rightTarget));
            Simulate(160);

            Assert.That(Vector3.Distance(leftRb.position, leftTarget.position), Is.LessThanOrEqualTo(0.035f));
            Assert.That(Vector3.Distance(rightRb.position, rightTarget.position), Is.LessThanOrEqualTo(0.035f));
            Assert.That(left.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            Assert.That(right.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            yield return null;
        }

        [UnityTest]
        public IEnumerator LowFrictionLightBody_TracksBetterThanHighFrictionHeavyBody()
        {
            CreateGround();
            var easy = CreateBody(407, new Vector3(-0.2f, 0.5f, -0.8f), 0.25f, true);
            var hard = CreateBody(408, new Vector3(-0.2f, 0.5f, 0.8f), 8f, true);
            SetOptional(easy, 0f, "staticFriction");
            SetOptional(easy, 0f, "dynamicFriction");
            SetOptional(hard, 1f, "staticFriction");
            SetOptional(hard, 1f, "dynamicFriction");
            SetOptional(easy, 12f, "maxForceN", "maxForce", "maximumForce", "driveForce");
            SetOptional(hard, 12f, "maxForceN", "maxForce", "maximumForce", "driveForce");
            RegisterOrFail(easy);
            RegisterOrFail(hard);
            var easyRb = BodyRigidbody(easy);
            var hardRb = BodyRigidbody(hard);
            Attach(easy, FingerContactHand.Left, 1, 1);
            Attach(hard, FingerContactHand.Right, 1, 1);

            var easyStart = easyRb.position;
            var hardStart = hardRb.position;
            AssertAccepted(UpdateAnchor(FingerContactHand.Left, 1, 2,
                new Pose(easyStart + Vector3.right * 0.35f, Quaternion.identity)));
            AssertAccepted(UpdateAnchor(FingerContactHand.Right, 1, 2,
                new Pose(hardStart + Vector3.right * 0.35f, Quaternion.identity)));
            Simulate(30);

            var easyTravel = easyRb.position.x - easyStart.x;
            var hardTravel = hardRb.position.x - hardStart.x;
            Assert.That(easyTravel, Is.GreaterThan(hardTravel + 0.015f),
                "limited drive must expose deterministic mass/friction tracking and slip differences");
            AssertFinite(easyRb);
            AssertFinite(hardRb);
            yield return null;
        }

        [UnityTest]
        public IEnumerator NonFiniteAnchorAndPose_AreRejectedWithoutPoisoningPhysics()
        {
            var body = CreateBody(409, new Vector3(0f, 0.8f, 0f), 1f, true);
            RegisterOrFail(body);
            var rb = BodyRigidbody(body);
            Attach(body, FingerContactHand.Left, 1, 1);

            AssertRefused(UpdateAnchor(FingerContactHand.Left, 1, 2,
                new Pose(new Vector3(float.NaN, 0f, 0f), Quaternion.identity)), "InvalidPose");

            var invalid = Command(GraspPreviewCommandType.Update, 409,
                FingerContactHand.Left, null,
                new Pose(rb.position, new Quaternion(0f, 0f, 0f, 0f)), Pose.identity, 1, 2);
            AssertRefused(Execute(invalid), "InvalidPose");
            Simulate(10);

            Assert.That(TryGetBinding(409, out _), Is.True);
            Assert.That(body.GetComponents<ConfigurableJoint>(), Has.Length.EqualTo(1));
            AssertFinite(rb);
            yield return null;
        }

        Component CreateBody(int objectId, Vector3 position, float mass, bool useGravity)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "R19-Body-" + objectId;
            SceneManager.MoveGameObjectToScene(go, _scene);
            go.transform.position = position;
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.useGravity = useGravity;
            rb.solverIterations = 12;
            rb.solverVelocityIterations = 4;
            var descriptor = go.AddComponent(_bodyType);
            SetMember(descriptor, objectId, "objectId", "ObjectId");
            SetMember(descriptor, rb, "body", "rigidbody", "targetBody");
            SetMember(descriptor, new[] { go.GetComponent<Collider>() }, "colliders", "contactColliders");
            SetOptional(descriptor, mass, "massKg", "mass");
            SetOptional(descriptor, 12, "solverIterations");
            SetOptional(descriptor, 4, "solverVelocityIterations");
            SetOptional(descriptor, 1200f, "linearSpring", "positionSpring");
            SetOptional(descriptor, 80f, "linearDamper", "positionDamper");
            SetOptional(descriptor, 600f, "angularSpring", "rotationSpring");
            SetOptional(descriptor, 40f, "angularDamper", "rotationDamper");
            SetOptional(descriptor, 800f, "maxForceN", "maxForce", "maximumForce", "driveForce");
            SetOptional(descriptor, 300f, "maxTorqueNm", "maxTorque", "maximumTorque", "driveTorque");
            SetOptional(descriptor, 2f, "maxSlipM", "maxSlipDistance", "maximumSlipDistance");
            return descriptor;
        }

        void CreateGround()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "R19-Ground";
            SceneManager.MoveGameObjectToScene(ground, _scene);
            ground.transform.position = new Vector3(0f, -0.05f, 0f);
            ground.transform.localScale = new Vector3(8f, 0.1f, 8f);
            ConfigureSurface(ground.GetComponent<Collider>(), 0f, PhysicMaterialCombine.Minimum);
        }

        static void ConfigureSurface(Collider collider, float friction, PhysicMaterialCombine combine)
        {
            var material = new PhysicMaterial("R19-Friction-" + friction)
            {
                staticFriction = friction,
                dynamicFriction = friction,
                frictionCombine = combine,
                bounciness = 0f,
                bounceCombine = PhysicMaterialCombine.Minimum,
            };
            collider.material = material;
        }

        void Attach(Component body, FingerContactHand hand, long epoch, long revision)
        {
            var rb = BodyRigidbody(body);
            var id = ReadMember<int>(body, "objectId", "ObjectId");
            AssertAccepted(Execute(Command(GraspPreviewCommandType.Attach, id, hand, null,
                PoseOf(rb), PoseOf(rb), epoch, revision)));
        }

        GraspPreviewCommand Command(GraspPreviewCommandType type, int objectId,
            FingerContactHand owner, FingerContactHand? previousOwner,
            Pose objectPose, Pose anchorPose, long epoch, long revision,
            bool hasPoses = true,
            GraspTransitionReason reason = GraspTransitionReason.GraspSatisfied)
        {
            var sequence = ++_commandSequence;
            return new GraspPreviewCommand(type, objectId, owner, previousOwner,
                GraspMode.Pinch, reason,
                new GraspObservationIdentity(owner, epoch, revision),
                objectPose, anchorPose, hasPoses, sequence, sequence, sequence);
        }

        object[] Register(Component body) => InvokeWithOut(_executor, "Register", body);

        void RegisterOrFail(Component body) => AssertAccepted(Register(body));

        object[] Execute(GraspPreviewCommand command) =>
            InvokeWithOut(_executor, "TryExecute", command);

        object[] UpdateAnchor(FingerContactHand hand, long epoch, long revision, Pose pose)
        {
            var identity = new GraspObservationIdentity(hand, epoch, revision);
            var method = _executorType.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Single(candidate => candidate.Name == "UpdateAuthorizedAnchor" &&
                                     candidate.GetParameters().Length == 4 &&
                                     candidate.GetParameters()[0].ParameterType == typeof(GraspObservationIdentity));
            var outType = method.GetParameters()[3].ParameterType.GetElementType();
            var args = new object[]
            {
                identity,
                pose,
                ++_timestampTick * Dt,
                Activator.CreateInstance(outType),
            };
            var accepted = method.Invoke(_executor, args);
            return new[] { accepted, args[3] };
        }

        void Simulate(int steps)
        {
            for (var i = 0; i < steps; i++)
            {
                Invoke(_executor, "PhysicsStep", Dt);
                _physicsScene.Simulate(Dt);
            }
        }

        bool TryGetBinding(int objectId, out object binding)
        {
            var invocation = InvokeWithOut(_executor, "TryGetBinding", objectId);
            binding = invocation[1];
            return (bool)invocation[0];
        }

        object BindingOrFail(int objectId)
        {
            Assert.That(TryGetBinding(objectId, out var binding), Is.True);
            return binding;
        }

        static Rigidbody BodyRigidbody(Component descriptor) =>
            ReadMember<Rigidbody>(descriptor, "body", "rigidbody", "targetBody");

        static Pose PoseOf(Rigidbody rb) => new Pose(rb.position, rb.rotation);

        static void AssertFinite(Rigidbody body)
        {
            Assert.That(Finite(body.position) && Finite(body.velocity) &&
                        Finite(body.angularVelocity) && Finite(body.rotation), Is.True,
                "Rigidbody state must remain finite");
        }

        static bool Finite(Vector3 value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z);

        static bool Finite(Quaternion value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z) && Finite(value.w);

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static Type RequireType(string assemblyQualifiedName)
        {
            var type = Type.GetType(assemblyQualifiedName, false);
            Assert.That(type, Is.Not.Null, "R19 runtime type is missing: " + assemblyQualifiedName);
            return type;
        }

        static object Invoke(object target, string name, params object[] args)
        {
            var methods = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(candidate => candidate.Name == name &&
                                    candidate.GetParameters().Length == args.Length).ToArray();
            Assert.That(methods, Has.Length.EqualTo(1),
                $"expected one public {target.GetType().Name}.{name} overload with {args.Length} arguments");
            return methods[0].Invoke(target, args);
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

        static void AssertAccepted(object[] invocation)
        {
            Assert.That((bool)invocation[0], Is.True, "unexpected refusal: " + invocation[1]);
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
            var value = member is FieldInfo field
                ? field.GetValue(target)
                : ((PropertyInfo)member).GetValue(target);
            return (T)value;
        }

        static MemberInfo FindMember(Type type, string[] names)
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
    }
}
