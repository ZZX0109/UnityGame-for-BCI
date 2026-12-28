using System;
using System.Collections.Generic;

namespace Neuralife.R4Interaction
{
    public readonly struct ToolSpec
    {
        public readonly float Min, Max, Speed, Pad, PadHeight, Thickness, Reach, OffsetY, Span;
        public ToolSpec(bool fine)
        {
            Span=fine?.014f:.030f;
            Min=Span-.00035f;
            Max=fine?.029f:.063f;
            Speed=fine?.020f:.041f;
            Pad=fine?.019f:.033f;
            PadHeight=fine?.012f:.024f;
            Thickness=fine?.003f:.006f;
            OffsetY=fine?-.013f:-.006f;
            Reach=fine?.116f:.14f;
        }
        public float Travel(float gap,float demand,float dt)
        {
            float delta=Max-(Max-Min)*Math.Max(0,Math.Min(demand,1))-gap;
            return gap+Math.Min(dt*Speed,Math.Max(-dt*Speed,delta));
        }
    }

    // Use the actual physical joint. A palm rebase may advance the logical
    // binding generation while keeping the same hand and the same joint.
    public readonly struct HandleGrip
    {
        public readonly int Side, Joint;
        public HandleGrip(int side,int joint) { Side=side; Joint=joint; }
        public bool Valid => (Side==1 || Side==2) && Joint!=0;
        public bool Matches(HandleGrip other) => Side==other.Side && Joint==other.Joint;
    }

    // A mouse gesture belongs to the physical grip that accepted its press.
    // Changing the viewed hand ends editing without opening a held target.
    public sealed class JawControl
    {
        int lastStep, editing;
        bool opened;
        internal bool Reclosed { get; private set; }
        HandleGrip active;
        public float Demand { get; private set; }
        // Keep the slider's actual reading separate from the limited pad drive.
        // A near-closed drag must not spread the pads while the latch is closed.
        public const float CloseAbove=.96f, ReleaseAt=.90f;
        public bool Pinching { get; private set; }
        public float Drive => Pinching?1f:Demand;

        public void Reset()
        {
            lastStep=0;
            Cancel();
        }

        public void Cancel()
        {
            active=default;
            editing=0;
            Demand=0;
            Pinching=opened=Reclosed=false;
        }

        public bool Observe(int step,HandleGrip grip,bool fresh,bool opening)
        {
            bool continuous=step>0 && step==lastStep+1;
            if(step>lastStep) lastStep=step;
            if(!continuous || !fresh || opening || !grip.Valid)
            {
                Cancel();
                return false;
            }
            if(!active.Matches(grip)) Cancel();
            active=grip;
            Reclosed=opened && Pinching;
            opened=false;
            return true;
        }

        public bool CanEdit(int side) => active.Valid && active.Side==side;
        public void BeginGesture(int side) => editing=CanEdit(side)?side:0;
        public void EndGesture() => editing=0;

        public bool TrySet(int side,float value)
        {
            if(editing!=side || !CanEdit(side) || !(value>=0 && value<=1))
            {
                EndGesture();
                return false;
            }
            Demand=value;
            if(Pinching && value<=ReleaseAt) opened=true;
            Pinching=value>(Pinching?ReleaseAt:CloseAbove);
            return true;
        }
    }

    public enum PlateZone { Unknown, Outside, Lip, Inside }

    public static class PlateGeometry
    {
        // The 32 rim boxes reach 75.35 mm at their corners. Use a conservative
        // outer envelope to start a crossing and the inscribed disk to end it.
        public const float Inner=.071f, Outer=.076f, Wall=.004f, Height=.024f;

        public static PlateZone Sphere(float x,float z,float radius)
        {
            float d2=x*x+z*z;
            if(!(d2<float.PositiveInfinity && radius>0 && radius<Inner)) return PlateZone.Unknown;
            if(d2<=(Inner-radius)*(Inner-radius)) return PlateZone.Inside;
            return d2>(Outer+radius)*(Outer+radius)?PlateZone.Outside:PlateZone.Lip;
        }

