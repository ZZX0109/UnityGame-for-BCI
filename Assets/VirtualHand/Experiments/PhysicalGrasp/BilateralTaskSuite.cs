// GLM bilateral task suite (H18-106 follow-on work order, 2026-12-11):
// five bimanual ADL tasks on the accepted PhysicalGraspLab manual desk,
// switched through an in-scene menu. Everything reuses the accepted
// chain — the ManualGraspDesk dual-arm rig, its table geometry and its
// grasp feedback — and only adds task-owned props and scoring decided
// by the actual manipulation. A player may pause, adjust and retry at
// any time. Software simulation only — no patient measurement and no
// clinical claim.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public enum BilateralTaskId
    {
        PourMilk = 0,
        CutPotato = 1,
        UnscrewLid = 2,
        CapPen = 3,
        CarryTray = 4,
    }

    // Production ownership is copied only from a matching live Host + joint.
    public class BilateralProp
    {
        public string Name;
        public GameObject Root;
        public Rigidbody Body;
        public Collider Collider;
        /// <summary>World-space collider size recorded at build time;
        /// EditMode has no physics refresh, so bounds are computed
        /// from this instead of Collider.bounds.</summary>
        public Vector3 Size;
        public int SupportMask;
        public bool Held;
        public SeatedHandSide? Holder;
        /// <summary>Second grip for two-hand carries (the tray).</summary>
        public SeatedHandSide? SecondHolder;

        public Vector3 Position => Root.transform.position;
        public Quaternion Rotation => Root.transform.rotation;

        public PhysicalGraspBody Profile;
        public int Id => Profile.objectId;
        public Vector3 Initial;
        public Quaternion InitialRotation;
        public void ClearOwnership()
        {
            SupportMask=0;
            Holder = SecondHolder = null;
            Held = false;
        }
    }

    /// <summary>The five-task bimanual suite. One instance drives all
    /// tasks; the menu selects the active one and reset/retry is free.
    /// Scoring is decided by the actual manipulation only.</summary>
    public sealed class BilateralTaskSuite
    {
        // ---- shared desk constants (metres, litres) ----
        public const float PourFlowRateLPerSecond = 0.22f;
        public const float JugCapacityL = 1.0f;
        public const float CupCapacityL = 0.5f;
        public const float TargetFillFraction = 0.5f;
        public const float SuccessHalfWindowL = 0.05f; // ±0.05 L of target
        public const float PourTiltThresholdDeg = 55f;
        // A single step just below the flow threshold can precede a dropped jug.
        internal const float PourReturnDeg = 45f;
        public const float SliceMinM = 0.006f;
        public const float SliceMaxM = 0.024f;
        public const float LidRequiredTurns = 3f;
        public const float CapInsertRequiredM = 0.024f;
        public const float TraySpillTiltDeg = 25f;

        readonly Func<Vector3> _deskCenter;
        readonly Func<Vector3> _deskSize;
        readonly Action<string> _log;
        readonly BoxCollider _desk;
        int _nextId=600;
        bool _lidUnlocked, _capApproach, _transported, _sliceReady;
        int _stable;
        internal int StableSteps=>_stable;
#if UNITY_EDITOR
        internal float? MeasuredToolGap {get;private set;}
#endif
        float _lastDepth, _previousSliceHeight;
        Quaternion _relativeLid;
        bool _hasLid;
        public IEnumerable<BilateralProp> ActiveProps => PropsFor(ActiveTask);
        public BilateralTaskSuite(Collider desk, Action<string> log)
            : this(()=>desk.bounds.center, ()=>desk.bounds.size, log) { _desk = desk as BoxCollider; }


        public BilateralTaskId ActiveTask { get; private set; } =
            BilateralTaskId.PourMilk;

        // ---- task 1: pour milk ----
        internal bool BottleDesk { get; set; }
        internal bool DirectCutDesk { get; set; }
        KitchenCut kitchen;
        internal void ProtectBlade(PhysicalGraspLabDriver lab)=>kitchen?.Protect(lab);
        internal bool CapLatched=>capDetent && capDetent.connectedBody==Pen.Body;
        internal BilateralTaskId? HomeProps;
        WaterBottleView props;
        internal bool SideGripDesk { get; set; }
        public BilateralProp Cup;
        public BilateralProp Jug;
        public float MilkInCupL;
        public float MilkSpilledL;
        public float RemainingMilkL=>Mathf.Max(0,JugCapacityL-MilkInCupL-MilkSpilledL);
        public float FlowLPerSecond { get; private set; }
        // The tall desktop vessels have a measured bore. The 500 mL line is
        // the cup's working limit, not its rim. Density in kg/L.
        const float MilkDensity=1.03f;
        static void SetLoad(BilateralProp prop,float kg)
        {
            if(prop.Profile.massKg==kg)return;
            prop.Profile.massKg=prop.Body.mass=kg;
            prop.Profile.linearDamper=2*Mathf.Sqrt(kg*prop.Profile.linearSpring);
            float inertia=kg*(1.5f*prop.Size.x*prop.Size.x+prop.Size.y*prop.Size.y)/12;
            prop.Profile.angularDamper=2*Mathf.Sqrt(inertia*prop.Profile.angularSpring);
        }
        void UpdateLiquid()
        {
            if(!SideGripDesk)return;
            SetLoad(Jug,.22f+RemainingMilkL*MilkDensity);
            SetLoad(Cup,.16f+MilkInCupL*MilkDensity);
            props?.Levels(MilkInCupL,RemainingMilkL);
        }
        // The renderer consumes the same emission and mouth intersection
        // as the volume integrator. A miss has no cup endpoint.
        public Ray? MilkStream { get; private set; }
        public float? StreamToCupM { get; private set; }
        public const float StreamRadiusM=.005f;
        internal Func<Ray,float,bool> StreamClear;
        public bool StreamBlocked { get; private set; }
        /// <summary>True when a pour was interrupted mid-fill: the jug
        /// left the cup mouth while the cup was below the target.</summary>
        public bool PourPausedMidway;
        public bool PourSuccess;
        public bool Practice { get; set; }
        public float SpillLimitL { get; set; } = .03f;
        public float ValidPourSeconds { get; private set; }
        public bool PourInterrupted { get; private set; }
        // The stabilising hand can intersect the jug even when its fingertips
        // are clear. Use the full deformed skin in both directions.
        bool _gapBlocked;
        public bool CarryBlocked { get; private set; }
        public bool PourBlocked => _gapBlocked || StreamBlocked || CarryBlocked;
        public void ObservePourGaps(float leftToJug, float rightToCup)
        {
            _gapBlocked=!(leftToJug>=0 && rightToCup>=0) ||
                float.IsInfinity(leftToJug) || float.IsInfinity(rightToCup);
        }
        bool _toolClear,_liveContacts;
        public void ObserveToolGap(float meters)
        {
            _liveContacts=true;
#if UNITY_EDITOR
            MeasuredToolGap=float.IsFinite(meters)?meters:(float?)null;
#endif
            _toolClear=meters>0 && !float.IsInfinity(meters);
        }
        Vector3 _cutStart;
        // Editor fixtures supply contact masks explicitly. A held flag alone never qualifies.
        static bool Supported(BilateralProp prop, SeatedHandSide side) =>
            prop.Held && prop.Holder==side && (prop.SupportMask & (prop.SupportMask-1) & 31)!=0;
        public bool BothSupported => ActiveTask==BilateralTaskId.PourMilk
            ? Supported(Cup,SeatedHandSide.Left) && Supported(Jug,SeatedHandSide.Right)
            : ActiveTask==BilateralTaskId.CutPotato &&
              (Supported(Potato,SeatedHandSide.Left) ||
               (holderLink && holderLink.connectedBody==Holder.Body && Supported(Holder,SeatedHandSide.Left))) &&
              Supported(Knife,SeatedHandSide.Right) && _toolClear;
        public bool PourQuality => !PourInterrupted && MilkSpilledL<=Mathf.Max(0,SpillLimitL) && ValidPourSeconds>0;


        // ---- task 2: cut potato ----
        public BilateralProp Potato,Holder;
        FixedJoint holderLink;
        public BilateralProp Knife;
        /// <summary>Cutting board the potato rests on; the left hand
        /// grips it to re-position potato+board as one unit.</summary>
        public BilateralProp Board;
        public List<float> SliceThicknessesM = new List<float>();
        bool _knifeWasOverPotato;

        // ---- task 3: unscrew lid ----
        public BilateralProp Jar,JarGrip;
        FixedJoint jarLink;
        HingeJoint _lidThread;
        GameObject collar;
        WaterBottleView bottle;
        public BilateralProp Lid;
        public float LidTurnProgress; // cumulative signed turns
        public bool LidLiftedOff;


        // ---- task 4: cap the pen ----
        FixedJoint capDetent;
        public BilateralProp Pen;
        public BilateralProp Cap;
        public float CapInsertDepthM;
        public bool CapSeated;
        // Current fit and historical insertion are distinct observations.
        public bool CapRetained { get; private set; }
        public float CapTipDepthM { get; private set; }
        public bool InsertionBlocked {get; private set;}
        public static bool ShaftClear(float minGapM) =>
            !float.IsInfinity(minGapM) && minGapM>=-.0005f;

        // ---- task 5: carry tray ----
        public BilateralProp Tray;
        public BilateralProp CupOnTray;
        public Vector3 TrayTargetCenter;
        public float TrayTargetRadiusM = 0.09f;
        /// <summary>Grip-to-grip span used to map a two-hand height
        /// difference onto a tray pitch angle.</summary>
        public float TraySpanM = 0.24f;
        public bool TrayTiltedSpill;
        public bool TrayDropped;
        public bool TrayDelivered;
        /// <summary>Both hands on the tray: true after the second grip
        /// lands, false again once either hand releases.</summary>
        public bool TrayCarriedByBothHands { get; private set; }

        public string StatusLine { get; private set; } = string.Empty;

        /// <summary>Seconds per TickTask step. Negative = the real
        /// Time.deltaTime; tests inject a fixed step so EditMode runs
        /// are deterministic.</summary>
        public float SimDeltaTime = -1f;

        float Delta() =>
            SimDeltaTime >= 0f ? SimDeltaTime : Time.deltaTime;

        public BilateralTaskSuite(Func<Vector3> deskCenter,
            Func<Vector3> deskSize, Action<string> log)
        {
            _deskCenter = deskCenter;
            _deskSize = deskSize;
            _log = log ?? (_ => { });
        }

        /// <summary>Desk-relative point: x is left/right across the
        /// desk, z is distance from the front edge, y is height above
        /// the tabletop.</summary>
        Vector3 DeskPoint(float offsetX, float heightAboveTop,
            float frontOffsetZ)
        {
            if (_desk)
            {
                Vector3 origin = _desk.transform.TransformPoint(_desk.center +
                    new Vector3(0, _desk.size.y*.5f, -_desk.size.z*.5f));
                return origin + _desk.transform.rotation * new Vector3(offsetX,heightAboveTop,frontOffsetZ);
            }
            var size = _deskSize();
            var frontZ = _deskCenter().z - size.z * 0.5f;
            // left(-x) to right(+x) across the table; the caller passes
            // offsets already oriented for a front-seated player
            return new Vector3(_deskCenter().x + offsetX,
                _deskCenter().y + size.y * 0.5f + heightAboveTop,
                frontZ + frontOffsetZ);
        }

        /// <summary>Builds the five tasks' props on the desk.</summary>
        public void BuildAll()
        {
            // The tall tumblers are specific to the desktop side-grasp task.
            // Free cup, practice, assessment and the other desks keep their authored geometry.
            Cup = MakeProp("Bilateral Cup", PrimitiveType.Cylinder,
                SideGripDesk ? new Vector3(.09f,.094f,.09f) : new Vector3(.075f,.05f,.075f),
                SideGripDesk ? DeskPoint(-.11f,.094f,.26f) : DeskPoint(-.14f,.05f,.24f),
                new Color(.85f,.93f,1f,.55f));
            Jug = MakeProp("Bilateral MilkJug", PrimitiveType.Cylinder,
                SideGripDesk ? new Vector3(.09f,.094f,.09f) : new Vector3(.09f,.0375f,.09f),
                SideGripDesk ? DeskPoint(.11f,.094f,.26f) : DeskPoint(.16f,.0375f,.26f),
                new Color(.95f,.95f,.98f));
            if(SideGripDesk){
                foreach(var vessel in new[]{Jug,Cup}){
                    // Finite soft drives sized for a full jug under gravity.
                    vessel.Profile.linearSpring=100000f;
                    vessel.Profile.angularSpring=110f;
                    vessel.Profile.maxForceN=60f;
                    vessel.Profile.maxTorqueNm=2f;
                }
            }
            Potato = MakeProp("Bilateral Potato", PrimitiveType.Sphere,
                Vector3.one*(DirectCutDesk?.088f:.065f),
                DirectCutDesk?DeskPoint(-.07f,.056f,.262f):DeskPoint(0.021f, 0.0405f, 0.28f),
                new Color(0.76f, 0.55f, 0.25f));
            Board = MakeProp("Bilateral Board", PrimitiveType.Cube,
                DirectCutDesk?new Vector3(.54f,.012f,.40f):new Vector3(0.22f, 0.008f, 0.14f),
                DirectCutDesk?DeskPoint(0,.006f,.26f):DeskPoint(0.021f, 0.004f, 0.28f),
                new Color(0.88f, 0.83f, 0.72f));

            Knife = MakeProp("Bilateral Knife", DirectCutDesk?PrimitiveType.Cylinder:PrimitiveType.Cube,
                DirectCutDesk?new Vector3(.05f,.061f,.05f):new Vector3(0.16f, 0.03f, 0.012f),
                DirectCutDesk?DeskPoint(.165f,.072f,.195f):DeskPoint(0.118f, 0.015f, 0.18f),
                new Color(0.82f, 0.84f, 0.88f));
            if(DirectCutDesk)
            {
                Knife.InitialRotation=Quaternion.Euler(0,55,0)*Quaternion.Euler(0,0,80);
                Knife.Profile.angularSpring=8f;
                Knife.Profile.angularDamper=.07f;
                Knife.Profile.maxTorqueNm=.28f;
                Knife.Root.GetComponent<GraspGeometryTarget>().FingerStopOffsetM=.0005f;
                Potato.Profile.angularSpring=3f;
                Potato.Profile.angularDamper=.06f;
                Potato.Profile.maxTorqueNm=.15f;
                Potato.Body.angularDrag=.5f;
                Board.Body.constraints=RigidbodyConstraints.FreezeAll;
                kitchen=new KitchenCut(Potato,Knife,Board);
            }
            Jar = MakeProp("Bilateral Jar", PrimitiveType.Cylinder,
                BottleDesk?new Vector3(.09f,.075f,.09f):new Vector3(0.088f, 0.055f, 0.088f),
                BottleDesk?DeskPoint(-.03f,.075f,.285f):DeskPoint(-0.030f, 0.055f, 0.26f),
                new Color(0.55f, 0.75f, 0.6f));
            Lid = MakeProp("Bilateral JarLid", PrimitiveType.Cylinder,
                new Vector3(0.05f, 0.007f, 0.05f),
                BottleDesk?DeskPoint(-.03f,.175f,.285f):DeskPoint(-0.030f, 0.117f, 0.26f),
                new Color(0.85f, 0.6f, 0.2f));
            Pen = MakeProp("Bilateral Pen", PrimitiveType.Cylinder,
                new Vector3(0.012f, 0.07f, 0.012f),
                DeskPoint(0.115f, 0.07f, 0.295f),
                new Color(0.2f, 0.2f, 0.75f));
            Cap = MakeProp("Bilateral PenCap", PrimitiveType.Cylinder,
                new Vector3(0.016f, 0.025f, 0.016f),
                DeskPoint(-0.115f, 0.025f, 0.295f),
                new Color(0.15f, 0.15f, 0.55f));
            if(HomeProps==BilateralTaskId.CapPen){
                Pen.Initial=DeskPoint(.092f,.006f,.274f);
                Cap.Initial=DeskPoint(-.092f,.008f,.274f);
                Pen.InitialRotation=Cap.InitialRotation=Quaternion.AngleAxis(-90,Vector3.forward);
            }
            Tray = MakeProp("Bilateral Tray", PrimitiveType.Cube,
                ServingTray?BoardSize:new Vector3(0.26f, 0.012f, 0.18f),
                ServingTray?DeskPoint(0,.040f,.142f):DeskPoint(0f, 0.006f, 0.12f),
                new Color(0.65f, 0.5f, 0.35f));
            CupOnTray = MakeProp("Bilateral TrayCup", PrimitiveType.Cylinder,
                new Vector3(0.06f, 0.045f, 0.06f),
                ServingTray?DeskPoint(0,.089f,.142f):DeskPoint(0f, 0.057f, 0.12f),
                new Color(0.9f, 0.9f, 0.95f));
            // A second, rigidly connected grip keeps the stabilising palm out of the lid's swept volume.
            // Construct last so all existing IDs and old recordings keep their meaning.
            JarGrip=MakeProp("Bilateral JarGrip",PrimitiveType.Cylinder,
                new Vector3(.088f,.055f,.088f),DeskPoint(-.174f,.055f,.26f),new Color(.32f,.56f,.42f));
            if(BottleDesk)
            {
                bottle=new WaterBottleView(Jar,Lid);
                Jar.Root.GetComponent<GraspGeometryTarget>().FingerStopOffsetM=.0005f;
                Jar.Body.angularDrag=.35f;
            }
            else
            {
            jarLink=Jar.Root.AddComponent<FixedJoint>();
            jarLink.connectedBody=JarGrip.Body;
            jarLink.enableCollision=true;
            }
            // Removable work holder. Its contact authorises the left grip only
            // while the physical link to the actual workpiece remains intact.
            Holder=MakeProp("Bilateral Holder",PrimitiveType.Cylinder,
                new Vector3(.088f,.055f,.088f),DeskPoint(-.174f,.055f,.26f),new Color(.25f,.53f,.66f));
            Holder.Root.SetActive(false);
            if(HomeProps.HasValue)props=new WaterBottleView(this,HomeProps.Value);
            TrayTargetCenter = DeskPoint(0f, 0f, 0.30f);
        }

        /// <summary>Makes one prop primitive. Cylinder/sphere scale
        /// semantics: cylinders are 1 m x 2 m at scale 1 (so y is half
        /// the wanted height), spheres are 1 m at scale 1.</summary>
        internal BilateralProp MakeProp(string name, PrimitiveType shape,
            Vector3 scale, Vector3 position, Color color)
        {
            var root = new GameObject(name);
            root.transform.SetPositionAndRotation(position, _desk ? _desk.transform.rotation : Quaternion.identity);
            var size = shape == PrimitiveType.Cylinder ? Vector3.Scale(scale,new Vector3(1,2,1)) : scale;
            var target=root.AddComponent<GraspGeometryTarget>();
            target.objectId=++_nextId;
            target.targetId="desk-"+target.objectId;
            target.shape=shape==PrimitiveType.Cylinder ? GraspGeometryTarget.SurfaceShape.Cylinder :
                shape==PrimitiveType.Sphere ? GraspGeometryTarget.SurfaceShape.Sphere : GraspGeometryTarget.SurfaceShape.Box;
            target.boxSizeM=size;
            target.cylinderRadiusM=target.sphereRadiusM=size.x*.5f;
            target.cylinderHeightM=size.y;
            if (name=="Bilateral Cup" || name=="Bilateral TrayCup" || name=="Bilateral MilkJug")
                target.wallM=.003f;
            if (name=="Bilateral PenCap") target.wallM=.001f;
            var colliders=new List<Collider>();
            void Part(PrimitiveType type,Vector3 dimensions,Vector3 offset,Quaternion rotation)
            {
                var part=GameObject.CreatePrimitive(type);
                part.name="Surface";
                part.transform.SetParent(root.transform,false);
                part.transform.localScale=dimensions;
                part.transform.localPosition=offset;
                part.transform.localRotation=rotation;
                var block=new MaterialPropertyBlock();
                block.SetColor("_Color",color);
                part.GetComponent<Renderer>().SetPropertyBlock(block);
                Collider col=part.GetComponent<Collider>();
                if(type==PrimitiveType.Cylinder)
                {
                    UnityEngine.Object.DestroyImmediate(col);
                    var disk=part.AddComponent<MeshCollider>();
                    disk.sharedMesh=part.GetComponent<MeshFilter>().sharedMesh;
                    disk.convex=true;
                    col=disk;
                }
                col.contactOffset=.0005f;
                colliders.Add(col);
            }
            if(target.wallM>0)
            {
                const int n=32;
                float wall=target.wallM, radius=target.cylinderRadiusM;
                Part(shape,new Vector3(size.x,wall*.5f,size.z),Vector3.down*((size.y-wall)*.5f),Quaternion.identity);
                for(int k=0;k<n;k++)
                {
                    var q=Quaternion.Euler(0,360f*k/n,0);
                    Part(PrimitiveType.Cube,new Vector3(2*radius*Mathf.Tan(Mathf.PI/n),size.y-wall,wall),
                        q*Vector3.forward*(radius-wall*.5f)+Vector3.up*(wall*.5f),q);
                }
            }
            else Part(shape,scale,Vector3.zero,Quaternion.identity);
            if(name=="Bilateral Pen")
            {
                // Sweep CCD needs a primitive at the leading point of the nib.
                var tip=root.AddComponent<SphereCollider>();
                tip.radius=HomeProps==BilateralTaskId.CapPen?.00045f:target.cylinderRadiusM*.9f;
                tip.center=Vector3.down*(size.y*.5f-tip.radius);
                tip.contactOffset=.0005f;
                colliders.Add(tip);
            }
            if(name=="Bilateral Holder")
                Part(PrimitiveType.Cube,new Vector3(.12f,.012f,.018f),new Vector3(.103f,-.0145f,.01056f),Quaternion.Euler(0,-5.86f,0));
            if(name=="Bilateral JarGrip")
                Part(PrimitiveType.Cube,new Vector3(.057f,.016f,.026f),new Vector3(.0705f,-.037f,0),Quaternion.identity);
            if(name=="Bilateral Tray")
            {
                if(ServingTray){
                    TraySpanM=.406f;
                    target.gripSpacingM=.415f;
                    target.gripSizeM=LipSize;
                    foreach(int sign in new[]{-1,1}){
                        Part(PrimitiveType.Cube,RailSize,RailAt(sign),Quaternion.identity);
                        Part(PrimitiveType.Cube,LipSize,LipAt(sign),Quaternion.identity);
                    }
                }else{
                    target.gripSpacingM=.23f;
                    target.gripSizeM=new Vector3(.030f,.030f,.012f);
                    foreach(int sign in new[]{-1,1})
                        Part(PrimitiveType.Cube,target.gripSizeM,
                            new Vector3(sign*target.gripSpacingM*.5f,(size.y+target.gripSizeM.y)*.5f,0),Quaternion.identity);
                }
            }
            target.sceneCollider=colliders[0];
            var profile=root.AddComponent<PhysicalGraspBody>();
            profile.objectId=target.objectId;
            profile.body=root.AddComponent<Rigidbody>();
            profile.colliders=colliders.ToArray();
            profile.massKg=profile.body.mass=.035f;
            profile.linearSpring=1600f;
            profile.linearDamper=12f;
            profile.angularSpring=.03f;
            profile.angularDamper=.001f;
            profile.maxForceN=10f;
            profile.maxTorqueNm=.015f;
            // Long spans transmit the supported load off-centre. Use bounded
            // rotational drives so the tray does not pitch out of the second grip.
            if(target.gripSpacingM>0)
            {
                if(name=="Bilateral Tray")
                {
                    // Both handle layouts carry the same 70 g combined load.
                    // Reserve the contact margin before loading the first grip
                    // and keep vertical sag below 0.1 mm at rest.
                    target.FingerStopOffsetM=HandRigDriver.DesktopGraspPenetrationToleranceM+.00035f;
                    profile.linearSpring=ServingTray ? 8000f : 14000f;
                    profile.linearDamper=2f*Mathf.Sqrt(.070f*profile.linearSpring);
                }
                // A single off-centre handle must resist the load until
                // the second hand engages. Preserve the torque ceiling.
                profile.angularSpring=ServingTray ? 7f : 56f;
                profile.angularDamper=ServingTray ? .08f : 2f*Mathf.Sqrt(
                    profile.angularSpring * profile.massKg * size.x * size.x / 12f);
                profile.maxTorqueNm=.35f;
            }
            else if (name=="Bilateral Cup" || name=="Bilateral MilkJug" || name=="圆柱")
            {
                // The hollow base shifts the centre of mass below the drive.
                // Target 0.025 mm static deflection at 35 g. Keep the drive
                // compliant with the original force/torque caps and gravity.
                target.FingerStopOffsetM=HandRigDriver.DesktopGraspPenetrationToleranceM+.00015f;
                profile.linearSpring=14000f;
                profile.linearDamper=2f*Mathf.Sqrt(profile.massKg*profile.linearSpring);
                // Limit static rim travel under the off-centre load. At the
                // estimated ~8 mNm disturbance allow ~0.03 mm over 37.5 mm.
                // Keep the existing torque cap for impacts and grip loss.
                profile.angularSpring=10.24f;
                float transverseInertia=profile.massKg *
                    (6f*target.cylinderRadiusM*target.cylinderRadiusM + size.y*size.y)/12f;
                profile.angularDamper=2f*Mathf.Sqrt(profile.angularSpring*transverseInertia);
            }
            else if(name=="Bilateral Holder" || name=="Bilateral JarGrip" || name=="Bilateral Jar" || name=="Bilateral JarLid" || name=="Bilateral Pen" || name=="Bilateral PenCap" || name=="Bilateral Knife")
            {
                profile.angularSpring=.8f;
                profile.angularDamper=.012f;
                profile.maxTorqueNm=.08f;
            }
            // Use the same solver resolution for both orientations of
            // the 1 mm shell, including the unsupported settling step.
            if (name=="Bilateral Pen" || name=="Bilateral PenCap")
            {
                profile.solverIterations=24;
                profile.solverVelocityIterations=8;
            }
            profile.maxSlipM=.012f;
            return new BilateralProp { Name=name,Root=root,Body=profile.body,Profile=profile,
                Collider=target.sceneCollider,Size=size,Initial=position,InitialRotation=root.transform.rotation };
        }

        /// <summary>Destroys every prop root (menu stop / desk teardown).
        /// EditMode teardown requires DestroyImmediate.</summary>
        public void DestroyAll()
        {

            bottle?.Dispose();
            props?.Dispose();
            kitchen?.Dispose();
            if(collar)UnityEngine.Object.Destroy(collar);
            if(BottleDesk && JarGrip.Root)UnityEngine.Object.Destroy(JarGrip.Root);
            if ((Practice || DirectCutDesk) && Holder.Root)
            {
                if(Application.isPlaying) UnityEngine.Object.Destroy(Holder.Root);
                else UnityEngine.Object.DestroyImmediate(Holder.Root);
            }
            foreach (BilateralTaskId task in Enum.GetValues(
                         typeof(BilateralTaskId)))
                foreach (var prop in PropsFor(task))
                    if (prop.Root != null)
                    {
                        prop.Root.SetActive(false);
                        if (Application.isPlaying) UnityEngine.Object.Destroy(prop.Root);
                        else UnityEngine.Object.DestroyImmediate(prop.Root);
                    }
        }

        public void SelectTask(BilateralTaskId id)
        {
            ActiveTask = id;
            // props outside the active task are parked disabled so no
            // stale collider interferes with the current task
            SetActive(BilateralTaskId.PourMilk, Cup, Jug);
            SetActive(BilateralTaskId.CutPotato, Potato, Knife, Board);
            Holder.ClearOwnership();
            Holder.Root.SetActive(id==BilateralTaskId.CutPotato && !Practice && !DirectCutDesk);
            SetActive(BilateralTaskId.UnscrewLid, Jar, Lid, JarGrip);
            if(BottleDesk) JarGrip.Root.SetActive(false);
            SetActive(BilateralTaskId.CapPen, Pen, Cap);
            SetActive(BilateralTaskId.CarryTray, Tray, CupOnTray);
            ResetTask();
        }

        void SetActive(BilateralTaskId task, params BilateralProp[] props)
        {
            bool on = ActiveTask == task;
            foreach (var prop in props)
            {
                prop.Root.SetActive(on);
                prop.ClearOwnership();
            }
        }

        public void ResetTask()
        {
            _stable=0;
            MilkStream=null;
            StreamToCupM=null;
            ValidPourSeconds=0;
            CarryBlocked=_gapBlocked=StreamBlocked=PourInterrupted=_toolClear=_liveContacts=false;
            if(capDetent){
                capDetent.connectedBody=null;
                UnityEngine.Object.Destroy(capDetent);
                capDetent=null;
            }
            _hasLid=_lidUnlocked=_capApproach=_transported=_sliceReady=_knifeWasOverPotato=false;
            _lastDepth=_previousSliceHeight=0;
            TrayCarriedByBothHands=TrayDelivered=TrayDropped=TrayTiltedSpill=false;
            CapTipDepthM=0;
            CapRetained=InsertionBlocked=LidLiftedOff=CapSeated=PourPausedMidway=PourSuccess=false;
            LidTurnProgress=CapInsertDepthM=MilkInCupL=MilkSpilledL=0;
            FlowLPerSecond=0;
            SliceThicknessesM.Clear();
            kitchen?.Reset();
            foreach (var prop in ActiveProps)
            {
                prop.ClearOwnership();
                if(HomeProps==BilateralTaskId.CapPen)prop.Body.constraints=RigidbodyConstraints.FreezeAll;
                prop.Body.isKinematic=false;
                prop.Body.velocity=prop.Body.angularVelocity=Vector3.zero;
                prop.Root.transform.SetPositionAndRotation(prop.Initial,prop.InitialRotation);
                prop.Body.position=prop.Initial;
                prop.Body.rotation=prop.InitialRotation;
            }
            UpdateLiquid();
            if(collar){
                var neck=collar.GetComponent<Rigidbody>();
                neck.position=Jar.Position;neck.rotation=Jar.Rotation;
                neck.velocity=neck.angularVelocity=Vector3.zero;
            }
            // Match the tracked task: the seated cap can rotate on its own
            // axis but cannot skate across the jar between regrips. Neither
            // body is attached to the desk or to an unauthorised hand.
            if(ActiveTask==BilateralTaskId.UnscrewLid && !_lidThread)
            {
                // Keep the assembly joint on the jar, like the side grip.
                // The executor rejects pre-existing joints on a grasp target.
                // Mount both joints on the threaded collar so each grasp surface
                // accepts only the joint made by its own physical grasp.
                if(BottleDesk){
                    if(!collar){
                        collar=new GameObject("Bottle threaded collar");
                        collar.transform.SetPositionAndRotation(Jar.Position,Jar.Rotation);
                        var neck=collar.AddComponent<Rigidbody>();
                        neck.mass=.012f;neck.solverIterations=20;
                        neck.inertiaTensor=Vector3.one*.00002f;
                        collar.AddComponent<FixedJoint>().connectedBody=Jar.Body;
                    }
                    _lidThread=collar.AddComponent<HingeJoint>();
                }else _lidThread=Jar.Root.AddComponent<HingeJoint>();
                _lidThread.connectedBody=Lid.Body;
                _lidThread.axis=Vector3.up;
                _lidThread.autoConfigureConnectedAnchor=false;
                _lidThread.anchor=Vector3.up*(Jar.Size.y*.5f+(BottleDesk?.018f:0));
                _lidThread.connectedAnchor=Vector3.down*(Lid.Size.y*.5f);
                _lidThread.enableCollision=true;
                _lidThread.enablePreprocessing=false;
                Lid.Body.solverIterations=Jar.Body.solverIterations=12;
            }
            if(Holder.Root.activeSelf && !holderLink)
            {
                holderLink=Potato.Root.AddComponent<FixedJoint>();
                holderLink.connectedBody=Holder.Body;
                holderLink.enableCollision=true;
            }
            StatusLine = ActiveTask + " reset";
        }

        IEnumerable<BilateralProp> PropsFor(BilateralTaskId id)
        {
            switch (id)
            {
                case BilateralTaskId.PourMilk:
                    yield return Cup; yield return Jug;
                    break;
                case BilateralTaskId.CutPotato:
                    yield return Potato; yield return Knife;
                    yield return Board;
                    if(!Practice && !DirectCutDesk) yield return Holder;
                    break;
                case BilateralTaskId.UnscrewLid:
                    yield return Jar; yield return Lid; if(!BottleDesk)yield return JarGrip;
                    break;
                case BilateralTaskId.CapPen:
                    yield return Pen; yield return Cap;
                    break;
                case BilateralTaskId.CarryTray:
                    yield return Tray; yield return CupOnTray;
                    break;
            }
        }

        public void ReadBindings(PhysicalGraspLabDriver lab)
        {
            foreach(var prop in ActiveProps)
            {
                prop.ClearOwnership();
                if(lab.TryGetManualGraspFeedback(prop.Id,out var feedback) && feedback.Owner.HasValue &&
                    feedback.State!=ManualGraspState.Separating)
                {
                    if(lab.contactDriver.TryGetManualGraspProximity(feedback.Owner.Value,prop.Id,out var proximity)
                        && string.IsNullOrEmpty(proximity.RejectionReason))
                        prop.SupportMask=proximity.SupportMask & 31;
                    prop.Held=true;
                    prop.Holder=feedback.Owner.Value==FingerContactHand.Left?SeatedHandSide.Left:SeatedHandSide.Right;
                }
            }
            if(HomeProps==BilateralTaskId.CapPen){
                if(Pen.Held)Pen.Body.constraints=RigidbodyConstraints.None;
                if(Cap.Held)Cap.Body.constraints=RigidbodyConstraints.None;
            }
            if(kitchen!=null && Knife.Held && Knife.Body.constraints!=RigidbodyConstraints.None)
                Knife.Body.constraints=RigidbodyConstraints.None;
            CarryBlocked=ActiveTask==BilateralTaskId.PourMilk && lab.ManualArms.CarryLimited;
            if(ActiveTask==BilateralTaskId.PourMilk)
                ObservePourGaps(
                    lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,Jug.Id,out var jugGap)
                        ? jugGap.MinimumSkinDistanceM : float.NaN,
                    lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Right,Cup.Id,out var cupGap)
                        ? cupGap.MinimumSkinDistanceM : float.NaN);
            if(ActiveTask==BilateralTaskId.CutPotato)
                ObserveToolGap(lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,Knife.Id,out var tool)
                    ? tool.MinimumSkinDistanceM : float.NaN);
            if(kitchen!=null && ActiveTask==BilateralTaskId.CutPotato && Knife.Held)
            {
                for(int side=0;side<2;side++){
                    var sampler=lab.ManualSampler(side==0?SeatedHandSide.Left:SeatedHandSide.Right);
                    _toolClear &= lab.contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)side,out var key,out _,out _) &&
                        kitchen.Clear(sampler,key.Epoch,key.Revision,side);
                }
            }
            if(ActiveTask==BilateralTaskId.CapPen)
            {
                // A valid pinch on the cap does not prove that the shaft can
                // pass through the mouth. Check the full other-hand surface.
                InsertionBlocked=!Pair(Cap,Pen) ||
                    !lab.contactDriver.TryGetManualGraspProximity(
                        Cap.Holder==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right,
                        Pen.Id,out var shaftContact) || !ShaftClear(shaftContact.MinimumSkinDistanceM);
            }
            TrayCarriedByBothHands=false;
            if (ActiveTask!=BilateralTaskId.CarryTray || !Tray.Held) return;
            var other=Tray.Holder==SeatedHandSide.Left?SeatedHandSide.Right:SeatedHandSide.Left;
            if (!Support(lab,other,out _) || !Support(lab,Tray.Holder.Value,out _)) return;
            Tray.SecondHolder=other;
            TrayCarriedByBothHands=true;
        }

        internal bool Support(PhysicalGraspLabDriver lab,SeatedHandSide side,out Vector3 point)
        {
            point=default;
            if(!lab.contactDriver.ManualIntent[side==SeatedHandSide.Left?0:1] ||
                !lab.contactDriver.TryGetManualGraspProximity(side==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right,Tray.Id,out var obs)
                || obs.SupportMask==0 || obs.RejectionReason.Length>0 || !(obs.MinimumSkinDistanceM>=-HandRigDriver.DesktopGraspPenetrationToleranceM)) return false;
            int count=0;
            for(int j=0;j<5;j++)
            {
                if ((obs.SupportMask&(1<<j))==0) continue;
                var sample=obs.Sample(j);
                var q=sample.Surface.ObjectLocalPositionM;
                if (Mathf.Abs(q.x-(side==SeatedHandSide.Left?-1:1)*TraySpanM*.5f)>.025f) continue;
                point+=sample.HandSurfaceWorldM;
                count++;
            }
            if(count<2) return false;
            point/=count;
            return true;
        }

