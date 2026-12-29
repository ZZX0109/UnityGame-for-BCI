using UnityEngine;
using Ring = Neuralife.Wheelchair.E50ModelMesh.Ring;

namespace Neuralife.Wheelchair
{
    public sealed partial class E50Model
    {
        MeshFilter[] wheelFilters;
        Mesh[] fullWheels, distantWheels;
        WheelchairProfile indoorProfile;
        public bool DistantWheels { get; private set; }

        // Only the indoor rig opts in. Exported, unmounted and inspection
        // meshes always keep their original vertex order and baked shading.
        void LateUpdate()
        {
            if(indoorProfile==null) return;
            var camera=Camera.main;
            if(camera) UpdateWheelDetail(Vector3.Distance(camera.transform.position,transform.position));
        }

        // Choose once at the camera centre, not independently for each eye.
        public void UpdateWheelDetail(float metres)
        {
            if(indoorProfile==null) return;
            bool distant=metres>=(DistantWheels ? 4f : 5f);
            if(DistantWheels==distant) return;
            if(wheelFilters==null)
            {
                var rig=GetComponent<OrbitRig>();
                wheelFilters=new MeshFilter[4];
                fullWheels=new Mesh[4];
                distantWheels=new Mesh[4];
                for(int i=0;i<4;i++)
                {
                    var anchor=i<2 ? rig.drives[i] : rig.rollers[i-2];
                    wheelFilters[i]=anchor.GetComponent<MeshFilter>();
                    fullWheels[i]=wheelFilters[i].sharedMesh;
                    distantWheels[i]=FarWheel(indoorProfile,i<2,i%2==0?-1:1,fullWheels[i].name);
                    generated.Add(distantWheels[i]);
                }
            }
            for(int i=0;i<4;i++)
                wheelFilters[i].sharedMesh=distant ? distantWheels[i] : fullWheels[i];
            DistantWheels=distant;
        }

        static Mesh FarWheel(WheelchairProfile p,bool rear,int side,string name)
        {
            var m=new E50ModelMesh();
            float r=rear ? p.radius : p.frontRadius;
            float w=rear ? (p.width-p.track)*.5f : .042f;
            var n=X*side;
            Ring R(float a,float b)=>new Ring(a*w,b*r);
            if(rear)
            {
                // Coarse sidewall and grooves. Keep the crown radius and hub width.
                m.Turn(Vector3.zero,n,Tyre,32,true,R(-.83f,.68f),R(-1,.84f),
                    R(-.61f,.98f),R(-.30f,1),R(.30f,1),R(.61f,.98f),R(1,.84f),R(.83f,.68f));
                for(int j=0;j<24;j++)
                {
                    var q=Quaternion.AngleAxis(j*15,X);
                    m.Rod(q*(Y*(r-.002f)-X*.018f),q*(Y*(r-.002f)+X*.018f),.002f,Tread,6);
                }
            }
            else
            {
                // The same two staggered lanes without individual bolts or end bearings.
                float pitch=r-.020f, span=pitch*Mathf.Tan(Mathf.PI/12)-.005f;
                for(int j=0;j<24;j++)
                {
                    var q=Quaternion.AngleAxis(j*15,X);
                    var c=q*Y*pitch+n*(j%2==0?.021f:-.021f);
                    m.Turn(c,q*Z,Tyre,8,false,new Ring(-span,.013f),new Ring(0,.020f),new Ring(span,.013f));
                    m.Rod(c-q*Y*.032f,c,.006f,WheelBlack,6);
                }
            }
            float edge=rear?.69f:.724f;
            m.Turn(Vector3.zero,n,WheelBlack,28,false,R(-.89f,edge),R(.74f,edge),
                R(.9f,edge-.045f),R(.91f,.29f),R(.98f,.15f));
            m.Rod(n*(.97f*w),n*w,.011f,Lathed,12);
            int count=rear?6:5;
            for(int j=0;j<count;j++)
            {
                var spoke=Quaternion.AngleAxis(360f*j/count,X)*Y;
                m.Rod(spoke*(r*.31f)+n*(.83f*w),spoke*(r*.61f)+n*(.83f*w),
                    .006f,rear?Gunmetal:Pocket,6);
            }
            return m.FinishDistant(name+" far");
        }
    }

    internal sealed partial class E50ModelMesh
    {
        internal Mesh FinishDistant(string name)
        {
            var mesh=new Mesh { name=name };
            mesh.SetVertices(points);
            mesh.SetColors(colours);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
