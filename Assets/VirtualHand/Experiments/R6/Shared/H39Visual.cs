using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;

namespace Neuralife.Integration
{
    // Shape deltas live only on the private display mesh. A neutral seam band
    // prevents double correction at the existing Elena graft and wrist split.
    public sealed class H39Visual : IDisposable
    {
        public readonly Mesh Mesh;
        public readonly SkinnedMeshRenderer Target;
        public readonly int Slot;
        public readonly Vector3[] Change;
        public float PeakMm{get;private set;}
        public H39Visual(SkinnedMeshRenderer target,Transform start,Transform end,int region,bool left)
        {
            Target=target;
            var src=target.sharedMesh;
            if(!src.isReadable)throw new InvalidDataException("蒙皮未开放 "+src.name);
            Mesh=UnityEngine.Object.Instantiate(src);
            Mesh.name="B39 fit "+src.name;
            var verts=Mesh.vertices;
            var bones=target.bones;
            var bp=Mesh.bindposes;
            int id=Array.IndexOf(bones,start),tip=Array.IndexOf(bones,end);
            var x=target.transform.worldToLocalMatrix;
            Vector3 At(Transform t,int i)=>i>=0?bp[i].inverse.MultiplyPoint3x4(Vector3.zero):x.MultiplyPoint3x4(t.position);
            var a=At(start,id);var b=At(end,tip);
            var axis=(b-a).normalized;
            var length=(b-a).magnitude;
            if(length<.00001f)throw new InvalidDataException("骨段尺寸无效");
            var delta=new Vector3[verts.Length];
            bool[] keep=new bool[verts.Length];
            float m=Vector3.Distance(start.position,end.position);
            for(int i=0;i<verts.Length;i++)
            {
                var local=verts[i]-a;
                float along=Vector3.Dot(local,axis)/length;
                var radial=Vector3.ProjectOnPlane(local,axis);
                float radius=radial.magnitude*m/length;
                keep[i]=along>-.055f&&along<1.54f&&radius<.084f;
                float bell=region==0?Mathf.Exp(-Mathf.Pow((along-.54f)/.30f,2)):
                    region==1?Mathf.Exp(-Mathf.Pow((along-.71f)/.14f,2)):Mathf.Exp(-Mathf.Pow((along-.6f)/.21f,2));
                float edge=Mathf.Clamp01(Mathf.Min(along,1-along)*9);
                float amount=(region==0?.003f:region==1?.0012f:.0008f)*bell*edge;
                if(!keep[i]||radius<.003f)continue;
                delta[i]=radial.normalized*(amount*length/m);
                PeakMm=Mathf.Max(PeakMm,1000*amount);
            }
            if(region==0)
            {
                for(int j=0;j<Mesh.subMeshCount;j++)
                {
                    var tris=Mesh.GetTriangles(j);var list=new List<int>();
                    for(int i=0;i<tris.Length;i+=3)
                        if(keep[tris[i]]&&keep[tris[i+1]]&&keep[tris[i+2]])
                        {list.Add(tris[i]);list.Add(tris[i+1]);list.Add(tris[i+2]);}
                    Mesh.SetTriangles(list,j,false);
                }
            }
            var transport=Resources.Load<TextAsset>("H39Fit");
            if(!transport)throw new InvalidDataException("缺失 FBX 修形数据");
            using(var reader=new BinaryReader(new MemoryStream(transport.bytes)))
            {
                if(reader.ReadInt32()!=3903)throw new InvalidDataException("修形版本不符");
                int slot=region+(left?3:0);
                for(int j=0;j<=slot;j++)
                {
                    int count=reader.ReadInt32(),n=reader.ReadInt32();
                    if(j!=slot){reader.BaseStream.Seek(n*16+((count+136)/137)*12,SeekOrigin.Current);continue;}
                    if(count!=verts.Length)throw new InvalidDataException("修形拓扑不符");
                    // The driver can initialize the hand's rest pose differently in Play Mode.
                    // Verify the mesh in local space, independently of live joint angles.
                    for(int k=0;k<count;k+=137)
                        if((new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle())-verts[k]).magnitude>1e-5f)
                            throw new InvalidDataException("修形网格与绑定不一致 "+region);
                    var actual=new Vector3[count];
                    for(int k=0;k<n;k++)actual[reader.ReadInt32()]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    delta=actual;
                }
            }
            Slot=Mesh.blendShapeCount;Change=delta;
            Mesh.AddBlendShapeFrame("B39_Fit_"+region,100,delta,null,null);
            target.sharedMesh=Mesh;
        }
        public void Weight(float fraction)=>Target.SetBlendShapeWeight(Slot,100*Mathf.Clamp01(fraction));
        public void Dispose(){BWearPreview.Release(Mesh);}
    }
}
