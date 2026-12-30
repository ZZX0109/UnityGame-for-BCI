using System;
using System.IO;
using System.Linq;
using static System.Math;

namespace Neuralife.Integration
{
    // SI, fixed shoulder, XYZ forward/up/right. No Unity or device dependencies.
    public static class Arm7
    {
        public static readonly string[] Names={"shoulderFlexion","shoulderAbduction","shoulderRotation",
            "elbowFlexion","forearmPronation","wristFlexion","wristDeviation"};
        public static readonly int[] Order={1,0,2,3,4,5,6};
        static readonly int[] Lo={-45,-20,-90,0,-90,-70,-35},Hi={150,130,90,145,90,70,35};
        public static void Require(bool ok,string error){if(!ok)throw new InvalidDataException(error);}
        public static int Side(int b)=>b==0?2:b==1?1:throw new InvalidDataException("B side");
        public static int BSide(int s)=>s==2?0:s==1?1:throw new InvalidDataException("Arm7 side");
        public static int Tracked(string meaning)=>meaning=="Left"?1:meaning=="Right"?2:throw new InvalidDataException("XR hand");
        public static bool In(double x,double lo,double hi)=>x>=lo&&x<=hi;
        public struct V
        {
            public double x,y,z;
            public V(double x,double y,double z){this.x=x;this.y=y;this.z=z;}
            public static V operator +(V a,V b)=>new V(a.x+b.x,a.y+b.y,a.z+b.z);
            public static V operator -(V a,V b)=>new V(a.x-b.x,a.y-b.y,a.z-b.z);
            public static V operator *(double k,V a)=>new V(k*a.x,k*a.y,k*a.z);
            public double Dot(V a)=>x*a.x+y*a.y+z*a.z;
            public V Cross(V b)=>new V(y*b.z-z*b.y,z*b.x-x*b.z,x*b.y-y*b.x);
            public V Rotate(V n,double t)=>this+Sin(t)*n.Cross(this)+(1-Cos(t))*n.Cross(n.Cross(this));
            public V Swap()=>new V(z,y,x);
            public V Axial()=>-1*Swap();
            public double[] Array()=>new[]{x,y,z};
        }
        [Serializable] public class Profile
        {
            public double[] lengths_m,masses_kg,radii_m,com_fraction,strength_scale;
            public double support_fraction,support_cap_n,fatigue_per_s,recovery_per_s;
            public void Check()
            {
                bool Valid(double[] a,int n,double max)=>a!=null&&a.Length==n&&a.All(x=>x>0&&x<=max);
                Require(Valid(lengths_m,3,1)&&Valid(masses_kg,3,20)&&Valid(radii_m,3,.25)&&
                    Valid(com_fraction,3,1)&&Valid(strength_scale,7,5)&&In(support_fraction,0,1)&&
                    In(support_cap_n,0,200)&&In(fatigue_per_s,0,5)&&In(recovery_per_s,0,5),"profile");
            }
        }
        [Serializable] public class Sample
        {
            public double t_s,support_n;
            public double[] q_rad,dq_rad_s,ddq_rad_s2;
            public void Check()
            {
                Require(In(t_s,0,1e12)&&In(support_n,0,500),"time or load");
                Require(q_rad?.Length==7&&dq_rad_s?.Length==7&&ddq_rad_s2?.Length==7,"seven axes");
                for(int i=0;i<7;i++)Require(In(q_rad[i],Lo[i]*PI/180,Hi[i]*PI/180)&&
                    Abs(dq_rad_s[i])<=50&&Abs(ddq_rad_s2[i])<=2000,"angle or rate");
            }
        }
        [Serializable] public class Frame:Sample
        {
            public string @case;
            public int side,index;
            public double payload_kg;
            public double[] joints_m,support_point_m,unassisted_nm,required_nm,residual_nm,activation,fatigue,force_n;
            [NonSerialized] public double[] h,length,speed,passive,capacity,excite;
            public bool feasible,balanced;
            public V Joint(int i)=>new V(joints_m[i*3],joints_m[i*3+1],joints_m[i*3+2]);
        }
        public static V[] Local(int side)
        {
            BSide(side);
            int s=side==2?1:-1;
            var a=new V(0,0,1);var b=new V(-s,0,0);var c=new V(0,s,0);
            return new[]{a,b,c,a,c,a,b};
        }

