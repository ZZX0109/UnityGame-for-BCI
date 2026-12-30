using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.VirtualHand.Tests")]
#endif

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public enum ManualGraspState
    {
        Unheld,
        Holding,
        Lifted,
        Released,
        Placed,
        Separating,
    }

    public enum ManualGripPose
    {
        Pinch,
        Tripod,
        Wrap,
    }

    public readonly struct ManualGraspFeedback
    {
        public readonly ManualGraspState State;
        public readonly FingerContactHand? Owner;
        public readonly GraspMode Mode;
        public readonly float TableClearanceM;

        // Linear velocity alone accepts a prop spinning about its centre.
        // Bound the rigid velocity field over the collider bounds. Its norm
        // is convex, so a corner attains the maximum, even for offset mass.
        public static bool WithinPlacementSpeed(Bounds bounds, Vector3 centerOfMass,
            Vector3 velocity, Vector3 angularVelocity, float maxSpeedSquared = .0016f)
        {
            if (!(velocity.sqrMagnitude <= maxSpeedSquared)) return false;
            if (angularVelocity.sqrMagnitude == 0f) return true;
            Vector3 offset = bounds.center - centerOfMass, e = bounds.extents;
            for (int i = 0; i < 8; i++)
            {
                var lever = offset + new Vector3((i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                var speed = velocity + Vector3.Cross(angularVelocity, lever);
                if (!(speed.sqrMagnitude <= maxSpeedSquared)) return false;
            }
            return true;
        }

        // A world AABB adds fictitious corners when a cylinder rolls
        // diagonally. The axial and radial levers bound its actual rim.
        public static bool WithinCylinderSpeed(Vector3 velocity, Vector3 spin,
            Vector3 axis, float radius, float halfHeight, float maxSpeed = .04f)
        {
            float rimSpeed = Vector3.Cross(spin, axis).magnitude * halfHeight +
                spin.magnitude * radius;
            return velocity.magnitude + rimSpeed <= maxSpeed;
        }

        internal ManualGraspFeedback(ManualGraspState state, FingerContactHand? owner,
            GraspMode mode, float tableClearanceM)
        {
            State = state;
            Owner = owner;
            Mode = mode;
            TableClearanceM = tableClearanceM;
        }
    }

    /// <summary>Full arm rig and tabletop objects for the manual lane of PhysicalGraspLab.</summary>
    internal sealed class ManualGraspDesk
    {
        internal const float LiftedClearanceM = 0.005f;
        static readonly (GraspGeometryTarget.SurfaceShape Shape, Vector3 SizeM, Vector2 DeskOffsetM)[] Props =
        {
            (GraspGeometryTarget.SurfaceShape.Sphere, Vector3.one * 0.030f, new Vector2(-0.105f, 0.117f)),
            (GraspGeometryTarget.SurfaceShape.Sphere, Vector3.one * 0.144f, new Vector2(0.046f, 0.230f)),
            (GraspGeometryTarget.SurfaceShape.Box, new Vector3(0.225f, 0.042f, 0.039f), new Vector2(-0.190f, 0.238f)),
            (GraspGeometryTarget.SurfaceShape.Cylinder, new Vector3(0.080f, 0.1375f, 0.080f), new Vector2(0.235f, 0.198f)),
        };

        // Starting hints in the right wrist frame. They mirror for the left
        // hand and never change the current wrist or decide contact ownership.
        internal const int Block36Hint=-36;
        // Leave closure travel for either pad after the approach is rounded
        // to desktop nudge increments. The per-digit skin sweep stops at
        // the measured face and can follow it as the load shifts.
        static readonly float[] ReceiveLongBox=GripControls(1f,.755f,0f,.568f,.54f,.475f,.082f,.311f);
        static readonly (int ObjectId, ManualGripPose Pose, Vector3 CenterInRightWristM, float[] Controls)[] GripReferences =
        {
            // Wrist-local material centres from the supported operator grips.
            // These only guide the distance display and the finger buttons.
            (11, ManualGripPose.Tripod, new Vector3(.050652f,.142191f,.076245f),
                GripControls(.81743f,.34696f,.74982f,.47107f,.33627f,.65207f,.86248f,.15082f,.6888f,.4936f,.346f,.187f)),
            (12, ManualGripPose.Pinch, new Vector3(.021526f,.148919f,.048808f),
                GripControls(1,.0652f,.1134f,.9705f,.6079f,.5427f,.3198f,.3586f)),
            (404, ManualGripPose.Pinch, new Vector3(0.043878f, 0.162566f, 0.057100f), null),
            (Block36Hint, ManualGripPose.Pinch, new Vector3(0.041741f, 0.145335f, 0.066699f),
                GripControls(1f, .729f, 0f, .61f, .556f, .459f, .082f, .311f)),
            (406, ManualGripPose.Pinch, new Vector3(0.041741f, 0.145335f, 0.066699f),
                GripControls(1f, 0.729f, 0f, 0.568f, 0.54f, 0.446f, 0.082f, 0.311f)),
            (406, ManualGripPose.Tripod, new Vector3(0.041499f, 0.145395f, 0.066412f),
                GripControls(1f, 0.684f, 0f, 0.568f, 0.458f, 0.51f, 0.061f, 0.52f,
                    0.55f, 0.55f, 0.386f, 0.721f)),
            // Near-edge thin cups use the raised forearm approach. Request
            // deeper ring flexion but leave each digit to the skin sweep.
            (PhysicalGraspLabDriver.NearCupHint, ManualGripPose.Wrap, new Vector3(.076106f,.104639f,.093561f),
                GripControls(.767f,.445f,.896f,.25f,.575f,.493f,.684f,0,
                    .72f,.66f,.38f,.228f,.967f,.888f,.977f,0)),
            (407, ManualGripPose.Wrap, new Vector3(0.076106f, 0.104639f, 0.093561f),
                GripControls(0.742f, 0.42f, 0.871f, 0.25f, 0.55f, 0.468f, 0.659f, 0f,
                    0.6888f, 0.4936f, 0.346f, 0.187f, 0.779f, 0.699f, 0.515f, 0f)),
        };

        struct WristNudge
        {
            public UpperLimbJointAngles JointTarget;
            public Pose DesiredPose;
            public bool Descending;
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
        readonly bool _acrossBox;
        readonly PhysicalGraspExecutor _executor;
        readonly bool[] _hasHeld;
        readonly bool _looseProps;
        internal int? SideGripCupId { get; set; }
        bool SideGripApproach => SideGripCupId.HasValue;
        bool _passiveSupport;
        int _passiveReceivers;
        readonly ManualGraspFeedback[] _feedback;
        readonly WristNudge?[] _lastNudge = new WristNudge?[2];
        struct ApproachBudget
        {
            public GraspGeometryTarget rim;
            public Quaternion origin;
            public float spent;
        }
        readonly ApproachBudget[] _approachBudget=new ApproachBudget[2];
        const float MaxApproachTurn=5f;

        bool TryClearRim(SeatedHandSide side,int hand,float remaining,ref Pose command,out ApproachBudget trial)
        {
            trial=_approachBudget[hand];
            if(!(_lastNudge[hand] is WristNudge last) || !last.Descending ||
               !last.JointTarget.ApproximatelyEquals(JointTarget(side),.0001f) ||
               !Arms.TryGetStoppedRim(side,out var prop) || SideGripCupId!=prop.objectId ||
               Host.TryGetGraspOwner(prop.objectId,out _))return false;
            var wrist=Wrists[hand];
            if(trial.rim!=prop)trial=new ApproachBudget{rim=prop,origin=wrist.rotation};
            if(trial.spent>=MaxApproachTurn || !Samplers[hand].TryReadSweepSkin(out var points))return false;
            var toLocal=prop.transform.worldToLocalMatrix;
            float radius=prop.DimensionsM.x*.5f,top=prop.DimensionsM.y*.5f;
            float best=prop.FingerStopOffsetM+prop.wallM;
            Vector3 point=default;
            bool found=false;
            foreach(var vertex in points)
            {
                Vector3 p=toLocal.MultiplyPoint3x4(vertex);
                if(Mathf.Abs(p.y-top)>best || Mathf.Abs(Mathf.Sqrt(p.x*p.x+p.z*p.z)-radius)>prop.wallM+best ||
                    !prop.TryProjectLocal(p,out var projected,out var normal,out float distance) ||
                    !(distance>=0f && distance<best) || normal.y<=0f || projected.y<top-1e-6f)continue;
                found=true;
                best=distance;
                point=vertex;
            }
            if(!found)return false;
            var up=prop.transform.up;
            var radial=Vector3.ProjectOnPlane(point-prop.transform.position,up);
            if(radial.sqrMagnitude<1e-8f || Vector3.Dot(up,Vector3.up)<.99f)return false;
            var axis=Vector3.Cross(point-wrist.position,up+.5f*radial.normalized);
            if(axis.sqrMagnitude<1e-8f)return false;
            float available=MaxApproachTurn-Mathf.Max(trial.spent,Quaternion.Angle(trial.origin,wrist.rotation));
            float degrees=Mathf.Min(2.5f*Mathf.Min(1f,remaining/.002f),available);
            float step=.002f*degrees/2.5f;
            if(degrees<.01f)return false;
            var pose=new Pose(wrist.position+Vector3.down*step,Quaternion.AngleAxis(degrees,axis.normalized)*wrist.rotation);
            if(!(Quaternion.Angle(trial.origin,pose.rotation)<=MaxApproachTurn))return false;
            trial.spent+=degrees;
            command=pose;
            return true;
        }

        // Reserve the final steps for the wrist after the original elbow-pole
        // solve. This does not change reach, ROM or pose tolerances.
        static void RefineWrist(ref UpperLimbIkOptions options)
        {
            int extra = Mathf.Max(0,8-options.wristRefinementIterations);
            options.wristRefinementIterations += extra;
            options.maxIterations += extra;
        }

        public ManualGraspDesk(GameObject armsPrefab, Collider table, GraspGeometryTarget[] shapes,
            PhysicalGraspExecutor executor, Mesh cylinderHull, PhysicalGraspBody[] taskBodies = null, bool mirrorLayout = false, int exchangeProp = -1)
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
            if (taskBodies == null) RefineWrist(ref wristIk);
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
            BindForearmSkin(rig, out var leftBend, out var rightBend);

            _acrossBox=exchangeProp==2;
            Bodies = taskBodies ?? new PhysicalGraspBody[Props.Length];
            Targets = new GraspGeometryTarget[Bodies.Length];
            _hasHeld = new bool[Bodies.Length];
            _looseProps=taskBodies==null;
            _feedback = new ManualGraspFeedback[Bodies.Length];
            for (int i = 0; i < Bodies.Length; i++)
            {
                if (taskBodies != null)
                {
                    Targets[i] = Bodies[i].GetComponent<GraspGeometryTarget>();
                    if (!Targets[i] || !Targets[i].TryValidate(out _) || Targets[i].objectId != Bodies[i].objectId)
                        throw new System.InvalidOperationException("Invalid manual target registration");
                    continue;
                }
                var geometry = Props[i];
                GraspGeometryTarget model = shapes.Single(item => item.shape == geometry.Shape);
                Vector2 offset = geometry.DeskOffsetM;
                if(exchangeProp==0 || exchangeProp==3)
                {
                    // Reserve the transfer corridor before the trial starts. Keep all colliders.
                    if(i==1) offset=new Vector2(.212f,.412f);
                    if(i==2) offset=new Vector2(-.16f,.416f);
                    if(i==0 && exchangeProp==3) offset=new Vector2(-.255f,.086f);
                    // Clear the receiving forearm sweep on the small-ball desk.
                    if(i==3 && exchangeProp==0) offset=new Vector2(.046f,.412f);
                }
                if(_acrossBox)
                {
                    // Leave the whole bar accessible from either side on a fresh exchange desk.
                    if(i==0) offset=new Vector2(-.254f,.088f);
                    if(i==2) offset.x=0;
                    if(i==1) offset=new Vector2(-.215f,.412f);
                    if(i==3) offset=new Vector2(.215f,.412f);
                }
                if(mirrorLayout) offset.x=-offset.x;
                Bodies[i] = PlaceProp(404 + i, front + new Vector3(offset.x, 0f, offset.y),
                    model, geometry.SizeM, cylinderHull, out Targets[i]);
                if (geometry.Shape == GraspGeometryTarget.SurfaceShape.Cylinder)
                    Bodies[i].gameObject.AddComponent<DeskCylinderRollingResistance>()
                        .Configure(table, Bodies[i].body, Targets[i].cylinderRadiusM, Targets[i].cylinderHeightM);
            }
            Arms.ConfigureGraspSurfaces(Samplers, Targets, executor, _table, _looseProps);
            foreach (ElenaSkinContactSampler sampler in Samplers)
            {
                sampler.ConfigureGraspDesk(Targets, _table, _looseProps ? executor : null);
                sampler.handDriver.GraspDeskSampler = sampler;
            }

            var area=new Bounds(front + new Vector3(0f, 0.08f, 0.175f),new Vector3(0.63f, 0.28f, 0.36f));
            // Include the whole compound prop and the intended carry space once,
            // without chasing a falling prop or zooming during a grasp.
            if(taskBodies!=null)foreach(var item in taskBodies){
                foreach(var col in item.colliders)if(col && col.enabled)area.Encapsulate(col.bounds);
                var geometry=item.GetComponent<GraspGeometryTarget>();
                if(geometry && geometry.wallM>0 && geometry.cylinderHeightM>.18f){
                    area.Encapsulate(front+new Vector3(0,.43f,.45f));
                }
                if(geometry && geometry.gripSpacingM>.4f)
                    area.Encapsulate(new Bounds(front+new Vector3(0,.1f,.21f),new Vector3(.84f,.22f,.49f)));
            }
            WorkArea=area;
            Root.SetActive(true);
            Arms.PrepareInitialPose();
            leftBend.RefreshInitialBend();
            rightBend.RefreshInitialBend();
        }

        void BindForearmSkin(GameObject rig, out UpperLimbWristSkinBend leftBend,
            out UpperLimbWristSkinBend rightBend)
        {
            var skins = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var left = skins.Single(value => value.name == "Bare forearm skin L");
            var right = skins.Single(value => value.name == "Bare forearm skin R");
            var proximal = skins.Single(value => value.name == "Body");
            leftBend = left.gameObject.AddComponent<UpperLimbWristSkinBend>();
            rightBend = right.gameObject.AddComponent<UpperLimbWristSkinBend>();
            leftBend.Configure(Wrists[0]);
            rightBend.Configure(Wrists[1]);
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

        public string[] Labels => Targets.Select(target => target.name).ToArray();

        public bool SetFingerShape(SeatedHandSide side, int objectId, ManualGripPose? pose, bool prepare=false)
        {
            HandRigDriver hand = Host.GetHand(side);
            hand.FreeWrapJoints=pose==ManualGripPose.Wrap && GripHints.TryGetValue(objectId,out var hint) && hint==PhysicalGraspLabDriver.NearCupHint;
            if (!pose.HasValue)
                return Arms.TrySetHandControls(side, PoseLibrary.OpenPose(hand));

            if (FindTarget(objectId) < 0)
                return false;
            int reference = FindGripReference(objectId, pose.Value);
            if (reference >= 0 && GripReferences[reference].Controls != null)
            {
                bool receiving=_acrossBox && objectId==406 &&
                    pose==ManualGripPose.Pinch && Host.TryGetGraspOwner(objectId,out var owner) &&
                    owner!=(side==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right);
                var target=receiving?ReceiveLongBox:GripReferences[reference].Controls;
                return Arms.TrySetHandControls(side, prepare
                    ? PoseLibrary.Lerp(PoseLibrary.OpenPose(hand),target,.67f):target);
            }

            float[] controls;
            switch (pose.Value)
            {
                case ManualGripPose.Pinch:
                    controls = PinchControls(hand);
                    break;
                case ManualGripPose.Tripod:
                    controls = ManualPinchPose.Build(hand);
                    for (int joint = 0; joint < 3; joint++)
                    {
                        controls[4 + joint] *= 0.62f;
                        controls[8 + joint] = controls[4 + joint];
                        controls[12 + joint] = controls[16 + joint] = 0f;
                    }
                    break;
                case ManualGripPose.Wrap:
                    controls = PoseLibrary.Lerp(PoseLibrary.OpenPose(hand), PoseLibrary.FistPose(hand), 0.68f);
                    controls[3] = 0.78f;
                    break;
                default:
                    return false;
            }
            return Arms.TrySetHandControls(side, prepare ? PoseLibrary.Lerp(PoseLibrary.OpenPose(hand), controls,.67f) : controls);
        }

        static float[] PinchControls(HandRigDriver hand)
        {
            var shape=ManualPinchPose.Build(hand);
            for(int i=4;i<=6;i++) shape[i]*=.55f;
            return shape;
        }

        public bool SetNarrowPinch(SeatedHandSide side)
        {
            var shape=PinchControls(Host.GetHand(side));
            // Bring the index pad closer to its own pinch axis before
            // approaching. A splayed fingertip can block the other index
            // while the receiving thumb is still clear of the ball.
            for(int i=0;i<8;i++)
                if(i%4!=3) shape[i]*=i<4 ? .91f : .96f;
            return Arms.TrySetHandControls(side,shape);
        }

#if UNITY_EDITOR
        internal Pose LastWristRequest { get; private set; }
#endif
        public bool TryNudgeWrist(SeatedHandSide side, Vector3 offset,float degrees=0,Vector3 axis=default)
        {
            int index = HandIndex(side);
            Pose command = WristCommandPose(side);
            ApproachBudget trial=default;
            bool guided=false;
            bool down=SideGripApproach && degrees==0 && float.IsFinite(offset.y) && offset.y<0 && offset.x==0 && offset.z==0;
            if(!down && (degrees!=0 || offset.sqrMagnitude>0 || !SideGripApproach))_approachBudget[index]=default;
            command.position += offset;
            if(degrees!=0) command.rotation=Quaternion.AngleAxis(degrees,axis==default?Vector3.up:axis)*command.rotation;
            // Translate a loaded cup from the measured wrist orientation.
            // A yaw command always stays under the operator's control.
            Transform carriedCup=null;
            if(degrees==0f)
                foreach(var hint in GripHints)
                    if(hint.Value==PhysicalGraspLabDriver.NearCupHint && Host.TryGetGraspOwner(hint.Key,out var owner) && (int)owner==index)
                    {
                        int slot=FindTarget(hint.Key);
                        if(slot>=0) carriedCup=Bodies[slot].transform;
                        break;
                    }
            var options=Arms.ikOptions;
            if(carriedCup)
            {
                // Keep at most one unfinished nudge in the same direction.
                // Never accumulate a target behind a sustained obstruction.
                var wrist=Wrists[index];
                if(_lastNudge[index] is WristNudge pending &&
                   pending.JointTarget.ApproximatelyEquals(JointTarget(side),.0001f) && !Arms.IsCarryLimited(side))
                {
                    var lag=pending.DesiredPose.position-wrist.position;
                    if(Vector3.Dot(lag,offset)>0 && lag.magnitude<offset.magnitude)
                        command.position=pending.DesiredPose.position+offset;
                }
                command.rotation=wrist.rotation;
                // On descent request a small tilt correction via IK only.
                if(offset.y<0f)
                {
                    var upright=Quaternion.FromToRotation(carriedCup.up,Vector3.up);
                    command.rotation=Quaternion.RotateTowards(Quaternion.identity,upright,1.5f)*command.rotation;
                }
                Arms.ikOptions.orientationWeightM=.025f;
            }
            Pose fallback=command;
            if(SideGripApproach && degrees==0f && offset.sqrMagnitude>0f)
            {
                bool loaded=false;
                foreach(var item in Bodies)
                    if(Host.TryGetGraspOwner(item.ObjectId,out var holder) && (int)holder==index)
                    {
                        loaded=true;
                        break;
                    }
                // During an empty translating approach the rotation is a secondary
                // objective. Preserve reach, ROM, both final pose tests and the
                // normal weight for loaded hands and deliberate wrist rotation.
                if(!loaded)
                {
                    // Translation has no rotation input. Start at the measured
                    // wrist instead of accumulating residual from an old pose.
                    command.rotation=Wrists[index].rotation;
                    fallback=command;
                    if(down)guided=TryClearRim(side,index,-offset.y,ref command,out trial);
                    RefineWrist(ref Arms.ikOptions);
                    Arms.ikOptions.orientationWeightM=.025f;
                }
                else _approachBudget[index]=default;
            }
#if UNITY_EDITOR
            LastWristRequest=command;
#endif
            bool accepted;
            UpperLimbIkResult result;
            try {
                accepted=Arms.TrySetWorldWristWithinTurn(side,command.position,command.rotation,
                    UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out result,
                    guided ? (Quaternion?)trial.origin : null,MaxApproachTurn);
                if(guided && !accepted)
                {
                    command=fallback;
                    guided=false;
#if UNITY_EDITOR
                    LastWristRequest=command;
                    Debug.Log("[RimApproach] rejected probe, using original descent");
#endif
                    accepted=Arms.TrySetWristTargetWorld(side,command.position,command.rotation,
                        UpperLimbInputProvenance.KinematicInference,"physical_grasp_lab_desktop",out result);
                }
            }
            finally { Arms.ikOptions=options; }
#if UNITY_EDITOR
            if(guided)
                Debug.Log($"[RimApproach] side={side} cup={trial.rim.objectId} accepted={accepted} plannedDeg={trial.spent:F4} initialToCommandDeg={Quaternion.Angle(trial.origin,command.rotation):F5} residualMm={result.positionResidualM*1000:F5}");
#endif
            if (!accepted)
            {
                Debug.Log($"Wrist refusal {side} mm={result.positionResidualM*1000:F5} deg={result.orientationResidualDeg:F4} n={result.iterations} status={result.status} reach={result.analyticReach.ReachStatus}");
                return false;
            }
            if(guided)_approachBudget[index]=trial;
            _lastNudge[index] = new WristNudge { JointTarget = JointTarget(side), DesiredPose = command, Descending=down };
            return true;
        }

        public bool TryGetPropAim(SeatedHandSide side, int objectId, ManualGripPose pose, out Vector3 wristOffset)
        {
            wristOffset = default;
            int target = FindTarget(objectId);
            if (target < 0)
                return false;
            int reference = FindGripReference(objectId, pose);
            if (reference < 0)
                return false;
            int hand = HandIndex(side);
            Vector3 centerInWrist = GripReferences[reference].CenterInRightWristM;
            if (side == SeatedHandSide.Left)
                centerInWrist.x = -centerInWrist.x;
            Pose command = WristCommandPose(side);
            wristOffset = Bodies[target].body.position - command.rotation * centerInWrist -
                Wrists[hand].position;
            if(_acrossBox && objectId==406)
                wristOffset+=Bodies[target].body.rotation*Vector3.right*(side==SeatedHandSide.Left?-.09f:.09f);
            if(objectId==406 && pose==ManualGripPose.Pinch)
            {
                // The index pad at the top edge can lose its opposing face during
                // the single unpowered step. Indicate a lower approach on either
                // side. Only the displayed guide changes, never a wrist or body.
                bool receiving = _acrossBox && Host.TryGetGraspOwner(objectId, out var owner) &&
                    (int)owner!=hand;
                if(receiving)
                {
                    float dt=Time.fixedDeltaTime;
                    // Allow part of the unsupported travel on both sides.
                    // The right palm starts slightly lower than the left.
                    float free=Mathf.Max(0f,-Physics.gravity.y)*dt*dt;
                    float travel=Mathf.Min((side==SeatedHandSide.Right?.42f:.5f)*free,
                        Targets[target].DimensionsM.y*.1f);
                    wristOffset+=Vector3.down*travel;
                    // Half the smallest desktop nudge along the pinch axis.
                    // The skin sweep, not this hint, determines the final grip.
                    wristOffset-=Bodies[target].body.rotation*Vector3.forward*.00025f;
                }
                else if(side==SeatedHandSide.Right)
                    wristOffset+=new Vector3(0,.0005f,.0005f);
            }
            return true;
        }

        Pose WristCommandPose(SeatedHandSide side)
        {
            int index = HandIndex(side);
            Transform wrist = Wrists[index];
            if (Arms.IsCarryLimited(side) || !(_lastNudge[index] is WristNudge last) ||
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

        // Optional per-desk operator hints. Object IDs and contact authorization are never remapped.
        internal readonly System.Collections.Generic.Dictionary<int,int> GripHints = new System.Collections.Generic.Dictionary<int,int>();
        int FindGripReference(int objectId, ManualGripPose pose)
        {
            int hint=GripHints.TryGetValue(objectId,out var reference)?reference:objectId;
            return System.Array.FindIndex(GripReferences, item => item.ObjectId == hint && item.Pose == pose);
        }

        static float[] GripControls(params float[] firstDigits)
        {
            var controls = new float[20];
            for (int i = 3; i < controls.Length; i += 4)
                controls[i] = 0.50f;
            System.Array.Copy(firstDigits, controls, firstDigits.Length);
            return controls;
        }

        const float CylinderContactOffset = .0045f;

        public void CheckLoosePropSupport(ContactGraspLabDriver contacts)
        {
            if(!_looseProps || _executor.ActiveBindingCount==0) return;
            foreach(var target in Targets)
            {
                int id=target.objectId;
                if(!_executor.TryGetBinding(id,out var b) || !b.Valid) continue;
                // A missing or rejected observation must never keep the spring
                // pulling during the Host's separate ownership debounce interval.
                if(!contacts.TryGetManualGraspProximity(b.OwnerHand,id,out var current) ||
                   !string.IsNullOrEmpty(current.RejectionReason) || !current.ValidSkinClearance)
                {
                    _executor.SetSeparated(id,b.OwnerHand,true);
                    continue;
                }
                if(current.SupportMask!=0)
                    _executor.SetSeparated(id,b.OwnerHand,false);
                else if(current.MinimumSkinDistanceM>VirtualHandHost.ManualContactEnterM)
                    _executor.SetSeparated(id,b.OwnerHand,true);
            }
        }

        public void ObserveGrasps(ContactGraspLabDriver contacts)
        {
            for (int index = 0; index < Targets.Length; index++)
            {
                _feedback[index] = ReadGrasp(index,contacts);
                if (_looseProps && _hasHeld[index] &&
                    Targets[index].shape == GraspGeometryTarget.SurfaceShape.Cylinder)
                {
                    // Predict rim travel only for the unowned falling body.
                    // The analytic radius, rest separation and grip gates stay fixed.
                    var prop = Targets[index];
                    var body = Bodies[index].body;
                    float margin = CylinderContactOffset;
                    if (!_feedback[index].Owner.HasValue && !body.IsSleeping())
                    {
                        float reach = .5f * Mathf.Sqrt(4f * prop.cylinderRadiusM * prop.cylinderRadiusM +
                            prop.cylinderHeightM * prop.cylinderHeightM);
                        // Contact generation precedes the next solve. Include
                        // the velocity gravity will add during that step.
                        float dt = Time.fixedDeltaTime;
                        Vector3 predicted = body.velocity;
                        if (body.useGravity) predicted += Physics.gravity * dt;
                        float travel = (Mathf.Max(body.velocity.magnitude, predicted.magnitude) +
                            reach * body.angularVelocity.magnitude) * dt;
                        if (float.IsFinite(travel))
                            margin = Mathf.Max(margin, Mathf.Min(travel, .25f * prop.cylinderRadiusM));
                    }
                    if (prop.sceneCollider.contactOffset != margin) prop.sceneCollider.contactOffset = margin;
                }
                // A one-sided contact at the end of a long box torques it
                // into the opposite palm. Introduce both skin surfaces at
                // the same physics step, while the giver still owns the box.
                if (!_passiveSupport && _acrossBox && _feedback[index].State == ManualGraspState.Lifted &&
                    Targets[index].shape == GraspGeometryTarget.SurfaceShape.Box &&
                    _feedback[index].Owner is FingerContactHand owner)
                {
                    var other = owner == FingerContactHand.Left ? FingerContactHand.Right : FingerContactHand.Left;
                    if (contacts.TryGetManualGraspProximity(other, Targets[index].objectId, out var pad) &&
                        string.IsNullOrEmpty(pad.RejectionReason) && pad.ValidSkinClearance &&
                        (pad.SupportMask & (pad.SupportMask - 1)) != 0)
                        _passiveReceivers |= (1 << (int)owner) | (1 << (int)other);
                }
                if((_looseProps || Samplers[0].GuardCylinderRelease) && _hasHeld[index] &&
                   (!_feedback[index].Owner.HasValue ||
                   _feedback[index].State==ManualGraspState.Separating))
                    _passiveSupport=true;
            }
            // Before first release the contact guard already bounds approach.
            // Once a prop is free to fall keep both passive surfaces live.
            if (!_passiveSupport && _passiveReceivers == 0) return;
            for (int h = 0; h < Samplers.Length; h++)
                if (_passiveSupport || (_passiveReceivers & (1 << h)) != 0)
                    Samplers[h].SyncDeskSupport(Root.transform);
            if (!_looseProps) return;
            for (int i = 0; i < Targets.Length; i++)
                if (_hasHeld[i] && !_feedback[i].Owner.HasValue &&
                    Targets[i].shape == GraspGeometryTarget.SurfaceShape.Cylinder &&
                    !_executor.TryGetBinding(Targets[i].objectId, out _))
                    GuardFallingRim(Targets[i], Bodies[i].body, Bodies[i].dynamicFriction);
        }

        // A moving rim can cross a one-sided triangle before the next
        // manifold is built. Predict its pose and apply a unilateral normal
        // impulse at the closest point, using the full rotational inertia.
        void GuardFallingRim(GraspGeometryTarget prop, Rigidbody body, float friction)
        {
            if (body.isKinematic || body.IsSleeping()) return;
            float dt = Time.fixedDeltaTime;
            Vector3 v = body.velocity, w = body.angularVelocity;
            if (body.useGravity) v += Physics.gravity * dt;
            // Rotation can move the closest point between the cap and
            // the barrel. Reserve a fraction of that rim travel for the
            // contact solver. There is no additional gap at rest.
            float rotationalTravel = w.magnitude * prop.DimensionsM.magnitude * .5f * dt;
            float guard = Mathf.Min(.002f, .2f * (v.magnitude * dt + rotationalTravel));
            // A second rim contact can redirect the spin during this solve.
            // Reserve up to half the angular sweep, bounded by the collider
            // contact skin. Pure translation keeps its original margin.
            guard = Mathf.Max(guard, Mathf.Min(.75f * CylinderContactOffset, .35f * rotationalTravel));
            Vector3 com = body.worldCenterOfMass;
            Vector3 localCom = body.centerOfMass;
            Vector3 inertia = body.inertiaTensor;
            if (inertia.x <= 0f || inertia.y <= 0f || inertia.z <= 0f) return;
            Quaternion principal = body.rotation * body.inertiaTensorRotation;
            for (int iteration = 0; iteration < 8; iteration++)
            {
                Quaternion rotation = Quaternion.AngleAxis(w.magnitude * dt * Mathf.Rad2Deg, w)
                    * body.rotation;
                Vector3 center = com + v * dt - rotation * localCom;
                Matrix4x4 inverse = Matrix4x4.TRS(center, rotation, Vector3.one).inverse;
                float gap = guard;
                Vector3 normal = default, point = default;
                foreach (var hand in Samplers)
                    hand.ClosestPassiveCylinderPoint(prop, inverse, ref gap, ref normal, ref point);
                if (!(gap < guard - .00001f)) return;
                Vector3 axis = -(rotation * normal);
                Vector3 arm = body.rotation * (point - localCom);
                Vector3 torque = Vector3.Cross(arm, axis);
                Vector3 t = Quaternion.Inverse(principal) * torque;
                Vector3 response = principal * new Vector3(t.x / inertia.x, t.y / inertia.y, t.z / inertia.z);
                float inverseMass = 1f / body.mass + Vector3.Dot(torque, response);
                float closing = -Vector3.Dot(axis, v + Vector3.Cross(w, arm));
                float impulse = Mathf.Min((guard - gap) / dt, closing) / inverseMass;
                if (!(impulse > 0f) || !float.IsFinite(impulse)) return;
                body.AddForceAtPosition(impulse * axis, com + arm, ForceMode.Impulse);
                v += impulse * axis / body.mass;
                w += impulse * response;
                // Account for sliding at this contact only. The passive mesh is
                // stationary during the solve. Limit the impulse by both the
                // load carried here and the effective mass at the rim.
                Vector3 drag = SlidingImpulse(v + Vector3.Cross(w,arm), axis, arm,
                    principal, inertia, body.mass, friction, impulse, out var spinChange);
                if (drag.sqrMagnitude > 0f)
                {
                    body.AddForceAtPosition(drag,com+arm,ForceMode.Impulse);
                    v += drag/body.mass;
                    w += spinChange;
                }
                // The predictive palm contact also carries a normal load.
                // Apply the same bounded rolling loss as for a tabletop hit.
                w += DeskCylinderRollingResistance.Apply(body,w,axis,impulse,prop.cylinderRadiusM);
            }
        }

        internal static Vector3 SlidingImpulse(Vector3 velocity, Vector3 normal, Vector3 arm,
            Quaternion principal, Vector3 inertia, float mass, float friction, float load, out Vector3 spinChange)
        {
            spinChange = Vector3.zero;
            if (!(mass > 0f && friction > 0f && load > 0f &&
                inertia.x > 0f && inertia.y > 0f && inertia.z > 0f)) return Vector3.zero;
            Vector3 slip = Vector3.ProjectOnPlane(velocity, normal);
            float speed = slip.magnitude;
            if (!(speed > 1e-6f) || !float.IsFinite(speed)) return Vector3.zero;
            Vector3 tangent = -slip / speed;
            Vector3 spin = Vector3.Cross(arm, tangent);
            Vector3 u = Quaternion.Inverse(principal) * spin;
            Vector3 angular = principal * new Vector3(u.x/inertia.x, u.y/inertia.y, u.z/inertia.z);
            float inverseMass = 1f/mass + Vector3.Dot(spin, angular);
            float impulse = Mathf.Min(friction * load, speed / inverseMass);
            if (!(impulse > 0f) || !float.IsFinite(impulse)) return Vector3.zero;
            spinChange = impulse * angular;
            return impulse * tangent;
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

        ManualGraspFeedback ReadGrasp(int index,ContactGraspLabDriver contacts)
        {
            Bounds prop = Targets[index].sceneCollider.bounds;
            foreach(var part in Bodies[index].colliders) prop.Encapsulate(part.bounds);
            float gap = prop.min.y - _table.max.y;
            int id=Targets[index].objectId;
            if (Host.TryGetGraspOwner(id,out var owner,out var mode) &&
                _executor.TryGetBinding(id,out var binding) && binding.Valid &&
                binding.Mode==mode && binding.OwnerHand==owner)
            {
                _hasHeld[index] = true;
                if(binding.Separated)
                    return new ManualGraspFeedback(ManualGraspState.Separating,owner,mode,Mathf.Max(0f,gap));
                return new ManualGraspFeedback(gap >= LiftedClearanceM ?
                    ManualGraspState.Lifted : ManualGraspState.Holding, owner, mode, Mathf.Max(0f, gap));
            }

            Rigidbody body = Bodies[index].body;
            Vector3 center = prop.center;
            bool overTable = center.x >= _table.min.x && center.x <= _table.max.x &&
                center.z >= _table.min.z && center.z <= _table.max.z;
            bool round = _looseProps && Targets[index].shape == GraspGeometryTarget.SurfaceShape.Cylinder;
            if (round)
            {
                // A rotated mesh AABB includes empty space below a resting
                // barrel. Project the actual axial and circular supports.
                Vector3 axis = body.rotation * Vector3.up;
                gap = body.position.y - _table.max.y -
                    Mathf.Abs(axis.y) * Targets[index].cylinderHeightM * .5f -
                    Vector3.ProjectOnPlane(axis, Vector3.up).magnitude * Targets[index].cylinderRadiusM;
            }
            bool settled = overTable && Mathf.Abs(gap) <= 0.002f && body.velocity.sqrMagnitude <= .0016f &&
                (round
                    ? ManualGraspFeedback.WithinCylinderSpeed(body.GetPointVelocity(body.position), body.angularVelocity,
                        body.rotation * Vector3.up, Targets[index].cylinderRadiusM, Targets[index].cylinderHeightM * .5f)
                    : ManualGraspFeedback.WithinPlacementSpeed(prop, body.worldCenterOfMass,
                        body.velocity, body.angularVelocity));
            // Ground contact alone can be a false positive when the object
            // settles through a stationary open hand.
            if(settled && _hasHeld[index] && _looseProps)
                for(int h=0;h<Samplers.Length;h++)
                    if(!contacts.TryGetManualGraspProximity((FingerContactHand)h,Targets[index].objectId,out var sample)
                       || !sample.ValidSkinClearance)
                        settled=false;
            var state = !_hasHeld[index] ? ManualGraspState.Unheld :
                settled ? ManualGraspState.Placed : ManualGraspState.Released;
            return new ManualGraspFeedback(state, null, GraspMode.None, Mathf.Max(0f, gap));
        }

        PhysicalGraspBody PlaceProp(int id, Vector3 floor, GraspGeometryTarget model, Vector3 sizeM,
            Mesh cylinderHull, out GraspGeometryTarget target)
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
                    // The stock 20-gon is nearly 0.5 mm inside the analytic surface.
                    // Reuse the palm lab's unit 120-gon with the same surface transform.
                    cylinder.sharedMesh = cylinderHull;
                    cylinder.convex = true;
                    collider = cylinder;
                    break;
                default:
                    var sphere = workpiece.AddComponent<SphereCollider>();
                    sphere.radius = sizeM.x * 0.5f;
                    collider = sphere;
                    break;
            }
            // Generate contacts before the rotating rim crosses a palm
            // triangle. This does not change the rest offset or grip radius.
            float placementGap = model.shape == GraspGeometryTarget.SurfaceShape.Cylinder ? CylinderContactOffset : .001f;
            collider.contactOffset = placementGap;

            target = workpiece.AddComponent<GraspGeometryTarget>();
            target.objectId = id;
            target.targetId = "manual-table-" + id;
            target.shape = model.shape;
            target.sphereRadiusM = sizeM.x * 0.5f;
            target.boxSizeM = sizeM;
            target.cylinderRadiusM = sizeM.x * 0.5f;
            target.cylinderHeightM = sizeM.y;
            target.sceneCollider = collider;
            // The rotating cylinder uses its live, velocity-dependent rim margin.
            if (model.shape != GraspGeometryTarget.SurfaceShape.Cylinder)
                target.PlacementGapM = placementGap;
            var profile = workpiece.AddComponent<PhysicalGraspBody>();
            profile.objectId = id;
            profile.body = workpiece.AddComponent<Rigidbody>();
            profile.colliders = new[] { collider };
            // On release the convex cylinder can rotate into the open palm
            // even when its centre is moving away. Include angular motion in CCD.
            profile.UseSpeculativeCcd = model.shape == GraspGeometryTarget.SurfaceShape.Cylinder;
            profile.massKg = 0.035f;
            // Minimize solver lag at the guarded skin surface under gravity.
            profile.linearSpring = 1600f;
            profile.linearDamper = 12f;
            profile.maxForceN = 10f;
            profile.angularSpring = 0.03f;
            profile.angularDamper = 0.001f;
            bool bar=_acrossBox && target.shape==GraspGeometryTarget.SurfaceShape.Box;
            // Stop at the measured face when closing on a long bar. Avoid
            // preloading the contact manifold before the second support arrives.
            if (bar) target.FingerStopOffsetM = HandRigDriver.DesktopGraspPenetrationToleranceM;
            if (bar || target.shape == GraspGeometryTarget.SurfaceShape.Cylinder)
            {
                // Critical damping about the transverse axis. Off-centre grips magnify
                // residual yaw oscillation into fingertip penetration on the long faces.
                float radius = target.cylinderRadiusM;
                float inertia = profile.massKg * (bar ? sizeM.x*sizeM.x+sizeM.z*sizeM.z :
                    3f * radius * radius + sizeM.y * sizeM.y) / 12f;
                const float tiltFrequencyRadPerSecond = 38f;
                profile.angularSpring = inertia * tiltFrequencyRadPerSecond * tiltFrequencyRadPerSecond;
                profile.angularDamper = (bar?2.6f:2f)*inertia*tiltFrequencyRadPerSecond;
            }
            // A newly opposed pad can perturb the far end of a long bar.
            // Bound the damping moment by the same pinch force acting over
            // one tenth of the short dimension. No drive on a released body.
            profile.maxTorqueNm=bar?Mathf.Min(.03f,profile.maxForceN*.1f*Mathf.Min(sizeM.y,sizeM.z)):.015f;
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

    // A smooth convex hull has almost no rolling loss under Coulomb friction.
    // Approximate a compliant desk mat. Only resist roll on the table, never flight.
    internal sealed class DeskCylinderRollingResistance : MonoBehaviour
    {
        Collider _table;
        Rigidbody _body;
        float _radius, _height;

        internal void Configure(Collider table, Rigidbody body, float radius, float height)
        {
            _table = table;
            _body = body;
            _radius = radius;
            _height = height;
        }

        // Both rims must be within the desk contact band. A leaning
        // cylinder pivots on one rim and has a different moment arm.
        internal static bool FlatBarrel(Vector3 axis,Vector3 normal,float height) =>
            height>0f && Mathf.Abs(Vector3.Dot(axis,normal))*height<=.001f;

        internal static float RollingDrag(float omega, float velocity, float mass, float radius,
            float inverseInertia, float budget, out float torque)
        {
            torque = 0f;
            if (!(velocity > 0f && omega > 0f && mass > 0f && radius > 0f &&
                inverseInertia > 0f && budget > 0f && float.IsFinite(budget))) return 0f;
            float effective = 1f / inverseInertia + mass * radius * radius;
            float dw = Mathf.Min(budget / effective, Mathf.Min(omega, velocity / radius));
            float drag = mass * radius * dw;
            if (!float.IsFinite(drag) || !(drag > 0f)) return 0f;
            torque = dw / inverseInertia;
            return drag;
        }

        void OnCollisionEnter(Collision collision) => ResistRoll(collision);
        void OnCollisionStay(Collision collision) => ResistRoll(collision);

        void ResistRoll(Collision collision)
        {
            if (collision.collider != _table || _body.isKinematic || _body.IsSleeping()) return;
            float support = Mathf.Abs(collision.impulse.y);
            if (!(support > 0f)) return;
            for (int i = 0; i < collision.contactCount; ++i)
            {
                Vector3 normal = collision.GetContact(i).normal;
                if (normal.y < .95f) continue;
                Apply(_body,_body.angularVelocity,normal,support,_radius,
                    FlatBarrel(_body.rotation * Vector3.up,normal,_height));
                break;
            }
        }

        internal static Vector3 Apply(Rigidbody body, Vector3 angularVelocity, Vector3 normal,
            float support, float radius, bool table = false)
        {
            if (!(support > 0f && radius > 0f)) return Vector3.zero;
            // A tilted cylinder also rolls around its rim. Oppose rotation
            // tangent to the contact plane, leaving normal spin alone.
            Vector3 roll = Vector3.ProjectOnPlane(angularVelocity, normal);
            float speed = roll.magnitude;
            if (!(speed > 1e-6f)) return Vector3.zero;
            Vector3 axis = roll / speed;
            Quaternion principal = body.rotation * body.inertiaTensorRotation;
            Vector3 u = Quaternion.Inverse(principal) * axis;
            Vector3 inertia = body.inertiaTensor;
            if (!(inertia.x > 0f && inertia.y > 0f && inertia.z > 0f)) return Vector3.zero;
            float inverse = u.x*u.x/inertia.x + u.y*u.y/inertia.y + u.z*u.z/inertia.z;
            if (!(inverse > 0f)) return Vector3.zero;
            // Resolve the actual normal impulse, including intermittent rim
            // contacts. A static weight cap would discard load across bounces.
            const float rollingCoefficient = .05f;
            float budget = rollingCoefficient * support * radius;
            float impulse = Mathf.Min(speed / inverse, budget);
            if (!(impulse > 0f) || !float.IsFinite(impulse)) return Vector3.zero;
            // A flat barrel rolling on the mat has coupled translation and
            // rotation. A torque alone leaves slip for the next solve, which
            // can restart motion. Share the same rolling moment between them.
            if (table && Mathf.Abs(Vector3.Dot(axis, body.rotation * Vector3.up)) > .999f)
            {
                Vector3 tangent = Vector3.Cross(axis, normal);
                float forward = Vector3.Dot(body.velocity, tangent);
                float drag = RollingDrag(speed, forward, body.mass, radius, inverse, budget, out float torque);
                if (drag > 0f)
                {
                    impulse = torque;
                    body.AddForce(-drag * tangent, ForceMode.Impulse);
                }
            }
            body.AddTorque(-axis * impulse, ForceMode.Impulse);
            return -impulse * (principal * new Vector3(u.x/inertia.x,u.y/inertia.y,u.z/inertia.z));
        }
    }
}
