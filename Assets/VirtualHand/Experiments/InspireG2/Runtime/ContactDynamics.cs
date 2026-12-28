using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // SI, unreflected URDF axes. Only BenchView performs the handedness conversion.
    internal sealed class MovingSolid
    {
        public SolidPose pose;
        public Vector3 v,angularMomentum;
        public readonly float inverseMass;
        Vector3 inverseDiagonal;
        Vector3 x,y,z;
        public MovingSolid(SolidPose initial,float kilograms,Vector3? specificInertia=null)
        {
            pose=initial;inverseMass=1/kilograms;
            var h=pose.half;
            float r2=h.x*h.x;
            Vector3 diag;
            if(pose.shape==SolidShape.Ball)diag=Vector3.one*(.4f*r2);
            else if(pose.shape==SolidShape.Drum)
            {
                float a=(3*r2+4*h.y*h.y)/12;
                diag=new Vector3(a,.5f*r2,a);
            }
            else diag=new Vector3(h.y*h.y+h.z*h.z,r2+h.z*h.z,r2+h.y*h.y)/3;
            if(specificInertia.HasValue)diag=specificInertia.Value;
            inverseDiagonal=new Vector3(inverseMass/diag.x,inverseMass/diag.y,inverseMass/diag.z);
            Axes();
        }
        void Axes()
        {
            x=pose.q*Vector3.right;y=pose.q*Vector3.up;z=pose.q*Vector3.forward;
        }
        public Vector3 InverseInertia(Vector3 l)
        {
            if(pose.shape==SolidShape.Ball)return l*inverseDiagonal.x;
            return x*(Vector3.Dot(x,l)*inverseDiagonal.x)+y*(Vector3.Dot(y,l)*inverseDiagonal.y)+
                   z*(Vector3.Dot(z,l)*inverseDiagonal.z);
        }
        public Vector3 Omega=>InverseInertia(angularMomentum);
        public Vector3 Velocity(Vector3 arm)=>v+Vector3.Cross(Omega,arm);
        public void Apply(Vector3 impulse,Vector3 arm)
        {
            v+=impulse*inverseMass;angularMomentum+=Vector3.Cross(arm,impulse);
        }
        public float Effective(Vector3 arm,Vector3 axis)
        {
            Vector3 a=Vector3.Cross(arm,axis);
            return inverseMass+Vector3.Dot(a,InverseInertia(a));
        }
        public void Integrate(float h)
        {
            pose.p+=v*h;
            var w=Omega;float speed=w.magnitude;
            if(speed>1e-7f)pose.q=(Quaternion.AngleAxis(speed*h*Rad2Deg,w/speed)*pose.q).normalized;
            Axes();
        }
    }

    // Projected sequential impulses. Rigid contacts use a small error bias.
    // Fingertips are compliant, with ERP/CFM from an implicit spring and damper.
    internal sealed class ContactDynamics
    {
        struct Contact
        {
            public MovingSolid a,b;
            public Vector3 n,r,s,external,tangent,angularVelocity;
            public float normal,invK,softness,bias,mu,patch,spin;
            public Vector3 rolling;
            public int digit,kind;
            public bool padHit;
            public Vector3 Relative=>a.Velocity(r)-(b==null?external:b.Velocity(s));
            void Impulse(Vector3 impulse)
            {
                a.Apply(impulse,r);b?.Apply(-impulse,s);
            }
            public void Resolve()
            {
                float rel=Vector3.Dot(n,Relative);
                float value=Max(0,normal+(bias-rel-softness*normal)*invK);
                Impulse(n*(value-normal));normal=value;
                Vector3 dv=Relative;
                var vt=dv-n*Vector3.Dot(n,dv);
                var trial=tangent;
                float speed=vt.magnitude;
                if(speed>1e-7f)
                {
                    var u=vt/speed;
                    float k=a.Effective(r,u)+(b==null?0:b.Effective(s,u));
                    trial-=vt/k;
                }
                trial-=n*Vector3.Dot(trial,n);
                var next=Vector3.ClampMagnitude(trial,mu*normal);
                Impulse(next-tangent);tangent=next;
                // Finite soft pad: static torsional friction about the patch normal,
                // bounded by its load. It can only remove relative spin.
                if(kind==Floor&&patch>0)
                {
                    // Bounded rolling resistance for the rubber ball on the flat tray.
                    var w=a.Omega;
                    var tangentSpin=w-n*Vector3.Dot(w,n);
                    var damped=Vector3.ClampMagnitude(rolling-tangentSpin/Vector3.Dot(n,a.InverseInertia(n)),patch*mu*normal);
                    a.angularMomentum+=damped-rolling;rolling=damped;
                }
                else if(patch>0)
                {
                    float maximum=patch*mu*normal;
                    float valueSpin=Clamp(spin-Vector3.Dot(a.Omega-angularVelocity,n)/Vector3.Dot(n,a.InverseInertia(n)),-maximum,maximum);
                    a.angularMomentum+=n*(valueSpin-spin);spin=valueSpin;
                }
            }
        }
        public const int Floor=0,Rail=1,Peer=2,Hand=3;
        readonly Contact[] patches=new Contact[128];
        readonly SurfaceHit[] hits=new SurfaceHit[4];
        int count;
        bool hasPad;
        public void Begin(){count=0;hasPad=false;}
        public void Add(MovingSolid a,SolidPose other,int kind,float mu,float dt,
            MovingSolid b=null,int digit=-1,Vector3 external=default,float patch=0)
        {
            bool pad=kind==Hand;
            int n=SolidGeometry.Contacts(a.pose,other,pad?0:.00003f,hits);
            for(int i=0;i<n;i++)AddPoint(a,other,hits[i],kind,mu,dt,b,digit,external,patch);
        }
        public void AddPoint(MovingSolid a,SolidPose other,SurfaceHit hit,int kind,float mu,float dt,
            MovingSolid b=null,int digit=-1,Vector3 external=default,float patch=0,bool padHit=false,Vector3 angularVelocity=default)
        {
                bool pad=kind==Hand;
                if(count>=patches.Length)throw new InvalidOperationException("Too many contact points");
                hasPad|=padHit;
                ref var c=ref patches[count++];
                c=new Contact{a=a,b=b,r=hit.point-a.pose.p,s=hit.point-other.p,n=hit.normal,
                    kind=kind,digit=digit,mu=mu,external=external,patch=patch,padHit=padHit,angularVelocity=angularVelocity};
                float k=a.Effective(c.r,c.n)+(b==null?0:b.Effective(c.s,c.n));
                if(pad)
                {
                    const float spring=1700,damper=5;
                    float d=dt*spring+damper;
                    c.softness=1/(dt*d);c.bias=Min(.7f,-hit.gap*spring/d);
                }
                else
                {
                    float incoming=-Vector3.Dot(c.Relative,c.n);
                    float restitution=kind==Peer?.62f:kind==Rail?.4f:.15f;
                    float rebound=incoming>.15f?restitution*incoming:0;
                    c.bias=Max(rebound,Min(.45f,.18f*Max(0,-hit.gap-.000015f)/dt));
                }
                c.invK=1/(k+c.softness);
                depth=Max(depth,-hit.gap);
        }
        float depth;
        public void Solve(SolidFrame frame,MovingSolid primary)
        {
            frame.pen=Max(frame.pen,depth);depth=0;
            for(int j=0;j<(hasPad?36:12);j++)
                for(int k=0;k<count;k++)patches[(j&1)==0?k:count-1-k].Resolve();
            for(int k=0;k<count;k++)
            {
                ref var c=ref patches[k];
                if(c.normal<1e-10f)continue;
                if(c.kind==Floor&&c.a==primary)frame.ground=true;
                if(c.kind==Rail)frame.wall=true;
                if(c.kind==Peer)frame.peer=true;
                if(c.kind!=Hand)continue;
                Vector3 impulse=c.n*c.normal+c.tangent;
                frame.impulse+=impulse;frame.twist+=Vector3.Cross(c.r,impulse)+c.n*c.spin;
                frame.loads[c.digit]+=c.normal;
                frame.mask|=1<<c.digit;
                if(c.padHit)frame.padMask|=1<<c.digit;
            }
        }
    }
}
