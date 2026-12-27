using System;
using System.Collections.Generic;

namespace Neuralife.R6
{
    // Fixed topology per session (5, 7 or 9 nodes per side). All state is local to this lab. SI units, Y up.
    public sealed class FoldDynamics
    {
        public const int N=7;
        public readonly int Size;
        readonly int M;
        readonly double W;
        const double Thickness=.003,Gap=2*Thickness;
        public readonly DPoint[] Points;
        readonly DPoint[] old,v,dx;
        readonly int[] degree;
        public readonly Jaw[] Pads;
        readonly int sub;
        readonly double h;
        public int Steps{get;private set;}
        public bool Stopped{get;private set;}
        public double Peak,Depth,Stretch,Overlap,SpatialOverlap;
        public bool Released=>!Pads[0].Closed&&!Pads[1].Closed;
        struct Link{public int A,B;public bool Bend;public double Rest;}
        readonly List<Link> links=new List<Link>();
        readonly List<Link> edges=new List<Link>();
        readonly List<Link> separate=new List<Link>();
        readonly double[] lambda;
        readonly DPoint[] corrections;
        struct Face{public int A,B,C;}
        readonly List<Face> faces=new List<Face>();
        struct Pair{public int A,B,C,D;}
        readonly List<Pair> vt=new List<Pair>(),ee=new List<Pair>();
        readonly DPoint[] low,high;
        bool Adjacent(int i,int j)=>Math.Abs(i/Size-j/Size)<=1&&Math.Abs(i%Size-j%Size)<=1;
        static double Clamp(double a)=>Math.Max(0,Math.Min(1,a));
        public FoldDynamics(int substeps=4,int size=N){
            if(size!=5&&size!=7&&size!=9)throw new ArgumentException("size");
            Size=size;M=size*size;W=M/.035;
            Points=new DPoint[M];old=new DPoint[M];v=new DPoint[M];dx=new DPoint[M];
            low=new DPoint[M];high=new DPoint[M];degree=new int[M];
            if(substeps!=2&&substeps!=4&&substeps!=8)throw new ArgumentException("substeps");
            sub=substeps;h=1.0/60/sub;
            for(int i=0;i<M;i++){
                Points[i]=new DPoint((i/Size)*.20/(Size-1),Thickness,(i%Size)*.14/(Size-1));
                if(i%Size==Size-1||i/Size==Size-1)continue;
                faces.Add(new Face{A=i,B=i+1,C=i+Size});
                faces.Add(new Face{A=i+1,B=i+Size+1,C=i+Size});
            }
            for(int i=0;i<M;i++)for(int j=i+1;j<M;j++){
                int a=j/Size-i/Size,b=Math.Abs(j%Size-i%Size);
                bool bend=a+b==2&&Math.Max(a,b)==2;
                var e=new Link{A=i,B=j,Bend=bend,Rest=(Points[i]-Points[j]).Length};
                if(!Adjacent(i,j))separate.Add(e);
                if(!bend&&!Adjacent(i,j))continue;
                links.Add(e);degree[i]++;degree[j]++;
                if(!bend&&(a+b==1||j%Size<i%Size))edges.Add(e);
            }
            lambda=new double[links.Count];corrections=new DPoint[links.Count];
            for(int i=0;i<M;i++)foreach(var t in faces)
                if(!Adjacent(i,t.A)&&!Adjacent(i,t.B)&&!Adjacent(i,t.C))
                    vt.Add(new Pair{A=i,B=t.A,C=t.B,D=t.C});
            for(int i=0;i<edges.Count;i++)for(int j=i+1;j<edges.Count;j++){
                var a=edges[i];var b=edges[j];
                if(!Adjacent(a.A,b.A)&&!Adjacent(a.A,b.B)&&!Adjacent(a.B,b.A)&&!Adjacent(a.B,b.B))
                    ee.Add(new Pair{A=a.A,B=a.B,C=b.A,D=b.B});
            }
            Pads=new[]{new Jaw(Points[M-Size],M),new Jaw(Points[M-1],M)};
        }
        public sealed class Jaw{
            public DPoint Center,Force;
            public int Contacts;
            public bool Closed;
            DPoint speed,total,rest;
            readonly DPoint[] anchors;
            readonly bool[] memory;
            readonly double[] weights;
            readonly int M;
            readonly double W;
            double inverse;
            internal Jaw(DPoint start,int count){
                Center=start;M=count;W=count/.035;
                anchors=new DPoint[M];memory=new bool[M];weights=new double[M];
            }
            internal void Clear(){
                speed=Force=total=default;
                Closed=false;Contacts=0;
                Array.Clear(memory,0,M);
            }
            internal void Prepare(DPoint[] p,DPoint target,bool close,double h){
                speed+=((target-Center)*140-speed*4).Bound(2)*h/.04;
                Force=total=rest=default;Closed=close;Contacts=0;
                double sum=0;
                for(int i=0;i<M;i++){
                    var d=p[i]-Center;
                    double r=Math.Max(0,1-Math.Sqrt(d.X*d.X+d.Y*d.Y)/.045);
                    weights[i]=close?r*r*Math.Max(0,1-Math.Abs(d.Z)/.006):0;
                    if(weights[i]<=0){memory[i]=false;continue;}
                    var e=memory[i]?anchors[i]-d:new DPoint();
                    e.Z=0;anchors[i]=d+e.Bound(.002);memory[i]=true;
                    Contacts++;sum+=weights[i];
                }
                Center+=speed*h;
                if(Contacts==0)return;
                inverse=25;
                for(int i=0;i<M;i++)if(memory[i]){
                    weights[i]/=sum;rest+=anchors[i]*weights[i];inverse+=W*weights[i]*weights[i];
                }
                rest.Z=0;
            }
            internal void Project(DPoint[] p,double h,double mu){
                if(Contacts==0)return;
                var avg=new DPoint();
                for(int i=0;i<M;i++)if(memory[i])avg+=p[i]*weights[i];
                var lam=total-(avg-Center-rest)/inverse;
                var xy=new DPoint(lam.X,lam.Y,0).Bound(mu*h*h);
                lam.X=xy.X;lam.Y=xy.Y;lam.Z=Math.Max(-.5*h*h,Math.Min(.5*h*h,lam.Z));
                var d=lam-total;
                for(int i=0;i<M;i++)if(memory[i])p[i]+=d*(W*weights[i]);
                Center-=d*25;speed-=d*25/h;total=lam;Force=lam*(-1/(h*h));
            }
        }
        // Match indexed accumulation in the reference. All increments read the same
        // positions and are then applied in two ordered, independent endpoint passes.
        void Constraints(double alpha){
            for(int k=0;k<links.Count;k++){
                Link e=links[k];int i=e.A,j=e.B;
                var d=Points[i]-Points[j];
                double len=d.Length,a=alpha*(e.Bend?100:1);
                double change=1.55/Math.Max(degree[i],degree[j])*(e.Rest-len-a*lambda[k])/(2*W+a);
                lambda[k]+=change;
                var r=Math.Max(1e-10,len);
                corrections[k]=new DPoint(d.X/r,d.Y/r,d.Z/r)*change*W;
            }
            for(int k=0;k<links.Count;k++)Points[links[k].A]+=corrections[k];
            for(int k=0;k<links.Count;k++)Points[links[k].B]-=corrections[k];
        }
        void Separate(){
            Array.Clear(dx,0,M);
            foreach(Link e in separate){
                var d=Points[e.B]-Points[e.A];
                double d2=d.Dot(d);if(d2>=Gap*Gap)continue;
                double len=Math.Sqrt(d2);
                var shift=(d2<1e-18?new DPoint(0,1,0):d/len)*((Gap-len)*.5);
                dx[e.B]+=shift;dx[e.A]-=shift;
            }
            for(int i=0;i<M;i++){Points[i]+=dx[i];Points[i].Y=Math.Max(Thickness,Points[i].Y);}
        }
        bool Box(Pair t,bool edge){
            for(int i=0;i<3;i++){
                double lo=low[t.A][i],hi=high[t.A][i];
                double l=Math.Min(low[t.C][i],low[t.D][i]),r=Math.Max(high[t.C][i],high[t.D][i]);
                if(edge){lo=Math.Min(lo,low[t.B][i]);hi=Math.Max(hi,high[t.B][i]);}
                else{l=Math.Min(l,low[t.B][i]);r=Math.Max(r,high[t.B][i]);}
                if(lo-r>=Gap||l-hi>=Gap)return false;
            }
            return true;
        }
        void Sweep(List<Pair> pairs,bool edge){
            Array.Clear(dx,0,M);
            foreach(var t in pairs){
                if(!Box(t,edge))continue;
                int a=t.A,b=t.B,c=t.C,d=t.D;
                var x=edge?Points[b]-Points[a]:Points[c]-Points[b];
                var y=edge?Points[d]-Points[c]:Points[d]-Points[b];
                var origin=edge?Points[c]-Points[a]:Points[a]-Points[b];
                double xx=x.Dot(x),yy=y.Dot(y),xy=x.Dot(y),det=xx*yy-xy*xy;
                double u=(origin.Dot(x)*yy-origin.Dot(y)*xy)/Math.Max(1e-15,det);
                double z=(origin.Dot(y)*xx-origin.Dot(x)*xy)/Math.Max(1e-15,det);
                if(edge){u=Clamp(u);z=Clamp(-z);}
                else if(u<0||z<0||u+z>1||det<=1e-15)continue;
                double p=edge?1-u:1,q=edge?u:u+z-1,r=edge?z-1:-u,s=-z;
                var now=Points[a]*p+Points[b]*q+Points[c]*r+Points[d]*s;
                var before=old[a]*p+old[b]*q+old[c]*r+old[d]*s;
                var diff=now-before;
                var near=before+diff*Clamp(-before.Dot(diff)/Math.Max(1e-14,diff.Dot(diff)));
                if(near.Length>=Gap)continue;
                // The sign of a sub-nanometre residual is unreliable at coplanarity.
                var normal=before.Dot(now)<0||now.Length<1e-10?before:now;
                if(normal.Length<1e-10)normal=x.Cross(y);
                normal/=Math.Max(1e-10,normal.Length);
                double depth=Gap-now.Dot(normal);
                if(depth<=0)continue;
                Depth=Math.Max(Depth,depth);
                var tangent=diff-normal*normal.Dot(diff);
                var shift=(normal*depth-tangent.Bound(.26*depth))*(.42/(p*p+q*q+r*r+s*s));
                dx[a]+=shift*p;dx[b]+=shift*q;dx[c]+=shift*r;dx[d]+=shift*s;
            }
            for(int i=0;i<M;i++)Points[i]+=dx[i];
        }
        public void Stop(){Stopped=true;foreach(var j in Pads)j.Clear();Array.Clear(v,0,M);}
        public void Step(double phase,bool l,bool r,int material,double mu=.55,bool valid=true,double asym=0){
            if(Stopped)return;
            if(!valid||!(phase>=0&&phase<=1&&mu>=0&&mu<=1&&Math.Abs(asym)<=.02)||material<0||material>2){Stop();return;}
            double angle=phase*Math.PI;
            var left=new DPoint(.1+.1*Math.Cos(angle),.003+.1*Math.Sin(angle)+.006*phase,0);
            var right=left+new DPoint(0,asym*Math.Sin(angle),.14);
            if((left-lastL).Length>.05||(right-lastR).Length>.05){Stop();return;}
            lastL=left;lastR=right;
            double alpha=(material==0?.00002:material==1?.0002:.002)/(h*h);
            Depth=0;
            for(int k=0;k<sub;k++){
                Array.Copy(Points,old,M);Array.Clear(lambda,0,lambda.Length);
                Pads[0].Prepare(Points,left,l,h);Pads[1].Prepare(Points,right,r,h);
                for(int i=0;i<M;i++){v[i].Y-=9.81*h;Points[i]+=v[i]*h;}
                for(int iter=0;iter<6;iter++){
                    Constraints(alpha);
                    Pads[0].Project(Points,h,mu);Pads[1].Project(Points,h,mu);
                    Separate();
                }
                for(int i=0;i<M;i++)for(int j=0;j<3;j++){
                    low[i][j]=Math.Min(old[i][j],Points[i][j]);high[i][j]=Math.Max(old[i][j],Points[i][j]);
                }
                Sweep(vt,false);Sweep(ee,true);
                for(int i=0;i<M;i++){
                    Points[i].Y=Math.Max(Thickness,Points[i].Y);
                    if(!Points[i].Valid||Points[i].Length>3){Array.Copy(old,Points,M);Stop();return;}
                    var d=Points[i]-old[i];
                    v[i]=new DPoint(d.X/h,d.Y/h,d.Z/h)*Math.Exp(-9*h);
                    if(Points[i].Y<=Thickness){v[i].X*=.65;v[i].Z*=.65;}
                }
            }
            foreach(Link e in separate)Depth=Math.Max(Depth,Gap-(Points[e.A]-Points[e.B]).Length);
            Stretch=0;
            foreach(Link e in links)if(!e.Bend)Stretch=Math.Max(Stretch,Math.Abs((Points[e.A]-Points[e.B]).Length/e.Rest-1));
            // fold.Cloth.metrics compares all mirror pairs in the XZ table plane.
            int hits=0,spatial=0,pairs=Size*(Size/2);
            for(int i=0;i<Size/2;i++)for(int j=0;j<Size;j++){
                var d=Points[i*Size+j]-Points[(Size-1-i)*Size+j];
                if(d.Length<.025)spatial++;
                d.Y=0;
                if(d.Length<.025)hits++;
            }
            Overlap=(double)hits/pairs;SpatialOverlap=(double)spatial/pairs;Peak=Math.Max(Peak,Depth);Steps++;
        }
        DPoint lastL=new DPoint(.2,.003,0),lastR=new DPoint(.2,.003,.14);
    }
}
