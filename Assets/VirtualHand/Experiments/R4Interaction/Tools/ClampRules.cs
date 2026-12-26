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

    // Enter from outside over the lip without dropping below its height.
    public sealed class PlateRoute
    {
        bool armed;
        public bool Eligible { get; private set; }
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
        public bool HandHeld,Fresh,Reserved,Pinching,Broken;
    }

    public sealed class Clamp
    {
        public int Target { get; private set; }
        public int Dwell { get; private set; }
        public string Reason { get; private set; }="open";
        int candidate;
        bool interlocked;
        public void Reset()
        {
            Target=Dwell=candidate=0;
            Reason="reset";
            interlocked=true;
        }
        public void Tick(Pair p, ToolSpec s)
        {
            if(!p.Pinching) interlocked=false;
            string problem=
                !p.Fresh?"tracking":
                !p.HandHeld?"handle_lost":
                !p.Pinching?"open":
                interlocked?"rearm":
                p.Broken?"joint_lost":
                p.Reserved?"owned":
                p.Left<=0 || p.Right<=0?"no_pair":
                p.Left!=p.Right || Target!=0 && p.Left!=Target?"different_targets":
                !(p.LeftDot>=.75f && p.RightDot>=.75f)?"wrong_face":
                !(p.Gap>=s.Min-.0001f && p.Gap<=s.Span+.0012f &&
                  p.Distance>=p.Gap-.002f && p.Distance<=p.Gap+.002f)?"spacing":
                !(p.Penetration>=0 && p.Penetration<=.002f)?"penetration":
                !(p.Slip>=0 && p.Slip<=.003f)?"slip":null;
            if(problem!=null)
            {
                if((Target!=0 || !p.HandHeld || !p.Fresh) && p.Pinching) interlocked=true;
                Target=Dwell=candidate=0;
                Reason=problem;
                return;
            }
            if(p.Left!=candidate) { candidate=p.Left; Dwell=0; }
            if(++Dwell>=3) Target=candidate;
            Reason=Target==0?"dwell":"stable";
        }
    }
}
