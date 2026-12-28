using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    // No ownership operations: evaluate only fixed, measured-in-Unity contact candidates.
    public struct PadContact
    {
        public bool valid;
        public int digit,generation;
        public SeatedHandSide side;
        public string target;
        public float gap,priorGap,boundDelta;
        public Vector3 point,normal;
        public bool Usable=>valid && float.IsFinite(gap)&&Math.Abs(normal.sqrMagnitude-1)<.01f&&float.IsFinite(point.sqrMagnitude);
    }

    public sealed class ContactSupport
    {
        public enum Evidence { Hover,Touch,GraspCandidate,Released,Cancelled }
        public Evidence State { get; private set; }
        public int Mask {get;private set;}
        public string Reason {get;private set;}="";
        public bool Stable=>State==Evidence.GraspCandidate;
        public bool Clear=>State==Evidence.Hover||State==Evidence.Released;
        public double StableSeconds {get;private set;}
        int generation,selected;
        double previous=double.NaN,since=double.NaN;
        string target;
        SeatedHandSide side;
        readonly float entry,exit,deep,dot;
        readonly double settle;
        public ContactSupport(float entry=.8f,float exit=1.5f,float deep=-2,float dot=-.4f,double settle=.1)
        {this.entry=entry;this.exit=exit;this.deep=deep;this.dot=dot;this.settle=settle;}
        public void Reset()
        {
            selected=Mask=0;State=Evidence.Hover;Reason="";
            previous=since=double.NaN;StableSeconds=0;target=null;
        }
        public void Cancel(string why)
        {
            Reset();State=Evidence.Cancelled;Reason=why;
        }
        public void Observe(double time,PadContact[] contacts,string id,int binding,SeatedHandSide hand,bool pinch)
        {
            if(target!=null && (target!=id || side!=hand || generation!=binding))
            {Cancel("target");return;}
            if(!double.IsFinite(time)||time<previous||time-previous>.3){Cancel("gap");return;}
            if(time==previous)return;
            target=id;generation=binding;side=hand;previous=time;
            if(contacts==null||string.IsNullOrEmpty(id)||binding<=0){Cancel("tracking");return;}
            int touched=0,seen=0;
            Vector3 thumb=default;
            foreach(var p in contacts)
            {
                if(p.target!=id||p.generation!=binding||p.side!=hand)continue;
                if(!p.Usable || p.digit<0 || p.digit>5 || (seen&(1<<p.digit))!=0){Cancel("invalid");return;}
                if(p.gap<deep){Cancel("deep");return;}
                seen|=1<<p.digit;
                if(p.digit==5)continue; // palm may veto penetration but cannot replace a finger
                int bit=1<<p.digit;
                if(p.gap<=entry || (Mask&bit)!=0 && p.gap<exit)touched|=bit;
                if(p.digit==0)thumb=p.normal;
            }
            if((seen&1)==0||(seen&Mask)!=Mask){Cancel("missing");return;}
            int prior=Mask;Mask=touched;
            int support=0;
            if((Mask&1)!=0)
            {
                foreach(var a in contacts)
                {
                    if(a.side!=hand||a.target!=id||a.generation!=binding||a.digit<1||a.digit>4||
                        (Mask&(1<<a.digit))==0||Vector3.Dot(thumb,a.normal)>dot)continue;
                    if(pinch){if(a.digit==1&&(Mask&28)==0)support=3;continue;}
                    foreach(var b in contacts)
                    {
                        if(b.side!=hand||b.target!=id||b.generation!=binding||b.digit<1||b.digit>4||
                            (Mask&(1<<b.digit))==0||a.digit==b.digit||Vector3.Dot(a.normal,b.normal)>.97f||
                            Vector3.Dot(thumb,b.normal)>.95f)continue;
                        support=1|(1<<a.digit)|(1<<b.digit);break;
                    }
                    if(support!=0)break;
                }
            }
            if(support==0)
            {
                selected=0;since=double.NaN;StableSeconds=0;
                State=Mask!=0?Evidence.Touch:prior!=0?Evidence.Released:Evidence.Hover;
                Reason=Mask==0?"separated":(Mask&1)==0?"thumb":"opposition";return;
            }
            if(selected!=support){since=time;selected=support;}
            StableSeconds=time-since;
            State=StableSeconds+1e-6>=settle?Evidence.GraspCandidate:Evidence.Touch;
            Reason=Stable?"supported":"settling";
        }
    }
}