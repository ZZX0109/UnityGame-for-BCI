using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.LowerLimb
{
    public sealed partial class LowerLimbLab : MonoBehaviour
    {
        [SerializeField] Shader stageShader;
        Camera view;
        Transform body;
        LegChain[] legs;
        LegChain Current=>legs[selected];
        Mesh sweater;
        SkinSoles soles;
        int selected,axis,mode,focus=0;
        bool overlay=false,linked,running,demo,paused;
        float yaw=23,pitch=8,zoom=1,phase,speed=.72f,stride=.72f,lift=.085f,blend,squat,demoTime;
        readonly Vector3[] targets=new Vector3[2];
        readonly Transform[] contacts=new Transform[2];
        Transform belt;
        float travel;

        void Awake()
        {
            
            
            view=Camera.main;
            legacy=GameObject.Find("Neuralife • Full Body").transform;
            CreateStage();
            SelectHuman(atlas?0:2);
            BeginStudy();
        }

        void OnDestroy(){if(sweater)Destroy(sweater);if(disc)Destroy(disc);if(text!=null && text.font)Destroy(text.font);}

        // The authored sweater hem and waistband overlap. Expand only the torso hem
        // in bind pose, preserving its skin weights and the original source mesh.
        void FitHem(SkinnedMeshRenderer top)
        {
            sweater=Instantiate(top.sharedMesh);
            var points=sweater.vertices;
            var weights=sweater.boneWeights;
            var bones=top.bones;
            var binds=sweater.bindposes;
            for(int i=0;i<points.Length;i++)
            {
                int j=weights[i].boneIndex0;
                if(bones[j].name!="pelvis" && !bones[j].name.StartsWith("spine") && !bones[j].name.StartsWith("thigh"))continue;
                var world=bones[j].localToWorldMatrix*binds[j];
                var p=world.MultiplyPoint3x4(points[i]);
                float u=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.09f,.97f,p.y));
                p.x*=1+.16f*u;p.z=(p.z+.012f)*(1+.23f*u)-.012f;
                points[i]=world.inverse.MultiplyPoint3x4(p);
            }
            sweater.vertices=points;sweater.RecalculateBounds();top.sharedMesh=sweater;
        }

        void ReadSoles()
        {
            soles.Bake();
            for(int i=0;i<2;i++)
            {
                var leg=legs[i];
                leg.floor=soles.Measure(i,out var p);
                contacts[i].position=new Vector3(p.x,.002f,p.z);
                float size=Mathf.Clamp01(1-Mathf.Max(0,leg.floor)*4);
                contacts[i].localScale=new Vector3(.096f*size,.001f,.096f*size);
            }
            CheckOverlap();
        }

        void ResetPose()
        {
            foreach(var leg in legs)leg.Reset();
            squat=phase=blend=travel=demoTime=0;
            halfPhase=lead=landing=beltStep=0; supportSide=0;
            demo=paused=running=false;
            motion=0;progress=lean=tilt=0;transition=false;
        }
        void Switch(int next)
        {
            if(next==mode)return;
            ResetPose();mode=next;
            if(focus==2)SetFocus(1);
        }
        void SetFocus(int next)
        {
            focus=next;zoom=1;
            if(next==2){yaw=selected==0?-61:61;pitch=12;}
        }
        void SetAngle(int index,float v)
        {
            Current.angles[index]=v;
            if(linked)legs[1-selected].angles[index]=v;
        }
        void StartAxis()
        {
            if(demo){demo=false;return;}
            ResetPose();demo=true;
        }
        void TogglePlay()
        {
            if(mode==0)StartAxis();
            if(mode==2){if(paused)paused=false;else running=!running;}
        }
        void Update()
        {
            if (StudyTick())
            {
                if (mode == 2 && blend > 0f) SetSteadyPhase();
                return;
            }
            if(transition){progress=Mathf.MoveTowards(progress,0,Time.deltaTime*.53f);if(progress<=0)transition=false;}
            if(Input.GetKeyDown(KeyCode.Escape))Application.Quit();
            if(Input.GetKeyDown(KeyCode.Alpha1))Switch(0);
            if(Input.GetKeyDown(KeyCode.Alpha2))Switch(1);
            if(Input.GetKeyDown(KeyCode.Alpha3))Switch(2);
            if(Input.GetKeyDown(KeyCode.Space))TogglePlay();
            if(Input.GetKeyDown(KeyCode.Tab))overlay=!overlay;
            if(Input.GetKeyDown(KeyCode.Home))ResetPose();
            
            
            if(Input.mousePosition.x>Panel*Scale)
            {
                if(Input.GetMouseButton(1))
                {
                    yaw-=Input.GetAxisRaw("Mouse X")*3;pitch=Mathf.Clamp(pitch-Input.GetAxisRaw("Mouse Y")*2,-5,65);
                }
                zoom=Mathf.Clamp(zoom*Mathf.Exp(-Input.mouseScrollDelta.y*.1f),.55f,2.1f);
            }
            float dt=Mathf.Min(.05f,Time.deltaTime);
            if(mode==0 && demo)
            {
                demoTime+=dt;
                float u=demoTime/4.5f;
                if(u>=1){demo=false;SetAngle(axis,0);}
                else
                {
                    float wave=Mathf.Sin((u*2%1)*Mathf.PI);
                    SetAngle(axis,wave*wave*(u<.5f?LegChain.Max[axis]:LegChain.Min[axis]));
                }
            }
            if(mode==2 && !paused) AdvanceGait(dt);
        }

        float halfPhase, lead, landing, beltStep, peakLift;
        int supportSide;

        // Plan from one double-support pose to the next. A stop finishes
        // the current swing, then brings the trailing foot level. Neither
        // planted ankle is rescaled when stride or playback changes.
        void AdvanceGait(float dt)
        {
            if (!(stride > 0f && speed > 0f) || !float.IsFinite(stride) || !float.IsFinite(speed)) return;
            while (dt > 0f)
            {
                if (halfPhase == 0f)
                {
                    if (lead == 0f && !running) return;
                    landing = running ? stride * .25f : 0f;
                    peakLift = lift;
                }
                float duration = (lead > 0f && landing > 0f ? lead + landing :
                                  2f * (lead + landing)) / speed;
                float remaining = duration * (1f - halfPhase);
                halfPhase = dt >= remaining ? 1f : halfPhase + dt / duration;
                float u = halfPhase;
                // Integral of smoothstep: start and brake at zero belt speed.
                float ramp = u * u * u * (2f - u);
                float moved = (lead + landing) * (lead == 0f ? ramp : landing == 0f ? 2f*u - ramp : u);
                travel = Mathf.Repeat(travel + (moved - beltStep), .2f);
                beltStep = moved;
                phase = (supportSide + u) * .5f;
                blend = 1f;
                if (u < 1f) return;
                dt -= remaining;
                lead = landing;
                halfPhase = beltStep = 0f;
                supportSide = 1 - supportSide;
                if (lead == 0f)
                {
                    phase = blend = 0f;
                    supportSide = 0;
                    return;
                }
                phase = supportSide * .5f;
            }
        }

        Vector3 WalkingOffset(int side)
        {
            if (supportSide == side) return Vector3.back * (beltStep - lead);
            float u = halfPhase;
            float swing = u - Mathf.Sin(2f * Mathf.PI * u) / (2f * Mathf.PI);
            float height = Mathf.Sin(Mathf.PI * u);
            return new Vector3(0f, peakLift * height * height,
                -lead - beltStep + 2f * (lead + landing) * swing);
        }

        // A recorded phase indexes the same trajectory at steady speed.
        void SetSteadyPhase()
        {
            float cycles = Mathf.Repeat(phase, 1f) * 2f;
            supportSide = cycles < 1f ? 0 : 1;
            halfPhase = cycles - supportSide;
            lead = landing = stride * .25f;
            beltStep = halfPhase * stride * .5f;
            peakLift = lift;
        }

        void LateUpdate()
        {
            ApplyPose();
            belt.localPosition=Vector3.back*travel;
            ReadSoles();
            if(!onHeadset)PositionCamera();
            SampleStudy();
        }

        void ApplyPose()
        {
            body.position=origin;
            if(HandlePosture())return;
            if(mode==0)foreach(var leg in legs)leg.Forward();
            else
            {
                float drop=mode==1?squat:0;
                for(int i=0;i<2;i++)
                {
                    var leg=legs[i];
                    targets[i]=leg.restAnkle+(mode==1 ? leg.offset :
                        WalkingOffset(i));
                    drop=Mathf.Max(drop,leg.RequiredDrop(targets[i]));
                }
                body.position=origin+Vector3.down*Mathf.Min(.28f,drop);
                for(int i=0;i<2;i++)legs[i].Inverse(targets[i]);
            }
        }

        void PositionCamera()
        {
            float left=recording?0:Panel*Scale/Screen.width;
            view.rect=new Rect(0,0,1,1);
            Vector3 center=focus==0?new Vector3(0,.85f,0):focus==1?new Vector3(0,.515f,0):Current.ankle.position+new Vector3(0,.03f,.045f);
            float radius=focus==0?1.09f:focus==1?.687f:.294f;
            view.orthographicSize=radius*zoom*Mathf.Max(1,.88f/(view.aspect*(1-left)));
            view.transform.rotation=Quaternion.Euler(pitch,180+yaw,0);
            view.transform.position=center-view.transform.forward*4-view.transform.right*(left*view.aspect*view.orthographicSize);
        }
        void CreateStage()
        {
            view.clearFlags=CameraClearFlags.SolidColor;view.backgroundColor=Hex(0x303D50);
            view.orthographic=true;view.nearClipPlane=.1f;view.farClipPlane=12;
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=Hex(0x737F8E);
            RenderSettings.reflectionIntensity=.12f;
            void LightAt(Vector3 direction,float power,Color color)
            {
                var l=new GameObject("Studio light").AddComponent<Light>();l.type=LightType.Directional;
                l.transform.rotation=Quaternion.LookRotation(direction);l.color=color;l.intensity=power;
            }
            LightAt(new Vector3(-.5f,-.5f,-1),.78f,Color.white);
            LightAt(new Vector3(.58f,-.6f,.56f),.6f,Hex(0xDEEBFF));
            var shader=stageShader;
            if(!shader)shader=Shader.Find("Standard");
            Material Paint(int rgb)=>new Material(shader){color=Hex(rgb)};
            var grid=Paint(0x526074);var shadow=Paint(0x192331);
            belt=new GameObject("20 cm grid").transform;
            Transform Shape(PrimitiveType type,Material material,Vector3 size,Vector3 pos)
            {
                var o=GameObject.CreatePrimitive(type);Destroy(o.GetComponent<Collider>());
                o.GetComponent<Renderer>().sharedMaterial=material;
                o.transform.position=pos;o.transform.localScale=size;
                return o.transform;
            }
            for(int i=-7;i<=7;i++)
            {
                float len=2*Mathf.Sqrt(2.28f-i*i*.04f);
                Shape(PrimitiveType.Cube,grid,new Vector3(.002f,.001f,len),new Vector3(i*.2f,0,0));
                Shape(PrimitiveType.Cube,grid,new Vector3(len,.001f,.002f),new Vector3(0,0,i*.2f)).SetParent(belt);
            }
            for(int i=0;i<2;i++)contacts[i]=Shape(PrimitiveType.Cylinder,shadow,Vector3.one,Vector3.zero);
        }
    }
}


