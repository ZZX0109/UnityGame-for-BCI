using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.Integration
{
    // Visual-only copy. No new joints, weights on existing vertices, input data or colliders.
    // Split smooth edges only in rigid bone interiors. Keep the deformation seams exact.
    public sealed class Arm7Surface : IDisposable
    {
        readonly SkinnedMeshRenderer target;
        readonly Mesh source;
        readonly Material donor;
        readonly Material finish;
        SkinnedMeshRenderer replica;
        bool suppressing;
        public bool CameraReady=>replica&&replica.enabled&&!suppressing;
        // The scene keeps its original mesh, material and bones. Keep a second,
        // pre-skinned visual renderer so a camera never requests skinning too late.
        public void BindReplica()
        {
            var go=new GameObject("B · 精细掌指显示"){layer=target.gameObject.layer};
            go.transform.SetParent(target.transform,false);
            replica=go.AddComponent<SkinnedMeshRenderer>();
            replica.sharedMesh=Fine;replica.sharedMaterial=finish;
            replica.bones=target.bones;replica.rootBone=target.rootBone;
            replica.localBounds=target.localBounds;replica.updateWhenOffscreen=true;
            replica.quality=SkinQuality.Bone4;
            replica.shadowCastingMode=ShadowCastingMode.Off;
        }
        public void Follow(bool visible)
        {
            if(!replica)return;
            replica.enabled=visible&&target&&target.sharedMesh==source;
            if(!replica.enabled)return;
            for(int i=0;i<Fine.blendShapeCount;i++)replica.SetBlendShapeWeight(i,target.GetBlendShapeWeight(i));
        }
        public void BeginCamera()
        {
            if(!target||!CameraReady||target.forceRenderingOff)return;
            suppressing=true;
            target.forceRenderingOff=true;
        }
        public void EndCamera()
        {
            if(suppressing&&target)target.forceRenderingOff=false;
            suppressing=false;
        }
        public readonly Mesh Fine;
        public readonly int Original;
        public bool Active=>target&&target.sharedMesh==Fine;
        public Arm7Surface(SkinnedMeshRenderer skin)
        {
            target=skin;source=skin.sharedMesh;donor=skin.sharedMaterial;
            if(!source.isReadable||source.subMeshCount!=1||!donor)
                throw new InvalidOperationException("B 精细皮肤需要单一可读蒙皮");
            Original=source.vertexCount;
            Fine=Refine(source,skin);
            finish=new Material(Resources.Load<Shader>("BWearStudio")){name="B · 指关节与掌纹"};
            var color=donor.HasProperty("_Skin")?donor.GetTexture("_Skin"):
                donor.HasProperty("baseColorTexture")?donor.GetTexture("baseColorTexture"):donor.mainTexture;
            if(color)finish.SetTexture("_Skin",color);
            else finish.color=new Color(.80f,.57f,.43f);
            finish.SetFloat("_Dermis",1);
        }
        static Mesh Refine(Mesh src,SkinnedMeshRenderer skin)
        {
            var v=src.vertices.ToList();var n=src.normals.ToList();var uv=src.uv.ToList();
            var weights=src.boneWeights.ToList();var binds=src.bindposes;
            int count=v.Count;
            if(n.Count!=count||uv.Count!=count||weights.Count!=count)throw new InvalidOperationException("手部顶点通道缺失");
            var scale=skin.transform.lossyScale;
            float mm=1000*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z));
            if(mm<.001f)throw new InvalidOperationException("手部尺寸无效");
            var bones=skin.bones;
            var spans=new List<(Vector3 at,Vector3 axis)>();
            for(int i=0;i<bones.Length;i++){
                var bone=bones[i];if(!bone||!(bone.name.Contains("_02.R_")||bone.name.Contains("_03.R_")))continue;
                int parent=Array.IndexOf(bones,bone.parent);
                if(parent<0)continue;
                Vector3 at=binds[i].inverse.MultiplyPoint3x4(Vector3.zero);
                var dir=(at-binds[parent].inverse.MultiplyPoint3x4(Vector3.zero)).normalized;
                spans.Add((at,dir));
            }
            var edges=new Dictionary<long,int>();var split=new List<(int i,int j)>();
            // Rank by chord sagitta. Reserve room for the large arm and keep
            // combined incremental L0 below 80k triangles even with all armour.
            var triangles=src.triangles;
            var benefit=new Dictionary<long,float>();
            for(int i=0;i<triangles.Length;i+=3)for(int j=0;j<3;j++){
                int a=triangles[i+j],b=triangles[i+(j+1)%3];
                if(a>b){int t=a;a=b;b=t;}
                if(weights[a].boneIndex0!=weights[b].boneIndex0||weights[a].weight0<.99999f||
                    weights[b].weight0<.99999f||Vector3.Dot(n[a],n[b])<.72f)continue;
                benefit[((long)a<<32)|(uint)b]=Mathf.Abs(Vector3.Dot(n[b]-n[a],v[b]-v[a]));
            }
            var selected=new HashSet<long>(benefit.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).Take(4850).Select(x=>x.Key));
            int Mid(int a,int b){
                if(a>b){int t=a;a=b;b=t;}
                long key=((long)a<<32)|(uint)b;
                if(edges.TryGetValue(key,out int old))return old;
                if(!selected.Contains(key))return -1;
                var wa=weights[a];var wb=weights[b];
                if(wa.boneIndex0!=wb.boneIndex0||wa.weight0<.99999f||wb.weight0<.99999f||
                    Vector3.Dot(n[a],n[b])<.72f)return -1;
                var edge=v[b]-v[a];
                Vector3 normal=(n[a]+n[b]).normalized;
                // Point-normal midpoint. Limit the added relief to 20 micrometres.
                float lift=Mathf.Clamp(Vector3.Dot(n[b]-n[a],edge)*.125f,-.02f/mm,.02f/mm);
                int i=v.Count;edges.Add(key,i);split.Add((a,b));
                v.Add((v[a]+v[b])*.5f+normal*lift);
                n.Add(normal);uv.Add((uv[a]+uv[b])*.5f);weights.Add(wa);
                return i;
            }
            var faces=new List<int>(triangles.Length*3);
            void Face(int i,int j,int k){faces.Add(i);faces.Add(j);faces.Add(k);}
            void Cut(int a,int b,int c,int ab,int bc,int ca){
                if(ab<0&&bc<0&&ca<0){Face(a,b,c);return;}
                if(ab<0){Cut(b,c,a,bc,ca,ab);return;}
                if(bc<0&&ca<0){Face(a,ab,c);Face(ab,b,c);return;}
                if(bc<0){Cut(c,a,b,ca,ab,bc);return;}
                Face(ab,b,bc);
                if(ca<0){Face(a,ab,bc);Face(a,bc,c);return;}
                Face(a,ab,ca);Face(ca,bc,c);Face(ab,bc,ca);
            }
            for(int i=0;i<triangles.Length;i+=3){
                int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                Cut(a,b,c,Mid(a,b),Mid(b,c),Mid(c,a));
            }
            var detail=new List<Vector4>(v.Count);
            foreach(var p in v){
                float crease=0;
                foreach(var span in spans){
                    var to=(p-span.at)*mm;float distance=to.magnitude;
                    if(distance>16)continue;
                    float z=Mathf.Abs(Vector3.Dot(to,span.axis));
                    float value=Mathf.Exp(-.23f*z*z)*Mathf.Clamp01((16-distance)*.25f);
                    crease=Mathf.Max(crease,value);
                }
                var offset=(p-v[0])*mm;
                detail.Add(new Vector4(offset.x,offset.y,offset.z,crease));
            }
            var m=new Mesh{name="Arm7 · refined "+src.name,indexFormat=v.Count>65534?IndexFormat.UInt32:IndexFormat.UInt16};
            m.SetVertices(v);m.SetNormals(n);m.SetUVs(0,uv);m.SetUVs(2,detail);
            m.bindposes=binds;m.boneWeights=weights.ToArray();m.SetTriangles(faces,0);
            Vector3[] Extend(Vector3[] original){
                var delta=new Vector3[v.Count];Array.Copy(original,delta,count);
                for(int i=0;i<split.Count;i++)delta[count+i]=(original[split[i].i]+original[split[i].j])*.5f;
                return delta;
            }
            for(int i=0;i<src.blendShapeCount;i++){
                var dv=new Vector3[count];var dn=new Vector3[count];var dt=new Vector3[count];
                for(int j=0;j<src.GetBlendShapeFrameCount(i);j++){
                    src.GetBlendShapeFrameVertices(i,j,dv,dn,dt);
                    m.AddBlendShapeFrame(src.GetBlendShapeName(i),src.GetBlendShapeFrameWeight(i,j),Extend(dv),Extend(dn),Extend(dt));
                }
            }
            return m;
        }
        public void Show(bool fine)
        {
            if(!target||Active==fine)return;
            if(fine&&target.sharedMesh!=source)return;
            if(!fine&&target.sharedMesh!=Fine)return;
            target.sharedMesh=fine?Fine:source;
            if(target.sharedMaterial==(fine?donor:finish))target.sharedMaterial=fine?finish:donor;
        }
        public void Dispose(){
            EndCamera();if(replica){replica.enabled=false;BWearPreview.Release(replica.gameObject);}
            Show(false);BWearPreview.Release(Fine);BWearPreview.Release(finish);}
    }
}
