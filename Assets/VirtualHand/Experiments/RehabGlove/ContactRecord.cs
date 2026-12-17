using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;
using System;
using System.IO;
using System.Globalization;

namespace Neuralife.VirtualHand.RehabGlove
{
    // One read-only sample on each changed final pose. Duration still advances on each new source sample.
    sealed class SkinReader
    {
        readonly ElenaSkinContactSampler skin;
        readonly int[] palm;
        readonly float[] previous=new float[20];
        readonly int[] closest=new int[6];
        readonly float[] distance=new float[6];
        readonly Transform root;
        Matrix4x4 pose;
        Vector3 center;
        int generation;
        public readonly PadContact[] Pads=new PadContact[6];
        public float MinGap {get;private set;}
        // Borrow the current Elena bake only until the next read on this sampler.
        internal System.Collections.Generic.IReadOnlyList<Vector3> Vertices {get;private set;}
        public SkinReader(ElenaSkinContactSampler skin,Transform root)
        {
            this.skin=skin;this.root=root;
            var bones=skin.skinRenderer.bones;
            var weights=skin.skinRenderer.sharedMesh.boneWeights;
            palm=new int[weights.Length];
            for(int i=0;i<weights.Length;i++)
            {
                string n=bones[weights[i].boneIndex0].name;
                // The Elena palmar surface is also weighted to the metacarpal bases.
                palm[i]=n.Contains("_base")||n.StartsWith("hand.")||n.Contains("_01.")?5:-1;
            }
        }
        public bool Current(GraspGeometryTarget target,int gen,float[] channels)
        {
            bool changed=gen!=generation||!pose.Equals(root.localToWorldMatrix)||!center.Equals(target.transform.position);
            for(int j=0;j<20;j++)changed|=channels[j]!=previous[j];
            return !changed;
        }
        public void Read(GraspGeometryTarget target,int gen,string id,SeatedHandSide hand,float[] channels)
        {
            if(Current(target,gen,channels))return;
            generation=gen;pose=root.localToWorldMatrix;center=target.transform.position;
            Array.Copy(channels,previous,20);
            Array.Fill(distance,float.MaxValue);Array.Fill(closest,-1);
            Array.Clear(Pads,0,6);
            Vertices=null;MinGap=float.MaxValue;
            if(!skin.TryReadBakedSkin(out var points,out var digit)){generation=-1;return;}
            Vertices=points;
            float min=float.MaxValue;
            for(int v=0;v<points.Count;v++)
            {
                float d=(points[v]-center).sqrMagnitude;
                if(d<min)min=d;
                int j=digit[v]>=0?digit[v]:palm[v];
                if(j>=0&&d<distance[j]){distance[j]=d;closest[j]=v;}
            }
            MinGap=(Mathf.Sqrt(min)-target.sphereRadiusM)*1000;
            for(int j=0;j<6;j++)
            {
                var pad=new PadContact{digit=j,target=id,generation=gen,side=hand};
                if(closest[j]>=0 && target.TryProject(points[closest[j]],out var hit))
                {
                    pad.valid=hit.GeometryValid;
                    pad.point=hit.SurfaceWorldM;pad.normal=hit.SurfaceNormalWorld;pad.gap=hit.SignedDistanceM*1000;
                }
                Pads[j]=pad;
            }
        }
    }

    public static class ContactRecord
    {
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        public static string Line(PadContact a,double t,long seq,int step,ContactSupport.Evidence state,float min)
        {
            var p=a.point;var n=a.normal;
            return FormattableString.Invariant($"{t:R},{a.side},{a.digit},{a.target},{a.generation},{seq},{step},{p.x:R},{p.y:R},{p.z:R},{n.x:R},{n.y:R},{n.z:R},{a.gap:R},{(a.valid?1:0)},{state},ElenaSkin,{min:R},{a.priorGap:R},{a.boundDelta:R}");
        }
        public static void Read(StreamReader reader,ExerciseSession session,GloveFrame f,int tick,PadContact[] pads)
        {
            string label=null;float minimum=0;
            for(int i=0;i<6;i++)
            {
                var r=reader.ReadLine()?.Split(',');
                float N(int j)=>float.Parse(r[j],Inv);
                if(r?.Length!=20 || !float.IsFinite(N(18)) || !(N(19)>=0 && N(19)<=1)||r[1]!=f.Hand.ToString()||int.Parse(r[2])!=i||r[3]!=session.ObjectId||
                    long.Parse(r[5])!=f.Sequence||int.Parse(r[6])!=tick||Math.Abs(double.Parse(r[0],Inv)-f.TimeS)>1e-6||r[16]!="ElenaSkin")
                    throw new InvalidDataException($"contacts.csv 记录不匹配，步 {tick} 指 {i}");
                if(i==0){label=r[15];minimum=N(17);}
                if(label!=r[15]||!float.IsFinite(minimum)||N(17)!=minimum)throw new InvalidDataException("contacts.csv 状态不一致");
                pads[i]=new PadContact{digit=i,target=r[3],generation=int.Parse(r[4]),side=f.Hand,point=new Vector3(N(7),N(8),N(9)),
                    normal=new Vector3(N(10),N(11),N(12)),gap=N(13),valid=r[14]=="1",priorGap=N(18),boundDelta=N(19)};
            }
            session.Sense(f,pads,minimum);
            if(session.Support.State.ToString()!=label)throw new InvalidDataException($"contacts.csv 判据冲突 {tick}");
        }
    }
}
