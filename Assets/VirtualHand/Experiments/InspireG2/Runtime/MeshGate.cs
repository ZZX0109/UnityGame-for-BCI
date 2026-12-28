using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // Triangulated aperture. Swept rigid body boundaries are checked even if
    // neither endpoint overlaps the thin wall. Coordinates below are world SI.
    public sealed class MeshGate
    {
        public const float Front=.143f,Depth=.007f;
        public readonly Vector3[] vertices=new Vector3[16];
        public readonly int[] indices=new int[96];
        readonly MeshSweep wall,load;
        public MeshGate(MeshWorkpiece handle)
        {
            int k=0;
            void Quad(int a,int b,int c,int d)
            {
                indices[k++]=a;indices[k++]=b;indices[k++]=c;
                indices[k++]=a;indices[k++]=c;indices[k++]=d;
            }
            for(int i=0;i<4;i++)
            {
                float x=i==0||i==3?-1:1,z=i<2?-1:1;
                for(int side=0;side<2;side++)
                {
                    float y=Front+side*Depth;
                    vertices[i+side*8]=new Vector3(x*.155f,y,.096f+z*.096f);
                    vertices[i+4+side*8]=new Vector3(x*.043f,y,.100f+z*.041f);
                }
                int j=(i+1)%4;
                Quad(i,j,j+4,i+4);Quad(i+8,i+12,j+12,j+8);
                Quad(i,i+8,j+8,j);Quad(i+4,j+4,j+12,i+12);
            }
            if(handle==null)return; // rendering needs no search trees
            wall=new MeshSweep(vertices,indices);load=new MeshSweep(handle.vertices,handle.indices);
        }

        public static SolidFrame Launch(int profile,float size,Vector3 start,Vector3 velocity,Quaternion rotation,
            Vector3 spin,float seconds)
        {
            if(!(seconds>0&&seconds<=.05f)||!Retarget.Finite(start)||!Retarget.Finite(velocity)||
                !Retarget.Finite(spin)||!(Abs(Quaternion.Dot(rotation,rotation)-1)<.0001f))
                throw new System.ArgumentException("Invalid gate shot");
            var mesh=new MeshWorkpiece(profile,size);
            var body=new MovingSolid(new SolidPose{shape=SolidShape.Mesh,p=start,q=rotation,
                half=MeshWorkpiece.Extent(profile,size)},.024f,mesh.inertia);
            body.v=velocity;
            body.angularMomentum=rotation*Vector3.Scale(Quaternion.Inverse(rotation)*spin,mesh.inertia)*.024f;
            var snapshot=new SolidFrame();
            new MeshGate(mesh).Advance(body,seconds,snapshot);
            snapshot.item=body.pose;snapshot.v=body.v;snapshot.omega=body.Omega;
            return snapshot;
        }

        // Split a step at its first impact, solve the normal impulse at the
        // actual lever arm, then re-query the remaining motion. Never step
        // through unverified space if the iteration cap is reached.
        internal void Advance(MovingSolid body,float dt,SolidFrame f)
        {
            var q=Quaternion.identity;var z=Vector3.zero;
            float remaining=dt;
            for(int iteration=0;iteration<5;iteration++)
            {
                var pose=body.pose;
                Vector3 omega=body.Omega;
                float h=Min(remaining,2f/Max(omega.magnitude,1e-6f));
                var target=pose.p+h*body.v;
                if(Max(pose.p.y,target.y)<Front-pose.half.magnitude)
                {body.Integrate(remaining);return;}
                var rot=Quaternion.AngleAxis(h*Rad2Deg*omega.magnitude,omega.normalized)*pose.q;
                var hit=load.Cast(pose.p,pose.q,target,rot,wall,z,q,z,q);
                f.meshPairs+=hit.checks;
                if(!hit.converged)break;
                if(!hit.hit)
                {
                    body.Integrate(h);remaining-=h;
                    if(remaining<1e-9f)return;
                    continue;
                }
                float used=h*hit.time;
                body.Integrate(used);remaining-=used;
                if(!f.wall)
                {
                    f.firstPoint=hit.point;f.firstNormal=hit.normal;
                    f.impactFraction=1-remaining/dt;
                }
                f.wall=true;f.meshImpacts++;
                Vector3 r=hit.point-body.pose.p;
                float vn=Vector3.Dot(body.Velocity(r),hit.normal);
                if(vn<0)
                {
                    var impulse=hit.normal*(-vn*1.08f/body.Effective(r,hit.normal));
                    body.Apply(impulse,r);f.gateImpulse+=impulse;
                }
                // Micrometre gap slop avoids repeated t=0 queries on the
                // same separating face. Only a contact normal can separate it.
                body.pose.p+=hit.normal*.000002f;
                if(remaining<1e-9f)return;
            }
            f.conservativeStops++;
        }
    }
}
