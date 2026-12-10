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
        const float LiftedClearanceM = 0.005f;
        // Reference contact poses from the baked Elena finger pads. The center
        // offsets are in the right wrist frame and mirror across X for the left.
        static readonly (GraspGeometryTarget.SurfaceShape Shape, Vector3 SizeM, Vector2 DeskOffsetM,
            float IndexCurl, float ThumbOppositionDelta, Vector3 CenterInRightWristM)[] Props =
        {
            (GraspGeometryTarget.SurfaceShape.Sphere, Vector3.one * 0.030f, new Vector2(-0.105f, 0.117f),
                0.55f, 0f, new Vector3(0.043878f, 0.162566f, 0.057100f)),
            (GraspGeometryTarget.SurfaceShape.Sphere, Vector3.one * 0.036f, new Vector2(0.105f, 0.117f),
                0.50f, -0.08f, new Vector3(0.041077f, 0.165663f, 0.056957f)),
            (GraspGeometryTarget.SurfaceShape.Box, new Vector3(0.050f, 0.028f, 0.026f), new Vector2(-0.120f, 0.195f),
                0.60f, -0.08f, new Vector3(0.048784f, 0.156658f, 0.066520f)),
            // Leave room for the orange ball's hand and fingers to lift and move.
            (GraspGeometryTarget.SurfaceShape.Cylinder, new Vector3(0.040f, 0.055f, 0.040f), new Vector2(0.140f, 0.205f),
                0.40f, 0f, new Vector3(0.053133f, 0.170683f, 0.060791f)),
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

            Bodies = new PhysicalGraspBody[Props.Length];
            Targets = new GraspGeometryTarget[Bodies.Length];
            _hasHeld = new bool[Bodies.Length];
            _feedback = new ManualGraspFeedback[Bodies.Length];
            for (int i = 0; i < Bodies.Length; i++)
            {
                var geometry = Props[i];
                GraspGeometryTarget model = shapes.Single(item => item.shape == geometry.Shape);
                Vector2 offset = geometry.DeskOffsetM;
                Bodies[i] = PlaceProp(404 + i, front + new Vector3(offset.x, 0f, offset.y),
                    model, geometry.SizeM, out Targets[i]);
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
            // Fixed, mirrored joint values leave the free fingers above the desk.
            Arms.TrySetJointAngles(SeatedHandSide.Left, Arms.leftTarget.With(4, 85f).With(5, 15f), out _, out _);
            Arms.TrySetJointAngles(SeatedHandSide.Right, Arms.rightTarget.With(4, 85f).With(5, 15f), out _, out _);
        }

        public bool SetFingerShape(SeatedHandSide side, int objectId, bool pinch)
        {
            HandRigDriver hand = Host.GetHand(side);
            if (!pinch)
                return Arms.TrySetHandControls(side, PoseLibrary.OpenPose(hand));

            int index = FindTarget(objectId);
            if (index < 0)
                return false;
            var prop = Props[index];
            float[] controls = ManualPinchPose.Build(hand);
            controls[3] += prop.ThumbOppositionDelta;
            for (int i = 4; i <= 6; i++)
                controls[i] *= prop.IndexCurl;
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

        public bool TryGetPropAim(SeatedHandSide side, int objectId, out Vector3 wristOffset)
        {
            wristOffset = default;
            int target = FindTarget(objectId);
            if (target < 0)
                return false;
            int hand = HandIndex(side);
            Vector3 centerInWrist = Props[target].CenterInRightWristM;
            if (side == SeatedHandSide.Left)
                centerInWrist.x = -centerInWrist.x;
            Pose command = WristCommandPose(side);
            wristOffset = Bodies[target].body.position - command.rotation * centerInWrist -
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

        PhysicalGraspBody PlaceProp(int id, Vector3 floor, GraspGeometryTarget model, Vector3 sizeM,
            out GraspGeometryTarget target)
        {
            var workpiece = new GameObject("Tabletop " + model.shape + " " + id);
            workpiece.transform.SetParent(Root.transform, false);
            workpiece.transform.position = floor + Vector3.up * (sizeM.y * 0.5f + 0.001f);
            var surface = new GameObject("Visual");
            surface.transform.SetParent(workpiece.transform, false);
            Mesh mesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
            Bounds meshBounds = mesh.bounds;
            surface.transform.localScale = new Vector3(sizeM.x / meshBounds.size.x,
                sizeM.y / meshBounds.size.y, sizeM.z / meshBounds.size.z);
            surface.transform.localPosition = -Vector3.Scale(meshBounds.center, surface.transform.localScale);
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
                    box.size = sizeM;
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
                    sphere.radius = sizeM.x * 0.5f;
                    collider = sphere;
                    break;
            }
            collider.contactOffset = 0.001f;

            target = workpiece.AddComponent<GraspGeometryTarget>();
            target.objectId = id;
            target.targetId = "manual-table-" + id;
            target.shape = model.shape;
            target.sphereRadiusM = sizeM.x * 0.5f;
            target.boxSizeM = sizeM;
            target.cylinderRadiusM = sizeM.x * 0.5f;
            target.cylinderHeightM = sizeM.y;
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
