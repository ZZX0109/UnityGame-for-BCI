using System;
using System.Linq;
using UnityEngine;

namespace Neuralife.LowerLimb
{
    public enum HumanView { Porcelain, Training, Anatomy }

    // Inputs are relative to a calibrated standing frame. Units: degrees, metres.
    public struct LimbCommand
    {
        public float flex, abduct, external, knee, dorsiflex, invert, forefoot;
        internal bool Valid=>float.IsFinite(flex+abduct+external+knee+dorsiflex+invert+forefoot);
        internal void Write(float[] values)
        {
            values[0]=flex; values[1]=abduct; values[2]=external; values[3]=knee;
            values[4]=dorsiflex; values[5]=invert; values[6]=forefoot;
        }
    }

    public struct BodyCommand
    {
        public LimbCommand left, right;
        public Vector3 pelvisOffset, pelvisDegrees, trunkDegrees;
    }

    public interface IBodySource { bool TrySample(double time, out BodyCommand pose); }
    public interface ISoleProbe { float Measure(int side, out Vector3 lowest); }

    [Serializable]
    public class LegBinding
    {
        public Transform hip,knee,ankle,toe;
        // Imported rigs can retain their authored names and axes.
        public LegBinding(Transform hip, Transform knee, Transform ankle, Transform toe)
        {
            this.hip=hip; this.knee=knee; this.ankle=ankle; this.toe=toe;
        }
        public LegBinding(Transform[] rig,int side)
        {
            Transform Bone(string name)=>rig.Single(t=>t.name==name+(side<0?"_l":"_r"));
            hip=Bone("thigh");knee=Bone("calf");ankle=Bone("foot");toe=Bone("ball");
        }
    }

    public sealed class HumanSkin : MonoBehaviour
    {
        public LegBinding left,right;
        public Transform pelvis,spine,head,leftWrist,rightWrist;
        public SkinnedMeshRenderer surface,eyes;
        public Material matte,graphite;
        Material[] suit,gaze;

        public void SetView(HumanView mode)
        {
            suit ??= surface.sharedMaterials;
            // Some FBXs pack eyes into the same multi-material skin.
            if(eyes && eyes!=surface) gaze ??= eyes.sharedMaterials;
            var tint=mode==HumanView.Porcelain?matte:graphite;
            surface.sharedMaterials=mode==HumanView.Training?suit:Enumerable.Repeat(tint,suit.Length).ToArray();
            if(eyes && eyes!=surface)eyes.sharedMaterials=mode==HumanView.Training?gaze:Enumerable.Repeat(tint,gaze.Length).ToArray();
        }
    }

    // Use only foot-weighted vertices. Do not infer the floor from the ankle or
    // assume a particular shoe. Samples include the articulated forefoot.
    internal sealed class SkinSoles : ISoleProbe
    {
        readonly int[][] sides;
        readonly Transform[] bones;
        readonly Matrix4x4[] bind,world;
        readonly Vector3[] points;
        readonly BoneWeight[] weights;
        public SkinSoles(SkinnedMeshRenderer renderer, LegChain[] legs, bool shoes)
        {
            bones=renderer.bones;
            var mesh=renderer.sharedMesh;
            bind=mesh.bindposes;world=new Matrix4x4[bones.Length];
            weights=mesh.boneWeights;points=mesh.vertices;
            sides=legs.Select(leg=>Enumerable.Range(0,weights.Length).Where(i=>{
                var bone=bones[weights[i].boneIndex0];
                return shoes ? bone.name.EndsWith(leg.sign<0?"_l":"_r") : bone==leg.ankle||bone==leg.toe;
            }).ToArray()).ToArray();
            if(sides.Any(s=>s.Length==0))throw new InvalidOperationException("Missing weighted foot surface");
        }
        public void Bake(){
            for(int i=0;i<bones.Length;i++)world[i]=bones[i].localToWorldMatrix*bind[i];
        }
        public float Measure(int side,out Vector3 lowest)
        {
            lowest=Vector3.positiveInfinity;
            foreach(int index in sides[side]){
                var w=weights[index];var v=points[index];
                var p=world[w.boneIndex0].MultiplyPoint3x4(v)*w.weight0;
                if(w.weight1>0)p+=world[w.boneIndex1].MultiplyPoint3x4(v)*w.weight1;
                if(w.weight2>0)p+=world[w.boneIndex2].MultiplyPoint3x4(v)*w.weight2;
                if(w.weight3>0)p+=world[w.boneIndex3].MultiplyPoint3x4(v)*w.weight3;
                if(p.y<lowest.y)lowest=p;
            }
            return lowest.y;
        }
    }
}
