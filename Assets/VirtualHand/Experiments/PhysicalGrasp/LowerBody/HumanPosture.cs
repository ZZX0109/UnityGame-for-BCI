using System;
using System.Linq;
using UnityEngine;

namespace Neuralife.LowerLimb
{
    public sealed partial class LowerLimbLab
    {
        [SerializeField] HumanSkin atlas,iris;
        public HumanSkin Avatar {get;private set;}
        public IBodySource InputSource {get;set;}
        public ISoleProbe ContactSensor=>soles;
        public bool LegsOverlap {get;private set;}
        Transform legacy,pelvis,spine;
        Quaternion pelvisBind,spineBind;
        Vector3 origin;
        int variant,motion;
        HumanView display=HumanView.Training;
        float progress,lean,tilt,height=1.76f,legRatio=1;
        bool transition;
        static readonly string[] Bodies={"Atlas · 男","Iris · 女","旧版对照"};
        static readonly string[] Styles={"科技白","康复运动服","解剖调试"};
        static readonly string[] Postures={"手动","坐姿","深蹲","坐 → 站"};
        public void SetAppearance(HumanView value){
            display=value;
            if(Avatar)Avatar.SetView(value);
        }
        public void Calibrate(float metres,float legLengthFactor)
        {
            if(!Avatar||!float.IsFinite(metres)||!float.IsFinite(legLengthFactor))return;
            height=Mathf.Clamp(metres,1.40f,2.05f);
            legRatio=Mathf.Clamp(legLengthFactor,.94f,1.06f);
            SelectHuman(variant,true);
        }
        void SelectHuman(int index,bool keepSize=false)
        {
            if(legs!=null){
                ResetPose();
                pelvis.localRotation=pelvisBind;spine.localRotation=spineBind;
                foreach(var leg in legs)leg.Forward();
                body.position=Vector3.zero;
                if(Avatar){Avatar.gameObject.SetActive(false);Destroy(Avatar.gameObject);}
            }
            variant=index;mode=0;origin=Vector3.zero;
            if(!keepSize){height=index==0?1.76f:1.65f;legRatio=1;}
            legacy.gameObject.SetActive(index==2);
            Avatar=index==2?null:Instantiate(index==0?atlas:iris);
            body=Avatar?Avatar.transform:legacy;
            var rig=body.GetComponentsInChildren<Transform>();
            pelvis=Avatar?Avatar.pelvis:rig.Single(t=>t.name=="pelvis");
            spine=Avatar?Avatar.spine:rig.Single(t=>t.name=="spine_01");
            pelvisBind=pelvis.localRotation;spineBind=spine.localRotation;
            if(Avatar||!sweater)foreach(var arm in rig.Where(t=>t.name.StartsWith("upperarm_")))
                arm.rotation=Quaternion.AngleAxis(arm.name.EndsWith("_l")?25:-25,Vector3.forward)*arm.rotation;
            LegChain[] Chains()=>Avatar?new[]{new LegChain(Avatar.left,-1),new LegChain(Avatar.right,1)}:
                new[]{new LegChain(rig,-1),new LegChain(rig,1)};
            SkinnedMeshRenderer surface;
            if(Avatar){
                float nominal=index==0?1.76f:1.65f;
                float length=Avatar.left.hip.position.y-Avatar.left.ankle.position.y;
                body.localScale*=height/(nominal+length*(legRatio-1));
                foreach(var chain in new[]{Avatar.left,Avatar.right}){
                    chain.knee.localPosition*=legRatio;chain.ankle.localPosition*=legRatio;
                }
                surface=Avatar.surface;Avatar.SetView(display);
            }else{
                var clothes=body.GetComponentsInChildren<SkinnedMeshRenderer>();
                if(!sweater)FitHem(clothes.Single(s=>s.name.Contains("fisherman_sweater")));
                surface=clothes.Single(s=>s.name.Contains("cloth_shoes"));
            }
            legs=Chains();soles=new SkinSoles(surface,legs,!Avatar);
            soles.Bake();
            origin.y=-Mathf.Min(soles.Measure(0,out _),soles.Measure(1,out _));
            body.position=origin;
            legs=Chains();ReadSoles();
            Debug.Log($"[LL01] {body.name} hip={legs[0].hip.position:F4} knee={legs[0].knee.position:F4} ankle={legs[0].ankle.position:F4} toe={legs[0].toe.position:F4} floor={legs[0].floor:F5} offset={origin.y:F5}");
        }

