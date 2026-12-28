using System;
using System.Collections.Generic;

namespace Neuralife.R4Interaction
{
    public enum Form { Cup, Block, Fruit, Eraser, Handle }

    public readonly struct Item
    {
        public readonly int Id, Hint, SettleSteps;
        public readonly string Name;
        public readonly Form Shape;
        public readonly float X, Z, Width, Height, Depth, Mass, Friction;
        public bool Wrap => Shape == Form.Cup;
        public bool AllowsHand => Shape!=Form.Eraser || Depth>=.030f;
        public bool AllowsGrip(int mask)
        {
            // One driver per body. Require thumb-index for pinch and at least
            // three supporting fingers for the cup's wrap at acquisition.
            if(!AllowsHand || (mask&1)==0) return false;
            if(!Wrap) return (mask&2)!=0;
            int count=0;
            for(int bits=mask&30;bits!=0;bits&=bits-1) count++;
            return count>=3;
        }
        public bool ToolTarget => Shape == Form.Fruit || Shape == Form.Eraser;
        public Item(int id, Form shape, float x, float z, bool miniature=false)
        {
            Id=id; Shape=shape; X=x; Z=z;
            // SI units. The grip volume is the primary shape. Accessories share its rigidbody.
            switch (shape)
            {
                case Form.Cup:
                    Name="陶杯"; Width=Depth=.080f; Height=.1375f; Mass=.075f; Hint=407; break;
                case Form.Fruit:
                    Name="青果"; Width=Height=Depth=.030f; Mass=.014f; Hint=404; break;
                case Form.Handle:
                    Name="夹柄"; Width=.114f; Height=.042f; Depth=.039f; Mass=.060f; Hint=406; break;
                case Form.Eraser:
                    Name="橡皮"; Width=.036f; Height=miniature?.016f:.036f;
                    Depth=miniature?.014f:.036f; Mass=miniature?.006f:.025f; Hint=-36; break;
                default:
                    Name="积木"; Width=Height=Depth=.036f; Mass=.025f; Hint=-36; break;
            }
            Friction=shape==Form.Fruit || shape==Form.Eraser ? .8f : .64f;
            SettleSteps=shape==Form.Cup ? 20 : 16;
        }

        public static Item[] Layout(int count, int seed)
        {
            if (count!=2 && count!=6 && count!=12) throw new ArgumentOutOfRangeException(nameof(count));
            var items=new Item[count];
            var r=new Random(seed);
            for (int i=0;i<count;i++)
            {
                float jitter=(r.Next(11)-5)*.001f;
                if (i<2) items[i]=new Item(101+i,Form.Cup,i==0?-.125f:.125f,.14f+jitter);
                else items[i]=new Item(101+i,(Form)(1+(i-2)%3),((i-2)%5-2)*.101f+jitter,
                    .264f+(i-2)/5*.11f);
            }
            return items;
        }
    }

    public static class DropZone
    {
        public const float DesktopRadius=.058f;

        // Project all corners of the rotated box onto the tabletop. A disk is
        // convex, so containing those eight points contains the full footprint.
        public static bool ContainsBox(float radius,float x,float z,
            float ax,float az,float bx,float bz,float cx,float cz)
        {
            float r2=radius*radius;
            if(!(radius>0 && r2<float.PositiveInfinity && ax*ax+az*az+bx*bx+bz*bz+cx*cx+cz*cz>0))
                return false;
            for(int i=-1;i<=1;i+=2)
            for(int j=-1;j<=1;j+=2)
            for(int k=-1;k<=1;k+=2)
            {
                float dx=x+i*ax+j*bx+k*cx, dz=z+i*az+j*bz+k*cz;
                if(!(dx*dx+dz*dz<=r2)) return false;
            }
            return true;
        }
    }

    public sealed class Registry
    {
        readonly HashSet<int> ids=new HashSet<int>();
        readonly HashSet<object> bodies=new HashSet<object>(), parts=new HashSet<object>();
        public void Add(int id, object body, params object[] colliders)
        {
            var set=new HashSet<object>(colliders);
            if (id<=0 || body==null || ids.Contains(id) || bodies.Contains(body) ||
                set.Count==0 || set.Count!=colliders.Length || set.Contains(null) || parts.Overlaps(set))
                throw new ArgumentException("Invalid or duplicate instance, rigidbody or collider");
            ids.Add(id); bodies.Add(body); parts.UnionWith(set);
        }
    }

