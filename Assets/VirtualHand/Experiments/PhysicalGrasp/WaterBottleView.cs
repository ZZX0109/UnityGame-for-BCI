using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;
namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Lathed profile adapted for the measured grip and independent threaded lid.
    // Reference: Microsoft WaterBottle, CC0, KhronosGroup/glTF-Sample-Assets.
    internal sealed class WaterBottleView
    {
        readonly List<Object> owned=new List<Object>();
        public void Dispose(){foreach(var asset in owned)if(asset)Object.Destroy(asset);}
        Material Finish(Color color,float smooth=.35f,float metallic=.05f)
        {
            var m=new Material(Shader.Find("Standard")){color=color};
            m.SetFloat("_Glossiness",smooth);m.SetFloat("_Metallic",metallic);
            owned.Add(m);return m;
        }
        static Vector2 Row(float height,float radius)=>new Vector2(height,radius);
        void Solid(BilateralProp prop,params Vector2[] rows)
        {
            const int sides=24;
            var points=new List<Vector3>();var indices=new List<int>();
            for(int k=0;k<rows.Length;k++){
                rows[k]*=.001f;
                for(int i=0;i<sides;i++){
                    float a=i*(2*Mathf.PI/sides);
                    points.Add(new Vector3(Mathf.Cos(a)*rows[k].y,rows[k].x,Mathf.Sin(a)*rows[k].y));
                    if(k==0)continue;
                    int v=(k-1)*sides+i,w=(k-1)*sides+(i+1)%sides;
                    indices.AddRange(new[]{v,v+sides,w,w,v+sides,w+sides});
                }
            }
            var mesh=new Mesh{name=prop.Name+" solid profile"};
            mesh.SetVertices(points);mesh.SetTriangles(indices,0);owned.Add(mesh);
            var collider=(MeshCollider)prop.Collider;
            collider.transform.localScale=Vector3.one;
            collider.sharedMesh=mesh;
            prop.Root.GetComponent<GraspGeometryTarget>().SolidProfile=rows;
        }
        void Turn(Transform parent,string name,Material finish,bool ribbed,params Vector2[] rows)
        {
            const int n=128;
            var points=new List<Vector3>();var tri=new List<int>();
            for(int k=0;k<rows.Length;k++)
            for(int i=0;i<n;i++)
            {
                float angle=i*2*Mathf.PI/n;
                float r=rows[k].y;
                if(ribbed && r>=24 && i%4==0)r-=.85f;
                points.Add(new Vector3(r*Mathf.Cos(angle),rows[k].x,r*Mathf.Sin(angle))*.001f);
                if(k>0){
                    int a=(k-1)*n+i,b=(k-1)*n+(i+1)%n;
                    tri.AddRange(new[]{a,a+n,b,b,a+n,b+n});
                }
            }
            var mesh=new Mesh{name=name};mesh.SetVertices(points);mesh.SetTriangles(tri,0);mesh.RecalculateNormals();
            owned.Add(mesh);
            var piece=new GameObject(name);piece.transform.SetParent(parent,false);
            piece.AddComponent<MeshFilter>().sharedMesh=mesh;piece.AddComponent<MeshRenderer>().sharedMaterial=finish;
        }
        LiquidPlane fill,source;
        public void Levels(float received,float remaining)
        {
            fill?.Set(received);source?.Set(remaining);
        }
        // Integrate circular segments at equal axial intervals. Plane heights
        // are measured from the inner floor, projected onto gravity-up.
        static float Volume(float cosine,float sine,float level,float radius,float height)
        {
            const int n=32;
            float area=Mathf.PI*radius*radius;
            if(sine<.0001f)return area*1000*Mathf.Clamp(cosine>0?level:height+level,0,height);
            float sum=0;
            for(int i=0;i<n;i++){
                float x=(level-cosine*height*((i+.5f)/n))/(sine*radius);
                if(x>=1)sum+=Mathf.PI;
                else if(x> -1)sum+=Mathf.Acos(-x)+x*Mathf.Sqrt(1-x*x);
            }
            return 1000*sum*radius*radius*height/n;
        }
        internal static float VolumeBelowLip(float cosine,float radius,float height)
        {
            if(cosine<=0)return 0;
            float sine=Mathf.Sqrt(Mathf.Max(0,1-cosine*cosine));
            return Volume(cosine,sine,cosine*height-sine*radius,radius,height);
        }
        sealed class LiquidPlane
        {
            const int Segments=48;
            const float Height=.185f, Radius=.042f;
            readonly Vector3[] vertices=new Vector3[2*(Segments+1)];
            readonly Mesh mesh;
            readonly Transform root;
            readonly MeshRenderer renderer;
            float last=-1;
            Vector3 previous;
            public LiquidPlane(WaterBottleView owner,Transform parent,Material finish)
            {
                root=parent;
                var surface=new GameObject("Milk surface");surface.transform.SetParent(root,false);
                mesh=new Mesh{name="Gravity level"};mesh.MarkDynamic();owner.owned.Add(mesh);
                var indices=new int[6*Segments];
                for(int j=0;j<Segments;j++){
                    int a=2*j,k=6*j;
                    indices[k]=a;indices[k+1]=a+2;indices[k+2]=a+1;
                    indices[k+3]=a+1;indices[k+4]=a+2;indices[k+5]=a+3;
                }
                mesh.vertices=vertices;mesh.triangles=indices;
                surface.AddComponent<MeshFilter>().sharedMesh=mesh;
                renderer=surface.AddComponent<MeshRenderer>();renderer.sharedMaterial=finish;
            }
            public void Set(float litres)
            {
                Vector3 up=root.InverseTransformDirection(-Physics.gravity.normalized);
                if(last==litres && (previous-up).sqrMagnitude<1e-8f)return;
                last=litres;previous=up;
                renderer.enabled=litres>.00001f && up.sqrMagnitude>.99f;
                if(!renderer.enabled)return;
                var radial=Vector3.ProjectOnPlane(up,Vector3.up);
                float c=up.y,s=radial.magnitude;
                radial=s<.0001f?Vector3.right:radial/s;
                Vector3 across=Vector3.Cross(Vector3.up,radial);
                float lo=Mathf.Min(0,c*Height)-s*Radius,hi=Mathf.Max(0,c*Height)+s*Radius;
                for(int i=0;i<15;i++){
                    float mid=(lo+hi)*.5f;
                    if(Volume(c,s,mid,Radius,Height)<litres)lo=mid;else hi=mid;
                }
                // Intersect the horizontal plane with both end caps and the side wall.
                float level=(lo+hi)*.5f;
                float start=-1,end=1;
                if(s>.00001f){start=(c*level-Height)/s;end=c*level/s;}
                if(Mathf.Abs(c)>.00001f){
                    float a=(-Radius-s*level)/c,b=(Radius-s*level)/c;
                    start=Mathf.Max(start,Mathf.Min(a,b));end=Mathf.Min(end,Mathf.Max(a,b));
                }
                for(int i=0;i<=Segments;i++){
                    float t=Mathf.Lerp(start,end,.5f-.5f*Mathf.Cos(Mathf.PI*i/Segments));
                    float x=s*level+c*t,y=c*level-s*t;
                    var centre=radial*x+Vector3.up*(y-.091f);
                    var width=across*Mathf.Sqrt(Mathf.Max(0,Radius*Radius-x*x));
                    vertices[2*i]=centre-width;vertices[2*i+1]=centre+width;
                }
                mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateBounds();
            }
        }
        static Transform Surface(BilateralProp item)
        {
            foreach(var r in item.Root.GetComponentsInChildren<Renderer>(true))r.enabled=false;
            return item.Root.transform;
        }
        static void Box(Transform parent,Vector3 size,Vector3 position,Material m)
        {
            var part=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent,false);
            part.transform.localScale=size*.001f;part.transform.localPosition=position*.001f;
            part.GetComponent<Renderer>().sharedMaterial=m;
        }
        Transform Liquid(Transform parent,Material material,float radius)
        {
            var disk=new GameObject("Liquid surface").transform;
            disk.SetParent(parent,false);
            Turn(disk,"Meniscus",material,false,Row(.6f,radius),Row(0,radius-1),Row(0,0));
            return disk;
        }
        public WaterBottleView(BilateralTaskSuite suite,BilateralTaskId task)
        {
            var enamel=Finish(new Color(.92f,.85f,.70f),.39f);
            var teal=Finish(new Color(.10f,.46f,.49f),.46f);
            var navy=Finish(new Color(.055f,.14f,.23f),.38f);
            var brass=Finish(new Color(.94f,.69f,.32f),.50f,.25f);
            var cream=Finish(new Color(.99f,.97f,.89f),.22f);
            if(task==BilateralTaskId.PourMilk)
            {
                var glass=Surface(suite.Cup);
                Turn(glass,"Glazed tumbler",teal,false,Row(-94,0),Row(-94,39),Row(-92,43),Row(-88,44),Row(-60,45),
                    Row(91,45),Row(93,44.7f),Row(94,43.5f),Row(94,42.7f),Row(92,42),Row(-90,42),Row(-91,0));
                Turn(glass,"Rim",enamel,false,Row(80,45.1f),Row(91,45.1f),Row(94,44),Row(94.2f,42.4f),Row(91,41.95f));
                Turn(glass,"Foot ring",navy,false,Row(-91,43.7f),Row(-87,44.1f),Row(-82,44.4f));
                var jug=Surface(suite.Jug);
                Turn(jug,"Porcelain milk carafe",cream,false,Row(-94,0),Row(-94,40),Row(-93,43),Row(-89,45),
                    Row(58,45),Row(65,44),Row(75,40),Row(82,40),Row(92,45),Row(94,44),Row(94,42),
                    Row(82,37),Row(74,37),Row(59,42),Row(-91,42),Row(-91,0));
                Turn(jug,"Cobalt glaze",navy,false,Row(65,44.2f),Row(75,40.2f),Row(82,40.2f),Row(93,45.6f),Row(94.2f,44),Row(94.2f,42));
                Turn(jug,"Blue line",navy,false,Row(52,45.1f),Row(55,45.1f));
                Turn(jug,"Blue foot",navy,false,Row(-91,44.3f),Row(-88,45.2f),Row(-82,45.2f));
                fill=new LiquidPlane(this,glass,cream);
                source=new LiquidPlane(this,jug,cream);
            }
            if(task==BilateralTaskId.CapPen)
            {
                var barrel=Surface(suite.Pen);
                Solid(suite.Pen,Row(-70,.12f),Row(-69,.8f),Row(-61,3.3f),Row(-53,5.5f),Row(-51,6),Row(65,6),Row(70,4));
                var cap=Surface(suite.Cap);
                Turn(barrel,"Lacquer barrel",navy,false,Row(-53,5),Row(-51,6),Row(65,6),Row(68,5.7f),Row(70,4),Row(70,0));
                Turn(barrel,"Nib",brass,false,Row(-70,0),Row(-69,.8f),Row(-65,1),Row(-61,3.2f),Row(-54,5),Row(-52,5.5f),Row(-51,5.8f));
                Turn(barrel,"Trim",brass,false,Row(60,6.1f),Row(63,6.1f));
                Turn(barrel,"Grip",teal,false,Row(-50,6.05f),Row(-22,6.05f));
                Turn(cap,"Cap",teal,false,Row(-25,0),Row(-25,6),Row(-23,8),Row(24,8),Row(25,7.8f),Row(25,7),Row(-24,7),Row(-24,0));
                Turn(cap,"Cap rim",brass,false,Row(19,8.1f),Row(24,8.1f),Row(25.1f,7.8f),Row(25.1f,7));

            }
            if(task==BilateralTaskId.CarryTray)
            {
                var t=Surface(suite.Tray);
                var timber=Finish(new Color(.64f,.36f,.18f),.25f);
                var rail=Finish(new Color(.34f,.155f,.082f),.32f);
                var tex=new Texture2D(256,128,TextureFormat.RGB24,true);
                for(int y=0;y<128;y++)for(int x=0;x<256;x++){
                    float grain=Mathf.PerlinNoise(x*.022f,y*.33f+Mathf.Sin(x*.06f+y*.035f));
                    tex.SetPixel(x,y,Color.white*(.68f+.32f*grain));
                }
                tex.Apply(true,true);owned.Add(tex);timber.mainTexture=tex;
                Box(t,1000*BilateralTaskSuite.BoardSize,Vector3.zero,timber);
                foreach(int sign in new[]{-1,1}){
                    Box(t,1000*BilateralTaskSuite.RailSize,1000*BilateralTaskSuite.RailAt(sign),rail);
                    Box(t,1000*BilateralTaskSuite.LipSize,1000*BilateralTaskSuite.LipAt(sign),rail);
                }
                var cup=Surface(suite.CupOnTray);
                Turn(cup,"Tea cup",enamel,false,Row(-45,0),Row(-45,24),Row(-41,24),Row(-38,28),Row(-31,30),Row(40,30),Row(45,29),Row(45,27),Row(-39,26),Row(-40,0));
                Turn(cup,"Painted band",teal,false,Row(24,30.15f),Row(34,30.15f));
                Turn(cup,"Accent line",brass,false,Row(18,30.1f),Row(20,30.1f));
                Liquid(cup,Finish(new Color(.45f,.18f,.068f),.6f),26.8f).localPosition=Vector3.up*.024f;
            }
        }
        public WaterBottleView(BilateralProp body,BilateralProp lid)
        {
            var shell=Finish(new Color(.085f,.49f,.55f),.42f,.18f);
            var silver=Finish(new Color(.81f,.87f,.90f),.55f,.38f);
            var dark=Finish(new Color(.07f,.135f,.19f),.23f);
            var marker=Finish(new Color(1f,.68f,.22f));
            var b=new GameObject("Flask").transform;b.SetParent(body.Root.transform,false);b.localPosition=Vector3.zero;var c=lid.Root.transform;
            body.Root.GetComponentInChildren<Renderer>().enabled=false;
            Solid(body,Row(-75,41),Row(-71,45),Row(51,45),Row(62,43),Row(72,35),Row(81,22),Row(93,21));
            c.GetComponentInChildren<Renderer>().enabled=false;
            Turn(b,"Bottle",shell,false,Row(-75,0),Row(-75,41),Row(-74,43),Row(-71,44.8f),Row(-68,45),
                Row(51,45),Row(56,44.7f),Row(62,43),Row(67,40),Row(72,35),Row(78,26),Row(81,22),Row(87,21),Row(89,19),Row(85,18),Row(78,18));
            Turn(b,"Base rim",silver,false,Row(-72,44),Row(-71,45),Row(-69,45.2f),Row(-63,45.2f),Row(-62,45));
            var neck=new GameObject("Neck").transform;neck.SetParent(b,false);neck.localPosition=Vector3.up*.018f;Turn(neck,"Threaded neck",silver,false,Row(65,21),Row(66,22),Row(68,22),Row(69,20),Row(73,20),Row(74,21),Row(75,21),Row(75,17),Row(60,17));
            Turn(b,"Opening",dark,false,Row(78,18),Row(60,0));
            Turn(c,"Knurled lid",dark,true,Row(-7,21),Row(-7,24),Row(-6,25),Row(5,25),Row(7,23),Row(7,0));
            Turn(c,"Brushed insert",silver,false,Row(7,18),Row(7.4f,17),Row(7.4f,0));
            var tab=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(tab.GetComponent<Collider>());
            tab.name="Lid alignment mark";tab.transform.SetParent(c,false);
            tab.transform.localScale=new Vector3(.004f,.001f,.013f);
            tab.transform.localPosition=new Vector3(0,.0076f,.014f);
            tab.GetComponent<Renderer>().sharedMaterial=marker;
        }
    }
}
