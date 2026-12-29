using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Manipulation;
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    [DefaultExecutionOrder(40)]
    [DisallowMultipleComponent]
    public sealed class InHandOperatorRuntime : MonoBehaviour
    {
        public const string SchemaVersion = "neuralife.inhand-operator/1.0.0";

        [Header("Reused accepted chain")]
        public PhysicalGraspLabDriver physicalLab;
        public ContactGraspLabDriver contactDriver;
        public PhysicalGraspExecutor executor;

        [Header("Training objects")]
        public PhysicalGraspBody die;
        public PhysicalGraspBody pen;

        [Header("Dice flip gating")]
        [Min(10f)] public float diceFlipSuccessDeg = 90f;
        [Min(1f)] public float palmLevelToleranceDeg = 25f;

        [Header("Pen regrip gating")]
        [Min(0.01f)] public float penBandSeparationM = 0.06f;

        [Header("Operator dynamics")]
        [Min(0.005f)] public float fingerStepIntervalS = 0.05f;
        [Min(0.01f)] public float maxHoldSeconds = 30f;

        public enum TrainingAction
        {
            DiceFlip = 0,
            PenRegrip = 1,
        }

        /// <summary>The documented operator keys. Editor manual demo
        /// and tests drive the SAME public seam (no test-only path).</summary>
        public enum OperatorKey
        {
            DiceTipPush = 0,        // thumb pushes the die face
            DiceRepositionForward = 1, // index/middle gait forward
            PenWalkFwd = 2,         // finger gaiting shifts the grip band
            PenWalkBack = 3,        // reverse gaiting
            ReleaseAll = 4,         // open every finger -> gravity drop
        }

        public enum OperatorPhase
        {
            Idle = 0,
            Holding = 1,
            Achieved = 2,
            Dropped = 3,
            TimedOut = 4,
            Ready = 5,
            Released = 6,
        }

        /// <summary>One finger-curl axis the operator key drives. The
        /// die uses thumb-push (thumb gait) + index/middle gaiting; the
        /// pen uses the same five keys mapped to finger pairs.</summary>
        [Serializable]
        public sealed class FingerKeyBinding
        {
            public KeyCode key = KeyCode.A;
            public int fingerIndex;
            [Range(-1f, 1f)] public float curlDelta = 0.25f;
        }

        public FingerKeyBinding[] fingerBindings = Array.Empty<FingerKeyBinding>();

        public OperatorPhase Phase { get; private set; } =
            OperatorPhase.Idle;
        public TrainingAction Action { get; private set; } =
            TrainingAction.DiceFlip;
        public int PipShownOnTop { get; private set; }
        public float AccumulatedFlipDeg { get; private set; }
        public float GripShiftM => progress.Shift;
        public string LastRefusal { get; private set; } = string.Empty;
        public bool TrainingActive => _held!=null;
        public bool OperatorRunning { get; private set; }
        readonly SkinVolumeGuard ownerGuard=new SkinVolumeGuard(), otherGuard=new SkinVolumeGuard();

        /// <summary>True once the operator has driven at least one
        /// documented key. The success gates stay dormant until then -
        /// settling physics cannot score an achievement.</summary>
        public bool OperatorActed { get; private set; }

        PhysicalGraspBody _held;
        Quaternion initial,initialPalm;
        Vector3 initialLocal;
        public float PalmTurn {get;private set;}
        public float RelativeSlide {get;private set;}
        public static bool StableSupport(int mask,bool rotate)
        {
            int m=mask&31;
            if(m==0 || mask!=m) return false;
            m&=m-1;
            return rotate?(m&(m-1))!=0:m!=0;
        }
        ulong generation;
        bool needsBaseline;
        float since;
        TrainingProgress progress;
        public bool FirstBandSeen=>progress.First;
        public bool SupportChanged=>progress.Alternated;
        public float CurrentGripM=>progress.Projection;
        public int StableSteps=>progress.Stable;
        public int ActiveMask{get;private set;}

        // A score belongs to one uninterrupted physical binding. Only an
        // authorized in-place contact rebase preserves these measurements.
        public struct TrainingProgress
        {
            public bool First {get;private set;}
            public bool Alternated {get;private set;}
            public float Projection {get;private set;}
            public float Shift {get;private set;}
            public int Stable {get;private set;}
            int firstMask;
            float start;
            public bool ObservePen(int mask,float projection,float separation,bool liftedAndDriven)
            {
                if((mask&~31)!=0 || (mask&(mask-1))==0 || !(separation>0) ||
                    float.IsNaN(projection) || float.IsInfinity(projection))
                { Stable=0; return false; }
                Projection=projection;
                float band=separation*.5f;
                if(!First && Mathf.Abs(projection+band)<.003f)
                {
                    First=true;
                    start=projection;
                    firstMask=mask;
                }
                if(!First) return false;
                // Require an incoming support digit before accepting a gait.
                // Loss of one finger from a tripod by itself is insufficient.
                Alternated|=(mask&~firstMask)!=0 && (mask&firstMask)!=0;
                Shift=Projection-start;
                return Count(liftedAndDriven && Alternated && Mathf.Abs(projection-band)<.003f &&
                    Shift>=separation);
            }
            public bool ObserveDie(float angle,float required,int face,bool liftedAndDriven)
            {
                return Count(liftedAndDriven && face==3 && required>0 && angle>=required && angle<=180);
            }
            bool Count(bool ok)
            {
                Stable=ok ? Mathf.Min(Stable+1,8) : 0;
                return Stable==8;
            }
        }
        SeatedHandSide side=SeatedHandSide.Right;
        public static Vector3 FaceNormal(int face)
        {
            switch(face)
            {
                case 1:return Vector3.down;
                case 2:return Vector3.right;
                case 3:return Vector3.forward;
                case 4:return Vector3.back;
                case 5:return Vector3.left;
                case 6:return Vector3.up;
                default:return Vector3.zero;
            }
        }
        public static int TopFace(Quaternion orientation,Vector3 gravity)
        {
            for(int i=1;i<=6;i++)
                if(Vector3.Dot(orientation*FaceNormal(i),-gravity.normalized)>.96f) return i;
            return 0;
        }
        public static float RelativeAngle(Quaternion initialRelative,Quaternion palm,Quaternion body) =>
            Quaternion.Angle(initialRelative,Quaternion.Inverse(palm)*body);

        void Start()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (physicalLab == null)
                physicalLab = GetComponentInParent<PhysicalGraspLabDriver>(true) ??
                              FindObjectOfType<PhysicalGraspLabDriver>(true);
            if (physicalLab == null)
                throw new InvalidOperationException("inhand_operator_physical_lab_missing");
            physicalLab.Initialize();
            contactDriver = contactDriver != null
                ? contactDriver : physicalLab.contactDriver;
            executor = executor != null ? executor : physicalLab.executor;
            if (contactDriver == null || executor == null)
                throw new InvalidOperationException("inhand_operator_chain_incomplete");
            if (fingerBindings.Length == 0)
                fingerBindings = DefaultBindings();
        }

        static FingerKeyBinding[] DefaultBindings()
        {
            // thumb=0 index=1 middle=2 ring=3 little=4
            return new[]
            {
                new FingerKeyBinding { key = KeyCode.J, fingerIndex = 0, curlDelta = +0.25f },
                new FingerKeyBinding { key = KeyCode.I, fingerIndex = 1, curlDelta = +0.25f },
                new FingerKeyBinding { key = KeyCode.K, fingerIndex = 2, curlDelta = +0.25f },
                new FingerKeyBinding { key = KeyCode.U, fingerIndex = 0, curlDelta = -0.25f },
                new FingerKeyBinding { key = KeyCode.O, fingerIndex = 1, curlDelta = -0.25f },
                new FingerKeyBinding { key = KeyCode.L, fingerIndex = 2, curlDelta = -0.25f },
            };
        }

        public bool StartAction(TrainingAction action)
        {
            Initialize();
            if(physicalLab.AssessmentOpen || physicalLab.PresetPlaying || !Enum.IsDefined(typeof(TrainingAction),action)) return false;
            if(physicalLab.ManualMode) physicalLab.UsePresetMode();
            Action=action;
            _held=action==TrainingAction.DiceFlip?die:pen;
            if(!_held || !_held.body || !_held.TryGetComponent<GraspGeometryTarget>(out var geo) ||
                !geo.TryValidate(out _) || !physicalLab.DeskTable) return false;
            Bounds b=physicalLab.DeskTable.bounds;
            _held.gameObject.SetActive(true);
            _held.transform.SetPositionAndRotation(new Vector3(b.center.x+.085f,b.max.y+geo.DimensionsM.y*.5f,b.min.z+(action==TrainingAction.DiceFlip ? .285f : .31f)),Quaternion.identity);
            _held.body.position=_held.transform.position;
            _held.body.rotation=Quaternion.identity;
            if(!physicalLab.StartManualMode(new[]{_held})) { _held.gameObject.SetActive(false); return false; }
            activeGeometry=geo;
            originalFingerStop=geo.FingerStopOffsetM;
            geo.FingerStopOffsetM=Mathf.Max(originalFingerStop,HandRigDriver.DesktopGraspPenetrationToleranceM+PadGap);
            ResetMotionReference();
            lastSet=0;
            pendingGeneration=0;
            TargetUpdates=0;
            physicalLab.ActiveTraining=this;
            physicalLab.ManualAnchorsReady+=Drive;
            physicalLab.ManualStepCompleted+=Step;
            physicalLab.ManualStopping+=Clear;
            Phase=OperatorPhase.Ready;
            OperatorRunning=true;
            OperatorActed=false;
            progress=default;
            PipShownOnTop=0;
            AccumulatedFlipDeg=0;
            ActiveMask=0;
            PalmTurn=RelativeSlide=0;
            generation=0;
            needsBaseline=false;
            side=SeatedHandSide.Right;
            LastRefusal="waiting_for_opposing_contact";
            return true;
        }

        void Clear()
        {
            if (padDriver) padDriver.TrackBarrelSurface=false;
            if(physicalLab.ActiveTraining==this) physicalLab.ActiveTraining=null;
            physicalLab.ManualStopping-=Clear;
            if (padDriver && padDriver.SlidingSurface == activeGeometry)
            {
                padDriver.SlidingSurface = null;
                padDriver.RollingPads = 0;
            }
            padDriver = null;
            if(activeGeometry)activeGeometry.FingerStopOffsetM=originalFingerStop;
            activeGeometry=null;
            physicalLab.ManualAnchorsReady-=Drive;
            physicalLab.ManualStepCompleted-=Step;
            if(_held) _held.gameObject.SetActive(false);
            _held=null;
            ResetMotionReference();
            pendingGeneration=generation=0;
            OperatorRunning=OperatorActed=false;
            Phase=OperatorPhase.Idle;
        }
        void OnDisable() { if(_held && physicalLab) StopAction(); }
        public void StopAction() { if(_held && physicalLab) physicalLab.UsePresetMode(); }
        void Update()
        {
            if(!OperatorRunning || KeyboardHandPoseProvider.TaskMenuOpen) return;
            bool fine=Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            foreach(var binding in fingerBindings)
            {
                if(fine && Input.GetKey(binding.key))
                    ApplyFinger(binding.fingerIndex,binding.curlDelta*Mathf.Min(.04f,Time.deltaTime*.35f));
                else if(!fine && Input.GetKeyDown(binding.key)) ApplyFinger(binding.fingerIndex,binding.curlDelta);
            }
            // Ring/little recruitment and individual abduction for active support changes.
            if(!physicalLab.EegOwnsRightFingers || side!=SeatedHandSide.Right)
            {
                for(int digit=0;digit<5;digit++)
                {
                    float direction=(Input.GetKey((KeyCode)((int)KeyCode.Alpha1+digit))?1:0)-
                        (Input.GetKey(digit==4?KeyCode.Alpha0:(KeyCode)((int)KeyCode.Alpha6+digit))?1:0);
                    if(direction==0) continue;
                    float delta=direction*Mathf.Min(.04f,Time.deltaTime*(fine?.12f:.65f));
                    if(Input.GetKey(KeyCode.LeftControl)) AdjustChannel(digit*4+3,delta);
                    else ApplyFinger(digit,delta);
                }
            }
            if(Input.GetKeyDown(KeyCode.Space)) PressKey(OperatorKey.ReleaseAll);
        }
        struct PadTrack
        {
            public Transform Tip;
            public Vector3 Material,Previous,Patch,BeforeReturn;
        }
        readonly PadTrack[] pads=new PadTrack[5];
        int padMask;
        bool padPending,unloading,returning,hasReturn,middleReturn;
        float middleReturnRemaining;
        // The longer working finger reaches its stops before the index.
        internal static bool NeedMiddleReturn(float[] controls)
        {
            if(controls==null || controls.Length!=20)return false;
            for(int i=9;i<12;i++)
                if(!(controls[i]>=.95f && controls[i]<=1))return false;
            return true;
        }
        const float RegripSeconds=.56f, ReturnStepM=.00075f;

        // Project only the inward part of an axial roll. Let the face lift
        // away. The gap controller below is the only normal preload.
        internal static Vector3 RollStroke(Vector3 step,Vector3 normal) =>
            step-normal*Mathf.Min(0,Vector3.Dot(step,normal));
        // Least-squares fit of displacement = common translation + lever * angle.
        // A uniform pad offset cannot supply twist, even for an asymmetric grip.
        public struct PadAxisFit
        {
            Vector3 sumLever, sumOffset;
            float moment, inertia;
            int samples;

            public void Add(Vector3 lever, Vector3 offset)
            {
                samples++;
                sumLever += lever;
                sumOffset += offset;
                moment += Vector3.Dot(lever, offset);
                inertia += lever.sqrMagnitude;
            }

            public bool TrySolve(out float radians, out Vector3 translation)
            {
                radians = 0f;
                translation = default;
                if (samples < 3) return false;
                float spread = inertia - sumLever.sqrMagnitude / samples;
                if (!(spread >= 1e-6f)) return false;
                radians = (moment - Vector3.Dot(sumLever, sumOffset) / samples) / spread;
                translation = (sumOffset - radians * sumLever) / samples;
                return true;
            }
        }

        // Project measured skin motion onto the operator axis. Contact migration
        // without motion of the same pad material cannot turn or slide an object.
        bool PadMotion(Pose palm,int mask,bool rotate,out float travel,out bool rolling,out Vector3 residual)
        {
            residual=Vector3.zero;
            var fit = new PadAxisFit();
            travel=0;
            rolling=false;
            int migrated=0, reseated=0;
            float norm=0;
            var body=_held.body;
            var axis=rotate?Vector3.left:-body.transform.up;
            for(int j=0;j<5;j++)
            {
                if((mask&(1<<j))==0) continue;
                ref var p=ref pads[j];
                if(!p.Tip) return false;
                var point=p.Tip.TransformPoint(p.Material);
                var offset=point-(palm.position+palm.rotation*p.Previous);
                if(offset.sqrMagnitude>.003f*.003f) return false;
                var tangent=rotate?Vector3.Cross(axis,point-body.position):axis;
                if (rotate) fit.Add(tangent, offset);
                else if ((mask & 4) == 0 || j == 2)
                {
                    travel+=Vector3.Dot(tangent,offset);
                    norm+=tangent.sqrMagnitude;
                }
                var patch = body.transform.InverseTransformPoint(point);
                if ((patch - p.Patch).sqrMagnitude > .0001f) migrated++;
                if (rotate && hasReturn && (patch - p.BeforeReturn).sqrMagnitude > .0001f) reseated++;
            }
            rolling = migrated >= 2 || reseated >= 2;
            if (rotate)
            {
                if (!fit.TrySolve(out travel, out residual)) return false;
                residual = Vector3.ClampMagnitude(residual, .00035f);
            }
            else
            {
                if (norm < 1e-6f) return false;
                travel /= norm;
            }
            return true;
        }

        readonly float[] padPlan=new float[20];
        GraspGeometryTarget activeGeometry;
        HandRigDriver padDriver;
        float originalFingerStop;
        float PadGap=>Action==TrainingAction.DiceFlip?.00055f:.00025f;
        // The operator chooses the axis direction. This only sends hand inputs.
        // Object motion remains a consequence of the live grip and measured tips.
        public bool NudgePads(float direction,bool recruit=false)
        {
            if(Phase!=OperatorPhase.Holding || !OperatorRunning || !_held || needsBaseline || KeyboardHandPoseProvider.TaskMenuOpen ||
               !(Mathf.Abs(direction)>0 && Mathf.Abs(direction)<=1) ||
               (side==SeatedHandSide.Right && physicalLab.EegOwnsRightFingers)) return false;
            var sampler=physicalLab.ManualSampler(side);
            var hand=side==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right;
            if(!executor.TryGetBinding(_held.objectId,out var binding) || !binding.Valid || binding.Separated ||
                binding.BindingGeneration!=generation || binding.OwnerHand!=hand ||
                !contactDriver.TryGetManualGraspProximity(hand,_held.objectId,out var obs) ||
                !StableSupport(obs.SupportMask,false) || obs.RejectionReason.Length!=0) return false;
            var body=_held.body;
            bool planned=false;
            // A qualifying support point may be on the opposite side of a
            // corner from the minimum. Back away from the deepest vertex.
            // Select the closest material point on the same routed snapshot.
            // Pen support can migrate to a different vertex than the one
            // limiting the sweep, even when the reported gap is positive.
            bool rollingDie=Action==TrainingAction.DiceFlip;
            var closest=
                contactDriver.TryGetLatestAuthorizedPalm(hand,out var sampleKey,out _,out _) &&
                sampler.TrySampleAllClosestSurfaces(activeGeometry,sampleKey.Epoch,sampleKey.Revision,out var skin)
                ? skin : null;
            for(int i=0;i<20;i++) padPlan[i]=physicalLab.ManualArms.GetHandControlValue(side,i);
            // No new motion is produced without the operator's forward
            // command. Recruiting a pad is non-driving in Drive().
            bool freeMiddle=false;
            if(!rollingDie || recruit || direction<=0 || (obs.SupportMask&7)!=7)
                middleReturnRemaining=0;
            else
            {
                if(middleReturnRemaining<=0 && NeedMiddleReturn(padPlan))
                    middleReturnRemaining=RegripSeconds;
                if(middleReturnRemaining>0)
                {
                    recruit=freeMiddle=true;
                    middleReturnRemaining-=Time.fixedDeltaTime;
                }
            }
            // Choose once from the observed input. TryPlanPadMotion changes
            // padPlan in place, so a second choice could unload two digits.
            bool thumbLimited=padPlan[0]>.97f && padPlan[2]<.03f;
            // Once the middle has started its return, finish it under
            // thumb support. Do not alternate unloaded pads at a joint limit.
            if(!recruit || direction>0 || !returning || padMask!=obs.SupportMask)
                middleReturn=false;
            int reset=freeMiddle?2:direction>0?1:thumbLimited && !middleReturn?0:2;
            // Retain thumb opposition near an edge. If the opposed patch
            // is already clear of the return band, seat it before rolling.
            if (recruit && Action==TrainingAction.DiceFlip &&
                obs.Sample(0).Surface.SignedDistanceM>3f*PadGap)
                reset=-1;
            for(int j=0;j<5;j++)
            {
                bool roll=Action==TrainingAction.DiceFlip;
                bool support = (obs.SupportMask & (1<<j)) != 0;
                if (!support && !(recruit && !roll && j==2)) continue;
                var pad=obs.Sample(j);
                if(!pad.Valid || !sampler.TryGetTipTransform((FingerContactFinger)j,out var tip,out _)) continue;
                if(closest!=null && closest[j].Valid &&
                    closest[j].Surface.SignedDistanceM < pad.Surface.SignedDistanceM)
                    pad=closest[j];
                if (recruit && !roll && j!=2)
                {
                    // The middle MCP also deforms the neighbouring index pad.
                    // Reserve room with a measured normal correction first.
                    float reserve = PadGap + .00020f - pad.Surface.SignedDistanceM;
                    if (direction > 0 && reserve > .00001f)
                        planned |= sampler.handDriver.TryPlanPadMotion(j, tip, pad.HandSurfaceWorldM,
                            pad.Surface.SurfaceNormalWorld * Mathf.Min(reserve, .0003f), padPlan);
                    continue;
                }
                if (recruit && !roll && direction>0 && pad.Surface.SignedDistanceM>.015f)
                {
                    // A straight finger has a singular local curl Jacobian.
                    // Pre-shape towards the neighbouring supporting finger,
                    // then switch to measured surface tracking within reach.
                    var actual = sampler.handDriver.LastControls;
                    for (int k=0;k<3;k++)
                        padPlan[8+k]=Mathf.MoveTowards(actual[8+k],actual[4+k],.012f);
                    planned=true;
                    continue;
                }
                var n=pad.Surface.SurfaceNormalWorld;
                var surface=pad.HandSurfaceWorldM;
                // Avoid pinning the two passive supports at the sweep floor
                // during an axial stroke. Their normal load remains measured.
                float gap = PadGap;
                if(!roll && !recruit && (obs.SupportMask&4)!=0)
                {
                    // The proximal web also moves with the middle MCP.
                    // Preserve clearance on the driving pad as well as the pinch.
                    gap += j==2 ? .0002f : .00035f;
                }
                var correction=-n*Mathf.Clamp(pad.Surface.SignedDistanceM-gap,-.0006f,recruit?.0012f:.0006f);
                Vector3 delta;
                if(recruit && roll)
                {
                    // Re-seat one pad at a time. The remaining contacts support
                    // the object, and the unloaded digit contributes no traction.
                    var back=Vector3.ProjectOnPlane(Vector3.Cross(Vector3.right,surface-body.position),n);
                    // Unload perpendicular to the current face before
                    // moving back. A loaded pad at a sharp edge cannot
                    // slide back across that edge in its tangent plane.
                    if (j == reset)
                    {
                        float distance = pad.Surface.SignedDistanceM;
                        float lift = Mathf.Clamp(2.5f * PadGap - distance, -.0005f, .0005f);
                        delta = n * lift;
                        if (distance > 2f * PadGap)
                            delta += back.normalized * (ReturnStepM * Mathf.InverseLerp(5f*PadGap,4f*PadGap,distance));
                    }
                    else delta = correction;
                }
                else if(recruit)
                {
                    // The passive pinch supports the pen while the working digit
                    // unloads radially, then slides back along the outside.
                    delta=direction>0?correction:
                        n*Mathf.Clamp(.00675f-pad.Surface.SignedDistanceM,-.001f,.001f)+
                        (pad.Surface.SignedDistanceM>.004f?body.transform.up*.00065f:Vector3.zero);
                }
                else if(Action==TrainingAction.DiceFlip)
                {
                    // Reduce lift as the die travels up the fingers. Keep
                    // the tangential stroke independent of the measured angle.
                    float liftScale = Mathf.InverseLerp(.02f, .01f, -RelativeSlide);
                    var step=Vector3.Cross(Vector3.left,surface-body.position)*(.009f*direction);
                    step=RollStroke(step,n);
                    delta=correction+step+Vector3.up*(.000085f*direction*liftScale);
                }
                else
                {
                    // The pinch pads yield slightly along the barrel while the
                    // middle pad is driving. This reduces tangential shear
                    // without letting either passive pad drive the target.
                    float stroke = .0005f;
                    if ((obs.SupportMask & 4) != 0 && j < 2)
                    {
                        // The thumb is already near its flexion stop. Give it
                        // a short axial stroke. Only the index can accommodate
                        // additional travel when the passive grip is skewed.
                        float skew = Vector3.Dot(surface - obs.Sample(1-j).HandSurfaceWorldM,
                            body.transform.up) * direction;
                        stroke = j==0 ? .00004f :
                            .00002f + .00008f * Mathf.Clamp01(skew / activeGeometry.cylinderRadiusM);
                    }
                    delta = correction - Vector3.ProjectOnPlane(body.transform.up, n) * (stroke * direction);
                    if (j == 1 && (obs.SupportMask & 4) != 0)
                    {
                        var middle = obs.Sample(2);
                        var tangent = Vector3.Cross(body.transform.up, n).normalized;
                        if (Vector3.Dot(tangent, middle.HandSurfaceWorldM - surface) > 0f) tangent = -tangent;
                        float pressure = Mathf.Clamp01(Vector3.Dot(n, middle.Surface.SurfaceNormalWorld));
                        float separation = Mathf.Abs(Vector3.Dot(middle.HandSurfaceWorldM - surface, body.transform.up));
                        delta += tangent * (.00036f * pressure * Mathf.Clamp01(1f - separation / .018f));
                    }
                }
                planned|=sampler.handDriver.TryPlanPadMotion(j,tip,surface,delta,padPlan);
            }
            if(!planned || !physicalLab.ManualArms.TrySetHandControls(side,padPlan)) return false;
            // Resolve loaded roll commands in the contact tangent. During
            // a return the unloaded digit must be free to lift off the face.
            if (rollingDie)
            {
                padDriver=sampler.handDriver;
                padDriver.SlidingSurface=activeGeometry;
                // Keep opposition at the thumb. Active fingers must be able
                // to lift off a moving corner before the next tangential step.
                padDriver.RollingPads=recruit ? 0 : obs.SupportMask&1;
            }
            if (recruit && rollingDie && reset==2) middleReturn=true;
            unloading=recruit;
            // Returning a digit must not drive the body through the free fit.
            padPending=true;
            OperatorActed=true;
            return true;
        }

        public void ApplyFinger(int digit,float delta)
        {
            if(!OperatorRunning || digit<0 || digit>=5 || float.IsNaN(delta) || float.IsInfinity(delta)) return;
            if(side==SeatedHandSide.Right && physicalLab.EegOwnsRightFingers) return;
            for(int i=0;i<3;i++) AdjustChannel(digit*4+i,delta);
        }
        void AdjustChannel(int index,float delta)
        {
            var arms=physicalLab.ManualArms;
            float previous=arms.GetHandControlValue(side,index);
            float value=Mathf.Clamp01(previous+delta);
            if(Mathf.Abs(value-previous)>1e-6f && arms.TrySetHandControl(side,index,value)) OperatorActed=true;
            contactDriver.ManualIntent[side==SeatedHandSide.Left?0:1]=true;
        }
        public void PressKey(OperatorKey key)
        {
            if(!OperatorRunning) return;
            switch(key)
            {
                case OperatorKey.DiceTipPush: ApplyFinger(0,.25f); break;
                case OperatorKey.DiceRepositionForward: ApplyFinger(1,.25f); ApplyFinger(2,.25f); break;
                case OperatorKey.PenWalkFwd: ApplyFinger(1,.25f); ApplyFinger(2,-.25f); break;
                case OperatorKey.PenWalkBack: ApplyFinger(2,.25f); ApplyFinger(1,-.25f); break;
                case OperatorKey.ReleaseAll:
                    for(int i=0;i<5;i++) ApplyFinger(i,-1);
                    Finish(OperatorPhase.Released,"intentional_release");
                    break;
            }
        }
        void Finish(OperatorPhase phase,string reason)
        {
            contactDriver.ManualIntent[0]=contactDriver.ManualIntent[1]=false;
            Phase=phase;
            LastRefusal=reason;
            OperatorRunning=false;
        }

        readonly List<InHandFingerPoint> points=new List<InHandFingerPoint>(5);
        InHandConstellation reference;
        Pose referenceObject;
        ulong pendingGeneration;
        int lastSet;
        public int TargetUpdates { get; private set; }

        // Use the same physical joint and rate-limited palm-relative command path as
        // the manipulation lab. Contacts authorize the participating digits. Track
        // their fixed bone endpoints so switching nearest skin vertex cannot drive it.
        void ResetMotionReference()
        {
            reference=default;
            padPending=unloading=returning=hasReturn=middleReturn=false;
            middleReturnRemaining=0;
            padMask=0;
        }

        // Project only the translation of a measured roll. The contact
        // point may switch from a face to a corner in this increment.
        // Resolve the worst constraint at each iteration. A new goal must
        // still pass both complete skin sweeps and Host admission.
        bool YieldAtRim(PhysicalGraspLabDriver lab,Pose palm,Vector3 pivot,float travel,ref Pose desired)
        {
            float budget=Mathf.Min(.0004f,Mathf.Abs(travel)*.026f);
            var origin=palm.position+palm.rotation*pivot;
            var goal=new Pose(palm.position+palm.rotation*desired.position,palm.rotation*desired.rotation);
            var inverse=Quaternion.Inverse(goal.rotation);
            float range=activeGeometry.DimensionsM.magnitude*.5f+.002f;
            for(int pass=0;pass<4;pass++)
            {
                float worst=.0001f;
                Vector3 away=default;
                for(int i=0;i<2;i++)
                {
                    var hand=lab.ManualSampler(i==0?SeatedHandSide.Left:SeatedHandSide.Right);
                    if(!hand || !contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)i,out var key,out _,out _) ||
                       !hand.TryReadAcceptedSkin(key.Epoch,key.Revision,out var skin))return false;
                    for(int k=0;k<skin.Count;k++)
                    {
                        var offset=skin[k]-goal.position;
                        if(offset.sqrMagnitude>range*range)continue;
                        if(!activeGeometry.TryProjectLocal(inverse*offset,out _,out var n,out float gap))
                            return false;
                        if(gap>=worst)continue;
                        worst=gap;
                        away=-(goal.rotation*n);
                    }
                }
                if(away==Vector3.zero)break;
                goal.position=origin+Vector3.ClampMagnitude(goal.position-origin+away*(.0001f-worst),budget);
                if(!HandsClear(lab,goal,true))continue;
                var next=Quaternion.Inverse(palm.rotation)*(goal.position-palm.position);
                if((next-pivot).sqrMagnitude<1e-10f && Mathf.Abs(travel)*Mathf.Rad2Deg<.05f)return false;
                desired.position=next;
                return true;
            }
            return false;
        }

        void Drive(PhysicalGraspLabDriver lab)
        {
            if(!OperatorRunning || !_held || generation==0 || needsBaseline) return;
            if(KeyboardHandPoseProvider.TaskMenuOpen){ResetMotionReference();return;}
            int id=_held.objectId;
            if(!executor.TryGetBinding(id,out var binding) || !binding.Valid || binding.Separated ||
               generation!=binding.BindingGeneration ||
               !contactDriver.TryGetLatestAuthorizedPalm(binding.OwnerHand,out var identity,out var palm,out var time) ||
               !contactDriver.TryGetManualGraspProximity(binding.OwnerHand,id,out var obs) ||
               obs.SupportMask==0 || obs.RejectionReason.Length!=0)
            { ResetMotionReference(); return; }
            if(Input.GetKey(KeyCode.N)) NudgePads(-1,true);
            else if(Input.GetKey(KeyCode.M)) NudgePads(1,true);
            else if(Input.GetKey(KeyCode.LeftBracket)!=Input.GetKey(KeyCode.RightBracket))
                NudgePads(Input.GetKey(KeyCode.RightBracket)?1:-1);
            var sampler=lab.ManualSampler(side);
            if (Action == TrainingAction.PenRegrip)
            {
                padDriver=sampler.handDriver;
                padDriver.SlidingSurface=activeGeometry;
                padDriver.TrackBarrelSurface=true;
            }
            points.Clear();
            for(int digit=0;digit<5;digit++)
            {
                if((obs.SupportMask&(1<<digit))==0) continue;
                var finger=(FingerContactFinger)digit;
                if(!obs.Sample(digit).Valid || !sampler.TryGetTipTransform(finger,out var tip,out _))
                { ResetMotionReference(); return; }
                points.Add(new InHandFingerPoint(finger,tip.position));
            }
            bool rotate=Action==TrainingAction.DiceFlip;
            // The die needs three non-collinear contacts for a rotation. A pinch
            // may keep the joint but never supply an invented twist.
            if(!InHandManipulationMath.TryBuildConstellation(palm,points,rotate,out var now,out var why))
            { ResetMotionReference(); LastRefusal=why; return; }
            bool advancing=padPending;
            if(!advancing)middleReturnRemaining=0;
            padPending=false;
            float travel=0;
            bool rolling=false;
            Vector3 residual=default;
            bool measured=advancing && !unloading && padMask==obs.SupportMask &&
                PadMotion(palm,obs.SupportMask,rotate,out travel,out rolling,out residual);
            if(advancing)
            {
                // Preserve the loaded patches immediately before a return.
                // The new seating can be near the original pickup even after
                // two pads have travelled over a centimetre across the die.
                bool startReturn = rotate && unloading && !returning && padMask == obs.SupportMask;
                returning = rotate && unloading;
                if (rolling || padMask != obs.SupportMask) hasReturn = false;
                else if (startReturn) hasReturn = true;
                for(int j=0;j<5;j++)
                {
                    if((obs.SupportMask&(1<<j))==0) continue;
                    ref var pad=ref pads[j];
                    if(!sampler.TryGetTipTransform((FingerContactFinger)j,out pad.Tip,out _)) return;
                    var point=obs.Sample(j).HandSurfaceWorldM;
                    if (startReturn) pad.BeforeReturn = _held.body.transform.InverseTransformPoint(point);
                    pad.Material=pad.Tip.InverseTransformPoint(point);
                    pad.Previous=Quaternion.Inverse(palm.rotation)*(point-palm.position);
                    if(rolling || padMask!=obs.SupportMask) pad.Patch=_held.body.transform.InverseTransformPoint(point);
                }
                padMask=obs.SupportMask;
            }
            else { padMask=0; returning=hasReturn=false; }
            bool changed=rolling || lastSet!=0 && lastSet!=obs.SupportMask;
            if((!reference.Valid && !advancing) || changed || (rotate && !advancing &&
                (reference.FirstBasisFinger!=now.FirstBasisFinger ||
                 reference.SecondBasisFinger!=now.SecondBasisFinger ||
                 reference.ThirdBasisFinger!=now.ThirdBasisFinger)))
            {
                if(changed)
                {
                    if(!executor.TryRebaseAuthorizedPalmRelativeTarget(id,identity,palm,time,out var refusal) ||
                        !executor.TryGetBinding(id,out binding))
                    { LastRefusal=refusal.ToString(); ResetMotionReference(); return; }
                    pendingGeneration=binding.BindingGeneration;
                }
                lastSet=obs.SupportMask;
                reference=now;
                referenceObject=new Pose(binding.PalmRelativePositionM,binding.PalmRelativeRotationXyzw);
                return;
            }
            Pose desired;
            if(advancing)
            {
                // Re-anchor the free 3-D solver so leaving axis control never
                // sends a stale command back to the executor.
                reference=default;
                if(!measured) return;
                var q=Quaternion.Inverse(palm.rotation);
                desired=new Pose(binding.PalmRelativePositionM,binding.PalmRelativeRotationXyzw);
                if(rotate)
                {
                    // A rolling cube must be free to yield to the pads. Fit the
                    // translational residual of the surface normal equations.
                    var yieldM=Vector3.zero;
                    for(int j=0;j<5;j++)
                    {
                        if((obs.SupportMask&(1<<j))==0) continue;
                        var patch=obs.Sample(j).Surface;
                        yieldM+=patch.SurfaceNormalWorld*Mathf.Clamp(patch.SignedDistanceM-PadGap,-.001f,.001f);
                    }
                    desired.position+=q*Vector3.ClampMagnitude(yieldM*.32f+residual,Mathf.Min(.0004f,Mathf.Abs(travel)*.026f));
                    desired.rotation=Quaternion.AngleAxis(travel*Mathf.Rad2Deg,q*Vector3.left)*desired.rotation;
                }
                else desired.position+=q*(-_held.body.transform.up)*travel;
            }
            else if(!InHandManipulationMath.TrySolvePalmRelativeTarget(reference,now,referenceObject,rotate,
                out desired,out why)) { LastRefusal=why; return; }
            if((desired.position-binding.PalmRelativePositionM).sqrMagnitude<1e-10f &&
                Quaternion.Angle(desired.rotation,binding.PalmRelativeRotationXyzw)<.05f) return;
            // Check the requested change before submitting it. The Host still
            // owns contact, binding and release. Neither hand is repositioned.
            var worldGoal=new Pose(palm.position+palm.rotation*desired.position,palm.rotation*desired.rotation);
            if(!HandsClear(lab,worldGoal,true))
            {
                // Near an edge only part of the measured increment may fit.
                // Shorten both components about the current joint target.
                bool clear=false;
                if(rotate && measured && Mathf.Abs(travel)>1e-5f)
                {
                    clear=YieldAtRim(lab,palm,binding.PalmRelativePositionM,travel,ref desired);
                    for(int pass=0;!clear && pass<3;pass++)
                    {
                        desired.position=Vector3.Lerp(binding.PalmRelativePositionM,desired.position,.5f);
                        desired.rotation=Quaternion.Slerp(binding.PalmRelativeRotationXyzw,desired.rotation,.5f);
                        worldGoal=new Pose(palm.position+palm.rotation*desired.position,palm.rotation*desired.rotation);
                        if ((desired.position-binding.PalmRelativePositionM).sqrMagnitude<1e-10f &&
                            Quaternion.Angle(desired.rotation,binding.PalmRelativeRotationXyzw)<.05f) break;
                        if(HandsClear(lab,worldGoal,true)) { clear=true; break; }
                    }
                }
                if(!clear) { LastRefusal="blocked_by_skin_or_missing_snapshot"; return; }
            }
            if(!executor.TryUpdateAuthorizedPalmRelativeTarget(id,identity,palm,desired,time,
                out var rejected,out bool clamped))
            { LastRefusal=rejected.ToString(); return; }
            LastRefusal=clamped?"relative_step_limited":"";
            TargetUpdates++;
        }

        bool HandsClear(PhysicalGraspLabDriver lab,Pose pose,bool sweep)
        {
            var inverse=Matrix4x4.TRS(pose.position,pose.rotation,Vector3.one).inverse;
            for(int i=0;i<2;i++){
                var hand=lab.ManualSampler(i==0?SeatedHandSide.Left:SeatedHandSide.Right);
                var guard=i==0?ownerGuard:otherGuard;
                if(!hand || !contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)i,out var key,out _,out _) ||
                    !hand.TryReadAcceptedSkin(key.Epoch,key.Revision,out var skin) ||
                    !guard.Clear(hand,skin,inverse,activeGeometry.shape,activeGeometry.DimensionsM*.5f) ||
                    (sweep && !ElenaSkinContactSampler.ClearsInHandMotion(activeGeometry,skin,pose)))return false;
            }
            return true;
        }

        void Step(PhysicalGraspLabDriver lab)
        {
            if(!OperatorRunning) return;
            var body=_held.body;
            if(Action==TrainingAction.DiceFlip) PipShownOnTop=body.angularVelocity.magnitude<.25f?
                TopFace(body.rotation,Physics.gravity):0;
            int id=_held.objectId;
            ActiveMask=0;
            if(!lab.TryGetManualGraspFeedback(id,out var feedback) || !feedback.Owner.HasValue ||
               !executor.TryGetBinding(id,out var b) || !b.Valid ||
               !contactDriver.TryGetLatestAuthorizedPalm(b.OwnerHand,out _,out Pose palm,out _) ||
               !contactDriver.TryGetManualGraspProximity(b.OwnerHand,id,out var contact) || contact.SupportMask==0)
            {
                if(generation!=0) Finish(OperatorPhase.Dropped,"lost_support");
                return;
            }
            side=b.OwnerHand==FingerContactHand.Left?SeatedHandSide.Left:SeatedHandSide.Right;
            if(pendingGeneration!=0 && pendingGeneration==b.BindingGeneration)
            {
                // A verified same-joint gait keeps the original score reference.
                generation=pendingGeneration;
                pendingGeneration=0;
            }
            if(generation==0) since=Time.fixedTime;
            if(Time.fixedTime-since>maxHoldSeconds){Finish(OperatorPhase.TimedOut,"timeout");return;}
            ActiveMask=contact.SupportMask;
            bool rotate=Action==TrainingAction.DiceFlip;
            bool supported=!b.Separated && StableSupport(ActiveMask,rotate) && string.IsNullOrEmpty(contact.RejectionReason);
            bool clear=HandsClear(lab,new Pose(body.position,body.rotation),false);
            if(!clear || b.Separated || ((needsBaseline || generation!=b.BindingGeneration) && !supported)){
                // Keep the physical binding and its timeout, discard only score and motion history.
                generation=b.BindingGeneration;
                Phase=OperatorPhase.Holding;
                LastRefusal=!clear?"actual_skin_intersection_or_missing_snapshot":b.Separated?"separating":
                    rotate?"waiting_for_three_finger_support":"waiting_for_opposing_contact";
                needsBaseline=true;
                progress=default;
                ResetMotionReference();
                pendingGeneration=0;
                lastSet=TargetUpdates=0;
                OperatorActed=false;
                AccumulatedFlipDeg=PalmTurn=RelativeSlide=0;
                return;
            }
            if(needsBaseline || generation!=b.BindingGeneration)
            {
                needsBaseline=false;
                ResetMotionReference();
                lastSet=0;
                pendingGeneration=0;
                generation=b.BindingGeneration;
                initialPalm=palm.rotation;
                initialLocal=Quaternion.Inverse(palm.rotation)*(body.position-palm.position);
                initial=Quaternion.Inverse(palm.rotation)*body.rotation;
                Phase=OperatorPhase.Holding;
                LastRefusal="";
                progress=default;
                OperatorActed=false;
                TargetUpdates=0;
            }
            bool ok;
            PalmTurn=Quaternion.Angle(initialPalm,palm.rotation);
            var local=Quaternion.Inverse(palm.rotation)*(body.position-palm.position);
            RelativeSlide=Vector3.Dot(initialLocal-local,initial*Vector3.up);
            bool eligible=OperatorActed && TargetUpdates>0 && supported && feedback.State==ManualGraspState.Lifted;
            if(!supported && !rotate){progress=default;return;}
            if(Action==TrainingAction.DiceFlip)
            {
                AccumulatedFlipDeg=RelativeAngle(initial,palm.rotation,body.rotation);
                ok=progress.ObserveDie(AccumulatedFlipDeg,diceFlipSuccessDeg,PipShownOnTop,
                    eligible && PalmTurn<=palmLevelToleranceDeg);
            }
            else
            {
                float value=0;
                int count=0;
                for(int i=0;i<5;i++) if((contact.SupportMask&(1<<i))!=0)
                {
                    value+=contact.Sample(i).Surface.ObjectLocalPositionM.y;
                    count++;
                }
                ok=progress.ObservePen(contact.SupportMask,count>1?value/count:float.NaN,
                    penBandSeparationM,eligible && RelativeSlide>=penBandSeparationM-.006f && body.angularVelocity.magnitude<.25f);
            }
            if(ok) Phase=OperatorPhase.Achieved;
        }
        void OnGUI()
        {
            if(!physicalLab || physicalLab.AssessmentOpen || physicalLab.PresetPlaying || !physicalLab.isActiveAndEnabled || !physicalLab.showOnGui || physicalLab.externalExperimentControl) return;
            GUILayout.BeginArea(new Rect(Screen.width-390,Screen.height-205,380,200),GUI.skin.box);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Die")) StartAction(TrainingAction.DiceFlip);
            if(GUILayout.Button("Pen")) StartAction(TrainingAction.PenRegrip);
            if(_held && GUILayout.Button("Exit")) StopAction();
            GUILayout.EndHorizontal();
            if(_held)
            {
                GUILayout.Label("1–5 屈指 / 6–0 伸指 · 左 Ctrl 张合 · Shift 微调");
                GUILayout.Label($"支撑 {Convert.ToString(ActiveMask,2).PadLeft(5,'0')} · 掌转 {PalmTurn:F1}° · 相对移笔 {RelativeSlide*1000:F1} mm");
                GUILayout.Label(Action==TrainingAction.DiceFlip?"三指抬起，掌转不超 "+palmLevelToleranceDeg+"°，翻到 3 朝上":"抬起后换指支撑，从 A 向 B 挪笔并保持");
                GUILayout.Label($"[ / ] 反向 / 正向指腹微动 · M / N 换指 · 空格松开   •   {Phase}   {LastRefusal}");
                GUILayout.Label($"Shift fine  •  band A {(FirstBandSeen?"yes":"-")}  •  gait {(SupportChanged?"yes":"-")}  •  stable {StableSteps}/8");
                GUILayout.Label($"Top {(PipShownOnTop==0?"?":PipShownOnTop.ToString())}  /  {AccumulatedFlipDeg:F1}°   •   {GripShiftM*1000:F1} mm");
            }
            GUILayout.EndArea();
        }
    }
}