    public struct Evidence
    {
        public int Id, Mask;
        public float Gap, RelativeStep;
        public bool Fresh, Blocked;
        // Mask is the host's qualified thumb/opposing digit support, never a pose request.
        public bool ValidIdentityAndMask => Id>0 && (Mask&~31)==0;
        public bool Qualified => ValidIdentityAndMask && Fresh && !Blocked && (Mask&1)!=0 && (Mask&30)!=0 &&
            Gap>=-.002f && Gap<=.005f && RelativeStep>=0 && RelativeStep<=.004f;
    }

    // One instance per hand. A stale or missing observation cannot advance dwell.
    public sealed class Arbiter
    {
        readonly Dictionary<int,(int step,int count)> history=new Dictionary<int,(int,int)>();
        readonly HashSet<int> seen=new HashSet<int>();
        readonly HashSet<int> contested=new HashSet<int>();
        readonly List<int> leaders=new List<int>(12);
        public IReadOnlyList<int> Leaders => leaders;
        public bool Ranked { get; private set; }
        public int QualifiedCount { get; private set; }
        public int ReadyCount { get; private set; }
        int lastStep;
        public string Reason { get; private set; }
        // Discard dwell without rolling back the last accepted step.
        public void CancelPending() => history.Clear();

        public void EndGesture()
        {
            CancelPending();
            contested.Clear();
        }

        public int Choose(int step, IReadOnlyList<Evidence> all, int held, int clamped=0, bool closing=true)
        {
            leaders.Clear();
            QualifiedCount=ReadyCount=0;
            Ranked=false;
            if(step<=lastStep)
            {
                CancelPending();
                Reason="stale_step";
                return 0;
            }
            lastStep=step;
            // An instance contributes exactly one host aggregate per hand and step.
            // Validate the whole batch before updating dwell or retaining a grip.
            seen.Clear();
            bool duplicate=false;
            for(int i=0;i<all.Count;i++)
            {
                var sample=all[i];
                if(!sample.ValidIdentityAndMask)
                {
                    CancelPending();
                    Reason="invalid_candidate";
                    return 0;
                }
                if(!seen.Add(sample.Id)) duplicate=true;
            }
            if(duplicate)
            {
                CancelPending();
                Reason="duplicate_candidate";
                return 0;
            }
            if(!closing) EndGesture();
            // Only a free hand can accumulate acquisition evidence. A brush
            // during another hold cannot count towards the next object's dwell.
            if(held!=0)
            {
                history.Clear();
                for(int i=0;i<all.Count;i++)
                    if(held!=clamped && all[i].Id==held && all[i].Qualified)
                    {
                        Reason="supported";
                        return held;
                    }
                Reason="lost_support";
                return 0;
            }
            Ranked=true;
            int top=int.MinValue;
            Reason="no_support";
            if(!closing) return 0;
            for(int i=0;i<all.Count;i++)
            {
                var e=all[i];
                // Block only a qualifying bid on the tool's actual target.
                // The same press may still pick a different, free prop.
                if(e.Qualified && e.Id==clamped) contested.Add(e.Id);
                if(contested.Contains(e.Id))
                {
                    history.Remove(e.Id);
                    if(e.Qualified && QualifiedCount==0) Reason="retry_grip";
                    continue;
                }
                history.TryGetValue(e.Id,out var prior);
                int dwell=e.Qualified ? (prior.step==step-1?prior.count:0)+1 : 0;
                history[e.Id]=(step,dwell);
                if (!e.Qualified) continue;
                QualifiedCount++;
                if (dwell<3) { Reason="dwell"; continue; }
                ReadyCount++;
                int fingers=0;
                for(int m=e.Mask&31;m!=0;m&=m-1) fingers++;
                int score=100*fingers+Math.Min(10,dwell) -
                    (int)Math.Round(2000*(Math.Abs(e.Gap)+e.RelativeStep));
                if(score<top) continue;
                if(score>top) { leaders.Clear(); top=score; }
                leaders.Add(e.Id);
            }
            if(leaders.Count>1)
            {
                // Canonical order for display and comparison only. A tie has no winner.
                leaders.Sort();
                Reason="ambiguous";
                return 0;
            }
            if(leaders.Count==0) return 0;
            Reason="supported";
            return leaders[0];
        }
    }

