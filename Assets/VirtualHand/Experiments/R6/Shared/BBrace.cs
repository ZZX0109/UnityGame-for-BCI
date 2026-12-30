using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Integration
{
    // All dimensions below are for visual proxies in metres. Pins are generated about
    // the calibrated joint axes, not about the mesh bounds. No writes to source bones.
    public sealed class BBrace : IDisposable
    {
        readonly Transform fore,wrist,mcp,pip,dip;
        readonly Quaternion wristBasis,armBasis;
        readonly Vector3 axis0,axis1;
        readonly List<Transform> parts=new List<Transform>();
        readonly List<MeshRenderer> renderers=new List<MeshRenderer>();
        readonly List<bool> marks=new List<bool>();
        readonly Transform root;
        readonly List<Transform> bars=new List<Transform>();
        readonly List<Vector3> vertices=new List<Vector3>();
        readonly Material steel,teal,ink,gold,signal;
        readonly Mesh plate,pin,cuff;
        int next;
        public float GapMm{get;private set;}
        public float Angle{get;private set;}
        public float DriftMm{get;private set;}
        public Vector3 Hub{get;private set;}
        public Vector3 IndexPin{get;private set;}
        public Vector3 EndPin{get;private set;}
        public Vector3 DistalPin{get;private set;}
        readonly Vector3 mountLocal;
        public float HeightMm=23;
        public float CuffOffsetMm=0;
        static Material Finish(Color c,float metallic,float gloss)
        {
            var material=new Material(Resources.Load<Shader>("BWearStudio")){color=c};
            material.SetFloat("_Metallic",metallic);
            material.SetFloat("_Glossiness",gloss);
            return material;
        }

        // Sweep a chamfered rectangle, a round axle or a split annular band along Z.
        internal static Mesh Section(int shape,int segments=40,int bevel=4)
        {
            var loop=new List<Vector2>();
            if(shape==0)
            {
                for(int corner=0;corner<4;corner++)
                for(int j=0;j<=bevel;j++)
                {
                    float t=(corner+j/(float)bevel)*Mathf.PI*.5f;
                    var center=new Vector2(corner==0||corner==3?.38f:-.38f,corner<2?.38f:-.38f);
                    loop.Add(center+new Vector2(Mathf.Cos(t),Mathf.Sin(t))*.12f);
                }
            }
            else if(shape==1)
            {
                for(int j=0;j<40;j++)
                {
                    float t=j*Mathf.PI/20;loop.Add(new Vector2(Mathf.Cos(t),Mathf.Sin(t))*.5f);
                }
            }
            else
            {
                for(int j=0;j<=segments;j++)
                {
                    float t=(-55+290*j/(float)segments)*Mathf.Deg2Rad;loop.Add(new Vector2(Mathf.Cos(t),Mathf.Sin(t))*.5f);
                }
                for(int j=segments;j>=0;j--)loop.Add(loop[j]*.875f);
            }
            var v=new List<Vector3>();var triangles=new List<int>();
            void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {
                int i=v.Count;v.Add(a);v.Add(b);v.Add(c);v.Add(d);
                triangles.AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
            }
            Vector3 P(int i,float z)=>new Vector3(loop[i].x,loop[i].y,z);
            for(int i=0;i<loop.Count;i++)
            {
                int j=(i+1)%loop.Count;
                Quad(P(i,-.5f),P(j,-.5f),P(j,.5f),P(i,.5f));
            }
            for(int side=-1;side<=1;side+=2)
            {
                float z=side*.5f;
                int n=shape==2?segments:loop.Count;
                for(int i=0;i<n;i++)
                {
                    int j=(i+1)%loop.Count;
                    Vector3 a=P(i,z),b=P(j,z);
                    Vector3 c=shape==2?P(2*segments+1-j,z):Vector3.forward*z;
                    Vector3 d=shape==2?P(2*segments+1-i,z):c;
                    if(side==1)Quad(a,b,c,d);else Quad(d,c,b,a);
                }
            }
            var mesh=new Mesh{name="B · 代理件截面"};
            mesh.SetVertices(v);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
            return mesh;
        }
        public BBrace(Transform parent,Transform forearm,Transform palm,Transform index,
            Transform middle,Transform distal,Quaternion zero)
        {
            root=parent;fore=forearm;wrist=palm;mcp=index;pip=middle;dip=distal;
            mountLocal=fore.InverseTransformPoint(wrist.position);
            wristBasis=Quaternion.Inverse(wrist.rotation)*zero;
            armBasis=Quaternion.Inverse(fore.rotation)*Quaternion.LookRotation(wrist.position-fore.position,zero*Vector3.up);
            axis0=mcp.InverseTransformDirection(zero*Vector3.right);
            axis1=pip.InverseTransformDirection(zero*Vector3.right);
            steel=Finish(new Color(.78f,.85f,.9f),.36f,.54f);
            teal=Finish(new Color(.025f,.53f,.57f),.28f,.58f);
            ink=Finish(new Color(.087f,.135f,.19f),.18f,.36f);
            gold=Finish(new Color(1,.59f,.11f),.35f,.48f);
            signal=Finish(new Color(1,.2f,.08f),0,.4f);
            plate=Section(0);pin=Section(1);cuff=Section(2);
        }
        Transform Part(string label,Mesh mesh,Material mat,Vector3 pos,Quaternion rot,Vector3 size,bool inspect=false)
        {
            if(next==parts.Count)
            {
                var go=new GameObject(label){layer=BWearPreview.Layer};
                go.transform.SetParent(root,false);
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var rend=go.AddComponent<MeshRenderer>();rend.sharedMaterial=mat;rend.enabled=false;
                if(label=="P09 · 浮动导杆"||label=="P10 · 食指近节"||label=="中节随动")bars.Add(go.transform);
                parts.Add(go.transform);renderers.Add(rend);marks.Add(inspect);
            }
            var t=parts[next++];t.SetPositionAndRotation(pos,rot);t.localScale=size;
            return t;
        }
        void Bar(string id,Vector3 a,Vector3 b,Vector3 up,float width,float thick,Material mat)
        {
            Part(id,plate,mat,(a+b)*.5f,Quaternion.LookRotation(b-a,up),new Vector3(width,thick,(b-a).magnitude));
        }
        void Axle(string id,Vector3 center,Vector3 axis,float radius,float depth)
        {
            var q=Quaternion.FromToRotation(Vector3.forward,axis);
            Part(id,pin,ink,center,q,new Vector3(radius,radius,depth));
            for(int i=-1;i<=1;i+=2)
            {
                var face=center+axis*i*depth*.5f;
                Part("垫圈",pin,gold,face,q,new Vector3(.78f*radius,.78f*radius,.0015f));
                Part("轴心",pin,steel,face+axis*i*.0009f,q,new Vector3(.42f*radius,.42f*radius,.001f));
            }
            Part("检查 · 铰轴",pin,signal,center,q,new Vector3(.0016f,.0016f,depth+.024f),true);
        }
        public void Visible(bool visible,bool inspect)
        {
            for(int j=0;j<renderers.Count;j++)renderers[j].enabled=visible&&(!marks[j]||inspect);
        }
        public void Follow()
        {
            next=0;
            var arm=fore.rotation*armBasis;
            var hand=wrist.rotation*wristBasis;
            var w=wrist.position;
            var along=arm*Vector3.forward;var top=arm*Vector3.up;
            var up=hand*Vector3.up;var right=hand*Vector3.right;var fwd=hand*Vector3.forward;
            var shift=along*(CuffOffsetMm*.001f);
            var mount=fore.TransformPoint(mountLocal);
            var band=mount+shift-along*.09f;
            var socket=mount+shift-along*.023f;
            Part("P01 · 前臂固定环",cuff,ink,band,arm,new Vector3(.091f,.083f,.046f));
            Part("P02 · 前臂锁带",cuff,teal,band,arm,new Vector3(.094f,.085f,.024f));
            var support=Part("P03 · 腕托",cuff,steel,socket,arm,new Vector3(.077f,.067f,.027f));
            Part("腕托衬垫",cuff,ink,socket,arm,new Vector3(.071f,.061f,.032f));
            Bar("P04 · 近端脊架",band+top*.045f,socket+top*.036f,top,.033f,.009f,steel);
            Bar("近端嵌条",band+top*.050f,socket+top*.041f,top,.011f,.002f,teal);
            Hub=mount+top*.035f;
            Bar("P05 · 腕铰座",socket+top*.036f,Hub,top,.022f,.009f,ink);
            Axle("P06 · 腕铰",Hub,arm*Vector3.right,.017f,.033f);
            var basePin=w+up*.032f+fwd*.03f;
            Bar("P07 · 腕桥",Hub,basePin,up,.021f,.008f,teal);
            var cover=w+up*.027f+fwd*.05f;
            Part("P08 · 掌背板",plate,steel,cover,hand,new Vector3(.067f,.007f,.058f));
            Part("背板嵌件",plate,teal,cover+up*.004f,hand,new Vector3(.041f,.003f,.047f));
            for(int j=0;j<3;j++)
                Part("散热槽",plate,ink,cover+up*.0057f+fwd*(j-1)*.008f,hand,new Vector3(.022f,.001f,.003f));
            var a=mcp.position;var b=pip.position;var c=dip.position;
            var x=mcp.TransformDirection(axis0);var y=pip.TransformDirection(axis1);
            var n=Vector3.Cross(b-a,x).normalized;
            var n2=Vector3.Cross(c-b,y).normalized;
            float h=.001f*HeightMm;
            IndexPin=a+h*n;
            // A sliding guide seats the PIP hole on the outer angular bisector.
            // Limit travel before the two segment normals approach opposition.
            var bisector=(n+n2).normalized;
            float travel=h/Mathf.Max(.8f,Vector3.Dot(n,bisector));
            EndPin=b+bisector*travel;
            var anchor=cover-right*.024f+fwd*.018f+up*.006f;
            Bar("P09 · 浮动导杆",anchor,IndexPin,up,.012f,.006f,ink);
            Bar("P10 · 食指近节",IndexPin,EndPin,n,.012f,.005f,teal);
            Bar("指背刻线",IndexPin+.003f*n,EndPin+.003f*n,n,.003f,.001f,steel);
            Axle("MCP 孔",IndexPin,x,.013f,.015f);
            Axle("PIP 孔",EndPin,y,.012f,.014f);
            var distal=DistalPin=Vector3.Lerp(b,c,.68f)+n2*h;
            Bar("中节随动",EndPin,distal,n2,.009f,.004f,steel);
            Part("指套",cuff,teal,distal-n2*h,Quaternion.LookRotation(c-b,n2),new Vector3(.025f,.024f,.011f));
            Bar("指套座",distal,distal-n2*(h-.011f),c-b,.008f,.007f,ink);
            float Gap(Vector3 u,Vector3 v,Vector3 p,Vector3 q)=>
                BHandRig.Distance(u,v,p,q,out _,out _)-.009f-.003f;
            GapMm=1000*Mathf.Min(Mathf.Min(Gap(IndexPin,EndPin,a,b),Gap(IndexPin,EndPin,b,c)),
                Mathf.Min(Gap(EndPin,distal,a,b),Gap(EndPin,distal,b,c)));
            Angle=Vector3.SignedAngle(b-a,c-b,x);
            DriftMm=1000*Vector3.Distance(support.position-shift+along*.023f,w);
        }
#if UNITY_EDITOR
        // Snapshots in metres for offline surface checks, with no writable handles.
        public int BarCount=>bars.Count;
        public void BarBox(int index,out Matrix4x4 worldToBar,out Vector3 halfSize)
        {
            Transform bar=bars[index];
            worldToBar=Matrix4x4.TRS(bar.position,bar.rotation,Vector3.one).inverse;
            halfSize=bar.lossyScale*.5f;
        }
#endif
        // Distances from baked skin vertices to oriented boxes enclosing the three
        // index bars. A negative sample is retained. Unmeasured joints and surfaces
        // are not inferred to be clear from this diagnostic.
        public float SkinBoxGap(Mesh mesh,Matrix4x4 skinToWorld)
        {
            mesh.GetVertices(vertices);
            float min=float.PositiveInfinity;
            foreach(var bar in bars)
            {
                Matrix4x4 map=bar.worldToLocalMatrix*skinToWorld;
                var scale=bar.lossyScale;
                foreach(var point in vertices)
                {
                    var p=map.MultiplyPoint3x4(point);
                    float x=(Mathf.Abs(p.x)-.5f)*scale.x;
                    float y=(Mathf.Abs(p.y)-.5f)*scale.y;
                    float z=(Mathf.Abs(p.z)-.5f)*scale.z;
                    float max=Mathf.Max(x,Mathf.Max(y,z));
                    if(max>=min)continue;
                    if(max<=0)min=max;
                    else
                    {
                        var v=new Vector3(Mathf.Max(x,0),Mathf.Max(y,0),Mathf.Max(z,0));
                        min=Mathf.Min(min,v.magnitude);
                    }
                }
            }
            return 1000*min;
        }
        public void Dispose()
        {
            foreach(var o in new UnityEngine.Object[]{plate,pin,cuff,steel,ink,gold,teal,signal})BWearPreview.Release(o);
        }
    }
}
