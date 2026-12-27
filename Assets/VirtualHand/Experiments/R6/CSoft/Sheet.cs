using System;
using System.Collections.Generic;
using V = System.Numerics.Vector3;

namespace Neuralife.R6
{
    // Metres, Y up. One-way kinematic pins, two XPBD substeps per 60 Hz tick.
    public sealed class Sheet
    {
        public enum Kind { Towel, Page, Rope }
        public readonly Kind Task;
        public readonly V[] Points;
        public bool Held { get; private set; }
        public bool Stopped { get; private set; }
        public float Penetration { get; private set; }
        public const int N=4;
        const float Radius=.003f;
        public int Substeps=2, Iterations=6;
        float H {get{return 1f/(60*Substeps);}}
        readonly V[] rest, old, velocity, correction;
        readonly float[] weights, lambda;
        readonly int[] degree;
        readonly int left,right;
        readonly List<Edge> edges=new List<Edge>();
        struct Edge
        {
            public int A,B;
            public float Length;
            public bool Bend;
        }
        public Sheet(Kind kind)
        {
            Task=kind;
            bool rope=kind==Kind.Rope;
            int width=rope?1:N, count=rope?17:N*N;
            Points=new V[count];old=new V[count];velocity=new V[count];correction=new V[count];
            weights=new float[count];degree=new int[count];
            left=kind==Kind.Page?N*(N-1):0;
            right=kind==Kind.Towel?N*(N-1):count-1;
            for(int i=0;i<count;i++)
            {
                float u=(float)(i/width)/(N-1),v=(float)(i%width)/(N-1);
                Points[i]=rope?new V(-.18f+.36f*i/16,Radius,-.04f):
                    new V(u*(kind==Kind.Towel?.2f:.16f),Radius,v*(kind==Kind.Towel?.14f:.12f));
                for(int j=0;j<i;j++)
                {
                    int a=Math.Abs(i/width-j/width),b=Math.Abs(i%width-j%width);
                    bool bend=Math.Max(a,b)==2 && a+b==2;
                    if(Math.Max(a,b)>1 && !bend)continue;
                    edges.Add(new Edge {A=j,B=i,Bend=bend,Length=V.Distance(Points[i],Points[j])});
                    degree[i]++;degree[j]++;
                }
            }
            rest=(V[])Points.Clone();
            lambda=new float[edges.Count];
        }
        public void Stop()
        {
            Held=false;Stopped=true;
            Array.Clear(lambda,0,lambda.Length);
            Array.Clear(velocity,0,velocity.Length);
            Array.Clear(correction,0,correction.Length);
        }
        V Target(int i,float t)
        {
            V p=rest[i];
            float s=(float)Math.Sin(Math.PI*t);
            if(Task==Kind.Towel)p.Y+=.065f*s;
            if(Task==Kind.Page){p.X=.16f*(float)Math.Cos(Math.PI*t);p.Y+=.16f*s;}
            if(Task==Kind.Rope){p.X*=1-.74f*t;p.Z+=.155f*t;}
            return p;
        }
        void Post()
        {
            Penetration=0;
            for(int i=0;i<Points.Length-1;i++)
            {
                V a=Points[i],d=Points[i+1]-a;
                a.Y=d.Y=0;
                float t=Math.Max(0,Math.Min(1,-V.Dot(a,d)/Math.Max(1e-12f,d.LengthSquared())));
                V p=a+t*d;
                float len=p.Length(),depth=.036f+Radius-len;
                if(depth<=0)continue;
                Penetration=Math.Max(depth,Penetration);
                float w=weights[i]*(1-t)*(1-t)+weights[i+1]*t*t;
                if(w<=0)continue;
                V push=(len<1e-9f?-V.UnitZ:p/len)*(depth/w);
                Points[i]+=push*(weights[i]*(1-t));Points[i+1]+=push*(weights[i+1]*t);
            }
        }
        public bool Step(float t,bool pinch,int material,bool valid=true)
        {
            if(Stopped)return false;
            if((Substeps!=2&&Substeps!=4&&Substeps!=8)||Iterations<1||Iterations>12||!valid || !(t>=0 && t<=1) || material<0 || material>2){Stop();return false;}
            V l=Target(left,t),r=Target(right,t);
            float tolerance=Held?.05f:.012f;
            if(pinch && (V.Distance(l,Points[left])>tolerance || V.Distance(r,Points[right])>tolerance))
            { Stop();return false; }
            Held=pinch;
            float alpha=(material==0?.00002f:material==1?.0002f:.002f)/(H*H);
            V startL=Points[left],startR=Points[right];
            for(int i=0;i<Points.Length;i++)
                weights[i]=((Task==Kind.Page && i<N) || (Held && (i==left || i==right)))?0:Points.Length/.035f;
            for(int sub=1;sub<=Substeps;sub++)
            {
                Array.Copy(Points,old,Points.Length);
                Array.Clear(lambda,0,lambda.Length);
                for(int i=0;i<Points.Length;i++)if(weights[i]>0)
                {
                    velocity[i].Y-=9.81f*H;
                    Points[i]+=velocity[i]*H;
                }
                if(Held){Points[left]=V.Lerp(startL,l,(float)sub/Substeps);Points[right]=V.Lerp(startR,r,(float)sub/Substeps);}
                for(int iteration=0;iteration<Iterations;iteration++)
                {
                    Array.Clear(correction,0,correction.Length);
                    for(int e=0;e<edges.Count;e++)
                    {
                        Edge edge=edges[e];
                        int a=edge.A,b=edge.B;
                        V d=Points[a]-Points[b];
                        float len=d.Length();
                        if(len<1e-9f)continue;
                        float soft=alpha*(edge.Bend?(Task==Kind.Page?20:100):1);
                        float dl=1.55f/Math.Max(degree[a],degree[b])*
                            (edge.Length-len-soft*lambda[e])/(weights[a]+weights[b]+soft);
                        lambda[e]+=dl;
                        correction[a]+=d*(dl*weights[a]/len);
                        correction[b]-=d*(dl*weights[b]/len);
                    }
                    for(int i=0;i<Points.Length;i++)
                    {
                        Points[i]+=correction[i];Points[i].Y=Math.Max(Radius,Points[i].Y);
                    }
                    if(Task==Kind.Rope)Post();
                }
                for(int i=0;i<Points.Length;i++)
                {
                    if(!(Points[i].LengthSquared()<9)){Array.Copy(old,Points,Points.Length);Stop();return false;}
                    velocity[i]=(Points[i]-old[i])*((float)Math.Exp(-9*H)/H);
                    if(Points[i].Y<=Radius){velocity[i].X*=.65f;velocity[i].Z*=.65f;}
                }
            }
            return true;
        }
        public float LengthError()
        {
            float total=0;
            for(int i=1;i<Points.Length;i++)total+=V.Distance(Points[i-1],Points[i]);
            return Math.Abs(total/.36f-1);
        }
    }
}
