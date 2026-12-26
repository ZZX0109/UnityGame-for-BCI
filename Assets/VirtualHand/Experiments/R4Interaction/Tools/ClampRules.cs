using System;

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
            Pinching=false;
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
            Pinching=value>(Pinching?ReleaseAt:CloseAbove);
            return true;
        }
    }

    // Enter from outside over the lip without dropping below its height.
    public sealed class PlateRoute
    {
        bool armed;
        public bool Eligible { get; private set; }
        HandleGrip settlingGrip;

        // Evaluate before Advance clears the crossing on release. The original
        // grip must remain live for the whole settling interval.
        public bool MaySettle(bool free,bool inside,bool released,HandleGrip grip)
        {
            if(!free || !inside || !grip.Valid) settlingGrip=default;
            else if(released && Eligible) settlingGrip=grip;
            else if(!grip.Matches(settlingGrip)) settlingGrip=default;
            return settlingGrip.Valid;
        }

        public bool Advance(bool clamped,bool raised,bool outside,bool inside)
        {
            if(!clamped) { armed=Eligible=false; return false; }
            if(!inside) Eligible=false;
            if(!raised) armed=false;
            else if(outside) armed=true;
            if(armed && inside) Eligible=true;
            return Eligible;
        }
    }

    public struct Pair
    {
        public int Left,Right;
        public float Gap,Distance,LeftDot,RightDot,Slip,Penetration;
        public HandleGrip Grip;
        public bool Fresh,Reserved,Pinching,Broken,HandleOpening,HasTipBatch;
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
        public bool AwaitingOpen => interlocked;
        public void Reset()
        {
            Released=Target=Dwell=candidate=0;
            holder=default;
            Reason="reset";
            interlocked=true;
        }
        public void Tick(Pair p, ToolSpec s)
        {
            Released=0;
            // User input describes the desired gap. Judge the completed physics
            // batch first, even if opening and a failure arrive in the same tick.
            string problem=
                !p.Fresh?"tracking":
                !p.Grip.Valid?"handle_lost":
                candidate!=0 && !p.Grip.Matches(holder)?"grip_changed":
                p.Broken?"joint_lost":
                p.HandleOpening?"handle_opening":
                p.Reserved?"owned":null;
            if(problem==null && (Target!=0 || p.Pinching))
                problem=ContactFailure(p,s);
            if(problem!=null)
            {
                if(Target!=0 || !p.Grip.Valid || !p.Fresh || p.HandleOpening || problem=="grip_changed") interlocked=true;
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
            if(p.Left!=p.Right || Target!=0 && p.Left!=Target) return "different_targets";
            if(!(p.LeftDot>=.75f && p.RightDot>=.75f)) return "wrong_face";
            if(!(p.Gap>=s.Min-.0001f && p.Gap<=s.Span+.0012f &&
                 p.Distance>=p.Gap-.002f && p.Distance<=p.Gap+.002f)) return "spacing";
            if(!(p.Penetration>=0 && p.Penetration<=.002f)) return "penetration";
            if(!(p.Slip>=0 && p.Slip<=.003f)) return "slip";
            return null;
        }
    }
}