        // The three local half-axes projected onto the horizontal plane.
        // All eight corners must fit. A separating plane along the radial
        // direction proves the entire box is outside, even when tilted.
        public static PlateZone Box(float x,float z,float ax,float az,float bx,float bz,float cx,float cz)
        {
            float d2=x*x+z*z;
            float support=Math.Abs(x*ax+z*az)+Math.Abs(x*bx+z*bz)+Math.Abs(x*cx+z*cz);
            float size=ax*ax+az*az+bx*bx+bz*bz+cx*cx+cz*cz;
            if(!(d2<float.PositiveInfinity && size>0 && size<float.PositiveInfinity && support<float.PositiveInfinity))
                return PlateZone.Unknown;
            if(d2-support>Outer*Math.Sqrt(d2)) return PlateZone.Outside;
            return DropZone.ContainsBox(Inner,x,z,ax,az,bx,bz,cx,cz)?PlateZone.Inside:PlateZone.Lip;
        }
    }

    // One route per target. Commit the crossing only on a later release by
    // the same physical grip. A gap in sampling invalidates pending settlement.
    public sealed class PlateRoute
    {
        int lastStep;
        HandleGrip holder;
        public int? OutsideStep { get; private set; }
        public int? InsideStep { get; private set; }
        public bool Eligible => InsideStep.HasValue && !CanSettle;
        public bool CanSettle { get; private set; }

        void Clear()
        {
            holder=default;
            OutsideStep=InsideStep=null;
            CanSettle=false;
        }

        public void Observe(int step,PlateZone zone,bool raised,bool clamped,bool free,bool released,HandleGrip grip)
        {
            bool continuous=step==lastStep+1 && grip.Matches(holder);
            if(step<=lastStep) { Clear(); return; }
            lastStep=step;
            if(!continuous) Clear();
            if(!grip.Valid || zone==PlateZone.Unknown || clamped && (free || released))
            {
                Clear();
                return;
            }
            if(!clamped)
            {
                if(free && zone==PlateZone.Inside && (released?Eligible:CanSettle)) CanSettle=true;
                else Clear();
                return;
            }
            if(CanSettle || Eligible && zone!=PlateZone.Inside) Clear();
            if(Eligible) return; // Lowering is allowed only after full entry.
            if(!raised) { Clear(); return; }
            if(zone==PlateZone.Outside)
            {
                holder=grip;
                OutsideStep=step;
            }
            else if(zone==PlateZone.Inside && OutsideStep.HasValue) InsideStep=step;
        }
    }

    // PhysX may report separated pairs inside the contact offset. Those are
    // proximity samples, not evidence that a working face touched the object.
    public struct TipContact
    {
        public int Id { get; private set; }
        public float X,Y,Z,Dot,Depth;
        float pointDepth;
        public bool WorkingFace => Id>0 && Facing(Dot);
        public static bool Facing(float dot) => dot>=.75f && dot<=1.000001f;

        public void Include(int id,float separation,float facing,float x,float y,float z)
        {
            if(Id<0 || id<=0 || !(separation<=0 && separation>float.NegativeInfinity &&
                Math.Abs(facing)<=1.000001f && Math.Abs(x)<float.PositiveInfinity &&
                Math.Abs(y)<float.PositiveInfinity && Math.Abs(z)<float.PositiveInfinity)) return;
            if(Id!=0 && Id!=id) { this=default; Id=-1; return; }
            // Retain worst penetration even if another point has a better normal.
            // Resolve equal faces independently of contact callback order.
            float depth=-separation;
            bool earlier=x<X || x==X && (y<Y || y==Y && z<Z);
            if(Id==0 || facing>Dot || facing==Dot && (depth>pointDepth || depth==pointDepth && earlier))
            {
                Id=id; Dot=facing; X=x; Y=y; Z=z; pointDepth=depth;
            }
            Depth=Math.Max(Depth,depth);
        }
    }

