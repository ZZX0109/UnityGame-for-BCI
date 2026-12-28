using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // Inverse kinematics supplies manual joint commands only. No body reference or
    // requested body trajectory enters ContactDynamics. Targets are relative to the wrist.
    public sealed class DexterousPose
    {
        public static readonly Vector3 Origin=new Vector3(.102067308f,.021104765f,.164235055f);
        public const float Radius=.01875f;
        static readonly float[] Seed={0,0,.692384f,-.006798f,.695346f,.007924f,0,0,.332303f,.327471f,1.242576f,.168757f,.746481f};
        public static float[] Neutral()=>(float[])Seed.Clone();
        readonly FK fk;
        readonly Vector3[] start=new Vector3[3],columns=new Vector3[3];
        public float Residual{get;private set;}
        // For the box, rotate around the opposing face normal. It follows the
        // measured thumb–two-finger plane, not the lab Z axis.
        public readonly Vector3 BoxAxis;
        public Vector3 TurnAxis(Arena mode)=>mode==Arena.PalmBox?BoxAxis:Vector3.forward;
        public DexterousPose(Mechanism m)
        {
            fk=new FK(m);fk.Set(Seed);
            for(int i=0;i<3;i++)start[i]=fk.pad[i]-Origin;
            var plane=Vector3.Cross(start[1]-start[0],start[2]-start[0]);
            BoxAxis=Vector3.Cross(plane.normalized,start[1]-start[2]).normalized;
            if(Vector3.Dot(start[0],BoxAxis)>0)BoxAxis=-BoxAxis;
        }
        // Damped least squares dq = J' (J J' + lambda² I)^-1 e.
        // Numerical columns include the actual URDF mimic links and offsets.
        public float[] Command(Vector3 offset,Quaternion turn,float open=0)
        {
            if(!Retarget.Finite(offset)||offset.magnitude>.02f||!float.IsFinite(open)||open<-.0004f||open>.015f||
               !(Abs(Quaternion.Dot(turn,turn)-1)<.001f))throw new ArgumentException("Pad target out of range");
            for(int i=0;i<3;i++)goals[i]=Origin+offset+turn*(start[i]+start[i].normalized*open);
            return SolvePads(goals);
        }

        readonly Vector3[] goals=new Vector3[3];
        public float[] SolvePads(Vector3[] targets)
        {
            if(targets?.Length!=3||Array.Exists(targets,v=>!Retarget.Finite(v)))throw new ArgumentException("Pad targets");
            return Fit(Neutral(),targets,0);
        }

        internal float[] Fit(float[] q,Vector3[] targets,int first)
        {
            Residual=0;
            for(int i=first;i<targets.Length;i++)
            {
                var goal=targets[i];
                var axes=Bench.Drives[i];
                for(int iter=0;iter<14;iter++)
                {
                    fk.Set(q);Vector3 p=fk.pad[i],err=goal-p;
                    if(err.sqrMagnitude<1e-12f)break;
                    var a=Vector3.right*1e-6f;var b=Vector3.up*1e-6f;var c=Vector3.forward*1e-6f;
                    for(int k=0;k<axes.Length;k++)
                    {
                        int j=axes[k];float v=q[j];
                        float step=v+.0007f>fk.m.hi[j]?-.0007f:.0007f;
                        q[j]=v+step;fk.Set(q);q[j]=v;
                        var col=(fk.pad[i]-p)/step;columns[k]=col;
                        a+=col.x*col;b+=col.y*col;c+=col.z*col;
                    }
                    var cross=Vector3.Cross(b,c);
                    float det=Vector3.Dot(a,cross);
                    if(det<1e-20f)break;
                    Vector3 inv=(err.x*cross+err.y*Vector3.Cross(c,a)+err.z*Vector3.Cross(a,b))/det;
                    for(int k=0;k<axes.Length;k++)
                    {
                        int j=axes[k];
                        q[j]=Clamp(q[j]+Clamp(Vector3.Dot(columns[k],inv),-.10f,.10f),fk.m.lo[j],fk.m.hi[j]);
                    }
                }
                fk.Set(q);Residual=Max(Residual,(goal-fk.pad[i]).magnitude);
            }
            return q;
        }
    }
}
