using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // One-shot IK using the current object centre in hand coordinates. Feed the bounded result through Bench's ordinary
    // rate / delay / collision path. The solver never writes feedback or predicts success.
    public static class GraspPose
    {
        public static float[] Tripod(Mechanism m,Setup s,Vector3? center=null)=>Opposition(m,s,true,center);
        public static float[] Pinch(Mechanism m,Setup s,Vector3? center=null)=>Opposition(m,s,false,center);
        static float[] Opposition(Mechanism m,Setup s,bool includeMiddle,Vector3? observed)
        {
            var fk=new FK(m);
            var q=Inputs.Pinch(.89f);
            q[4]=1.083f;q[5]=.078f;q[9]=.107f;
            if(includeMiddle){q[2]=1.116f;q[3]=-.243f;q[8]=.11f;}
            q[10]=1.072f;q[11]=.197f;q[12]=.152f;
            var center=observed??ContactGeometry.Center(s);
            var z=ContactGeometry.Axis(s);
            var x=Vector3.Cross(Vector3.up,z).normalized;
            var y=Vector3.Cross(z,x);
            var anchor=new Vector3[]{center-y*.005f,center+y*.002f,center-y*.0187f};
            float Cost(int finger)
            {
                fk.Set(q);
                float gap=ContactGeometry.Distance(fk.pad[finger],s,center,FK.Radius,out var hit,out var normal);
                Vector3 face=(finger==0?-1:1)*z;
                Vector3 point=anchor[finger]+face*(s.thickness*.5f);
                // Slight virtual overtravel in the target only; swept contact stops the feedback.
                float cost=Pow(1000*(gap+.0014f),2)+.06f*(point-hit).sqrMagnitude*1e6f;
                cost+=12*Pow(1-Vector3.Dot(face,normal),2);
                cost+=8*Pow(1+Vector3.Dot(fk.normal[finger],normal),2);
                if(finger==2)
                    cost+=2*Pow(Max(0,.014f-Vector3.Distance(fk.pad[1],fk.pad[2]))*1000f,2);
                return cost;
            }
            for(int i=0;i<(includeMiddle?3:2);i++)Refine(i,m,q,Cost);
            return q;
        }

        public static float[] Wrap(Mechanism m,Setup s,Vector3? observed=null)
        {
            var fk=new FK(m);
            float[] q=new float[13];
            var c=observed??ContactGeometry.Center(s);
            float size=InverseLerp(.030f,.046f,2*ContactGeometry.Radius(s));
            for(int j=0;j<13;j++)
                q[j]=j==3||j==5?0:m.hi[j]*Lerp(.82f,.66f,size);
            q[10]=1.4f;q[11]=.47f;q[12]=.63f;
            float Cost(int finger)
            {
                fk.Set(q);
                float clearance=Bench.Clearance(fk,finger,s,c);
                float cost=Pow(1000*(clearance+.0014f),2);
                if(finger>0)
                {
                    // Prefer distal contact on the side opposite the palm without driving
                    // the proximal or middle links through the cylinder.
                    float gap=ContactGeometry.Distance(fk.pad[finger],s,c,FK.Radius,out _,out var n);
                    cost+=.8f*Pow(1000*(gap+.0014f),2);
                    cost+=8*Pow(1+Vector3.Dot(fk.normal[finger],n),2)+4*Pow(1-n.x,2);
                    if(finger<3)cost+=8*Pow(q[finger==1?5:3],2);
                }
                return cost;
            }
            for(int i=0;i<5;i++)Refine(i,m,q,Cost);
            return q;
        }

        static void Refine(int finger,Mechanism m,float[] q,Func<int,float> cost)
        {
            float best=cost(finger);
            float step=.12f;
            for(int round=0;round<11;round++,step*=.59f)
            foreach(int j in Bench.Drives[finger])
            {
                float x=q[j],selected=x;
                for(int sign=-1;sign<=1;sign+=2)
                {
                    q[j]=Clamp(x+sign*step,m.lo[j],m.hi[j]);
                    float value=cost(finger);
                    if(float.IsFinite(value)&&value<best){best=value;selected=q[j];}
                }
                q[j]=selected;
            }
        }
    }
}
