using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public enum ManualGraspState
    {
        Unheld,
        Holding,
        Lifted,
        Released,
        Placed,
    }

    public readonly struct ManualGraspFeedback
    {
        public readonly ManualGraspState State;
        public readonly FingerContactHand? Owner;
        public readonly float TableClearanceM;

        internal ManualGraspFeedback(ManualGraspState state, FingerContactHand? owner, float tableClearanceM)
        {
            State = state;
            Owner = owner;
            TableClearanceM = tableClearanceM;
        }
    }

    /// <summary>Full arm rig and tabletop objects for the manual lane of PhysicalGraspLab.</summary>
    internal sealed class ManualGraspDesk
    {
        public const float BallRadiusM = 0.015f;
        const float LiftedClearanceM = 0.005f;

        // Center of the 30 mm sphere in each wrist frame for SetFingerShape.
        // Read from the full-arm rig's opposing-thumb/index contact pose.
        static readonly Vector3[] BallCenterInWrist =
        {
            Quaternion.Inverse(Quaternion.Euler(333.70f, 101.16f, 96.63f)) *
                new Vector3(0.1076f, -0.0306f, 0.1382f),
            Quaternion.Inverse(Quaternion.Euler(333.70f, 258.84f, 263.37f)) *
                new Vector3(-0.1076f, -0.0306f, 0.1382f),
        };

        struct WristNudge
        {
            public UpperLimbJointAngles JointTarget;
            public Pose DesiredPose;
        }

        public readonly GameObject Root;
        public readonly VirtualHandHost Host;
        public readonly BilateralUpperLimbController Arms;
        public readonly ElenaSkinContactSampler[] Samplers = new ElenaSkinContactSampler[2];
        public readonly Transform[] Wrists;
        public readonly PhysicalGraspBody[] Bodies;
        public readonly GraspGeometryTarget[] Targets;
        public readonly Bounds WorkArea;
        readonly Bounds _table;
        readonly PhysicalGraspExecutor _executor;
        readonly bool[] _hasHeld;
        readonly ManualGraspFeedback[] _feedback;
        readonly WristNudge?[] _lastNudge = new WristNudge?[2];

        public ManualGraspDesk(GameObject armsPrefab, Collider table, GraspGeometryTarget[] shapes,
            PhysicalGraspExecutor executor)
        {
            Root = new GameObject("Manual grasp at the experiment table");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(Root, table.gameObject.scene);
            Root.SetActive(false);
            GameObject rig = Object.Instantiate(armsPrefab, Root.transform, false);
            var body = rig.GetComponent<FullBodyPoseController>();
            Transform space = body.bodySpace;
            _table = table.bounds;
            _executor = executor;
            Vector3 front = new Vector3(_table.center.x, _table.max.y, _table.min.z);
            // Keep the rig fixed once the user starts. This offset aligns the
            // avatar to the desk in metres, independent of the FBX bone scale.
            rig.transform.position += front - space.position + Vector3.up * 0.052f -
                rig.transform.rotation * new Vector3(0f, 0.20f, 0.24f);

            Host = rig.AddComponent<VirtualHandHost>();
            Host.inputRouter = rig.AddComponent<HandInputRouter>();
            Arms = rig.AddComponent<BilateralUpperLimbController>();
            Arms.bodyController = body;
            Arms.handHost = Host;
            Arms.bodySpace = space;
            Arms.trackingOrigin = Root.transform;
            Arms.sourceId = "Neuralife.PhysicalGraspLab.ManualArms";
            Arms.maximumJointSpeedDegPerSecond = 180f;
            Arms.enableWristPosePrediction = false;
            var wristIk = Arms.ikOptions;
            wristIk.positionToleranceM = 0.0003f;
            wristIk.orientationToleranceDeg = 5f;
            wristIk.elbowPoleWeight = 0.12f;
            Arms.ikOptions = wristIk;
            Arms.trunkCollisionLower = space;
            var chest = new GameObject("Chest reference").transform;
            chest.SetParent(space, false);
            chest.localPosition = (space.InverseTransformPoint(body.leftUpperArm.position) +
                space.InverseTransformPoint(body.rightUpperArm.position)) * 0.5f;
            Arms.trunkCollisionUpper = chest;

            Wrists = new[] { body.leftWrist, body.rightWrist };
            for (int i = 0; i < Wrists.Length; i++)
            {
                HandRigDriver driver = Wrists[i].GetComponentInChildren<HandRigDriver>(true);
                var sampler = driver.gameObject.AddComponent<ElenaSkinContactSampler>();
                sampler.hand = (FingerContactHand)i;
                sampler.handDriver = driver;
                Samplers[i] = sampler;
            }
            BindForearmSkin(rig);

            Bodies = new PhysicalGraspBody[4];
            Targets = new GraspGeometryTarget[Bodies.Length];
            _hasHeld = new bool[Bodies.Length];
            _feedback = new ManualGraspFeedback[Bodies.Length];
            for (int i = 0; i < Bodies.Length; i++)
            {
                var shape = i < 2 ? GraspGeometryTarget.SurfaceShape.Sphere :
                    i == 2 ? GraspGeometryTarget.SurfaceShape.Box : GraspGeometryTarget.SurfaceShape.Cylinder;
                GraspGeometryTarget model = shapes.Single(item => item.shape == shape);
                float x = (i % 2 == 0 ? -1f : 1f) * (i < 2 ? 0.105f : 0.26f);
                float z = i < 2 ? 0.117f : 0.245f;
                Bodies[i] = PlaceProp(404 + i, front + new Vector3(x, 0f, z), model, out Targets[i]);
            }
            Arms.ConfigureGraspSurfaces(Samplers, Targets, executor, _table);
            foreach (ElenaSkinContactSampler sampler in Samplers)
                sampler.handDriver.GraspPropClearance = () => sampler.MeasureDeskClearance(Targets, _table);

            WorkArea = new Bounds(front + new Vector3(0f, 0.08f, 0.175f),
                new Vector3(0.63f, 0.28f, 0.36f));
            Root.SetActive(true);
        }

        void BindForearmSkin(GameObject rig)
        {
            var skins = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var left = skins.Single(value => value.name == "Bare forearm skin L");
            var right = skins.Single(value => value.name == "Bare forearm skin R");
            var proximal = skins.Single(value => value.name == "Body");
            left.gameObject.AddComponent<UpperLimbWristSkinBend>().Configure(Wrists[0]);
            right.gameObject.AddComponent<UpperLimbWristSkinBend>().Configure(Wrists[1]);
            var twist = rig.AddComponent<UpperLimbForearmSkinTwist>();
            twist.controller = Arms;
            twist.leftForearmSkin = left;
            twist.rightForearmSkin = right;
            twist.proximalSkin = proximal;
        }

        public void SetTabletopWristRest()
        {
            // Fixed, mirrored joint values leave the three free fingers above
            // the table along the approach to either 30 mm sphere.
            Arms.TrySetJointAngles(SeatedHandSide.Left, Arms.leftTarget.With(4, 85f).With(5, 15f), out _, out _);
            Arms.TrySetJointAngles(SeatedHandSide.Right, Arms.rightTarget.With(4, 85f).With(5, 15f), out _, out _);
        }

        public bool SetFingerShape(SeatedHandSide side, bool pinch)
        {
            HandRigDriver hand = Host.GetHand(side);
            if (!pinch)
                return Arms.TrySetHandControls(side, PoseLibrary.OpenPose(hand));

            float[] controls = ManualPinchPose.Build(hand);
            // The full-arm rig needs a wider gap than the short-forearm baseline.
            for (int i = 4; i <= 6; i++)
                controls[i] *= 0.55f;
            return Arms.TrySetHandControls(side, controls);
        }

        public bool TryNudgeWrist(SeatedHandSide side, Vector3 offset)
        {
            int index = HandIndex(side);
            Pose command = WristCommandPose(side);
            command.position += offset;
            if (!Arms.TrySetWristTargetWorld(side, command.position, command.rotation,
                UpperLimbInputProvenance.KinematicInference, "physical_grasp_lab_desktop", out _))
                return false;
            _lastNudge[index] = new WristNudge { JointTarget = JointTarget(side), DesiredPose = command };
            return true;
        }

        public bool TryGetBallAim(SeatedHandSide side, int objectId, out Vector3 wristOffset)
        {
            wristOffset = default;
            int target = FindTarget(objectId);
            if (target < 0 || Targets[target].shape != GraspGeometryTarget.SurfaceShape.Sphere)
                return false;
            int hand = HandIndex(side);
            Pose command = WristCommandPose(side);
            wristOffset = Bodies[target].body.position - command.rotation * BallCenterInWrist[hand] -
                Wrists[hand].position;
            return true;
        }

        Pose WristCommandPose(SeatedHandSide side)
        {
            int index = HandIndex(side);
            Transform wrist = Wrists[index];
            if (!(_lastNudge[index] is WristNudge last) ||
                !last.JointTarget.ApproximatelyEquals(JointTarget(side), 0.0001f))
                return new Pose(wrist.position, wrist.rotation);

            // Preserve submillimetre inputs after the IK reaches its last target.
            // Rebase an obstructed or still travelling command on the visible hand.
            Vector3 position = Vector3.Distance(wrist.position, last.DesiredPose.position) <= 0.001f
                ? last.DesiredPose.position : wrist.position;
            return new Pose(position, last.DesiredPose.rotation);
        }

        UpperLimbJointAngles JointTarget(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? Arms.leftTarget : Arms.rightTarget;

        static int HandIndex(SeatedHandSide side) => side == SeatedHandSide.Left ? 0 : 1;

        int FindTarget(int objectId) => System.Array.FindIndex(Targets, target => target.objectId == objectId);

        bool TryGetPinchOwner(int objectId, out FingerContactHand owner) =>
            Host.TryGetGraspOwner(objectId, out owner, out GraspMode mode) && mode == GraspMode.Pinch &&
            _executor.TryGetBinding(objectId, out var binding) && binding.Valid &&
            binding.Mode == mode && binding.OwnerHand == owner;

        public void ObserveGrasps()
        {
            for (int index = 0; index < Targets.Length; index++)
                _feedback[index] = ReadGrasp(index);
        }

        public bool TryGetFeedback(int objectId, out ManualGraspFeedback feedback)
        {
            feedback = default;
            int index = FindTarget(objectId);
            if (index < 0)
                return false;

            feedback = _feedback[index];
            return true;
        }

        ManualGraspFeedback ReadGrasp(int index)
        {
            Bounds prop = Targets[index].sceneCollider.bounds;
            float gap = prop.min.y - _table.max.y;
            if (TryGetPinchOwner(Targets[index].objectId, out var owner))
            {
                _hasHeld[index] = true;
                return new ManualGraspFeedback(gap >= LiftedClearanceM ?
                    ManualGraspState.Lifted : ManualGraspState.Holding, owner, Mathf.Max(0f, gap));
            }

            Rigidbody body = Bodies[index].body;
            Vector3 center = prop.center;
            bool overTable = center.x >= _table.min.x && center.x <= _table.max.x &&
                center.z >= _table.min.z && center.z <= _table.max.z;
            bool settled = overTable && Mathf.Abs(gap) <= 0.002f && body.velocity.sqrMagnitude <= 0.0016f;
            var state = !_hasHeld[index] ? ManualGraspState.Unheld :
                settled ? ManualGraspState.Placed : ManualGraspState.Released;
            return new ManualGraspFeedback(state, null, Mathf.Max(0f, gap));
        }

        PhysicalGraspBody PlaceProp(int id, Vector3 floor, GraspGeometryTarget model,
            out GraspGeometryTarget target)
        {
            const float width = BallRadiusM * 2f;
            float height = model.shape == GraspGeometryTarget.SurfaceShape.Cylinder ? 0.034f : width;
            var workpiece = new GameObject("Tabletop " + model.shape + " " + id);
            workpiece.transform.SetParent(Root.transform, false);
            workpiece.transform.position = floor + Vector3.up * (height * 0.5f + 0.001f);
            var surface = new GameObject("Visual");
            surface.transform.SetParent(workpiece.transform, false);
            surface.transform.localScale = new Vector3(width,
                model.shape == GraspGeometryTarget.SurfaceShape.Cylinder ? height * 0.5f : height, width);
            Mesh mesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
            surface.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = surface.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            if (id == 405)
            {
                var color = new MaterialPropertyBlock();
                color.SetColor("_Color", new Color(1f, 0.65f, 0.21f));
                renderer.SetPropertyBlock(color);
            }

            Collider collider;
            switch (model.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Box:
                    var box = workpiece.AddComponent<BoxCollider>();
                    box.size = new Vector3(width, height, width);
                    collider = box;
                    break;
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    var cylinder = surface.AddComponent<MeshCollider>();
                    cylinder.sharedMesh = mesh;
                    cylinder.convex = true;
                    collider = cylinder;
                    break;
                default:
                    var sphere = workpiece.AddComponent<SphereCollider>();
                    sphere.radius = BallRadiusM;
                    collider = sphere;
                    break;
            }
            collider.contactOffset = 0.001f;

            target = workpiece.AddComponent<GraspGeometryTarget>();
            target.objectId = id;
            target.targetId = "manual-table-" + id;
            target.shape = model.shape;
            target.sphereRadiusM = BallRadiusM;
            target.boxSizeM = new Vector3(width, height, width);
            target.cylinderRadiusM = BallRadiusM;
            target.cylinderHeightM = height;
            target.sceneCollider = collider;
            var profile = workpiece.AddComponent<PhysicalGraspBody>();
            profile.objectId = id;
            profile.body = workpiece.AddComponent<Rigidbody>();
            profile.colliders = new[] { collider };
            profile.massKg = 0.035f;
            // Minimize solver lag at the guarded skin surface under gravity.
            profile.linearSpring = 1600f;
            profile.linearDamper = 12f;
            profile.maxForceN = 10f;
            profile.angularSpring = 0.03f;
            profile.angularDamper = 0.001f;
            profile.maxTorqueNm = 0.015f;
            profile.maxSlipM = 0.012f;
            return profile;
        }

        public void Dispose()
        {
            if (Root)
            {
                Root.SetActive(false);
                Object.Destroy(Root);
            }
        }
    }
}
