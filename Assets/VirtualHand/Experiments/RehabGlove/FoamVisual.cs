using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Renderer owns only the mesh copy. The undeformed analytic target is the contact reference.
    sealed class FoamVisual
    {
        readonly Mesh mesh;
        readonly Transform ball;
        readonly Vector3[] rest,work,radial,shading;
        readonly Material reference,solid;
        Material material;
        readonly Renderer surface;
        readonly Vector3[] normals=new Vector3[5];
        readonly float[] dent=new float[5];
        readonly Color neutral=new Color(.105f,.41f,.86f);
        readonly Color supported=new Color(.04f,.66f,.67f);
        public float PeakMm {get;private set;}
        public FoamVisual(Transform t)
        {
            ball=t;surface=t.GetComponent<Renderer>();solid=surface.material;
            reference=new Material(Resources.Load<Shader>("NeuralifePractice/Reference"));
            mesh=t.GetComponent<MeshFilter>().mesh;mesh.MarkDynamic();
            rest=mesh.vertices;work=new Vector3[rest.Length];
            radial=new Vector3[rest.Length];shading=new Vector3[rest.Length];
            for(int k=0;k<rest.Length;k++)radial[k]=rest[k].normalized;
            solid.SetFloat("_Glossiness",.23f);
        }
        public void Reset(bool ghost)
        {
            surface.sharedMaterial=material=ghost?reference:solid;
            surface.shadowCastingMode=ghost?ShadowCastingMode.Off:ShadowCastingMode.On;
            material.color=ghost?new Color(.16f,.57f,.93f,.32f):neutral;
            System.Array.Clear(dent,0,5);
            PeakMm=0;mesh.vertices=rest;mesh.normals=radial;
        }
        public void Draw(ContactSupport contact,PadContact[] pads,bool ghost,bool qualified)
        {
            bool support=contact!=null&&contact.Stable;
            Color tint=(support||ghost&&qualified)?supported:(!ghost&&contact?.Mask>0?new Color(.06f,.54f,.92f):neutral);
            tint.a=ghost?.32f:1;
            material.color=Color.Lerp(material.color,tint,Time.unscaledDeltaTime*14);
            if(ghost)return;
            bool dirty=false;
            for(int j=0;j<5;j++)
            {
                bool active=support&&pads!=null&&(contact.Mask&(1<<j))!=0;
                if(active)
                {
                    var local=ball.InverseTransformDirection(pads[j].normal);
                    dirty|=(normals[j]-local).sqrMagnitude>1e-5f;
                    normals[j]=local;
                }
                // Limit the discrepancy from the fixed surface. No force estimate.
                float goal=active?Mathf.Clamp(.98f-pads[j].gap,.15f,1.1f):0;
                float value=Mathf.MoveTowards(dent[j],goal,Time.unscaledDeltaTime*7);
                dirty|=value!=dent[j];dent[j]=value;
            }
            if(!dirty)return;
            PeakMm=0;
            for(int i=0;i<rest.Length;i++)
            {
                var n=radial[i];
                float d=0;Vector3 slope=Vector3.zero;
                for(int j=0;j<5;j++)if(dent[j]>0)
                {
                    float falloff=Mathf.Clamp01((Vector3.Dot(n,normals[j])-.915f)/.085f);
                    if(dent[j]*falloff*falloff<=d)continue;
                    d=dent[j]*falloff*falloff;
                    slope=Vector3.ProjectOnPlane(normals[j],n)*(2*dent[j]*falloff/.085f);
                }
                work[i]=rest[i]-n*(d*.001f/ball.localScale.x);
                shading[i]=(n+slope/(ball.localScale.x*500-d)).normalized;
                PeakMm=Mathf.Max(PeakMm,d);
            }
            mesh.vertices=work;mesh.normals=shading;
        }
    }
}