#if UNITY_EDITOR
        // Rule fixtures may seed inputs only outside the player and PlayMode.
        public bool TryGrab(SeatedHandSide side,Vector3 handPosition,out BilateralProp grabbed)
        {
            grabbed=null;
            if(Application.isPlaying) return false;
            var prop=ActiveProps.OrderBy(x=>(x.Position-handPosition).sqrMagnitude).First();
            if(!prop.Root.GetComponent<GraspGeometryTarget>().TryProject(handPosition,out var hit)
                || hit.SignedDistanceM>.001f && (handPosition-prop.Position).magnitude>.011f) return false;
            if (prop.Held)
            {
                if (prop!=Tray || prop.Holder==side || prop.SecondHolder.HasValue) return false;
                prop.SecondHolder=side;
                TrayCarriedByBothHands=true;
            }
            else { prop.Held=true; prop.Holder=side; }
            grabbed=prop;
            return true;
        }

        public void Release(SeatedHandSide side)
        {
            if(Application.isPlaying) return;
            foreach(var prop in ActiveProps)
                if(prop.Holder==side || prop.SecondHolder==side)
                {
                    prop.ClearOwnership();
                    TrayCarriedByBothHands=false;
                }
        }
#endif

        /// <summary>Runs the active task's physics/scoring tick once
        /// per frame, after both hands have followed.</summary>
        public void TickTask()
        {
            switch (ActiveTask)
            {
                case BilateralTaskId.PourMilk:
                    TickPourMilk();
                    break;
                case BilateralTaskId.CutPotato:
                    TickCutPotato();
                    break;
                case BilateralTaskId.UnscrewLid:
                    TickUnscrewLid();
                    break;
                case BilateralTaskId.CapPen:
                    TickCapPen();
                    break;
                case BilateralTaskId.CarryTray:
                    TickCarryTray();
                    break;
            }
        }

        static Vector3 Up(BilateralProp p) => p.Rotation * Vector3.up;
        static Vector3 Top(BilateralProp p) => p.Position + Up(p)*(p.Size.y*.5f);
        static bool Pair(BilateralProp a,BilateralProp b) =>
            a.Held && b.Held && a.Holder.HasValue && b.Holder.HasValue && a.Holder!=b.Holder &&
            (a.SupportMask & (a.SupportMask-1) & 31)!=0 && (b.SupportMask & (b.SupportMask-1) & 31)!=0;

        void TickPourMilk()
        {
            var down=Physics.gravity.normalized;
            var normal=Up(Cup);
            float denominator=Vector3.Dot(down,normal);
            float tilt=Vector3.Angle(-down,Up(Jug));
            float reserve=RemainingMilkL;
            float rate=PourFlowRateLPerSecond;
            if(SideGripDesk){
                // Smooth ramp at the pour angle; reduce flow as the head falls.
                float slope=Mathf.InverseLerp(PourTiltThresholdDeg,75f,tilt);
                rate*=Mathf.Sqrt(slope*reserve/JugCapacityL);
            }
            bool flowing=Jug.Held && tilt>=PourTiltThresholdDeg && reserve>0 && rate>0 && down.sqrMagnitude>.99f;
            FlowLPerSecond=0;
            MilkStream=null;
            StreamToCupM=null;
            // Gravity selects the lowest point on the rim, not the centre
            // of the mouth (a ray from the centre cuts through the shell).
            var lip=Vector3.ProjectOnPlane(down,Up(Jug)).normalized*(Jug.Size.x*.5f);
            var outlet=Top(Jug)+lip;
            var offset=outlet-Top(Cup);
            float travel=denominator<-.001f ? -Vector3.Dot(offset,normal)/denominator : -1;
            bool inside=travel>0 && (offset+travel*down).magnitude + StreamRadiusM/(-denominator) < Cup.Size.x*.5f-.003f;
            var ray=new Ray(outlet,down);
            StreamBlocked=!CarryBlocked && !_gapBlocked && (!PourSuccess || SideGripDesk) && flowing && inside &&
                StreamClear!=null && !StreamClear(ray,travel);
            if(!Practice && !PourSuccess && (flowing || MilkInCupL>0) && !BothSupported)
                PourInterrupted=true;
            if((!PourSuccess || SideGripDesk) && !PourBlocked && flowing)
            {
                float dt=Delta();
                float amount=Mathf.Clamp(rate*dt,0,reserve);
                float received=inside?Mathf.Min(amount,CupCapacityL-MilkInCupL):0;
                if(amount>0)
                {
                    MilkStream=ray;
                    FlowLPerSecond=amount/dt;
                    if(inside) StreamToCupM=travel;
                }
                MilkInCupL+=received;
                MilkSpilledL+=amount-received;
                if(BothSupported && amount>0) ValidPourSeconds+=amount/rate;
                PourSuccess=Practice && Mathf.Abs(MilkInCupL-CupCapacityL*TargetFillFraction)<=SuccessHalfWindowL;
            }
            if(SideGripDesk){
                if(MilkInCupL>0 && denominator>-.9999f){
                    float retained=WaterBottleView.VolumeBelowLip(-denominator,.042f,.185f);
                    float loss=Mathf.Max(0,MilkInCupL-retained);
                    MilkInCupL-=loss;MilkSpilledL+=loss;
                }
                UpdateLiquid();
                if(tilt>PourReturnDeg || !PourQuality || Mathf.Abs(MilkInCupL-CupCapacityL*TargetFillFraction)>SuccessHalfWindowL)
                    PourSuccess=false;
            }
            if(!Practice && !PourSuccess && !PourBlocked && BothSupported && tilt<=PourReturnDeg && PourQuality &&
                Mathf.Abs(MilkInCupL-CupCapacityL*TargetFillFraction)<=SuccessHalfWindowL)
                PourSuccess=true;
            if(!PourSuccess && MilkInCupL>0 && !(inside && flowing && !PourBlocked)) PourPausedMidway=true;
            string reason=PourSuccess?(Practice?"练习完成（未考核洒出）":"完成"):!Practice && PourInterrupted?"支撑中断，请重试":
                !Practice && MilkSpilledL>SpillLimitL?"洒出超限，请重试":!Practice && MilkInCupL>CupCapacityL*TargetFillFraction+SuccessHalfWindowL?"过量，请重试":
                CarryBlocked?"搬移受阻，请先退开再抬高，避开另一只手":
                StreamBlocked?"请露出杯口，避开手指后继续倾倒":
                PourBlocked?"双手与对侧道具间距不足或未知，抬高奶壶后再倒":
                !Practice && tilt>PourReturnDeg && MilkInCupL>=CupCapacityL*TargetFillFraction-SuccessHalfWindowL?"回正奶壶至 45° 以内":
                !flowing?"暂停":inside?"入杯":"偏离杯口";
            StatusLine=$"入杯 {MilkInCupL*1000:F0} / 200–300 mL　洒出 {MilkSpilledL*1000:F0} mL　"+
                (Practice?"":$"上限 {SpillLimitL*1000:F0} mL　双手 {ValidPourSeconds:F1}s　")+reason;
        }

        void TickUnscrewLid()
        {
            Quaternion inv=Quaternion.Inverse(Jar.Rotation);
            Quaternion rel=inv*Lid.Rotation;
            Vector3 delta=inv*(Lid.Position-Jar.Position);
            float rise=delta.y-(Lid.Size.y+Jar.Size.y)*.5f-(BottleDesk?.018f:0);
            bool stabilised=Supported(Lid,SeatedHandSide.Right) &&
                (Supported(Jar,SeatedHandSide.Left) ||
                 (jarLink && jarLink.connectedBody==JarGrip.Body && Supported(JarGrip,SeatedHandSide.Left)));
            bool coaxial=stabilised && delta.x*delta.x+delta.z*delta.z<.008f*.008f
                && Vector3.Dot(Up(Jar),Up(Lid))>.98f;
            bool seated=coaxial && Mathf.Abs(rise)<.004f;
            if(_lidUnlocked)
            {
                LidLiftedOff=coaxial && rise>=.04f;
            }
            else if(seated && _hasLid)
            {
                var dq=rel*Quaternion.Inverse(_relativeLid);
                float change=Mathf.DeltaAngle(0,2*Mathf.Atan2(dq.y,dq.w)*Mathf.Rad2Deg);
                if(Mathf.Abs(change)<120) LidTurnProgress=Mathf.Max(0,LidTurnProgress-change/360f);
                _lidUnlocked=LidTurnProgress>=LidRequiredTurns-.00001f;
                if(_lidUnlocked)LidTurnProgress=Mathf.Max(LidTurnProgress,LidRequiredTurns);
                if(_lidUnlocked && _lidThread)
                {
                    if(Application.isPlaying) UnityEngine.Object.Destroy(_lidThread);
                    else UnityEngine.Object.DestroyImmediate(_lidThread);
                    _lidThread=null;
                }
            }
            _relativeLid=rel;
            _hasLid=seated;
            StatusLine=$"{LidTurnProgress:F2} / 3 圈  {rise*1000:F1} mm  "+
                (LidLiftedOff?"完成":!stabilised?(BottleDesk?"左手扶瓶，右手握盖":"左手握侧柄，右手握盖"):!coaxial?"保持同轴":_lidUnlocked?"已解锁，请上提":"俯视逆时针转，可松手换握");
        }

        void TickCapPen()
        {
            var inv=Quaternion.Inverse(Cap.Rotation);
            var axis=inv*Up(Pen);
            // Work in the cap frame to avoid subtracting rounded world
            // endpoints when comparing the nib with the inner floor.
            var tip=inv*(Pen.Position-Cap.Position)-axis*(.5f*Pen.Size.y)
                -Vector3.up*(.5f*Cap.Size.y);
            float depth=-tip.y;
            float room=.5f*(Cap.Size.x-Pen.Size.x)-.001f;
            var entry=tip+axis*(Mathf.Max(depth,0)/Mathf.Max(.01f,axis.y));
            bool fits=room>0 && axis.y>.99f &&
                tip.x*tip.x+tip.z*tip.z<room*room && entry.x*entry.x+entry.z*entry.z<room*room;
            bool aligned=fits && !InsertionBlocked && Pair(Cap,Pen);
            if(!aligned || depth>Cap.Size.y-.001f || depth-_lastDepth>.015f) _capApproach=false;
            if(aligned && depth<=0 && depth>=-.05f) _capApproach=true;
            CapInsertDepthM=_capApproach ? Mathf.Max(0,depth) : 0;
            if(CapInsertDepthM>=CapInsertRequiredM-.000001f) CapSeated=true;
            _lastDepth=depth;
            CapTipDepthM=depth;
            CapRetained=CapSeated && fits && depth>=CapInsertRequiredM && depth<=Cap.Size.y-.001f &&
                (HomeProps!=BilateralTaskId.CapPen || _capApproach || CapLatched);
            // A seated snap cap grips the shaft. Preserve the actual insertion
            // pose, only after independent contact, depth and alignment checks.
            if(HomeProps==BilateralTaskId.CapPen && !capDetent && CapRetained &&
                aligned && depth>=.037f){
                // The 1 mm radial gap is smaller than the default solver drift when
                // the pen settles. Constrain at the actual mouth, with no pose change.
                Pen.Body.solverIterations=Cap.Body.solverIterations=24;
                Pen.Body.solverVelocityIterations=Cap.Body.solverVelocityIterations=8;
                capDetent=Cap.Root.AddComponent<FixedJoint>();
                capDetent.anchor=Vector3.up*(Cap.Size.y*.5f);
                capDetent.connectedBody=Pen.Body;
                capDetent.breakForce=8f;
                capDetent.breakTorque=.15f;
            }
            if(CapSeated)
            {
                string hint=!CapRetained?"当前偏离或退出，重新对准":
                    Pen.Held?(HomeProps==BilateralTaskId.CapPen && !CapLatched?"沿轴推进至 37 mm 锁合":"先松笔，再松帽"):
                    Cap.Held?"松开笔帽":"双手已松开，当前仍套合";
                StatusLine=$"曾达标 · 当前深度 {depth*1000:F1} mm  {hint}";
                return;
            }
            StatusLine=$"{CapInsertDepthM*1000:F1} / 24 mm  "+(!Pair(Cap,Pen)?"请双手分别持笔与帽":InsertionBlocked?"手指挡住入口":!aligned?"方向或轴线偏离":!_capApproach?"退出至入口重新对准":"已对准，缓慢插入");
        }

        // All desktop CarryTray inputs share the same board and edge profiles.
        internal bool ServingTray => HomeProps==BilateralTaskId.CarryTray;
        internal static readonly Vector3 BoardSize=new Vector3(.420f,.008f,.266f);
        internal static readonly Vector3 RailSize=new Vector3(.420f,.052f,.007f);
        internal static readonly Vector3 LipSize=new Vector3(.005f,.004f,.266f);
        internal static Vector3 RailAt(int sign)=>new Vector3(0,-.014f,sign*.1365f);
        internal static Vector3 LipAt(int sign)=>new Vector3(sign*.2075f,.006f,0);
        internal float RailClearance(ElenaSkinContactSampler.SkinSweep sweep,Matrix4x4 delta)
        {
            var local=Tray.Root.transform.worldToLocalMatrix*delta;
            return Mathf.Min(sweep.Box(Matrix4x4.Translate(-RailAt(-1))*local,RailSize*.5f),
                sweep.Box(Matrix4x4.Translate(-RailAt(1))*local,RailSize*.5f));
        }
        void TickCarryTray()
        {
            var q=Quaternion.Inverse(Tray.Rotation)*(CupOnTray.Position-Up(CupOnTray)*.045f-Tray.Position);
            bool supported=!CupOnTray.Held && Mathf.Abs(q.x)<=.1f && Mathf.Abs(q.z)<=.06f &&
                Mathf.Abs(q.y-Tray.Size.y*.5f)<.004f && Vector3.Dot(Up(CupOnTray),Up(Tray))>.98f;
            if(Vector3.Angle(Up(Tray),-Physics.gravity)>TraySpillTiltDeg) TrayTiltedSpill=true;
            float distance=Vector3.ProjectOnPlane(CupOnTray.Position-TrayTargetCenter,Vector3.up).magnitude;
            bool placed=ServingTray && TrayDelivered && supported && distance<=TrayTargetRadiusM && Mathf.Abs(Tray.Position.y-Tray.Initial.y)<.003f &&
                Tray.Body.velocity.sqrMagnitude<.0016f && !TrayTiltedSpill;
            if(_transported && !placed && (!supported || !TrayCarriedByBothHands)) TrayDropped=true;
            if((!TrayCarriedByBothHands || !supported)) _transported=false;
            else if(distance>TrayTargetRadiusM && Tray.Position.y>Tray.Initial.y+.008f) _transported=true;
            bool steady=Tray.Body.velocity.magnitude<.02f && CupOnTray.Body.velocity.magnitude<.02f &&
                Tray.Body.angularVelocity.magnitude<.2f && CupOnTray.Body.angularVelocity.magnitude<.2f;
            if(_transported && steady && !TrayDropped && !TrayTiltedSpill && Tray.Position.y>Tray.Initial.y+.008f && distance<=TrayTargetRadiusM) _stable++;
            else _stable=0;
            TrayDelivered=!TrayDropped && !TrayTiltedSpill && supported && distance<=TrayTargetRadiusM &&
                (_stable>=10 || placed || (TrayDelivered && TrayCarriedByBothHands));
            StatusLine=$"{distance*1000:F0} mm  "+(TrayDelivered?"完成":TrayTiltedSpill?"倾斜超限，请重试":TrayDropped?"失去支撑，请重试":
                !supported?"请扶稳杯子":!TrayCarriedByBothHands?"两手分别托住两端":!_transported?"从起点提起":"移动至目标区并停稳");
        }

        void TickCutPotato()
        {
            // Virtual scoring volume. No task object is teleported by the scorer.
            if(kitchen!=null)
            {
                StatusLine=kitchen.Tick(BothSupported,SliceThicknessesM);
                if(Knife.Held && !_toolClear)StatusLine="刀刃与手部间距不足或观测失效 · 停止切割并退刀";
                return;
            }
            Vector3 v=Quaternion.Inverse(Board.Rotation)*(Knife.Position-Potato.Position);
            if(!Practice || _liveContacts)
            {
                // Score a downstroke ending at the physical surface. No pass-through.
                Vector3 q=Quaternion.Inverse(Board.Rotation)*(Potato.Position-Board.Position);
                bool stable=(Practice?Knife.Held && !Potato.Held && _toolClear:BothSupported) && Mathf.Abs(q.y-.0365f)<.005f && Mathf.Abs(q.x)<.077f &&
                    Mathf.Abs(q.z)<.038f && Potato.Body.velocity.magnitude<.04f &&
                    Mathf.Abs(v.x)<.029f && Mathf.Abs(v.z)<.065f;
                if(!stable || (_sliceReady && (Vector3.Distance(Potato.Position,_cutStart)>.005f ||
                    Mathf.Abs(v.y-_previousSliceHeight)>.035f))) _sliceReady=false;
                if(stable && v.y>.06f) { _sliceReady=true; _cutStart=Potato.Position; }
                float gap=Vector3.Distance(Knife.Collider.ClosestPoint(Potato.Position),Potato.Position)-Potato.Size.x*.5f;
                if(_sliceReady && v.y<_previousSliceHeight && v.y>.03f && v.y<.051f &&
                    gap>=-.002f && gap<=.001f && SliceThicknessesM.Count<3)
                {
                    SliceThicknessesM.Add(Mathf.Clamp(Mathf.Abs(v.x)*.35f,SliceMinM,SliceMaxM));
                    _sliceReady=false;
                }
                _previousSliceHeight=v.y;
                StatusLine=$"{SliceThicknessesM.Count} / 3　"+(SliceThicknessesM.Count==3?"完成":
                    !_toolClear?"左手避开工具":!stable?(Practice?"持工具对准":"需双手持稳并对准"):_sliceReady?"下压至表面":"抬起工具复位");
                return;
            }
            // Historical volume samples only. Live trials always have contact observations.
            bool valid=Knife.Held && !Potato.Held && Mathf.Abs(v.x)<.029f && Mathf.Abs(v.z)<.065f;
            if(!valid || Mathf.Abs(v.y-_previousSliceHeight)>.035f)
                _sliceReady=_knifeWasOverPotato=false;
            if(valid && v.y>.05f) _sliceReady=true;
            if(valid && _sliceReady && v.y<=0 && _previousSliceHeight>0)
                _knifeWasOverPotato=true;
            if(valid && _knifeWasOverPotato && v.y<=-.013f && SliceThicknessesM.Count<3)
            {
                SliceThicknessesM.Add(Mathf.Clamp(Mathf.Abs(v.x)*.35f,SliceMinM,SliceMaxM));
                _knifeWasOverPotato=_sliceReady=false;
            }
            _previousSliceHeight=v.y;
            StatusLine=$"{SliceThicknessesM.Count} / 3";
        }
    }
}