        // Feet are constrained in the lab frame; pelvic tilt is independent of
        // the commanded leg frames. Trunk angles are relative to the pelvis.
        static Quaternion Bounded(Vector3 v,float limit)=>Quaternion.Euler(
            Mathf.Clamp(v.x,-limit,limit),Mathf.Clamp(v.y,-limit,limit),Mathf.Clamp(v.z,-limit,limit));
        static bool Valid(Vector3 v)=>float.IsFinite(v.sqrMagnitude);
        bool HandlePosture()
        {
            pelvis.localRotation=pelvisBind;spine.localRotation=spineBind;
            var p=new Vector3(tilt,0,0);var s=new Vector3(lean,0,0);
            bool external=InputSource!=null;
            if(external){
                if(!InputSource.TrySample(Time.timeAsDouble,out var cmd)||!Valid(cmd.pelvisOffset)||
                   !Valid(cmd.pelvisDegrees)||!Valid(cmd.trunkDegrees)||!cmd.left.Valid||!cmd.right.Valid){
                    foreach(var leg in legs){leg.Reset();leg.Forward();}return true;
                }
                p=cmd.pelvisDegrees;s=cmd.trunkDegrees;body.position+=Vector3.ClampMagnitude(cmd.pelvisOffset,.45f);
                cmd.left.Write(legs[0].angles);cmd.right.Write(legs[1].angles);
            }
            if(!external&&mode==0&&motion!=0){
                float u=Mathf.SmoothStep(0,1,progress);
                float bend=(motion==2?124:90)*u;
                float ankle=(motion==2?22:0)*u+10*4*u*(1-u);
                s.x+=(motion==2?28*u:0)+22*4*u*(1-u);
                var command=new LimbCommand{flex=bend-ankle,knee=bend,dorsiflex=ankle};
                foreach(var leg in legs)command.Write(leg.angles);
            }
            pelvis.rotation=Bounded(p,20)*pelvis.rotation;
            spine.rotation=Bounded(s,48)*spine.rotation;
            if(!external&&(motion==0||mode!=0))return false;
            foreach(var leg in legs)leg.Forward();
            if(!external){
                // Equal sagittal commands on a symmetric rig preserve both foot frames.
                body.position+=((legs[0].restAnkle-legs[0].ankle.position)+(legs[1].restAnkle-legs[1].ankle.position))*.5f;
            }
            return true;
        }
        void CheckOverlap()
        {
            // Conservative opposing-segment spheres; excludes the shared pelvis.
            LegsOverlap=false;
            for(int i=1;i<=10;i++)for(int j=1;j<=10;j++){
                Vector3 Point(LegChain l,int k)=>k<=5?Vector3.Lerp(l.hip.position,l.knee.position,k*.2f):
                    Vector3.Lerp(l.knee.position,l.ankle.position,(k-5)*.2f);
                float radius=(i<5?.063f:.041f)+(j<5?.063f:.041f);
                if((Point(legs[0],i)-Point(legs[1],j)).sqrMagnitude<radius*radius){LegsOverlap=true;return;}
            }
        }
        void AppearancePanel()
        {
            int index=GUILayout.Toolbar(variant,Bodies);
            if(index!=variant)SelectHuman(index);
            if(Avatar){
                var viewMode=(HumanView)GUILayout.Toolbar((int)display,Styles);
                if(display!=viewMode)SetAppearance(viewMode);
            }
            if(mode==0){
                int pose=GUILayout.Toolbar(motion,Postures);
                if(pose!=motion){ResetPose();motion=pose;progress=1;transition=pose==3;}
                if(motion!=0){
                    float next=Field("屈曲进度",progress,0,1,"%");
                    if(next!=progress){transition=false;progress=next;}
                    if(GUILayout.Button("坐站回放")){motion=3;progress=1;transition=true;}
                }
            }
            tilt=Field("骨盆前倾",tilt,-20,20);lean=Field("躯干前屈",lean,-25,45);
            if(LegsOverlap)GUILayout.Label("双腿碰撞预警 · 检查内收与交叉");
        }
        void CalibrationPanel()
        {
            if(!Avatar)return;
            GUILayout.Label("比例标定 · 应用后回到站姿",GUI.skin.box);
            float h=Field("身高",height,1.4f,2.05f,"cm");
            float ratio=Field("腿长比例",legRatio,.94f,1.06f,"%");
            if(h!=height||ratio!=legRatio)Calibrate(h,ratio);
        }
    }
}
