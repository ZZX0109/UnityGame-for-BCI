using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;
using Object=UnityEngine.Object;
namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Desktop cut: a graspable root, a soft cutting region and independent pieces.
    internal sealed class KitchenCut
    {
        MeshCollider bladeCollider,workpiece;
        Vector3 tailInterior;
        readonly SkinVolumeGuard[] guards={new SkinVolumeGuard(),new SkinVolumeGuard()};
        const float InitialMass=.18f;
        float initialVolume;
        bool soft;
        Quaternion FoodFrame=>food.Rotation*yaw;
        internal Vector3 Axis=>FoodFrame*Vector3.forward;
        readonly BilateralProp food,tool,board;
        readonly Quaternion yaw=Quaternion.Euler(0,55,0);
        readonly Quaternion unroll=Quaternion.Euler(0,0,-80);
        readonly List<GameObject> slices=new List<GameObject>();
        readonly List<SliceContact> sliceContacts=new List<SliceContact>();

        // Thin convex meshes in a stack can lose an edge of the board
        // manifold for a step. Supplement it at actual support vertices.
        // The board is fixed. No position, rotation or ownership is imposed.
        sealed class SliceContact
        {
            readonly Rigidbody body;
            readonly Vector3[] support;
            readonly float skin;
            public SliceContact(Rigidbody rigidbody,MeshCollider hull)
            {
                body=rigidbody;
                skin=hull.contactOffset;
                support=hull.sharedMesh.vertices;
                for(int i=0;i<support.Length;i++)
                    support[i]=hull.transform.localPosition+Vector3.Scale(hull.transform.localScale,support[i]);
            }

            public void Solve(BilateralProp board)
            {
                if(!body || body.IsSleeping() || body.isKinematic)return;
                var dt=Time.fixedDeltaTime;
                var half=board.Size*.5f;
                var n=board.Rotation*Vector3.up;
                var local=Quaternion.Inverse(board.Rotation);
                var rotation=body.rotation;
                var origin=body.position;
                var center=body.worldCenterOfMass;
                var velocity=body.velocity+(body.useGravity?Physics.gravity*dt:Vector3.zero);
                var spin=body.angularVelocity;
                var inertia=body.inertiaTensor;
                if(!(dt>0 && inertia.x>0 && inertia.y>0 && inertia.z>0))return;
                var principal=rotation*body.inertiaTensorRotation;
                var inverse=Quaternion.Inverse(principal);
                var supportPlane=board.Position+n*half.y;
                // Sequential impulses include the angular compliance at a rim.
                // Limit friction by the normal load at that same contact.
                for(int i=0;i<support.Length;i++)
                {
                    var point=origin+rotation*support[i];
                    var v=local*(point-supportPlane);
                    if(v.y>skin || Mathf.Abs(v.x)>half.x || Mathf.Abs(v.z)>half.z)continue;
                    var arm=point-center;
                    var speed=velocity+Vector3.Cross(spin,arm);
                    float desired=v.y>=0 ? -v.y/dt : Mathf.Min(.01f,-.3f*v.y/dt);
                    float delta=desired-Vector3.Dot(n,speed);
                    if(!(delta>0))continue;
                    var torque=Vector3.Cross(arm,n);
                    var t=inverse*torque;
                    var response=principal*new Vector3(t.x/inertia.x,t.y/inertia.y,t.z/inertia.z);
                    float impulse=delta/(1f/body.mass+Vector3.Dot(torque,response));
                    if(!(impulse>0 && float.IsFinite(impulse)))continue;
                    velocity+=n*(impulse/body.mass);
                    spin+=response*impulse;
                    var friction=ManualGraspDesk.SlidingImpulse(velocity+Vector3.Cross(spin,arm),
                        n,arm,principal,inertia,body.mass,board.Profile.dynamicFriction,impulse,out var angular);
                    velocity+=friction/body.mass;
                    spin+=angular;
                    body.AddForceAtPosition(n*impulse+friction,point,ForceMode.Impulse);
                }
            }
        }
        float end,previous,plane;
        bool raised,cutting;
        Vector3 start;
        Quaternion Blade=>tool.Rotation*unroll;
        static readonly Vector3 bladeCenter=Mm(-168,-21,0),bladeHalf=Mm(111,39,2.5f);
        Matrix4x4 BladeWorld=>Matrix4x4.TRS(tool.Position+Blade*bladeCenter,Blade,Vector3.one);
        readonly ElenaSkinContactSampler.SkinSweep otherSweep=new ElenaSkinContactSampler.SkinSweep();
        float Clearance(ElenaSkinContactSampler.SkinSweep sweep,Matrix4x4 delta,float margin)
        {
            float blade=sweep.Box(BladeWorld.inverse*delta,bladeHalf+Vector3.one*margin);
            // Keep a small approach margin for drift between the hand sweep
            // and the rigid-body solve. This is never a grasp contact.
            const float tailMarginM=.0003f;
            return Mathf.Min(blade,sweep.ConvexClearance(workpiece,tailInterior,delta,tailMarginM));
        }
        public void Protect(PhysicalGraspLabDriver lab)
        {
            var left=lab.ManualSampler(SeatedHandSide.Left);
            var right=lab.ManualSampler(SeatedHandSide.Right);
            left.ExtraClearance=(sweep,delta)=>Clearance(sweep,delta,.008f);
            right.ExtraClearance=(sweep,delta)=>Clearance(sweep,delta,.002f);
            bool carrying=false,ready=false;
            var anchor=Matrix4x4.identity;
            var half=bladeHalf+Vector3.one*.008f;
            float limit=0;
            lab.ManualArms.CarriedToolClear=(side,delta,first)=>{
                if(first){
                    carrying=lab.executor.TryGetBinding(tool.Id,out var grip) && grip.Valid && (int)grip.OwnerHand==side;
                    if(!carrying)return true;
                    var other=side==1?left:right;
                    ready=other.TryReadSweepSkin(out var points);
                    if(!ready)return false;
                    otherSweep.Prepare(points);
                    var rotation=grip.DesiredWorldRotationXyzw*unroll;
                    anchor=Matrix4x4.TRS(grip.DesiredWorldPositionM+rotation*bladeCenter,rotation,Vector3.one);
                    limit=otherSweep.Box(BladeWorld.inverse,half);
                }
                return !carrying || (ready && otherSweep.Box((delta*anchor).inverse,half)>=limit);
            };
        }
        public KitchenCut(BilateralProp potato,BilateralProp knife,BilateralProp block)
        {
            food=potato;tool=knife;board=block;
            Build();
        }
        public void Reset()
        {
            SoftCut(false);
            tool.Body.constraints=RigidbodyConstraints.FreezeAll;
            end=.120f;raised=cutting=false;previous=0;
            food.Profile.massKg=food.Body.mass=InitialMass;
            foreach(var s in slices)if(s)Object.Destroy(s);
            slices.Clear();
            sliceContacts.Clear();
            Rebuild();
            initialVolume=Volume(main);
        }
        public bool Clear(ElenaSkinContactSampler hand,long epoch,long revision,int side)
        {
            if(!hand || !hand.TryReadAcceptedSkin(epoch,revision,out var points))return false;
            float margin=side==0?.008f:.002f;
            return guards[side].Clear(hand,points,BladeWorld.inverse,GraspGeometryTarget.SurfaceShape.Box,
                bladeHalf+Vector3.one*margin);
        }
        void SoftCut(bool allow)
        {
            if(allow==soft)return;
            Physics.IgnoreCollision(bladeCollider,workpiece,allow);
            soft=allow;
        }
        public string Tick(bool held,List<float> cuts)
        {
            foreach(var contact in sliceContacts)contact.Solve(board);
            var rel=Quaternion.Inverse(FoodFrame)*(tool.Position-food.Position);
            var edge=tool.Position+Blade*new Vector3(.036f-rel.x,-.060f,0);
            float height=edge.y-board.Position.y-.006f;
            float z=(Quaternion.Inverse(FoodFrame)*(edge-food.Position)).z;
            float thickness=end-z;
            bool valid=held && Mathf.Abs(food.Position.y-board.Position.y-.050f)<.005f &&
                food.Body.velocity.sqrMagnitude<.0016f && Quaternion.Angle(Blade,FoodFrame)<5 &&
                Vector3.Angle(food.Rotation*Vector3.up,Vector3.up)<5 &&
                rel.x>.145f && rel.x<.21f && z>.071f &&
                thickness>=BilateralTaskSuite.SliceMinM && thickness<=BilateralTaskSuite.SliceMaxM;
            if(!valid || Mathf.Abs(previous-height)>.022f || (raised &&
                (Vector3.Distance(start,food.Position)>.004f || Mathf.Abs(plane-z)>.005f)))raised=cutting=false;
            if(valid && height>.079f){raised=true;start=food.Position;plane=z;}
            // Only a verified pass through the soft end may bypass that hull.
            // Keep the blade in the kerf until withdrawn; the grasp root and board stay solid.
            SoftCut(raised || (soft && height<.085f && Mathf.Abs(plane-z)<.005f && held));
            if(raised && height<.060f && height<previous)cutting=true;
            if(cutting && height<previous && height<=.004f && height>=-.004f && cuts.Count<3)
            {
                cuts.Add(thickness);
                Detach(z,end);
                end=z;Rebuild();
                raised=cutting=false;
            }
            previous=height;
            return cuts.Count+" / 3　"+(cuts.Count==3?"完成":!held?"左手握土豆，右手握刀柄":!valid?"对准右端，避开左手":raised?"垂直切至砧板":"抬刀越过土豆");
        }
        static Vector3 Mm(float x,float y,float z)=>new Vector3(x,y,z)*.001f;
        readonly List<Object> assets=new List<Object>();
        Material peel,flesh,wood,steel,edgeMat,grip;
        Mesh main;
        Material Finish(Color tint,float gloss=.2f,float metal=0)
        {
            var m=new Material(Shader.Find("Standard"));
            m.color=tint;m.SetFloat("_Glossiness",gloss);m.SetFloat("_Metallic",metal);
            assets.Add(m);
            return m;
        }
        Texture2D Pattern(bool grain)
        {
            const int n=256;
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,true);
            var pixels=new Color32[n*n];
            var rng=new System.Random(603);
            for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
            {
                float a=Mathf.PerlinNoise(x*.035f,y*.035f);
                float b=Mathf.PerlinNoise(x*.17f,y*.17f);
                float c=grain?.77f+.16f*Mathf.PerlinNoise(x*.014f,y*.37f+a*2)+.07f*Mathf.Sin(y*.42f+a*2)
                    :.54f+.36f*a+.17f*b+(float)rng.NextDouble()*.1f;
                if(!grain && b>.78f)c*=.53f;
                pixels[y*n+x]=new Color(c,c,c);
            }
            tex.SetPixels32(pixels);tex.Apply(true,true);assets.Add(tex);
            return tex;
        }
        static GameObject Part(string name,Transform parent,Vector3 p,Quaternion q)
        {
            var go=new GameObject(name);
            go.transform.SetParent(parent,false);go.transform.localPosition=p;go.transform.localRotation=q;
            return go;
        }
        void Solid(Transform root,PrimitiveType type,Vector3 pos,Vector3 size,Material mat)
        {
            var part=GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(root,false);part.transform.localPosition=pos;part.transform.localScale=size;
            part.GetComponent<Renderer>().sharedMaterial=mat;
        }
        Mesh Surface(Transform root,string name,params Material[] mats)
        {
            var obj=Part(name,root,Vector3.zero,Quaternion.identity);
            var mesh=new Mesh{name=name};
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterials=mats;
            assets.Add(mesh);return mesh;
        }
        void Build()
        {
            peel=Finish(new Color(.94f,.665f,.335f),.12f);peel.mainTexture=Pattern(false);
            flesh=Finish(new Color(1f,.90f,.61f),.18f);
            wood=Finish(new Color(.81f,.566f,.352f));wood.mainTexture=Pattern(true);
            steel=Finish(new Color(.79f,.84f,.88f),.48f,.18f);
            edgeMat=Finish(new Color(.99f,1f,1f),.35f);
            grip=Finish(new Color(.215f,.105f,.065f));grip.mainTexture=wood.mainTexture;
            var plank=board.Root.GetComponentInChildren<Renderer>();
            plank.SetPropertyBlock(null);plank.sharedMaterial=wood;
            var handle=tool.Root.GetComponentInChildren<Renderer>();
            handle.SetPropertyBlock(null);handle.sharedMaterial=grip;
            food.Root.GetComponentInChildren<Renderer>().enabled=false;
            var tuber=Part("Potato",food.Root.transform,Vector3.zero,yaw).transform;
            main=Surface(tuber,"Skin and cut face",peel,flesh);
            workpiece=Part("Tail hull",tuber,Vector3.zero,Quaternion.identity).AddComponent<MeshCollider>();
            workpiece.convex=true;workpiece.contactOffset=.0003f;
            food.Profile.colliders=new[]{food.Collider,workpiece};
            var shaft=tool.Root.transform;
            foreach(float y in new[]{-60f,60f})
                Solid(shaft,PrimitiveType.Cylinder,Mm(0,y,0),Mm(51,3,51),steel);
            foreach(float y in new[]{-36f,0,36f})
                Solid(shaft,PrimitiveType.Sphere,Mm(0,y,0),Mm(10,10,53),steel);
            var blade=Part("Chef knife",shaft,Vector3.zero,unroll).transform;
            var mesh=Surface(blade,"Spine and bevel",steel,edgeMat);
            var verts=new List<Vector3>();var faces=new List<int>();var bevel=new List<int>();
            void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,List<int> indices)
            {
                int i=verts.Count;verts.AddRange(new[]{a,b,c,d});
                indices.AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
            }
            Vector3 Point(float u,int row,float side)
            {
                float tip=Mathf.Pow(Mathf.Max(0,(u-.68f)/.32f),2);
                float top=18-15*u*u, low=-60+63*tip;
                return Mm(-57-222*u,row==2?top:row==1?low+7*(1-tip):low,side*(row==2?2.5f:row==1?1.75f:.15f)*(1-tip));
            }
            for(int k=0;k<40;k++)
            {
                float a=k/40f,b=(k+1)/40f;
                for(int row=0;row<2;row++)
                {
                    var ix=row==0?bevel:faces;
                    Quad(Point(a,row,1),Point(a,row+1,1),Point(b,row+1,1),Point(b,row,1),ix);
                    Quad(Point(a,row,-1),Point(b,row,-1),Point(b,row+1,-1),Point(a,row+1,-1),ix);
                }
                Quad(Point(a,2,1),Point(a,2,-1),Point(b,2,-1),Point(b,2,1),bevel);
            }
            Quad(Point(0,0,-1),Point(0,2,-1),Point(0,2,1),Point(0,0,1),faces);
            mesh.SetVertices(verts);mesh.subMeshCount=2;mesh.SetTriangles(faces,0);mesh.SetTriangles(bevel,1);mesh.RecalculateNormals();
            var rb=tool.Body;
            var col=bladeCollider=blade.gameObject.AddComponent<MeshCollider>();
            col.convex=true;col.sharedMesh=mesh;col.contactOffset=.0003f;
            tool.Profile.colliders=new[]{tool.Collider,col};
            rb.ResetCenterOfMass();rb.ResetInertiaTensor();
        }
        // Sections follow the oblique cutting plane. The left end matches the
        // 44 mm grasp surface, the right end tapers and has a flat resting patch.
        static Vector3 Ring(float z,float a)
        {
            float t=Mathf.SmoothStep(0,1,Mathf.InverseLerp(16,46,z));
            float u=Mathf.SmoothStep(0,1,Mathf.InverseLerp(42,92,z));
            float x=23*t+17*u,y=-8*t+3*u;
            float rr=Mathf.Sqrt(Mathf.Max(0,1936-z*z));
            float tail=Mathf.Clamp01((z-89)/31);
            float r=Mathf.Lerp(rr,39+1.5f*u,Mathf.SmoothStep(0,1,Mathf.InverseLerp(12,26,z)))*Mathf.Sqrt(1-tail*tail);
            float irregular=1+.026f*Mathf.Sin(3*a+z*.02f)+.016f*Mathf.Cos(5*a-z*.09f);
            float arc=Mathf.Sin(Mathf.PI*Mathf.InverseLerp(23,68,z));
            float flank=Mathf.Max(0,Mathf.Cos(a));
            return Mm(x+(1+.08f*t)*r*Mathf.Cos(a)*irregular+5*arc*flank,
                Mathf.Max(-44,y+r*Mathf.Sin(a)*irregular),z);
        }
        static void Shape(Mesh mesh,float lo,float hi)
        {
            const int sides=48;
            int count=Mathf.CeilToInt((hi-lo)/2);
            var vertices=new List<Vector3>();var uv=new List<Vector2>();
            var shell=new List<int>();var ends=new List<int>();
            for(int i=0;i<=count;i++)
            {
                float z=Mathf.Lerp(lo,hi,i/(float)count);
                for(int j=0;j<=sides;j++)
                {
                    int v=vertices.Count;
                    vertices.Add(Ring(z,j*2*Mathf.PI/sides));uv.Add(new Vector2(j/(float)sides,(z+44)/164));
                    if(i>0 && j>0)shell.AddRange(new[]{v-sides-2,v-sides-1,v,v-sides-2,v,v-1});
                }
            }
            for(int dir=-1;dir<=1;dir+=2)
            {
                float z=dir>0?hi:lo;
                if(z<=-44 || z>=120)continue;
                int first=vertices.Count;
                vertices.Add((Ring(z,0)+Ring(z,Mathf.PI))*.5f);uv.Add(Vector2.zero);
                for(int j=0;j<=sides;j++)
                {
                    vertices.Add(Ring(z,j*2*Mathf.PI/sides));uv.Add(Vector2.zero);
                    if(j>0)ends.AddRange(new[]{first,first+j+(dir<0?1:0),first+j+(dir<0?0:1)});
                }
            }
            mesh.Clear();mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.subMeshCount=2;
            mesh.SetTriangles(shell,0);mesh.SetTriangles(ends,1);mesh.RecalculateNormals();
        }
        // The visible mesh can have >800 extreme points. PhysX truncates
        // that hull. Keep the rendering and mass calculation at full resolution
        // and bound collision cooking to 8 x 16 points (<=252 triangular faces).
        static readonly float[] SectionMm={37,58,90,104,113,118};
        static void CookShape(Mesh collider,Mesh visible,float loMm,float hiMm,bool slice=false)
        {
            int n=slice?20:16, down=n/2;
            const float skin=.00004f;
            float floor=Mathf.Max(-.044f,visible.bounds.min.y-skin);
            var z=new List<float>(8){loMm*.001f};
            if(slice)
            {
                // Detached slices get their own sections on actual render rings.
                // Concentrate samples near the tapered tip without exceeding 120 points.
                int count=Mathf.CeilToInt((hiMm-loMm)/2);
                for(int j=1;j<5;j++)
                {
                    float t=1-j/5f;
                    int k=Mathf.RoundToInt((1-(hiMm>=119.99f?Mathf.Pow(t,1.45f):t))*count);
                    float depth=Mathf.Lerp(loMm,hiMm,k/(float)count)*.001f;
                    if(k<count && depth>z[z.Count-1])z.Add(depth);
                }
            }
            else foreach(float mm in SectionMm)
                if(mm>loMm+.5f && mm<hiMm-.5f)z.Add(mm*.001f);
            z.Add(hiMm*.001f);
            var normal=new Vector2[n];
            var support=new float[n*z.Count];
            var pad=new float[support.Length];
            for(int j=0;j<n;j++)
            {
                float a=2*Mathf.PI*j/n;
                normal[j]=new Vector2(-Mathf.Sin(a),Mathf.Cos(a));
            }
            for(int i=0;i<z.Count;i++)
            {
                for(int j=0;j<n;j++)support[n*i+j]=float.NegativeInfinity;
                for(int k=0;k<48;k++)
                {
                    Vector2 v=Ring(z[i]*1000f,2*Mathf.PI*k/48);
                    for(int j=0;j<n;j++)
                        support[n*i+j]=Mathf.Max(support[n*i+j],Vector2.Dot(v,normal[j]));
                }
            }

            // Corresponding edges share a normal. Increase their support at
            // both ends by the largest deficit of any intervening skin vertex.
            var vertices=visible.vertices;
            int Interval(float depth)
            {
                int i=0;
                while(i+2<z.Count && depth>z[i+1])i++;
                return i;
            }
            foreach(var p in vertices)
            {
                if(p.z<z[0])continue;
                int i=Interval(p.z);
                float t=Mathf.InverseLerp(z[i],z[i+1],p.z);
                for(int j=0;j<n;j++)
                {
                    int a=n*i+j,b=a+n;
                    float deficit=Vector2.Dot(p,normal[j])-Mathf.Lerp(support[a],support[b],t);
                    pad[a]=Mathf.Max(pad[a],deficit);
                    pad[b]=Mathf.Max(pad[b],deficit);
                }
            }
            for(int i=0;i<support.Length;i++)
            {
                support[i]+=pad[i]+skin;
                if(i%n==down)support[i]=Mathf.Min(-floor,support[i]);
            }
            // Never expand through the board. If one endpoint is on the
            // floor, the adjacent endpoint carries the remaining correction.
            foreach(var p in vertices)
            {
                if(p.z<z[0])continue;
                int i=Interval(p.z),a=n*i+down,b=a+n;
                float t=Mathf.InverseLerp(z[i],z[i+1],p.z);
                float delta=-p.y-Mathf.Lerp(support[a],support[b],t);
                if(delta<=0f)continue;
                if(t<1f)support[a]=Mathf.Min(-floor,support[a]+delta/(1f-t));
                if(t>0f)support[b]=Mathf.Min(-floor,support[b]+delta/t);
            }

            var points=new Vector3[support.Length];
            var triangles=new List<int>((points.Length-2)*6);
            float angle=2*Mathf.PI/n;
            for(int i=0;i<z.Count;i++)
            for(int j=0;j<n;j++)
            {
                int a=i*n+j,b=i*n+(j+1)%n;
                Vector2 axis=normal[j];
                float along=(support[b]-support[a]*Mathf.Cos(angle))/Mathf.Sin(angle);
                Vector2 q=axis*support[a]+new Vector2(-axis.y,axis.x)*along;
                points[a]=new Vector3(q.x,Mathf.Max(floor,q.y),z[i]);
                if(i>0){
                    triangles.Add(a-n);triangles.Add(b-n);triangles.Add(b);
                    triangles.Add(a-n);triangles.Add(b);triangles.Add(a);
                }
            }
            int last=points.Length-n;
            for(int j=1;j<n-1;j++){
                triangles.Add(0);triangles.Add(j+1);triangles.Add(j);
                triangles.Add(last);triangles.Add(last+j);triangles.Add(last+j+1);
            }
            collider.Clear();
            collider.vertices=points;
            collider.SetTriangles(triangles,0);
        }

        // PhysX cooks in mesh coordinates. Thin metre-scale sections lose
        // support planes. Centre and condition the input, then invert the scale
        // on the collider child only. The skin, mass and grasp frame are unchanged.
        static void BindHull(MeshCollider col,Mesh hull,Mesh visible,bool slice)
        {
            var shift=hull.bounds.center;
            var stretch=new Vector3(100f,100f,slice?600f:100f);
            var points=hull.vertices;
            var center=visible.bounds.center;
            bool tapered=slice || visible.bounds.max.z>.11999f;
            float floor=Mathf.Max(-.044f,visible.bounds.min.y-.00004f);
            for(int i=0;i<points.Length;i++)
            {
                var v=points[i];
                var outward=new Vector3(v.x-center.x,v.y-center.y,0);
                // Retain the full shoulder support until the first cut. The
                // exposed flat-ended body already has support on its rim.
                if(tapered)v+=outward.normalized*.0002f;
                v.y=Mathf.Max(floor,v.y);
                // Give the degenerate tip a finite support margin. Keep
                // matching cut planes coincident, even on adjacent slices.
                if(v.z>.11999f)v.z+=.000035f;
                points[i]=Vector3.Scale(v-shift,stretch);
            }
            hull.vertices=points;
            hull.RecalculateBounds();
            col.transform.localPosition=shift;
            col.transform.localScale=new Vector3(1f/stretch.x,1f/stretch.y,1f/stretch.z);
            col.sharedMesh=hull;
        }

        static float Volume(Mesh mesh)
        {
            var v=mesh.vertices;var t=mesh.triangles;
            double sum=0;
            for(int i=0;i<t.Length;i+=3)sum+=Vector3.Dot(v[t[i]],Vector3.Cross(v[t[i+1]],v[t[i+2]]));
            return Mathf.Abs((float)(sum/6));
        }
        Mesh tail;
        void Rebuild()
        {
            Shape(main,-44,end*1000);
            // Cook a new section before replacing the live collider. Mutating
            // the previously bound mesh can cook its unconditioned vertices
            // as soon as the index buffer changes, even after unbinding it.
            var old=tail;
            tail=new Mesh{name="Cuttable end"};
            assets.Add(tail);
            CookShape(tail,main,16,end*1000);
            BindHull(workpiece,tail,main,false);
            // The mean is inside a convex even when the AABB centre is not.
            tailInterior=Vector3.zero;
            foreach(var vertex in tail.vertices)tailInterior+=vertex;
            tailInterior/=tail.vertexCount;
            if(old){assets.Remove(old);Object.Destroy(old);}
            food.Body.ResetCenterOfMass();
            food.Body.ResetInertiaTensor();
            food.Profile.linearDamper=2*Mathf.Sqrt(food.Profile.linearSpring*food.Body.mass);
            if(soft)Physics.IgnoreCollision(bladeCollider,workpiece,true);
        }
        void Detach(float lo,float hi)
        {
            var piece=Part("Potato slice",null,food.Position,FoodFrame);
            slices.Add(piece);
            var mesh=Surface(piece.transform,"Slice",peel,flesh);
            Shape(mesh,lo*1000,hi*1000);
            var col=Part("Slice hull",piece.transform,Vector3.zero,Quaternion.identity).AddComponent<MeshCollider>();
            var hull=new Mesh{name="Separated section"};
            assets.Add(hull);
            CookShape(hull,mesh,lo*1000,hi*1000,true);
            col.convex=true;BindHull(col,hull,mesh,true);col.contactOffset=.0003f;
            // Separating impulse from the blade wedge. Pieces settle on the board.
            var body=piece.AddComponent<Rigidbody>();
            // Thin sections can settle against another slice and the board
            // simultaneously. Resolve the coupled contacts before sleeping.
            // Keep the scene defaults for the knife, workpiece and hands.
            body.solverIterations=Mathf.Max(body.solverIterations,16);
            body.solverVelocityIterations=Mathf.Max(body.solverVelocityIterations,8);
            const float restSpeedMps=.003f;
            body.sleepThreshold=Mathf.Min(body.sleepThreshold,.5f*restSpeedMps*restSpeedMps);
            body.mass=Mathf.Clamp(InitialMass*Volume(mesh)/initialVolume,.0001f,food.Body.mass-.0001f);
            food.Profile.massKg=food.Body.mass=food.Body.mass-body.mass;
            body.velocity=food.Body.GetPointVelocity(body.worldCenterOfMass);
            body.angularVelocity=food.Body.angularVelocity;
            body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
            sliceContacts.Add(new SliceContact(body,col));
            body.AddForceAtPosition(FoodFrame*Vector3.forward*(body.mass*.0875f),food.Position+FoodFrame*Mm(40,20,lo*1000),ForceMode.Impulse);
        }
        public void Dispose()
        {
            foreach(var piece in slices)if(piece)Object.Destroy(piece);
            foreach(var asset in assets)if(asset)Object.Destroy(asset);
        }
    }
}
