using System;
using System.Collections.Generic;

namespace Neuralife.R6
{
    // Two 4x4 hinged sheets. SI units. Scripted tips, matched-particle contacts.
    public sealed class PagePair
    {
        public const int N=4, Count=N*N;
        const double Radius=.012;
        const int Left=Count-N,Right=Count-1;
        const double H=1.0/120.0;
        public bool Stopped{get;private set;}
        public bool DoubleTurn{get;private set;}
        public int Steps{get;private set;}
        public int Retries{get;private set;}
        public int UpperCaught{get;private set;}
        public int LowerCaught{get;private set;}
        public int Pins=>upper.Pins+lower.Pins;
        public double Peak{get;private set;}
        public bool Passed=>!Stopped && !DoubleTurn && Steps==85 && upper.Turned;
        public DPoint[] Upper=>upper.P;
        public DPoint[] Lower=>lower.P;
        readonly Panel upper,lower;
        readonly double thick,friction;

        public static PagePair EdgeCase(bool retry){
            // Frozen synthetic offset, spacing and material from trial 106010.
            return new PagePair(-.009372926432815613,-.0027853814168129916,.008256275157414847,
                                .003482365816758752,.2969675964433881,retry);
        }

        struct Link{public int A,B;public double Rest,Alpha;}
        sealed class Panel
        {
            public readonly DPoint[] P=new DPoint[Count],V=new DPoint[Count];
            readonly DPoint[] old=new DPoint[Count],deltas,anchor=new DPoint[Count],start=new DPoint[Count];
            readonly int[] degree=new int[Count];
            readonly List<Link> edges=new List<Link>();
            readonly double[] lambda;
            public int Pins{get;private set;}
            readonly bool[] pinned=new bool[Count];
            public bool Free(int i)=>i>=N&&!pinned[i];
            public bool Turned{
                get{
                    for(int i=Left;i<=Right;i++)if(P[i].X>=-.06||P[i].Y>=.012)return false;
                    return true;
                }
            }
            public Panel(double shift,double rise){
                for(int i=0;i<Count;i++)P[i]=new DPoint((i/N)*.16/3,.003,(i%N)*.12/3);
                for(int i=0;i<Count;i++)for(int j=i+1;j<Count;j++){
                    int x=j/N-i/N,z=Math.Abs(j%N-i%N);
                    bool bend=Math.Max(x,z)==2&&x+z==2;
                    if(!bend&&Math.Max(x,z)>1)continue;
                    edges.Add(new Link{A=i,B=j,Rest=(P[i]-P[j]).Length,Alpha=.0002*(bend?20:1)/(H*H)});
                    degree[i]++;degree[j]++;
                }
                lambda=new double[edges.Count];deltas=new DPoint[edges.Count];
                for(int i=0;i<Count;i++)P[i]+=new DPoint(shift,rise,0);
            }
            public void Grip(int i,DPoint probe){
                if((probe-P[i]).Length>Radius)return;
                pinned[i]=true;Pins++;anchor[i]=probe;start[i]=P[i];
            }
            public void Clear(){
                Pins=0;Array.Clear(pinned,0,Count);
            }
            public void Stop(){Clear();Array.Clear(V,0,Count);Array.Clear(lambda,0,lambda.Length);}
            void Project(){
                const double w=Count/.035;
                for(int k=0;k<edges.Count;k++){
                    var e=edges[k];var d=P[e.A]-P[e.B];double len=d.Length;
                    double change=1.55/Math.Max(degree[e.A],degree[e.B])*
                        (e.Rest-len-e.Alpha*lambda[k])/((Free(e.A)?w:0)+(Free(e.B)?w:0)+e.Alpha);
                    lambda[k]+=change;
                    deltas[k]=d/Math.Max(len,1e-10)*change*w;
                }
                // Match the two scatter passes in the CPU solver.
                for(int k=0;k<edges.Count;k++)if(Free(edges[k].A))P[edges[k].A]+=deltas[k];
                for(int k=0;k<edges.Count;k++)if(Free(edges[k].B))P[edges[k].B]-=deltas[k];
                for(int i=N;i<Count;i++)if(Free(i))P[i].Y=Math.Max(.003,P[i].Y);
            }
            public bool Advance(DPoint travel){
                for(int i=Left;i<=Right;i++)
                    if(pinned[i]&&(start[i]+travel-anchor[i]).Length>.05)return false;
                for(int sub=1;sub<=2;sub++){
                    Array.Copy(P,old,Count);Array.Clear(lambda,0,lambda.Length);
                    for(int i=N;i<Count;i++){
                        V[i].Y-=9.81*H;
                        if(Free(i))P[i]+=V[i]*H;
                        else P[i]=anchor[i]+(start[i]+travel-anchor[i])*sub/2;
                    }
                    for(int k=0;k<6;k++)Project();
                    for(int i=N;i<Count;i++){
                        if(!(Math.Abs(P[i].X)<=3&&Math.Abs(P[i].Y)<=3&&Math.Abs(P[i].Z)<=3))
                        {Array.Copy(old,P,Count);return false;}
                        V[i]=(P[i]-old[i])/H*Math.Exp(-9*H);
                        if(P[i].Y<=.003){V[i].X*=.65;V[i].Z*=.65;}
                    }
                }
                for(int i=Left;i<=Right;i++)if(pinned[i])anchor[i]=start[i]+travel;
                return true;
            }
        }

