using System;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Object=UnityEngine.Object;

namespace Neuralife.VirtualHand.GloveVR
{
    public sealed class VrDesk
    {
        public readonly Transform root,ball,cup,post;
        public readonly GraspGeometryTarget target;
        public readonly Transform[] marks=new Transform[2];
        readonly SkinReader[] readers=new SkinReader[2];
        readonly FoamVisual foam;
        readonly VrBallGuard[] guard={new(),new()};
        readonly bool[] ready=new bool[2];
        readonly Transform halo;
        readonly Material haloInk;
        public float VisibleGapMm=>guard[lab.side].VisibleGapMm;
        public Vector3 Push=>guard[lab.side].Shift;
        public void ResetSurface(){
            for(int i=0;i<2;i++){ready[i]=false;guard[i].Reset();}
        }
        public Vector3 SurfaceOffset(int i){
            if(!lab.contact||!ball.gameObject.activeSelf||!lab.wrist[i].gameObject.activeSelf){
                guard[i].Reset();ready[i]=false;return Vector3.zero;
            }
            var away=lab.wrist[i].position-ball.position;
            if(away.sqrMagnitude>.34f*.34f&&i!=lab.side){guard[i].Reset();ready[i]=false;return Vector3.zero;}
            var sensor=readers[i];
            var channels=lab.Driver(i).LastControls;
            bool current=sensor.Current(target,generation,channels);
            if(ready[i]&&current)return guard[i].Shift;
            if(!current)
                sensor.Read(target,generation,lab.task==Exercise.Opposition?"pinch32":"foam72",GloveVrLab.Hand(i),channels);
            ready[i]=true;
            return guard[i].Project(sensor.Vertices,ball.position,target.sphereRadiusM,sensor.MinGap,away);
        }
        readonly GloveVrLab lab;
        int generation;
        public float Peak=>foam.PeakMm;
        public float Gap=>readers[lab.side].MinGap;
        public PadContact[] Pads=>readers[lab.side].Pads;
        public static Color Ink(int c)=>new Color((c>>16&255)/255f,(c>>8&255)/255f,(c&255)/255f);
        public static Transform Part(Transform parent,string name,PrimitiveType type,Vector3 at,Vector3 size,int rgb)
        {
            var t=GameObject.CreatePrimitive(type).transform;t.SetParent(parent,false);
            t.name=name;t.localPosition=at;t.localScale=size;
            Object.Destroy(t.GetComponent<Collider>());
            var m=t.GetComponent<Renderer>().material;
            m.color=Ink(rgb);m.SetFloat("_Glossiness",.17f);return t;
        }
        public VrDesk(GloveVrLab l)
        {
            lab=l;
            root=new GameObject("Seated desk | metres").transform;
            for(int i=0;i<2;i++)
            {
                var rig=i==0?l.rig.leftDriver:l.rig.rightDriver;
                var s=rig.gameObject.AddComponent<ElenaSkinContactSampler>();
                s.skinRenderer=GloveVisualBinder.Body(rig);
                s.handDriver=rig;s.hand=(FingerContactHand)i;
                if(!s.TryResolve(out string reason))throw new Exception(reason);
                readers[i]=new SkinReader(s,l.wrist[i]);
                foreach(var r in l.wrist[i].GetComponentsInChildren<SkinnedMeshRenderer>(true))r.updateWhenOffscreen=true;
            }
            Part(root,"Oak",PrimitiveType.Cube,new Vector3(0,-.035f,.01f),new Vector3(1.57f,.062f,.85f),0xC7AF96);
            Part(root,"Mat trim",PrimitiveType.Cylinder,new Vector3(0,-.001f,0),new Vector3(.90f,.002f,.62f),0x426680);
            Part(root,"Mat",PrimitiveType.Cylinder,Vector3.zero,new Vector3(.892f,.002f,.612f),0xA4C4D4);
            for(int i=0;i<2;i++)
            {
                marks[i]=Part(root,"Wrist mark",PrimitiveType.Cylinder,Vector3.zero,new Vector3(.062f,.001f,.062f),0xE2FAFF);
                Part(marks[i],"Centre",PrimitiveType.Cylinder,Vector3.up,new Vector3(.78f,.4f,.78f),0x209FBC);
            }
            for(int j=-6;j<=6;j++)
                Part(root,"Scale",PrimitiveType.Cube,new Vector3(.047f*j,.003f,.155f),new Vector3(.002f,.0009f,j%3==0?.018f:.008f),0xEBF4FA);
            post=Part(root,"Fixed support",PrimitiveType.Cylinder,Vector3.zero,Vector3.one,0x527292);
            halo=Part(root,"Contact cue",PrimitiveType.Cylinder,Vector3.zero,new Vector3(.094f,.0015f,.094f),0x1876AD);
            haloInk=halo.GetComponent<Renderer>().material;
            Part(halo,"Inset",PrimitiveType.Cylinder,Vector3.up*.7f,new Vector3(.80f,.55f,.80f),0xD4ECF0);
            target=new GameObject("Fixed analytic surface").AddComponent<GraspGeometryTarget>();
            target.transform.SetParent(root,false);
            target.shape=GraspGeometryTarget.SurfaceShape.Sphere;
            ball=Object.Instantiate(Resources.Load<GameObject>("NeuralifePractice/Foam"),root).transform;
            foam=new FoamVisual(ball);
            cup=Part(root,"Stationary cup",PrimitiveType.Cylinder,Vector3.zero,new Vector3(.056f,.048f,.056f),0x008995);
            Part(cup,"Lip",PrimitiveType.Cylinder,new Vector3(0,1,0),new Vector3(1.04f,.04f,1.04f),0xE4FBFF);
            Part(cup,"Interior",PrimitiveType.Cylinder,new Vector3(0,1.04f,0),new Vector3(.92f,.01f,.92f),0x143642);
        }
        public Pose Mark(int i)
        {
            var sign=i==1?1:-1;
            bool active=lab.Dual||lab.Follow||lab.side==i;
            return new Pose(root.TransformPoint(new Vector3(sign*.146f,active?.106f:.058f,-.103f)),
                root.rotation*Quaternion.Euler(0,-sign*12,active?-sign*87:-sign*12));
        }
        public void Place()
        {
            generation++;ResetSurface();
            for(int j=0;j<2;j++){
                var p=root.InverseTransformPoint(Mark(j).position);p.y=.004f;marks[j].localPosition=p;
            }
            bool pinch=lab.task==Exercise.Opposition, isCup=lab.task==Exercise.Cup;
            bool sphere=lab.task==Exercise.Ball||pinch;
            var w=Mark(lab.side);float sign=lab.side==1?1:-1;
            var local=pinch?new Vector3(-sign*.033f,-.068f,.144f):
                    isCup?new Vector3(sign*.021f,-.071f,.090f):new Vector3(sign*.003f,-.072f,.096f);
            target.transform.position=ball.position=cup.position=w.position+w.rotation*local;
            float radius=target.sphereRadiusM=pinch?.016f:.036f;
            ball.localScale=Vector3.one*2*radius;
            // In flexion-only trials the prop is a reference, not a grasp target.
            if(lab.IntentPreview)
            {
                ball.localPosition=new Vector3(0,radius+.002f,.21f);
                cup.localPosition=new Vector3(0,.05f,.21f);
            }
            var q=isCup?cup.localPosition:ball.localPosition;float h=isCup?q.y-.048f:q.y-radius;
            post.localPosition=new Vector3(q.x,h*.5f,q.z);
            post.localScale=new Vector3(radius*.65f,h*.5f,radius*.65f);
            halo.localPosition=new Vector3(q.x,.003f,q.z);halo.gameObject.SetActive(lab.contact&&sphere);
            post.gameObject.SetActive(isCup&&!lab.IntentPreview||lab.contact&&sphere);
            cup.gameObject.SetActive(isCup);ball.gameObject.SetActive(sphere);
            foam.Reset(!lab.contact);
            // Keep a visible fixed base under the analytic target.
            if(post.gameObject.activeSelf)post.GetComponent<Renderer>().material.color=Ink(0x345978);
        }
        public void Sense(ExerciseSession score,GloveFrame f)
        {
            // Update the reader and the stop together, using a single raw bake.
            SurfaceOffset(lab.side);
            for(int j=0;j<6;j++)Pads[j].priorGap=Pads[j].gap;
            score.Sense(f,Pads,Gap);
        }
        public void Feedback(ExerciseSession score)
        {
            if(halo.gameObject.activeSelf)haloInk.color=Ink(lab.ContactInk);
            if(ball.gameObject.activeSelf)foam.Draw(score?.Support,Pads,!lab.contact,score?.Stage==Phase.Release);
        }
    }
}