    // Per hand, per trial. A new press must be logged even when the open
    // hand had exactly the same support mask. No reference enters Choose().
    public sealed class GraspAttempt
    {
        string lastReason;
        int reference, qualified, ready;
        readonly List<int> leaders=new List<int>(12);
        public string Reason { get; private set; }

        public void End() => lastReason=null;

        public void Observe(Trace trace,int step,int side,bool closing,int requested,Arbiter gate)
        {
            Reason=gate?.Reason??"tracking";
            if(!closing || Reason=="supported") { End(); return; }
            bool ranked=gate!=null && gate.Ranked;
            int count=ranked?gate.QualifiedCount:-1, mature=ranked?gate.ReadyCount:-1;
            int n=ranked?gate.Leaders.Count:0;
            bool changed=Reason!=lastReason || requested!=reference || qualified!=count ||
                ready!=mature || leaders.Count!=n;
            for(int i=0;!changed && i<n;i++) changed=leaders[i]!=gate.Leaders[i];
            if(!changed) return;
            leaders.Clear();
            for(int i=0;i<n;i++) leaders.Add(gate.Leaders[i]);
            trace.Event(step,"O","rejected",side,0,0,false,Trace.Fields("reason",Reason,
                "selection_v",1,"reference_id",requested,"qualified",ranked?(int?)count:null,
                "ready",ranked?(int?)mature:null)+",\"leaders\":"+(ranked?"["+string.Join(",",leaders)+"]":"null"));
            lastReason=Reason;
            reference=requested;
            qualified=count;
            ready=mature;
        }
    }

    // Collect the full step before changing input. Losing a target held by the
    // jaws (owner 3) never means the operator has let go of the handle.
    public struct GripTransitions
    {
        int ended, held;
        static int Bit(int hand) => hand==1 ? 1 : hand==2 ? 2 : 0;

        public void Add(int before,int after,int unverifiedHand=0)
        {
            if(before!=after) ended|=Bit(before);
            ended|=Bit(unverifiedHand);
            held|=Bit(after);
        }

        public bool ShouldWithdraw(int hand,bool fresh) =>
            !fresh || (ended & ~held & Bit(hand))!=0;
    }

    // Only explicit physical drops are faults. Manual opening also invalidates
    // finger contacts, so a coordinator cancellation alone is not a drop.
    public enum HandDrop { None, Slip, InvalidPhysics, RecordGap }

    public static class ExecutorWindow
    {
        // Losing already-consumed records is normal for the bounded history.
        public static bool Missing(ulong cursor,ulong first,ulong latest) =>
            latest<cursor || first>latest || (first>cursor && first-cursor>1);
    }

    public struct Observation
    {
        public float X, Z;
        public int? FixedStep;
        public bool PriorLost, SettlementBlocked;
        public HandDrop PhysicalDrop;
        public int ToolSide;
        public int Owner; // 0 free, 1 left, 2 right, 3 tool. Derived from verified binding only.
        public bool Bound, Fresh, Touch, Moving, Raised, Transported, Inside, Supported, Still, IntendedRelease;
        public float? Depth;
    }