        Panel Hit(int i,ref DPoint probe){
            double highest=double.NegativeInfinity,best=double.PositiveInfinity;
            Panel hit=null;
            for(int j=0;j<2;j++){
                Panel panel=j==0?upper:lower;
                var d=panel.P[i]-probe;double planar=d.X*d.X+d.Z*d.Z;
                if(planar>Radius*Radius)continue;
                double y=d.Y+Math.Sqrt(Radius*Radius-planar);
                if(y<-.003||y>.020||y<highest||(y==highest&&planar>=best))continue;
                hit=panel;highest=y;best=planar;
            }
            if(hit!=null)probe.Y+=highest-1e-7;
            return hit;
        }
        public PagePair(double dx,double dy,double spacing,double thickness,double mu,bool retry){
            upper=new Panel(0,.004);lower=new Panel(-spacing,0);
            thick=thickness;friction=mu;
            if(!(Math.Abs(dx)<=.012&&Math.Abs(dy)<=.006&&spacing>=.002&&spacing<=.010
                 &&thickness>=.001&&thickness<=.004&&mu>=.1&&mu<=.55)){Stop();return;}
            foreach(int i in new[]{Left,Right}){
                var initial=Upper[i]+new DPoint(dx,dy,0);
                var probe=initial;Panel hit=Hit(i,ref probe);
                if(retry&&hit!=null&&hit.P[i].X-probe.X>=-.004){
                    probe=initial+new DPoint(.005,0,0);
                    hit=Hit(i,ref probe);Retries++;
                }
                hit?.Grip(i,probe);
            }
            UpperCaught=upper.Pins;LowerCaught=lower.Pins;
        }
        public void Stop(){Stopped=true;upper.Stop();lower.Stop();}
        public void Step(bool valid=true){
            if(Stopped||Steps>=85)return;
            if(!valid){Stop();return;}
            if(Steps>=52){upper.Clear();lower.Clear();}
            double angle=Math.PI*Math.Min(1,Steps/48.0);
            var travel=new DPoint(.16*(Math.Cos(angle)-1),.16*Math.Sin(angle),0);
            if(!upper.Advance(travel)||!lower.Advance(travel)){Stop();return;}
            for(int i=N;i<Count;i++){
                var d=Upper[i]-Lower[i];double len=d.Length;
                int count=(upper.Free(i)?1:0)+(lower.Free(i)?1:0);
                if(len>=2*thick||count==0)continue;
                double depth=2*thick-len;
                Peak=Math.Max(Peak,depth);
                var normal=len>1e-9?d/len:new DPoint(0,1,0);
                var v=upper.V[i]-lower.V[i];var t=v-normal*normal.Dot(v);
                var shift=(normal*depth-t*Math.Min(1.0/60,friction*depth/Math.Max(1e-9,t.Length)))/count;
                if(upper.Free(i)){Upper[i]+=shift;upper.V[i]+=shift*60;}
                if(lower.Free(i)){Lower[i]-=shift;lower.V[i]-=shift*60;}
            }
            for(int i=Left;i<=Right;i++)if(Lower[i].X<-.06)DoubleTurn=true;
            Steps++;
        }
    }
}
