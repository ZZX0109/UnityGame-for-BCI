using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    /// <summary>Full arm rig and tabletop objects for the manual lane of PhysicalGraspLab.</summary>
    internal sealed class ManualGraspDesk
    {
        public const float BallRadiusM = 0.015f;

        public readonly GameObject Root;
        public readonly VirtualHandHost Host;
        public readonly BilateralUpperLimbController Arms;
        public readonly ElenaSkinContactSampler[] Samplers = new ElenaSkinContactSampler[2];
        public readonly Transform[] Wrists;
        public readonly PhysicalGraspBody[] Bodies;
        public readonly GraspGeometryTarget[] Targets;
        public readonly Bounds WorkArea;

        public ManualGraspDesk(GameObject armsPrefab, Collider table, GraspGeometryTarget[] shapes,
            PhysicalGraspExecutor executor)
        {
            Root = new GameObject("Manual grasp at the experiment table");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(Root, table.gameObject.scene);
            Root.SetActive(false);
            GameObject rig = Object.Instantiate(armsPrefab, Root.transform, false);
            var body = rig.GetComponent<FullBodyPoseController>();
            Transform space = body.bodySpace;
            Bounds bench = table.bounds;
            Vector3 front = new Vector3(bench.center.x, bench.max.y, bench.min.z);
            // Keep the rig fixed once the user starts. This offset aligns the
            // avatar to the desk in metres, independent of the FBX bone scale.
            rig.transform.position += front - space.position -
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
            wristIk.positionToleranceM = 0.0007f;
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
            for (int i = 0; i < Bodies.Length; i++)
            {
                var shape = i < 2 ? GraspGeometryTarget.SurfaceShape.Sphere :
                    i == 2 ? GraspGeometryTarget.SurfaceShape.Box : GraspGeometryTarget.SurfaceShape.Cylinder;
                GraspGeometryTarget model = shapes.Single(item => item.shape == shape);
                float x = (i % 2 == 0 ? -1f : 1f) * (i < 2 ? 0.105f : 0.26f);
                float z = i < 2 ? 0.117f : 0.245f;
                Bodies[i] = PlaceProp(404 + i, front + new Vector3(x, 0f, z), model, out Targets[i]);
            }
            Arms.ConfigureGraspSurfaces(Samplers, Targets, executor);
            foreach (ElenaSkinContactSampler sampler in Samplers)
                sampler.handDriver.GraspPropClearance =
                    () => sampler.MeasurePropClearance(Targets, Matrix4x4.identity);

            WorkArea = new Bounds(front + new Vector3(0f, 0.06f, 0.175f),
                new Vector3(0.63f, 0.24f, 0.36f));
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
            for (int i = 0; i < Wrists.Length; i++)
            {
                var side = i == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
                Transform wrist = Wrists[i];
                Vector3 axis = Quaternion.AngleAxis(i == 0 ? 36f : -36f, Vector3.up) * Vector3.right;
                Quaternion tilt = Quaternion.AngleAxis(35f, axis) * wrist.rotation;
                Arms.TrySetWristTargetWorld(side, wrist.position, tilt,
                    UpperLimbInputProvenance.KinematicInference, "tabletop_rest_pose", out _);
            }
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