    // One completed collision batch is available to the following fixed step.
    // Keep the last timestamp after consumption so a late callback cannot refill it.
    public struct TipBatchClock
    {
        double timestamp;
        bool seen, pending;
        public bool Note(double time,out bool first)
        {
            first=false;
            if(!(time>=0 && time<double.PositiveInfinity) || seen && time<timestamp) return false;
            if(seen && time==timestamp) return pending;
            first=seen=pending=true;
            timestamp=time;
            return true;
        }

        public bool Current(double now,double interval) =>
            pending && interval>0 && Math.Abs(now-timestamp-interval)<interval*.1;

        public bool Consume(double now,double interval)
        {
            bool current=Current(now,interval);
            pending=false;
            return current;
        }
    }

    public struct Pair
    {
        public int Left,Right;
        public float Gap,Distance,LeftDot,RightDot,Slip,Penetration;
        public HandleGrip Grip;
        public bool Fresh,Reserved,Pinching,Broken,HandleOpening,HasTipBatch;

        // Retain each claim independently even if grip loss wins arbitration.
        public bool LeftReserved,RightReserved,TetherReserved;

        internal bool FirstPair;
        public float? SlipFor(int id) =>
            id>0 && id==Left && id==Right && HasTipBatch && Fresh && Grip.Valid && !HandleOpening &&
            TipContact.Facing(LeftDot) && TipContact.Facing(RightDot) && Slip>=0 && Slip<float.PositiveInfinity
                ? Slip : (float?)null;

        // Reserve either contact, including a one-sided approach. A missing
        // patch cannot hide a competing binding on the already tethered body.
        public void CheckReservation(int id,bool bound,int tethered)
        {
            if(!bound || id<=0) return;
            LeftReserved|=id==Left;
            RightReserved|=id==Right;
            TetherReserved|=id==tethered;
            Reserved|=LeftReserved || RightReserved || TetherReserved;
        }
    }

    // Positions are in the handle frame. During approach compare adjacent
    // samples. During a hold keep the position at attachment as the origin.
    public struct JawSlip
    {
        int last,target;
        HandleGrip grip;
        float x,y,z;
        bool wasHeld;

        public void Measure(int step,int held,ref Pair pair,float px,float py,float pz)
        {
            pair.Slip=float.NaN;
            pair.FirstPair=false;
            if(step<=last || !pair.HasTipBatch || !pair.Fresh || !pair.Grip.Valid || pair.HandleOpening ||
               pair.Left<=0 || pair.Left!=pair.Right || !TipContact.Facing(pair.LeftDot) ||
               !TipContact.Facing(pair.RightDot) || !(Math.Abs(px)<float.PositiveInfinity &&
               Math.Abs(py)<float.PositiveInfinity && Math.Abs(pz)<float.PositiveInfinity))
            {
                this=default;
                return;
            }
            bool continuous=step==last+1 && target==pair.Left && grip.Matches(pair.Grip);
            if(held!=0 && (!continuous || held!=pair.Left))
            {
                this=default;
                return;
            }
            if(continuous && (held!=0 || !wasHeld))
            {
                float dx=px-x,dy=py-y,dz=pz-z;
                pair.Slip=(float)Math.Sqrt(dx*dx+dy*dy+dz*dz);
            }
            else pair.FirstPair=true;
            if(held==0) { x=px; y=py; z=pz; }
            wasHeld=held!=0;
            last=step; target=pair.Left; grip=pair.Grip;
        }
    }

    // A passive warning only. Never smooth or delay the hard release checks.
    public struct SlipTrend
    {
        HandleGrip grip;
        int target, last, rising;
        float previous;
        public bool Warning { get; private set; }
        public float? Speed { get; private set; }

        public bool Observe(int step,float dt,int id,HandleGrip hand,float slip)
        {
            if(id<=0 || !hand.Valid || !(dt>0 && dt<=.1f && slip>=0 && slip<=.003f))
            {
                this=default;
                return false;
            }
            bool continuous=target==id && hand.Matches(grip) && step==last+1;
            if(!continuous) this=default;
            else
            {
                Speed=(slip-previous)/dt;
                rising=Speed>=.003f?Math.Min(2,rising+1):0;
            }
            previous=slip; grip=hand; target=id; last=step;
            if(slip<.0007f) Warning=false;
            if(Warning || rising<2 || slip<.0009f || slip+.12f*Speed.Value<.0018f) return false;
            Warning=true;
            return true;
        }
    }

