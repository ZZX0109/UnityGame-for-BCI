using UnityEngine;
using System.IO;
using System;

namespace Neuralife.Integration
{
    // Metres, in the local up/forward plane.  P Q B C D E F G H I.
    public sealed class H39Chain
    {
        public readonly int[] Ids=new int[7];
        public readonly Vector2[] Rest=new Vector2[10],Solved=new Vector2[10];
        public readonly float Yaw,Lateral;
        public readonly static int[] First={8,0,4,1,2,5,7},Last={9,2,6,3,3,6,9};
        public float Stroke,Angle,Residual,LengthError,HoleError,Gap,AnatomyError;
        public bool Valid;
        public string Fault;
        readonly Vector2[] work=new Vector2[10];
        internal H39Chain(BinaryReader reader)
        {
            for(int i=0;i<7;i++)Ids[i]=reader.ReadInt32();
            Yaw=reader.ReadSingle();Lateral=reader.ReadSingle()*.001f;
            for(int i=0;i<10;i++)Rest[i]=Solved[i]=new Vector2(reader.ReadSingle(),reader.ReadSingle())*.001f;
        }
        static Vector2 Turn(Vector2 p,float angle)
        {
            float a=angle*Mathf.Deg2Rad,s=Mathf.Sin(a),c=Mathf.Cos(a);
            return new Vector2(c*p.x+s*p.y,-s*p.x+c*p.y);
        }
        float Rotation(int a,int b)=>-Vector2.SignedAngle(Rest[b]-Rest[a],work[b]-work[a]);
        Vector2 Map(int a,int b,int t)=>work[a]+Turn(Rest[t]-Rest[a],Rotation(a,b));
        bool Close(int a,int b,int t)
        {
            Vector2 delta=work[b]-work[a],start=Rest[b]-Rest[a],refDir=Rest[t]-Rest[a];
            float d=delta.magnitude,r=refDir.magnitude,s=(Rest[t]-Rest[b]).magnitude;
            if(d<1e-6f||d>r+s+1e-7f||d<Mathf.Abs(r-s)-1e-7f)return false;
            float x=(r*r-s*s+d*d)/(2*d),h=Mathf.Sqrt(Mathf.Max(0,r*r-x*x));
            Vector2 u=delta/d,v=new Vector2(-u.y,u.x);
            float sign=Mathf.Sign(Vector2.Dot(refDir,new Vector2(-start.y,start.x)));
            if(h<.00015f&&Valid)sign=Mathf.Sign(Vector2.Dot(Solved[t]-Solved[a],v));
            work[t]=work[a]+x*u+sign*h*v;
            return true;
        }
        bool Reject(string why){Fault=why;Valid=false;return false;}
        public bool Solve(float input)
        {
            // Never modify a recorded pose or stretch a part to close a loop.
            if(!(input>=0&&input<=76))return Reject("input");
            work[0]=Rest[0];work[1]=Rest[1];
            work[2]=work[0]+Turn(Rest[2]-Rest[0],input);
            if(!Close(2,1,3))return Reject("BC");
            work[4]=Map(1,3,4);work[5]=Map(2,3,5);
            if(!Close(4,5,6))return Reject("EF");
            work[7]=Map(4,6,7);work[8]=Map(5,6,8);
            if(!Close(7,8,9))return Reject("HI");
            LengthError=HoleError=0;
            for(int i=0;i<7;i++)
            {
                int a=First[i],b=Last[i];
                LengthError=Mathf.Max(LengthError,1000*Mathf.Abs((work[a]-work[b]).magnitude-(Rest[a]-Rest[b]).magnitude));
                HoleError=Mathf.Max(HoleError,1000*(Map(a,b,b)-work[b]).magnitude);
            }
            if(!(LengthError<.1f&&HoleError<.5f))return Reject("closure");
            Angle=input;Array.Copy(work,Solved,10);Fault="";Valid=true;return true;
        }
        public float TurnDegrees(int i)=>Rotation(First[i],Last[i]);
        public static Vector3 Point(Vector2 p)=>new Vector3(0,p.x,p.y);
    }
}
