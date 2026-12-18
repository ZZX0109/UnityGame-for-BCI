#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Authored in millimetres, wrist-local. Regenerate from the untouched Elena bind pose.
    public sealed class GloveLoom
    {
        const string Output="Assets/VirtualHand/Experiments/RehabGlove/Visuals/Resources/";
        const float StandOff=2.1f, RibHeight=2.5f;
        const int Ink=0x172D45, Weave=0x274661, Edge=0x437083, Seal=0x0A2536,
            Pipe=0x27CDC2, Bellows=0xE2EEEA, Tab=0xFC9B58;
        readonly List<V> vertices=new();
        readonly List<int> indices=new();
        readonly List<Color32> colors=new();
        readonly List<Vector2> uv=new();
        readonly List<BoneWeight> weights=new();
        readonly Transform wrist;
        readonly Transform[] bones;
        readonly float sign;
        readonly V[] skin;
        readonly BoneWeight[] influence;
        readonly List<int>[] slices=new List<int>[300];
        int zone;
        V Side(V x)=>new V(sign*x.x,x.y,x.z);
        V Joint(int i)=>Side(wrist.InverseTransformPoint(bones[i].position)*1000);
        GloveLoom(Transform w,SkinnedMeshRenderer source,bool left)
        {
            wrist=w;sign=left?-1:1;bones=source.bones;
            var mesh=source.sharedMesh;
            var rest=mesh.bindposes;
            var matrices=bones.Select((b,i)=>w.worldToLocalMatrix*b.localToWorldMatrix*rest[i]).ToArray();
            influence=mesh.boneWeights;skin=mesh.vertices;
            for(int i=0;i<slices.Length;i++)slices[i]=new List<int>();
            for(int i=0;i<skin.Length;i++){
                var a=influence[i];var v=skin[i];
                var p=matrices[a.boneIndex0].MultiplyPoint3x4(v)*a.weight0+matrices[a.boneIndex1].MultiplyPoint3x4(v)*a.weight1+
                    matrices[a.boneIndex2].MultiplyPoint3x4(v)*a.weight2+matrices[a.boneIndex3].MultiplyPoint3x4(v)*a.weight3;
                skin[i]=Side(p*1000);slices[Slice(skin[i])].Add(i);
            }
            IndexFaces(mesh);
            if(bones[22].name.IndexOf("index_01",StringComparison.Ordinal)<0||Joint(22).x>0)
                throw new InvalidDataException("Unexpected Elena skeleton "+w);
        }
        // Intersect the actual skin triangles in a narrow slab. The first exit from inside
        // a phalanx keeps the strap on that digit even when two fingers almost touch.
        readonly List<int>[] faces=new List<int>[300];
        int[] triangles;
        void IndexFaces(Mesh mesh)
        {
            triangles=mesh.triangles;
            for(int i=0;i<faces.Length;i++)faces[i]=new List<int>();
            for(int i=0;i<triangles.Length;i+=3){
                int a=Slice(skin[triangles[i]]),b=Slice(skin[triangles[i+1]]),c=Slice(skin[triangles[i+2]]);
                for(int j=Min(a,Min(b,c));j<=Max(a,Max(b,c));j++)faces[j].Add(i);
            }
        }
        float Exit(V p,V dir,float fallback,float limit=32)
        {
            float hit=limit;
            int end=Slice(p+dir*limit);
            for(int j=Min(Slice(p),end);j<=Max(Slice(p),end);j++)
            foreach(var i in faces[j]){
                var a=skin[triangles[i]];
                var e=skin[triangles[i+1]]-a;
                var f=skin[triangles[i+2]]-a;
                var h=V.Cross(dir,f);float det=V.Dot(e,h);
                if(Abs(det)<.00001f)continue;
                float u=V.Dot(p-a,h)/det;
                if(u<0||u>1)continue;
                V q=V.Cross(p-a,e);float v=V.Dot(dir,q)/det;
                if(v<0||u+v>1)continue;
                float d=V.Dot(f,q)/det;if(d>0&&d<hit)hit=d;
            }
            return hit==limit?fallback:hit;
        }
        static int Slice(V v)=>Clamp(RoundToInt(v.z)+50,0,299);
        // Local weighted surface fit. Preserve blended influences from the skin at the attachment,
        // not the nearest joint of the raised pneumatic chamber.
        readonly float[] mix=new float[69];
        readonly int[] ids=new int[4];
        readonly float[] dist=new float[4];
        BoneWeight Weights(V anchor)
        {
            if(anchor.z<8)return new BoneWeight{boneIndex0=2,weight0=1};
            Array.Clear(mix,0,mix.Length);
            for(int j=0;j<4;j++)dist[j]=float.PositiveInfinity;
            int at=Slice(anchor);
            for(int s=Max(0,at-9);s<=Min(299,at+9);s++)foreach(var i in slices[s]){
                float d=(skin[i]-anchor).sqrMagnitude;
                if(d>=dist[3])continue;
                int k=3;
                while(k>0&&dist[k-1]>d){dist[k]=dist[k-1];ids[k]=ids[k-1];k--;}
                dist[k]=d;ids[k]=i;
            }
            for(int j=0;j<4;j++){
                var a=influence[ids[j]];float q=1/(3+dist[j]);
                mix[a.boneIndex0]+=a.weight0*q;mix[a.boneIndex1]+=a.weight1*q;
                mix[a.boneIndex2]+=a.weight2*q;mix[a.boneIndex3]+=a.weight3*q;
            }
            float sum=0;
            for(int j=0;j<4;j++){
                int best=0;
                for(int k=1;k<mix.Length;k++)if(mix[k]>mix[best])best=k;
                ids[j]=best;dist[j]=mix[best];sum+=dist[j];mix[best]=0;
            }
            if(sum<=0)throw new InvalidDataException("Outside skin "+anchor);
            return new BoneWeight{boneIndex0=ids[0],boneIndex1=ids[1],boneIndex2=ids[2],boneIndex3=ids[3],
                weight0=dist[0]/sum,weight1=dist[1]/sum,weight2=dist[2]/sum,weight3=dist[3]/sum};
        }
        // Cross sections are ordered along each path. Winding is resolved separately for each side.
        void Loft(int length,int around,int rgb,Func<float,float,V> point,Func<float,V> centre,bool loop=false)
        {
            int start=vertices.Count;
            for(int j=0;j<=length;j++){
                float t=(float)j/length;V c=centre(t);
                for(int k=0;k<around;k++){
                    V p=point(t,2*PI*k/around);
                    vertices.Add(Side(p)*.001f);weights.Add(Weights(loop||p.z<12?p:c+(p-c)*.65f));
                    colors.Add(new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,(byte)(zone*32)));
                    uv.Add(new Vector2(p.x+.31f*p.y,p.z+.42f*p.y));
                }
            }
            int end=start+length*around;
            bool flip=V.Dot(V.Cross(vertices[start+1]-vertices[start],vertices[start+around]-vertices[start]),
                vertices[start]-Side(centre(0))*.001f)<0;
            void Tri(int a,int b,int c){indices.Add(a);indices.Add(flip?c:b);indices.Add(flip?b:c);}
            for(int k=0;k<around;k++){
                int h=(k+1)%around;
                for(int i=start;i<end;i+=around){
                    Tri(i+k,i+h,i+k+around);Tri(i+h,i+h+around,i+k+around);
                }
                if(!loop&&k>0&&k<around-1){Tri(start,start+h,start+k);Tri(end,end+k,end+h);}
            }
        }
        static float Round(float f)=>Sign(f)*Pow(Abs(f),.62f);
        void Tube(Func<float,V> path,float radius,int color,int steps=16,bool loop=false)
        {
            Loft(steps,6,color,(t,a)=>{
                var axis=(path(Min(t+.001f,1))-path(Max(0,t-.001f))).normalized;
                var b=V.Cross(axis,loop?V.forward:V.up).normalized;
                return path(t)+radius*(Cos(a)*b+Sin(a)*V.Cross(axis,b));
            },path,loop);
        }
        // Dorsal textile with rolled selvedges and five independent air lines.
        V Deck(float t,float across)
        {
            float width=26+9*Sin(t*PI*.74f);
            float z=Lerp(-22,92,t)-Pow(t,4)*(10*across*across+7*across);
            float y=23-9*SmoothStep(0,1,(z-8)/53)+2.3f*t*across-4.8f*across*across;
            float x=3+width*across;
            if(z>=0)y=Lerp(y,Exit(new V(x,0,z),V.up,y),SmoothStep(0,1,z/12));
            return new V(x,y+StandOff+.5f,z);
        }
        void Base()
        {
            Loft(22,40,Weave,(t,a)=>Deck(t,Cos(a))+V.up*1.55f*Round(Sin(a)),t=>Deck(t,0));
            foreach(float s in new[]{-1f,1f}){
                Tube(t=>Deck(t,s),1.45f,Ink,26);
                Tube(t=>Deck(t,s*.91f)+V.up*1.45f,.54f,Pipe,26);
            }
            // Anatomical tapered elliptical cuff, bound around the forearm.
            void Band(float front,float depth,float offset,int color){
                V Centre(float t)=>new V(-2.6f+t,-1.7f,front+depth*t);
                Loft(5,36,color,(t,a)=>{
                    var c=Centre(t);float r=offset+1.3f+Min(1,5*Min(t,1-t));
                    return c+new V((31+r)*Cos(a),(26.5f+r)*Sin(a),0);
                },Centre);
            }
            Band(-51,35,0,Ink);Band(-49,2,.45f,Edge);Band(-20,2,.45f,Pipe);
            Band(-43,18,1.1f,Weave);
            void Panel(float x,float z,float y,float width,float high,float depth,int color){
                V C(float t)=>new V(x,y,z+depth*(t-.5f));
                Loft(5,16,color,(t,a)=>C(t)+new V(width*Round(Cos(a)),high*Round(Sin(a)),0)*
                    (.87f+.13f*Min(1,6*Min(t,1-t))),C);
            }
            Panel(0,-25,28,22,4,23,Seal);Panel(0,-25,31,19,2.6f,19,Edge);
            Panel(0,-25,33,17,1.2f,15,Ink);
            for(int i=-2;i<=2;i++)Panel(i*5,-25,34.1f,1,.52f,i==0?9:6, i==0?Tab:Pipe);
            for(int j=-1;j<=1;j+=2){
                Tube(t=>new V(j*(7+5*t),30-7*t,-34-32*t),2.65f,Seal);
                Tube(t=>new V(j*(7+4*t),30-5*t,-38-17*t),3.1f,Edge,8);
            }
        }
        static V Curve(V[] p,float t)
        {
            float q=Clamp01(t)*(p.Length-1);int i=Min(p.Length-2,(int)q);
            float r=q-i;var a=p[Max(0,i-1)];var b=p[i];var c=p[i+1];var d=p[Min(p.Length-1,i+2)];
            return b+.5f*r*(c-a+r*(2*a-5*b+4*c-d+r*(3*(b-c)+d-a)));
        }
        void Finger(int finger)
        {
            int k=new[]{10,22,33,44,55}[finger];
            bool thumb=finger==0;
            V a=Joint(k),b=Joint(k+1),c=Joint(k+2),d=Joint(k+3);
            V normal=thumb?new V(-.87f,.42f,-.26f).normalized:V.up;
            float width=finger==4?5.4f:thumb?7.6f:6.55f;
            var start=thumb?new V(-38,12,40):new V(a.x,Deck(.8f,(a.x-3)/38).y+4,a.z-25);
            V Dorsum(V p,float expected){
                float r=Clamp(Exit(p,normal,expected),expected-5,expected+6);
                return p+normal*(r+3.4f);
            }
            var points=new[]{start,Dorsum(a,thumb?20:15),Dorsum(V.Lerp(a,b,.55f),thumb?15:10),Dorsum(b,thumb?13:8),
                Dorsum(c,thumb?11:6),Dorsum(V.Lerp(c,d,.53f),thumb?10:5)};
            if(thumb){
                points[1]=new V(-53,-6,57);
                points[2]=new V(-59,-13,69);
            }
            V Path(float t)=>Curve(points,t);
            V Axis(float t)=>(Path(t+.002f)-Path(t-.002f)).normalized;
            V Across(float t)=>V.Cross(normal,Axis(t)).normalized;
            V Out(float t)=>V.Cross(Axis(t),Across(t));
            float sx=(finger-2)*6.6f;
            V line=new V(sx,29,-13);
            var hose=new[]{line,new V(sx,27,9),thumb?new V(-24,23,23):new V(Lerp(sx,a.x,.45f),22,39),
                thumb?new V(-33,18,34):V.Lerp(new V(a.x,21,53),start,.46f),start};
            Tube(t=>Curve(hose,t),2.45f,Seal,30);
            Tube(t=>Curve(hose,t)+V.up*1.28f,1.38f,Pipe,30);
            // Radial straps at proximal and intermediate phalanges; leave pads exposed.
            for(int j=thumb?1:0;j<2;j++){
                var u=j==0?a:b;var v=j==0?b:c;
                V axis=(v-u).normalized;V x=V.Cross(normal,axis).normalized;V y=V.Cross(axis,x);
                V centre=V.Lerp(u,v,j==0?.76f:.52f)-V.up*(thumb?6:5);
                if(thumb)centre+=V.right*2;
                const int segments=32;
                var border=new V[segments+1];
                for(int r=0;r<=segments;r++){
                    float phi=2*PI*r/segments;
                    V ray=x*Cos(phi)+y*Sin(phi);
                    float radius=Exit(centre,ray,10,thumb?22:18);
                    border[r]=centre+(radius+.85f)*ray;
                }
                V Loop(float t)=>border[RoundToInt(t*segments)];
                Loft(segments,8,Ink,(t,f)=>Loop(t)+axis*Round(Cos(f))*2.8f+(Loop(t)-centre).normalized*Round(Sin(f))*.93f,Loop,true);
            }
            zone=finger+1;
            float Tip(float t)=>.54f+.46f*Min(1,Min(t,1-t)*17);
            Loft(27,12,Edge,(t,f)=>Path(t)+Tip(t)*(width*Round(Cos(f))*Across(t)+3.05f*Round(Sin(f))*Out(t)),Path);
            V Bladder(float t)=>Path(t)+Out(t)*2.3f;
            Loft(64,12,Bellows,(t,f)=>{
                float wave=Pow(.5f-.5f*Cos(t*PI*2*16),.55f);
                return Bladder(t)+Tip(t)*((width-1.5f+wave)*Round(Cos(f))*Across(t)+
                    (1.3f+RibHeight*wave)*Round(Sin(f))*Out(t));
            },Bladder);
            foreach(float s in new[]{-1f,1f})Tube(t=>Path(t)+Across(t)*width*Tip(t)*s+Out(t)*1.15f,.89f,Pipe,24);
            zone=0;
        }
        void Save(string label,Material mat)
        {
            Base();for(int f=0;f<5;f++)Finger(f);
            var mesh=new Mesh{name=label};
            mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);mesh.SetUVs(0,uv);mesh.SetColors(colors);
            mesh.boneWeights=weights.ToArray();
            mesh.bindposes=bones.Select(b=>b.worldToLocalMatrix*wrist.localToWorldMatrix).ToArray();
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            string path=Output+label;
            var prior=AssetDatabase.LoadAssetAtPath<Mesh>(path+".asset");
            if(prior){EditorUtility.CopySerialized(mesh,prior);UnityEngine.Object.DestroyImmediate(mesh);mesh=prior;}
            else AssetDatabase.CreateAsset(mesh,path+".asset");
            var go=new GameObject(label);
            var r=go.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh=mesh;r.sharedMaterial=mat;r.localBounds=new Bounds(new V(0,0,.07f),V.one*.48f);
            var fit=go.AddComponent<GloveVisualBinder>();
            fit.boneNames=bones.Select(b=>b.name).ToArray();
            PrefabUtility.SaveAsPrefabAsset(go,path+".prefab");UnityEngine.Object.DestroyImmediate(go);
            Debug.Log($"LOOM {label} {vertices.Count} verts {indices.Count/3} triangles {bones.Length} joints skin bounds {skin.Min(p=>p.z)} {skin.Max(p=>p.z)}");
        }
        [MenuItem("Neuralife/Rehab Glove/Generate wearable pair")]
        public static void Generate()
        {
            Directory.CreateDirectory(Output);AssetDatabase.Refresh();
            const string file=Output+"Pneumatic textile.mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(file);
            if(!mat){mat=new Material(Shader.Find("Neuralife/Pneumatic textile"));AssetDatabase.CreateAsset(mat,file);}
            var pair=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab"));
            try{
                foreach(var driver in pair.GetComponentsInChildren<HandRigDriver>(true)){
                    var wrist=driver.transform;
                    while(wrist&&!wrist.name.ToLowerInvariant().Contains("wrist"))wrist=wrist.parent;
                    var skin=GloveVisualBinder.Body(driver);
                    new GloveLoom(wrist,skin,driver.IsMirrored).Save(GloveVisualBinder.Key(driver),mat);
                }
            }finally{UnityEngine.Object.DestroyImmediate(pair);}
            AssetDatabase.SaveAssets();
        }
    }
}
#endif