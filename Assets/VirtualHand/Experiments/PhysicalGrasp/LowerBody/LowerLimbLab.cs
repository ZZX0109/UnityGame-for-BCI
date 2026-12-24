using System;
using System.Collections.Generic;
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
        SkinnedMeshRenderer shoes;
        Mesh shoePose,sweater;
        readonly List<Vector3> vertices=new List<Vector3>(900);
        int[] shoeSide;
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
            body=GameObject.Find("Neuralife • Full Body").transform;
            var rig=body.GetComponentsInChildren<Transform>();
            legs=new[]{new LegChain(rig,-1),new LegChain(rig,1)};
            foreach(var arm in rig.Where(t=>t.name.StartsWith("upperarm_")))
                arm.rotation=Quaternion.AngleAxis(arm.name.EndsWith("_l")?25:-25,Vector3.forward)*arm.rotation;
            var clothes=body.GetComponentsInChildren<SkinnedMeshRenderer>();
            shoes=clothes.Single(s=>s.name.Contains("cloth_shoes"));
            FitHem(clothes.Single(s=>s.name.Contains("fisherman_sweater")));
            shoePose=new Mesh();shoePose.MarkDynamic();
            var bones=shoes.bones;
            shoeSide=shoes.sharedMesh.boneWeights.Select(w=>bones[w.boneIndex0].name.EndsWith("_l")?0:1).ToArray();
            CreateStage();ReadSoles();
            Debug.Log($"[LowerLab] {gameObject.scene.name} | {rig.Length} transforms | {shoes.name} {shoeSide.Length} vertices | hip/knee/ankle/ball L+R | sole mm {legs[0].floor*1000:F2}, {legs[1].floor*1000:F2} | FK idle");
        }

        void OnDestroy(){if(shoePose)Destroy(shoePose);if(sweater)Destroy(sweater);if(disc)Destroy(disc);if(text!=null && text.font)Destroy(text.font);}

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

        // Read the actual cloth shoes, including the toe weights, rather than ankle origins.
        void ReadSoles()
        {
            shoes.BakeMesh(shoePose,true);shoePose.GetVertices(vertices);
            legs[0].floor=legs[1].floor=float.PositiveInfinity;
            Matrix4x4 world=shoes.localToWorldMatrix;
            for(int i=0;i<vertices.Count;i++)
            {
                LegChain leg=legs[shoeSide[i]];
                leg.floor=Mathf.Min(leg.floor,world.MultiplyPoint3x4(vertices[i]).y);
            }
            for(int i=0;i<2;i++)
            {
                var leg=legs[i];var p=leg.ankle.position;
                contacts[i].position=new Vector3(p.x,.002f,p.z+.047f);
                float size=Mathf.Clamp01(1-Mathf.Max(0,leg.floor)*4);
                contacts[i].localScale=new Vector3(.155f*size,.001f,.315f*size);
            }
        }

        void ResetPose()
        {
            foreach(var leg in legs)leg.Reset();
            squat=phase=blend=travel=demoTime=0;
            demo=paused=running=false;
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
            if(mode==2 && !paused)
            {
                blend=Mathf.MoveTowards(blend,running?1:0,dt*3.2f);
                float delta=dt*speed*blend;
                phase=Mathf.Repeat(phase+delta/stride,1);travel=Mathf.Repeat(travel+delta,.2f);
            }
        }

        Vector3 Step(float t)
        {
            // Treadmill frame. Stance velocity exactly matches the moving grid.
            // Swing joins stance at the same velocity, with zero vertical takeoff speed.
            t=Mathf.Repeat(t,1);
            float u=Mathf.Clamp01((t-.5f)*2);
            float advance=.25f-t+u-Mathf.Sin(2*Mathf.PI*u)/(2*Mathf.PI);
            float h=Mathf.Sin(Mathf.PI*u);
            return new Vector3(0,lift*h*h,stride*advance)*blend;
        }

        void LateUpdate()
        {
            body.position=Vector3.zero;
            if(mode==0)foreach(var leg in legs)leg.Forward();
            else
            {
                float drop=mode==1?squat:0;
                for(int i=0;i<2;i++)
                {
                    var leg=legs[i];
                    targets[i]=leg.restAnkle+(mode==1?leg.offset:Step(phase+i*.5f));
                    drop=Mathf.Max(drop,leg.RequiredDrop(targets[i]));
                }
                body.position=Vector3.down*Mathf.Min(.28f,drop);
                for(int i=0;i<2;i++)legs[i].Inverse(targets[i]);
            }
            belt.localPosition=Vector3.back*travel;
            ReadSoles();
            PositionCamera();
        }

        void PositionCamera()
        {
            float left=Panel*Scale/Screen.width;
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