    public sealed class Transfer
    {
        public int Owner, Stable, Drops, PenetratingSteps, LongestPenetration;
        public bool Lifted, Carried, Scored, Dropped;
        // Credit belongs to the trial. Physical rest belongs to the current release.
        public bool Settled { get; private set; }
        public bool AwaitingRest => awaitRest;
        public int LastObservedStep => lastStep;
        public int? ReleaseStep { get; private set; }
        public int? StableFrom { get; private set; }
        public bool UnownedLift { get; private set; }
        public string LossReason { get; private set; }
        public Observation? Departure { get; private set; }
        public bool DepartureGap { get; private set; }
        public int? LastHoldStep { get; private set; }
        public int DepartureMissingSteps { get; private set; }
        public int? OpeningSince { get; private set; }
        public int? DepartureRequest { get; private set; }
        public int? CancelledOpening { get; private set; }
        // A resumed binding is evidence only at the two observed endpoints.
        public int? HoldGapAfter { get; private set; }
        public int? InterruptedOpening { get; private set; }
        public int RetainedMissingSteps { get; private set; }
        bool raised;
        public float? Peak;
        public int? MeasuredPenetrationSteps => Peak.HasValue?LongestPenetration:(int?)null;
        // Retain the previous physical side through a release and the entire
        // settle interval. Later touches do not identify the releasing hand.
        public int PreviousSide { get; private set; }
        public int LastSide { get; private set; }
        public bool ContinuedToolHold { get; private set; }
        // Only this step's former owner may receive a loss cue. Dropped is the
        // persistent display state of a free object, not an input for new grips.
        int lostOwner, lastStep;
        public bool DroppedBy(int side,bool jaw) =>
            lostOwner!=0 && PreviousSide==side && (lostOwner==3)==jaw;
        bool touched, pushed, awaitRest, trackingLift;
        float liftX,liftZ;
        const float CarryDistance=.035f;
        public void Step(Observation s, int settle, Action<string> emit)
        {
            // Legacy callers submit one frame per call. The desktop host supplies
            // the actual completed step, including any missed observations.
            // Rejected samples must not replay one-step edges from the last frame.
            UnownedLift=false;
            ContinuedToolHold=false;
            lostOwner=0;
            LossReason=null;
            Departure=null;
            DepartureRequest=LastHoldStep=null;
            CancelledOpening=HoldGapAfter=InterruptedOpening=null;
            DepartureGap=false;
            int tick=s.FixedStep??(lastStep+1);
            if(tick<=lastStep) return;
            int previousStep=lastStep;
            bool gap=lastStep!=0 && tick!=lastStep+1;
            lastStep=tick;
            if(gap)
            {
                PenetratingSteps=Stable=0;
                StableFrom=ReleaseStep=null;
                Settled=awaitRest=Carried=trackingLift=false;
                touched=pushed=false;
                if(Owner!=0) s.PriorLost=true;
            }
            // An unbounded coordinate would otherwise count as arbitrary travel.
            if(!float.IsFinite(s.X) || !float.IsFinite(s.Z))
            {
                s.Fresh=false;
                s.Inside=s.Raised=false;
            }
            bool measured=s.Depth>=0 && s.Depth<float.PositiveInfinity;
            if (measured && (!Peak.HasValue || s.Depth>Peak)) Peak=s.Depth;
            PenetratingSteps=measured && s.Depth>0 ? PenetratingSteps+1 : 0;
            LongestPenetration=Math.Max(LongestPenetration,PenetratingSteps);
            int next=s.Bound && s.Fresh && s.Owner>=1 && s.Owner<=3 ? s.Owner : 0;
            if(gap && Owner!=0 && next==Owner)
            {
                HoldGapAfter=previousStep;
                InterruptedOpening=OpeningSince;
                RetainedMissingSteps+=tick-previousStep-1;
            }
            UnownedLift=Owner==0 && !s.Bound && s.Raised && !raised;
            raised=s.Raised;
            if(Settled && (!s.Fresh || s.Bound || !s.Inside || !s.Supported || !s.Still))
            {
                Settled=false;
                StableFrom=null;
                Stable=0;
            }
            ContinuedToolHold=!gap && !s.PriorLost && Owner==3 && next==3 && LastSide==s.ToolSide;
            PreviousSide=LastSide;
            if(next!=0) LastSide=next==3?s.ToolSide:next;
            if (s.Touch && !touched) emit("touch");
            touched=s.Touch;
            if (Owner==0 && next==0 && touched && s.Moving && !pushed) emit("push");
            pushed=touched && s.Moving;
            // A delayed solver acknowledgement keeps the old owner, but motion
            // after the operator opened must never create lift/carry evidence.
            if(Owner>=1 && Owner<=2 && s.IntendedRelease)
            {
                if(!OpeningSince.HasValue || gap) OpeningSince=tick;
                if(next==Owner)
                {
                    trackingLift=false;
                    if(!s.Raised && !s.Inside) Carried=false;
                    return;
                }
                DepartureRequest=OpeningSince;
            }
            // Only a fresh observation of the original binding can confirm
            // cancellation. A loss or a new owner is a departure instead.
            if(OpeningSince.HasValue && !gap && !s.PriorLost && next==Owner && !s.IntendedRelease)
                CancelledOpening=OpeningSince;
            OpeningSince=null;
            if (Owner!=0 && Owner!=next)
            {
                Departure=s;
                DepartureGap=gap;
                LastHoldStep=previousStep;
                DepartureMissingSteps+=tick-previousStep-1;
                bool physical=s.PhysicalDrop!=HandDrop.None;
                bool handoff=Owner<=2 && next>=1 && next<=2 && !s.PriorLost && !physical;
                // Input alone cannot certify a clean release when a coordinator
                // or executor still claims the body without a verified holder.
                bool orphan=s.Bound && next==0;
                bool lost=s.PriorLost || !s.Fresh || physical || orphan ||
                    (!handoff && (!s.IntendedRelease || next!=0));
                // Only a continuous airborne hand-to-hand transfer can carry
                // earlier motion evidence across the ownership boundary.
                if(next!=0 && (!handoff || !s.Raised || !trackingLift)) Lifted=Carried=trackingLift=false;
                if(Owner==3 && (lost || !s.Inside || s.SettlementBlocked)) Carried=false;
                Dropped=lost && next==0;
                if (lost)
                {
                    lostOwner=Owner;
                    Drops++;
                    LossReason=gap?"sample_gap":s.PriorLost?"prior_contact_invalid":
                        !s.Fresh?"tracking":s.PhysicalDrop==HandDrop.InvalidPhysics?"invalid_physics":
                        s.PhysicalDrop==HandDrop.RecordGap?"executor_gap":
                        s.PhysicalDrop==HandDrop.Slip?"physical_slip":orphan?"unverified_binding":"unexpected_release";
                }
                emit(!lost?"release":LossReason=="physical_slip" || LossReason=="unexpected_release"?"slip":"lost");
                awaitRest=!lost && Carried && next==0;
                ReleaseStep=awaitRest?tick:(int?)null;
                StableFrom=null;
                Stable=0;
            }
            if (next!=0)
            {
                if (Owner==0)
                {
                    Lifted=Carried=Dropped=awaitRest=false;
                    StableFrom=ReleaseStep=null;
                    Stable=0;
                }
                if (next!=Owner)
                {
                    emit("grab");
                    if (Owner!=0 && Lifted && s.Raised) emit("lift");
                }
                if (!Lifted && s.Raised) { Lifted=true; emit("lift"); }
                if (next==3) Carried=Lifted && s.Transported;
            }
            // Measure only the uninterrupted airborne portion of a hand carry.
            // Pushing a cup to the goal before lifting it earns no transport.
            if(next>=1 && next<=2 && !s.Raised && !s.Inside) Carried=false;
            if(next==0 || next==3 || !s.Raised) trackingLift=false;
            else if(!trackingLift)
            {
                liftX=s.X; liftZ=s.Z;
                trackingLift=true;
            }
            else
            {
                float dx=s.X-liftX, dz=s.Z-liftZ;
                if(dx*dx+dz*dz>CarryDistance*CarryDistance) Carried=true;
            }
            Owner=next;
            if (!awaitRest) return;
            if (!s.Fresh || s.Bound || !s.Inside || s.SettlementBlocked)
            {
                awaitRest=false;
                StableFrom=ReleaseStep=null;
                Stable=0;
                return;
            }
            Stable=s.Supported && s.Still ? Stable+1 : 0;
            if(Stable==0) StableFrom=null;
            else if(Stable==1) StableFrom=tick;
            if(Stable<settle) return;
            Settled=true;
            awaitRest=false;
            if(!Scored) { Scored=true; emit("placed"); }
        }
    }
}
