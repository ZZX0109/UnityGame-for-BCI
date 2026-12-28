#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Linq;
using Object=UnityEngine.Object;

namespace Neuralife.VirtualHand.RehabGlove
{
    // The Blender authoring space is right-handed (x, forward, up), millimetres.
    public static class GloveLoom
    {
        const string Output="Assets/VirtualHand/Experiments/RehabGlove/Visuals/Resources/";
        const string Cache="Library/Wearable/";
        static void WithHands(Action<HandRigDriver,Transform,SkinnedMeshRenderer> visit)
        {
            Directory.CreateDirectory(Cache);
            var pair=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab"));
            try{
                foreach(var d in pair.GetComponentsInChildren<HandRigDriver>(true)){
                    var w=d.transform;
                    while(w&&!w.name.ToLowerInvariant().Contains("wrist"))w=w.parent;
                    var skin=GloveVisualBinder.Body(d);
                    if(!w||!skin||skin.bones.Length!=69||!skin.bones[22].name.Contains("index_01"))
                        throw new InvalidDataException("Unknown Elena profile "+d);
                    visit(d,w,skin);
                }
            }finally{Object.DestroyImmediate(pair);}
        }
        [MenuItem("Neuralife/Rehab Glove/Export Elena fitting surface")]
        public static void Export()
        {
            WithHands((d,w,skin)=>{
                if(d.IsMirrored)return;
                using var file=new BinaryWriter(File.Create(Cache+"right.fit"));
                void Point(Vector3 v){file.Write(v.x*1000);file.Write(v.z*1000);file.Write(v.y*1000);}
                var bones=skin.bones;var m=skin.sharedMesh;
                var matrices=bones.Select((b,i)=>w.worldToLocalMatrix*b.localToWorldMatrix*m.bindposes[i]).ToArray();
                foreach(var b in bones)Point(w.InverseTransformPoint(b.position));
                var pos=m.vertices;var weights=m.boneWeights;
                file.Write(pos.Length);
                for(int i=0;i<pos.Length;i++){
                    var a=weights[i];var p=pos[i];
                    Point(matrices[a.boneIndex0].MultiplyPoint3x4(p)*a.weight0+matrices[a.boneIndex1].MultiplyPoint3x4(p)*a.weight1+
                          matrices[a.boneIndex2].MultiplyPoint3x4(p)*a.weight2+matrices[a.boneIndex3].MultiplyPoint3x4(p)*a.weight3);
                    file.Write((byte)a.boneIndex0);file.Write((byte)a.boneIndex1);file.Write((byte)a.boneIndex2);file.Write((byte)a.boneIndex3);
                    file.Write(a.weight0);file.Write(a.weight1);file.Write(a.weight2);file.Write(a.weight3);
                }
                var tri=m.triangles;file.Write(tri.Length);
                foreach(int i in tri)file.Write(i);
            });
        }

        [MenuItem("Neuralife/Rehab Glove/Generate wearable pair")]
        public static void Generate()
        {
            var mat=AssetDatabase.LoadAssetAtPath<Material>(Output+"Pneumatic textile.mat");
            if(!mat)throw new InvalidDataException("Missing glove material");
            WithHands((d,w,body)=>{
                bool left=d.IsMirrored;
                string key=GloveVisualBinder.Key(d);
                using var file=new BinaryReader(File.OpenRead(Cache+"shell.bin"));
                if(file.ReadInt32()!=30001)throw new InvalidDataException("Wearable format");
                float F()=>file.ReadSingle();
                int n=file.ReadInt32();
                var p=new Vector3[n];var bw=new BoneWeight[n];var uv=new Vector2[n];var c=new Color32[n];
                for(int i=0;i<n;i++){
                    float x=F(),z=F(),y=F();
                    p[i]=new Vector3(left?-x:x,y,z)*.001f;
                    c[i]=new Color32(file.ReadByte(),file.ReadByte(),file.ReadByte(),file.ReadByte());
                    uv[i]=new Vector2(F(),F());
                    bw[i]=new BoneWeight{boneIndex0=file.ReadByte(),boneIndex1=file.ReadByte(),boneIndex2=file.ReadByte(),boneIndex3=file.ReadByte(),
                        weight0=F(),weight1=F(),weight2=F(),weight3=F()};
                }
                var indices=new int[file.ReadInt32()];
                for(int i=0;i<indices.Length;i+=3){
                    indices[i]=file.ReadInt32();indices[i+(left?1:2)]=file.ReadInt32();indices[i+(left?2:1)]=file.ReadInt32();
                }
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(Output+key+".asset");
                // The fitting hand is already posed. Map each surface point back to Elena's
                // original bind space before skinning, or blended knuckles diverge when curled.
                var rest=body.sharedMesh.bindposes;
                var bones=body.bones;
                var reference=(w.worldToLocalMatrix*bones[2].localToWorldMatrix*rest[2]).inverse;
                var bind=rest.Select(m=>m*reference).ToArray();
                var pose=bones.Select((b,i)=>w.worldToLocalMatrix*b.localToWorldMatrix*bind[i]).ToArray();
                for(int i=0;i<n;i++){
                    var a=bw[i]; var m=Matrix4x4.identity;
                    for(int k=0;k<16;k++)
                        m[k]=pose[a.boneIndex0][k]*a.weight0+pose[a.boneIndex1][k]*a.weight1+
                             pose[a.boneIndex2][k]*a.weight2+pose[a.boneIndex3][k]*a.weight3;
                    if(Mathf.Abs(m.determinant)<1e-6f)throw new InvalidDataException("Singular fitting pose");
                    p[i]=m.inverse.MultiplyPoint3x4(p[i]);
                }
                mesh.Clear();mesh.vertices=p;mesh.triangles=indices;mesh.uv=uv;mesh.colors32=c;
                mesh.bindposes=bind;
                mesh.boneWeights=bw;mesh.RecalculateNormals();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
                var layer=AssetDatabase.LoadAssetAtPath<GloveVisualBinder>(Output+key+".prefab");
                if(!layer.boneNames.SequenceEqual(body.bones.Select(b=>b.name)))throw new InvalidDataException(key+" bone order");
                Debug.Log($"LOOM {key} {n} vertices {indices.Length/3} triangles");
            });
            AssetDatabase.SaveAssets();
        }
    }
}
#endif