        // Rotate each following axis in world space. I = Itransverse * Id + (Ilong-Itransverse) d d^T.
        static void Load(Frame f,Profile p)
        {
            var axes=Local(f.side);var origins=new V[7];var tip=new V();
            var omega=new V();var alpha=new V();var acc=new V();var down=new V(0,-1,0);
            var gravity=9.80665*down;var dir=down;
            var tau=f.unassisted_nm=new double[7];var lever=f.h=new double[7];
            f.joints_m=new double[12];
            int active=0;
            void Project(V point,V force,V moment)
            {
                for(int j=0;j<active;j++)tau[j]+=axes[j].Dot((point-origins[j]).Cross(force)+moment);
            }
            for(int i=0;i<3;i++)
            {
                while(active<3+2*i)
                {
                    int j=Order[active++];var n=axes[j];origins[j]=tip;
                    alpha+=f.ddq_rad_s2[j]*n+f.dq_rad_s[j]*omega.Cross(n);
                    omega+=f.dq_rad_s[j]*n;
                    for(int k=active;k<7;k++)axes[Order[k]]=axes[Order[k]].Rotate(n,f.q_rad[j]);
                    dir=dir.Rotate(n,f.q_rad[j]);
                }
                double l=p.lengths_m[i],m=p.masses_kg[i],r=p.radii_m[i],c=p.com_fraction[i];
                var link=l*dir;
                var rel=alpha.Cross(link)+omega.Cross(omega.Cross(link));
                double it=m*(l*l+3*r*r)/12;
                V I(V b)=>it*b+((.5*m*r*r-it)*dir.Dot(b))*dir;
                Project(tip+c*link,m*(acc+c*rel-gravity),I(alpha)+omega.Cross(I(omega)));
                if(i==1){
                    var point=tip+p.support_fraction*link;f.support_point_m=point.Array();
                    for(int j=0;j<active;j++)lever[j]=axes[j].Cross(point-origins[j]).y;
                }
                acc+=rel;tip+=link;tip.Array().CopyTo(f.joints_m,3*i+3);
            }
            Project(tip,f.payload_kg*(acc-gravity),new V());
            f.required_nm=new double[7];
            for(int j=0;j<7;j++)f.required_nm[j]=tau[j]-f.support_n*lever[j];
        }
        public sealed class Solver
        {
            readonly Profile p;
            readonly string label;
            readonly int side;
            readonly double payload;
            static readonly double[] Radius={.030,.026,.018,.026,.012,.014,.010},Length={.18,.15,.14,.14,.11,.10,.09},
                MaxForce={1100,900,1000,900,650,650,1050,900,420,380,460,410,400,360};
            readonly double[] excitation=new double[14],a=new double[14],fatigue=new double[14];
            readonly double[] previous=new double[14];
            public bool Forecast;
            int count;
            double last;
            public Solver(string label,Profile p,int side,double payload)
            {
                BSide(side);p.Check();Require(In(payload,0,50),"payload");
                this.p=p;this.side=side;this.payload=payload;this.label=label;
            }
            public Frame Step(Sample s,bool zero=false)
            {
                s.Check();
                double dt=count==0?0:s.t_s-last;
                Require(count==0||dt>0&&dt<=.100000001,"time gap or reversal");
                var f=new Frame{@case=label,index=count,side=side,payload_kg=payload,t_s=s.t_s,
                    support_n=zero?0:s.support_n,q_rad=(double[])s.q_rad.Clone(),dq_rad_s=(double[])s.dq_rad_s.Clone(),
                    ddq_rad_s2=(double[])s.ddq_rad_s2.Clone(),residual_nm=new double[7],force_n=new double[14],
                    feasible=true,balanced=true};
                Load(f,p);
                var capacity=f.capacity=new double[14];var passive=f.passive=new double[14];
                f.length=new double[14];f.speed=new double[14];
                for(int i=0;i<14;i++)
                {
                    int j=i/2;
                    double d=p.fatigue_per_s*a[i],rate=d+p.recovery_per_s*(1-a[i]),limit=rate>0?d/rate:0;
                    fatigue[i]=limit+(fatigue[i]-limit)*Exp(-dt*rate);
                    double u=excitation[i];
                    a[i]=u+(a[i]-u)*Exp(-dt/(u>=a[i]?.030:.060));
                    double m=(i%2==0?1:-1)*Radius[j];
                    double stretch=-m*(s.q_rad[j]-(Lo[j]+Hi[j])*PI/360)/Length[j];
                    double v=-m*s.dq_rad_s[j]/(10*Length[j]);
                    f.length[i]=Length[j]*(1+stretch);f.speed[i]=v*10*Length[j];
                    double fv=v<=0?Max(0,1+v)/(1-4*v):1+.4*v/(.1+v);
                    double max=MaxForce[i]*p.strength_scale[j];
                    capacity[i]=max*Exp(-Pow(stretch/.45,2))*fv*(1-fatigue[i]);
                    passive[i]=max*.15*Pow(Max(0,stretch)/.3,2);
                }
                for(int j=0;j<7;j++)
                {
                    int b=2*j;double r=Radius[j],gap=f.required_nm[j]-r*(passive[b]-passive[b+1]);
                    for(int i=b;i<=b+1;i++)
                    {
                        double want=Max(0,i==b?gap:-gap),available=r*capacity[i];
                        f.feasible&=want<=available+1e-9;
                        double target=Min(1,want/Max(1e-12,available));
                        // Research only. Extrapolate from the last two desired activations, never the next sample.
                        double delta=target-previous[i];
                        double lead=Forecast&&count>0&&f.feasible?Min(2.5,(delta>=0?.030:.055)/dt):0;
                        excitation[i]=Max(0,Min(1,target+Max(-.055,Min(.055,lead*delta))));
                        previous[i]=target;
                        if(count==0)a[i]=excitation[i];
                        f.force_n[i]=passive[i]+capacity[i]*a[i];
                    }
                    f.residual_nm[j]=f.required_nm[j]-r*(f.force_n[b]-f.force_n[b+1]);
                    f.balanced&=Abs(f.residual_nm[j])<=.05;
                }
                f.excite=(double[])excitation.Clone();
                f.activation=(double[])a.Clone();f.fatigue=(double[])fatigue.Clone();
                last=s.t_s;count++;return f;
            }
        }
    }
}
