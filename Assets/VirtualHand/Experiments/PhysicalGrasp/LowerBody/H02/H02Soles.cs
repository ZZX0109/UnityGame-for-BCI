using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.LowerLimb
{
    // Cache only the LOD0 vertices dominated by the feet. A material landmark
    // stays on the same vertex even when the lowest point switches to a toe.
    internal sealed class H02Soles : ISoleProbe
    {
        sealed class Morph
        {
            public int index;
            public float full;
            public Vector3[] displacements;
        }

        readonly SkinnedMeshRenderer surface;
        readonly Transform[] bones;
        readonly Matrix4x4[] bind, world;
        readonly List<Morph> morphs=new List<Morph>();
        readonly int[] start=new int[3];
        readonly Vector3[] rest, displaced, positions;
        readonly BoneWeight[] weights;

        internal H02Soles(HumanSkin skin)
        {
            surface=skin.surface;
            var mesh=surface.sharedMesh;
            if (!mesh || !mesh.isReadable) throw new InvalidOperationException("H02 needs a readable LOD0 body mesh");
            bones=surface.bones;
            bind=mesh.bindposes;
            world=new Matrix4x4[bones.Length];
            var vertices=mesh.vertices;
            var influences=mesh.boneWeights;
            if (bones.Length==0 || bind.Length!=bones.Length || influences.Length!=vertices.Length)
                throw new InvalidOperationException("H02 incomplete skin weights");
            var selected=new List<int>();
            for(int side=0;side<2;side++)
            {
                var ankle=(side==0 ? skin.left : skin.right).ankle;
                for(int i=0;i<vertices.Length;i++)
                {
                    Transform dominant=bones[influences[i].boneIndex0];
                    if(dominant && dominant.IsChildOf(ankle)) selected.Add(i);
                }
                start[side+1]=selected.Count;
                if(start[side+1]==start[side]) throw new InvalidOperationException("H02 missing sole vertices on "+ankle.name);
            }

            int count=selected.Count;
            rest=new Vector3[count]; weights=new BoneWeight[count];
            positions=new Vector3[count]; displaced=new Vector3[count];
            for(int i=0;i<count;i++)
            {
                rest[i]=vertices[selected[i]];
                weights[i]=influences[selected[i]];
            }
            // The H02 exporter creates independent, single-frame corrective shapes.
            // A multi-frame morph touching the feet cannot be silently approximated.
            var delta=new Vector3[vertices.Length];
            for(int n=0;n<mesh.blendShapeCount;n++)
            {
                int frames=mesh.GetBlendShapeFrameCount(n);
                for(int j=0;j<frames;j++)
                {
                    mesh.GetBlendShapeFrameVertices(n,j,delta,null,null);
                    if (!selected.Exists(i=>delta[i].sqrMagnitude>1e-16f)) continue;
                    float full=mesh.GetBlendShapeFrameWeight(n,j);
                    if(frames!=1 || full<=0)
                        throw new InvalidOperationException("H02 unsupported foot morph "+mesh.GetBlendShapeName(n));
                    var relevant=new Vector3[count];
                    for(int i=0;i<count;i++) relevant[i]=delta[selected[i]];
                    morphs.Add(new Morph{index=n,full=full,displacements=relevant});
                }
            }
        }

        internal void Bake()
        {
            for(int i=0;i<bones.Length;i++) world[i]=bones[i].localToWorldMatrix*bind[i];
            Array.Copy(rest,displaced,rest.Length);
            foreach(var m in morphs)
            {
                float factor=surface.GetBlendShapeWeight(m.index)/m.full;
                if(factor==0) continue;
                for(int i=0;i<rest.Length;i++) displaced[i]+=factor*m.displacements[i];
            }
            for(int i=0;i<rest.Length;i++)
            {
                var w=weights[i];
                Vector3 v=displaced[i];
                Vector3 p=world[w.boneIndex0].MultiplyPoint3x4(v)*w.weight0;
                if(w.weight1>0) p+=world[w.boneIndex1].MultiplyPoint3x4(v)*w.weight1;
                if(w.weight2>0) p+=world[w.boneIndex2].MultiplyPoint3x4(v)*w.weight2;
                if(w.weight3>0) p+=world[w.boneIndex3].MultiplyPoint3x4(v)*w.weight3;
                positions[i]=p;
            }
        }

        internal int LowestIndex(int side)
        {
            if(side<0 || side>1) throw new ArgumentOutOfRangeException(nameof(side));
            int low=start[side];
            for(int i=low+1;i<start[side+1];i++)
                if(positions[i].y<positions[low].y) low=i;
            return low;
        }

        internal Vector3 Landmark(int index)=>positions[index];
        public float Measure(int side,out Vector3 lowest)
        {
            lowest=positions[LowestIndex(side)];
            return lowest.y;
        }
    }
}
