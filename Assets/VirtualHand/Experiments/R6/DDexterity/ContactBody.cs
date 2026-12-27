using System;
namespace Neuralife.R6
{
    // SI units, Y up. Pure C# counterpart of rigid.py. No PhysX or device commands.
    public struct DPoint
    {
        public double X,Y,Z;
        public DPoint(double x,double y,double z){X=x;Y=y;Z=z;}
        public double this[int i] {get {return i==0?X:i==1?Y:Z;} set {if(i==0)X=value;else if(i==1)Y=value;else Z=value;}}
        public double Length=>Math.Sqrt(Dot(this));
        public bool Valid=>!double.IsInfinity(X+Y+Z)&&!double.IsNaN(X+Y+Z);
        public double Dot(DPoint a)=>X*a.X+Y*a.Y+Z*a.Z;
        public DPoint Cross(DPoint a)=>new DPoint(Y*a.Z-Z*a.Y,Z*a.X-X*a.Z,X*a.Y-Y*a.X);
        public DPoint Bound(double r)=>this*Math.Min(1,r/Math.Max(Length,1e-12));
        public static DPoint operator +(DPoint a,DPoint b)=>new DPoint(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static DPoint operator -(DPoint a,DPoint b)=>new DPoint(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static DPoint operator *(DPoint a,double v)=>new DPoint(a.X*v,a.Y*v,a.Z*v);
        public static DPoint operator /(DPoint a,double v)=>a*(1/v);
        public DPoint Rotate(DPoint rotation){
            double a=rotation.Length;
            if(a<1e-15)return this;
            var n=rotation/a;
            return this*Math.Cos(a)+n.Cross(this)*Math.Sin(a)+n*(n.Dot(this)*(1-Math.Cos(a)));
        }
    }
    public sealed class ContactBody
    {
        public struct Node {
            public int Index;
            public bool Left;
            public DPoint Local,Arm,Inward,Velocity,Tangent,Force;
            public double Gap,Age,Confidence,Cap;
        }
        public const double Dt=.02;
        const double Scale=.035;
        public readonly double Radius,Mass,Rest,Half;
        public readonly string Shape;
        public readonly Node[] Graph=new Node[22];
        public DPoint Position,Velocity,Spin;
        public DPoint X=new DPoint(1,0,0),Y=new DPoint(0,1,0),Z=new DPoint(0,0,1);
        public int Count,Steps;
        public double Mu,Slip,Limit,Residual,Margin,Speed;
        public string Phase="approach",Owner="",Reason="";
        public bool Supported=true,Reserve;
        public bool Stopped=>Phase=="abort";
        public double Angle=>Math.Atan2(X.Y,X.X)*180/Math.PI;
        bool left;
        int deep,n;
        double bad,good,extra;
        readonly DPoint inertia;
        readonly int[] ids=new int[11];
        readonly double[] age=new double[52];
        readonly DPoint[][] previous={new DPoint[26],new DPoint[26]};
        readonly bool[] seen=new bool[2];
        readonly DPoint[] forces=new DPoint[11],backup=new DPoint[11];
        readonly double[,] basis=new double[6,6],gram=new double[6,6];
        readonly double[] u=new double[6],rhs=new double[6];

        public ContactBody(string kind="key",double mass=.074,double radius=.024,double mu=.52,bool leftHand=false,
                           DPoint offset=default,double angle=0,bool reserve=false){
            if((kind!="cup"&&kind!="key"&&kind!="box")||mass<=0||radius<.01||mu<0||
                !new DPoint(mass,radius,angle+mu).Valid||!offset.Valid)throw new ArgumentException("body");
            Shape=kind; Mass=mass; Radius=radius; Mu=mu; left=leftHand; Reserve=reserve;
            Half=kind=="key"?.015:.04; Rest=kind=="key"?radius:Half;
            double a=.5*radius*radius;
            inertia=(kind=="key"?new DPoint(a+Half*Half/3,a+Half*Half/3,a):new DPoint(.001,.00065,.001))*mass;
            Position=offset+new DPoint(0,Rest,0);
            var rotation=Z*(angle*Math.PI/180);
            X=X.Rotate(rotation); Y=Y.Rotate(rotation);
        }
        public void Stop(string why="cancel"){
            if(Stopped)return;
            Reason=why;Phase="abort";Owner="";extra=Limit=0;Count=0;
            Array.Clear(Graph,0,Graph.Length);
        }
        DPoint World(DPoint v)=>X*v.X+Y*v.Y+Z*v.Z;
        DPoint Local(DPoint v)=>new DPoint(X.Dot(v),Y.Dot(v),Z.Dot(v));
        DPoint Tensor(DPoint v,bool inverse=false){
            var a=Local(v);
            for(int i=0;i<3;i++)a[i]=inverse?a[i]/inertia[i]:a[i]*inertia[i];
            return World(a);
        }
        double Surface(DPoint p,out DPoint normal){
            if(Shape=="box"){
                DPoint sizes=new DPoint(Radius,Half,.041);
                normal=default; int face=0; double gap=double.NegativeInfinity;
                for(int i=0;i<3;i++){
                    double d=Math.Abs(p[i])-sizes[i];
                    if(d>gap){gap=d;face=i;}
                    normal[i]=Math.Sign(p[i])*Math.Max(0,d);
                }
                double r=normal.Length;
                if(r>0){normal/=r;return r;}
                normal[face]=p[face]<0?-1:1;
                return gap;
            }
            int j=Shape=="cup"?1:2;
            normal=p; normal[j]=0;
            double l=normal.Length,radial=l-Radius,end=Math.Abs(p[j])-Half;
            normal/=Math.Max(1e-10,l);
            if(end>0&&radial>0){
                normal*=radial;normal[j]=Math.Sign(p[j])*end;
                double d=normal.Length;normal/=d;return d;
            }
            if(end>radial){normal=default;normal[j]=p[j]<0?-1:1;return end;}
            return radial;
        }
        bool Scan(DPoint[] hand,double confidence,int side){
            if(hand==null){seen[side]=false;Array.Clear(age,side*26,26);return true;}
            if(hand.Length!=26||!(confidence>=0&&confidence<=1))return false;
            foreach(var p in hand)if(!p.Valid)return false;
            for(int i=0;i<11;i++){
                int id=i==10?1:(i%5+1)*5-(i<5?1:0),key=26*side+id;
                double radius=i==10?.024:i<5?.009:.007;
                var start=seen[side]?previous[side][id]:hand[id];
                if((hand[id]-start).Length>.015)start=hand[id];
                var q=Local(start-Position);
                double gap=Surface(q,out var outward);
                if(gap-radius>1e-8){age[key]=0;continue;}
                var local=q-outward*gap;var arm=World(local);var normal=World(outward)*(-1);
                var v=(hand[id]-start)/Dt;var relative=v-Velocity+arm.Cross(Spin);
                Graph[Count++]=new Node{Index=id,Left=side==1,Gap=gap-radius,Age=age[key]+=Dt,
                    Local=local,Arm=arm,Inward=normal,Velocity=v,Tangent=relative-normal*normal.Dot(relative),
                    Cap=Math.Min(9.6,Math.Max(0,5000*(radius-gap)))*confidence,Confidence=confidence};
            }
            Array.Copy(hand,previous[side],26);seen[side]=true;return true;
        }
        bool Trusted(bool side){
            n=0;
            for(int i=0;i<Count;i++){
                var c=Graph[i];
                if(c.Left==side&&c.Confidence>=.7&&c.Cap>.02)ids[n++]=i;
            }
            for(int i=0;i<n;i++){
                var c=Graph[ids[i]];
                if(c.Index>5||c.Index<4)continue;
                for(int j=0;j<n;j++)if(c.Inward.Dot(Graph[ids[j]].Inward)<-.6)return true;
            }
            n=0;return false;
        }
        // Orthogonal Jacobi diagonalisation of W W^T. Discard the unobservable twist
        // about the line joining two contacts. The force solve uses separate damping.
        void Factor(){
            Array.Clear(gram,0,36);Array.Clear(basis,0,36);
            for(int i=0;i<6;i++)basis[i,i]=1;
            for(int k=0;k<n;k++){
                var arm=Graph[ids[k]].Arm/Scale;
                for(int axis=0;axis<3;axis++){
                    var dir=new DPoint();dir[axis]=1;
                    var moment=arm.Cross(dir);
                    for(int i=0;i<6;i++)u[i]=i<3?dir[i]:moment[i-3];
                    for(int i=0;i<6;i++)for(int j=0;j<6;j++)gram[i,j]+=u[i]*u[j];
                }
            }
            for(int sweep=0;sweep<32;sweep++){
                bool changed=false;
                for(int i=0;i<6;i++)for(int j=i+1;j<6;j++){
                    double a=gram[i,i],b=gram[i,j],d=gram[j,j];
                    if(Math.Abs(b)<1e-15)continue;
                    changed=true;
                    double angle=.5*Math.Atan2(2*b,a-d),c=Math.Cos(angle),s=Math.Sin(angle);
                    for(int h=0;h<6;h++){
                        double x=basis[h,i],y=basis[h,j];
                        basis[h,i]=c*x+s*y;basis[h,j]=c*y-s*x;
                        if(h==i||h==j)continue;
                        x=gram[h,i];y=gram[h,j];
                        gram[i,h]=gram[h,i]=c*x+s*y;gram[j,h]=gram[h,j]=c*y-s*x;
                    }
                    gram[i,i]=c*c*a+2*s*c*b+s*s*d;gram[j,j]=s*s*a-2*s*c*b+c*c*d;
                    gram[i,j]=gram[j,i]=0;
                }
                if(!changed)break;
            }
        }
        void Solve(DPoint linear,DPoint torque,bool damp,out DPoint f,out DPoint m){
            double peak=0;
            for(int k=0;k<6;k++){peak=Math.Max(peak,gram[k,k]);rhs[k]=k<3?linear[k]:torque[k-3];u[k]=0;}
            for(int i=0;i<6;i++){
                if(!damp&&gram[i,i]<=peak*1e-12)continue;
                double x=0;
                for(int j=0;j<6;j++)x+=basis[j,i]*rhs[j];
                x/=gram[i,i]+(damp?1e-7:0);
                for(int j=0;j<6;j++)u[j]+=x*basis[j,i];
            }
            f=new DPoint(u[0],u[1],u[2]);m=new DPoint(u[3],u[4],u[5]);
        }
        void Allocate(DPoint force,DPoint moment,double preload){
            DPoint df=force,dm=moment;
            for(int i=0;i<n;i++){
                var c=Graph[ids[i]];
                double share=c.Index==4||c.Index==5?1:1.0/Math.Max(1,n-1);
                forces[i]=c.Inward*(Math.Min(Limit,c.Cap)*share*preload);
                df-=forces[i];dm-=c.Arm.Cross(forces[i])/Scale;
            }
            for(int pass=0;pass<6;pass++){
                Solve(df,dm,true,out var f,out var m);
                df=force;dm=moment;Margin=double.PositiveInfinity;
                for(int i=0;i<n;i++){
                    var c=Graph[ids[i]];
                    var trial=forces[i]+f+m.Cross(c.Arm)/Scale;
                    double normal=trial.Dot(c.Inward);
                    var tangent=trial-c.Inward*normal;double magnitude=tangent.Length;
                    normal=Math.Min(Math.Min(Limit,c.Cap),Math.Max(0,Math.Max(normal,(normal+Mu*magnitude)/(1+Mu*Mu))));
                    double friction=Math.Min(magnitude,Mu*normal);
                    forces[i]=c.Inward*normal+tangent*(friction/Math.Max(magnitude,1e-14));
                    Margin=Math.Min(Margin,Mu*normal-friction);
                    df-=forces[i];dm-=c.Arm.Cross(forces[i])/Scale;
                }
                Residual=Math.Sqrt(df.Dot(df)+dm.Dot(dm));
                if(Residual<1e-5)break;
            }
        }

        public void Tick(DPoint[] right,DPoint[] leftHand=null,double rightTrust=1,double leftTrust=1,
                         bool intent=true,bool adapt=true,DPoint disturb=default,bool cancel=false,bool? transferLeft=null){
            if(Stopped)return;
            if(cancel){Stop();return;}
            if(!disturb.Valid||!(Mu>=0)||double.IsInfinity(Mu)){Stop("invalid");return;}
            Count=0;
            if(!Scan(right,rightTrust,0)||!Scan(leftHand,leftTrust,1)){Stop("tracking");return;}
            Steps++;
            bool penetration=false;
            for(int i=0;i<Count;i++)penetration|=Graph[i].Gap<-.003;
            deep=penetration?deep+1:0;
            if(deep>=3){Stop("sustained_penetration");return;}
            if(transferLeft.HasValue&&intent&&Trusted(transferLeft.Value))left=transferLeft.Value;
            bool g=intent&&Trusted(left);
            extra=g&&adapt?Math.Min(4.8,extra+.8):0;Limit=4.8+extra;
            Margin=Speed=0; Residual=Mass*9.81;
            var gravity=new DPoint(0,-9.81,0);
            var force=gravity*Mass+disturb;
            var torque=new DPoint();
            if(g){
                Factor();
                var target=new DPoint();var rotation=new DPoint();
                for(int i=0;i<n;i++){
                    var c=Graph[ids[i]];
                    target+=c.Velocity;rotation+=c.Arm.Cross(c.Velocity)/Scale;
                }
                Solve(target,rotation,false,out var v,out var w);
                var f=((v-Velocity).Bound(.22)/Dt-gravity)*Mass;
                var m=Tensor((w/Scale-Spin).Bound(3))/(Dt*Scale);
                Allocate(f,m,.85);
                if(Reserve&&adapt&&Residual>1e-5){
                    Array.Copy(forces,backup,n); double old=Residual,margin=Margin;
                    Allocate(f,m,1);
                    if(Residual>=old-1e-7){Residual=old;Margin=margin;Array.Copy(backup,forces,n);}
                }
                for(int i=0;i<n;i++){
                    Graph[ids[i]].Force=forces[i];
                    force+=forces[i]; torque+=Graph[ids[i]].Arm.Cross(forces[i]);
                }
            }
            Velocity+=force*(Dt/Mass); Position+=Velocity*Dt;
            Spin+=Tensor(torque-Spin.Cross(Tensor(Spin)),true)*Dt;
            X=X.Rotate(Spin*Dt);Y=Y.Rotate(Spin*Dt);Z=Z.Rotate(Spin*Dt);
            if(!Position.Valid||!Velocity.Valid||!Spin.Valid||!X.Valid||!Y.Valid||!Z.Valid){Stop("nonfinite");return;}
            Supported=Position.Y<=Rest+.00001;
            if(Supported&&Velocity.Y<=0){
                Position.Y=Math.Max(Rest,Position.Y);
                Velocity.Y=0;Velocity*=.55;Spin*=.55;
            }
            if(g){
                for(int i=0;i<n;i++){
                    var c=Graph[ids[i]];
                    Speed=Math.Max(Speed,(c.Velocity-Velocity+c.Arm.Cross(Spin)).Length);
                }
                Slip+=Speed*Dt;
            }
            bad=!g||Speed>.045||Residual>.08||Slip>.008?bad+Dt:0;
            good=g&&Speed<.025&&Residual<.03&&Margin>=-1e-8?good+Dt:0;
            if(!intent){Phase=Supported?"release":"drop";Owner="";}
            else if(!g){Phase=!Supported?"drop":Count>0?"contact":"approach";Owner="";}
            else if(bad>=.04||Residual>.08){Phase="slip";Owner="";}
            else if(good>=.06){Phase=Phase=="slip"||Phase=="drop"?"regrasp":"hold";Owner=left?"L":"R";}
            else Phase=Owner==""?"contact":"hold";
        }

        // Generates input only. Nothing in Tick reads a desired position or rotation.
        public void Pads(DPoint[] points,DPoint center,double roll,bool thumb=true,bool closed=true,int fingers=3){
            for(int k=0;k<26;k++)points[k]=center+new DPoint(0,0,-.16);
            for(int i=0;i<fingers;i++){
                if(i==0&&!thumb)continue;
                double z=fingers==2?0:i==1?-.008:i==2?.008:0;
                double x=Shape=="cup"?Math.Sqrt(Radius*Radius-z*z):Radius;
                points[4+5*i]=center+new DPoint((i==0?-1:1)*(x+(closed?.007:.023)),0,z).Rotate(new DPoint(0,0,roll));
            }
        }
    }
}
