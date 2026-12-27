using System;
using UnityEngine;
using Neuralife.VirtualHand.TrackedTasks;
using V = System.Numerics.Vector3;

namespace Neuralife.VirtualHand
{
    // A final, optional display pass after the normal skin and desk constraints.
    // Measurements refer to a spherical palm proxy, not the rendered skin surface.
    internal sealed class CrossPalmDisplay
    {
        [Serializable]
        internal sealed class Report
        {
            public string schema="cross-palm/1", status;
            public bool enabled;
            public int blockedMask;
            public Vector3 wristShift, oppositePalm;
            public float oppositeRadius;
            public float[] radii=new float[5], degrees=new float[5];
            public Vector3[] axes=new Vector3[5], before=new Vector3[26];
            public float depthBeforeMm, depthAfterMm, displacementMm;
        }

        internal readonly Report Result=new Report();
        readonly CrossPalmArc.Turn[] turns=new CrossPalmArc.Turn[5];
        long previous=-1, otherPrevious=-1;
        double at=-1;
        Matrix4x4 previousOrigin;
        TrackedDesk previousDesk;
        int previousAttempt;

        internal void Invalidate(bool enabled, string reason)
        {
            at=-1;
            Result.status=reason;
            Result.enabled=enabled;
            Result.blockedMask=0;
            Result.depthBeforeMm=Result.depthAfterMm=Result.displacementMm=-1;
            Result.wristShift=Result.oppositePalm=default;
            Result.oppositeRadius=0;
            Array.Clear(Result.before,0,26);
            Array.Clear(Result.degrees,0,5);
            Array.Clear(Result.axes,0,5);
            Array.Clear(Result.radii,0,5);
            Array.Clear(turns,0,5);
        }

        static V Num(Vector3 v)=>new V(v.x,v.y,v.z);
        static Vector3 Unity(V v)=>new Vector3(v.X,v.Y,v.Z);

        // Reject an otherwise useful turn if it makes any sampled desk or
        // vessel clearance worse inside the surface. Never move a collider.
        static bool Clear(TrackedDesk desk,Transform space,Pose[] pose,int root,Vector3 shift,
                          Quaternion q,float radius)
        {
            if(desk==null) return true;
            Vector3 centre=pose[root].position+shift;
            for(int j=root;j<root+3;j++)
            for(int k=1;k<=4;k++)
            {
                var v=Vector3.Lerp(pose[j].position,pose[j+1].position,k*.25f)+shift-centre;
                var a=space.TransformPoint(centre+v);
                var b=space.TransformPoint(centre+q*v);
                float pad=HandDisplayContacts.SegmentRadius(radius,root+2-j);
                if(desk.TablePush(b,pad)>desk.TablePush(a,pad)+.000001f) return false;
                foreach(var contact in desk.Objects)
                    if(contact.Gap(b,pad,out _)<Mathf.Min(0,contact.Gap(a,pad,out _))-.000001f)
                        return false;
            }
            return true;
        }

        internal bool Apply(Pose[] copy,Vector3 shift,float width,Vector3 palm,float palmWidth,
                            BareHandJointFrame hand,BareHandJointFrame other,bool enabled,
                            Transform space,TrackedDesk desk)
        {
            var origin=space.localToWorldMatrix;
            double dt=hand.UpdatedAt-at;
            int attempt=desk?.Attempt ?? -1;
            bool same=at>=0 && previousDesk==desk && previousAttempt==attempt && previousOrigin==origin;
            bool repeated=same && dt==0 && hand.Sequence==previous && other.Sequence==otherPrevious;
            if(!repeated && (!same || !CrossPalmArc.Continuous(hand.Sequence,previous,dt) ||
                                     !CrossPalmArc.Continuous(other.Sequence,otherPrevious,dt)))
                Array.Clear(turns,0,turns.Length);
            previousDesk=desk;
            previousAttempt=attempt;
            previousOrigin=origin;
            previous=hand.Sequence;
            otherPrevious=other.Sequence;
            at=hand.UpdatedAt;
            var r=Result;
            r.enabled=enabled;
            r.status="paired";
            r.blockedMask=0;
            r.wristShift=shift;
            r.oppositePalm=palm;
            r.oppositeRadius=.020f*Mathf.Clamp(palmWidth/.062f,.65f,1.4f);
            r.depthBeforeMm=r.depthAfterMm=r.displacementMm=0;
            for(int j=0;j<26;j++) r.before[j]=copy[j].position+shift;
            bool changed=false;
            for(int f=0;f<5;f++)
            {
                int j=2+5*f;
                var pad=r.radii[f]=HandDisplayContacts.PadRadius(f,width);
                float radius=pad+r.oppositeRadius;
                var a=Num(r.before[j]); var b=Num(r.before[j+1]);
                var c=Num(r.before[j+2]); var d=Num(r.before[j+3]);
                float before;
                CrossPalmArc.Turn turn=default;
                if(enabled)
                    turn=CrossPalmArc.Solve(a,b,c,d,Num(palm),radius,turns[f],dt,out before);
                else before=Mathf.Max(0,-CrossPalmArc.Gap(a,b,c,d,Num(palm),radius,out _));
                r.depthBeforeMm=Mathf.Max(r.depthBeforeMm,before*1000);
                if(turn.Degrees!=0)
                {
                    var q=Quaternion.AngleAxis(turn.Degrees,Unity(turn.Axis));
                    if(Clear(desk,space,copy,j,shift,q,pad))
                    {
                        for(int k=j;k<=j+3;k++)
                        {
                            var v=copy[k].position-copy[j].position;
                            copy[k].position=copy[j].position+q*v;
                            copy[k].rotation=q*copy[k].rotation;
                            r.displacementMm=Mathf.Max(r.displacementMm,(q*v-v).magnitude*1000);
                        }
                        changed=true;
                    }
                    else { turn=default; r.blockedMask|=1<<f; }
                }
                turns[f]=turn;
                r.axes[f]=Unity(turn.Axis);
                r.degrees[f]=turn.Degrees;
                float after=CrossPalmArc.Gap(a,Num(copy[j+1].position+shift),
                    Num(copy[j+2].position+shift),Num(copy[j+3].position+shift),Num(palm),radius,out _);
                r.depthAfterMm=Mathf.Max(r.depthAfterMm,-after*1000);
            }
            return changed;
        }
    }
}