    public sealed class Clamp
    {
        public int Target { get; private set; }
        public int Released { get; private set; }
        public int Dwell { get; private set; }
        public string Reason { get; private set; }="open";
        int candidate;
        HandleGrip holder;
        bool interlocked;
        // Bindings can outlast both contact patches. Remember which bodies
        // were occupied during this closure without claiming they still are.
        readonly HashSet<int> contested=new HashSet<int>();

        // Process input once, before collecting this step's reservations.
        // A rapid open/close ends a pending bid, but a held object did not
        // physically detach between observations. Tick still checks its grip.
        public bool ObserveInput(JawControl input,int step,HandleGrip grip,bool fresh,bool opening)
        {
            bool authorized=input.Observe(step,grip,fresh,opening);
            if(authorized && input.Reclosed && Target==0)
            {
                contested.Clear();
                Clear("open");
            }
            return authorized;
        }

        public void ObserveReservation(ref Pair pair,int id,bool bound)
        {
            pair.CheckReservation(id,bound,Target);
            if(pair.Pinching && Target==0 && bound && id>0) contested.Add(id);
        }

        public bool AwaitingOpen => interlocked;
        public void Reset()
        {
            contested.Clear();
            Released=Target=Dwell=candidate=0;
            holder=default;
            Reason="reset";
            interlocked=true;
        }
        public void Tick(Pair p, ToolSpec s)
        {
            Released=0;
            if(!p.Pinching) contested.Clear();
            bool retry=Target==0 && p.HasTipBatch && (contested.Contains(p.Left) || contested.Contains(p.Right));
            // User input describes the desired gap. Judge the completed physics
            // batch first, even if opening and a failure arrive in the same tick.
            string problem=
                !p.Fresh?"tracking":
                !p.Grip.Valid?"handle_lost":
                candidate!=0 && !p.Grip.Matches(holder)?"grip_changed":
                p.Broken?"joint_lost":
                p.HandleOpening?"handle_opening":
                p.Reserved?"owned":
                retry?"retry_pinch":null;
            if(problem==null && (Target!=0 || p.Pinching))
                problem=ContactFailure(p,s);
            if(problem!=null)
            {
                // An incomplete approach may continue. Once dwell starts, a
                // break or substitution must end the gesture just like a loss.
                if(candidate!=0 || retry || p.Reserved && p.Pinching || !p.Grip.Valid || !p.Fresh || p.HandleOpening)
                    interlocked=true;
                Clear(problem);
                return;
            }
            if(!p.Pinching)
            {
                interlocked=false;
                Released=Target;
                Clear("open");
                return;
            }
            if(interlocked) { Clear("rearm"); return; }
            holder=p.Grip;
            if(p.Left!=candidate) { candidate=p.Left; Dwell=0; }
            if(++Dwell>=3) Target=candidate;
            Reason=Target==0?"dwell":"stable";
        }

        void Clear(string reason)
        {
            Target=Dwell=candidate=0;
            holder=default;
            Reason=reason;
        }

        string ContactFailure(Pair p, ToolSpec s)
        {
            if(!p.HasTipBatch) return "no_batch";
            if(p.Left<=0 || p.Right<=0) return "no_pair";
            if(p.Left!=p.Right || candidate!=0 && p.Left!=candidate) return "different_targets";
            if(!TipContact.Facing(p.LeftDot) || !TipContact.Facing(p.RightDot)) return "wrong_face";
            if(!(p.Gap>=s.Min-.0001f && p.Gap<=s.Span+.0012f &&
                 p.Distance>=p.Gap-.002f && p.Distance<=p.Gap+.002f)) return "spacing";
            if(!(p.Penetration>=0 && p.Penetration<=.002f)) return "penetration";
            // Only the first approach sample may seed dwell without a delta.
            if(!(candidate==0 && p.FirstPair) && !(p.Slip>=0 && p.Slip<=.003f)) return "slip";
            return null;
        }
    }
}
