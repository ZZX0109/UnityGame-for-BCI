using System;
using UnityEngine;

namespace Neuralife.Rehab
{
    public sealed partial class RehabView
    {
        M01Display pedals;
        bool showDiagram, unavailable;

        void ReleasePedals()
        {
            pedals?.Dispose();
            pedals=null;
            unavailable=false;
        }

        void LateUpdate()
        {
            if (!(Current is Pedals p) || showDiagram || p.Locked || p.Missing || unavailable ||
                SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            try
            {
                if (pedals==null)
                {
                    pedals=new M01Display();
                    pedals.Build();
                }
                pedals.Refresh(p);
            }
            catch(Exception ex)
            {
                ReleasePedals();
                unavailable=true;
                Debug.LogWarning("[R5 M01] Using the original contact diagram. "+ex.Message);
            }
        }

        bool DrawPedals(Pedals p)
        {
            bool visible=!showDiagram && !p.Locked && !p.Missing && pedals!=null &&
                pedals.Trial==p && pedals.Image && pedals.Image.IsCreated();
            if (GUI.Button(new Rect(850,344,206,40),showDiagram?"显示立体坐姿":"显示原始接触图",button))
            {
                showDiagram=!showDiagram;
                if (showDiagram) ReleasePedals();
            }
            if (unavailable) Text(850,393,"立体视图不可用，已保留接触图",Canvas.Gold,16,330);
            if (!visible || showDiagram) return false;

            GUI.DrawTexture(new Rect(24,104,440,440),pedals.Image);
            RectFill(new Rect(464,104,360,440),"0E2132");
            Text(482,118,"接触诊断     "+p.Hits+" / "+p.Required+"     "+p.State,Canvas.White,19,336);
            Text(482,155,"脚侧            前掌          足跟",Canvas.Blue,17,330);
            for (int i=0;i<2;i++)
            {
                int y=187+36*i;
                Text(482,y,(i==0?"左脚":"右脚")+(p.Expected==i?"  ‹":""),p.Expected==i?Canvas.Gold:Canvas.White,18,90);
                for (int j=0;j<2;j++)
                {
                    var c=j==0?p.Front[i]:p.Heel[i];
                    string reading=c.HeightM.HasValue?(c.HeightM.Value*1000).ToString("F1")+" mm":"—";
                    Text(580+112*j,y,reading,c.Down?Canvas.Mint:Canvas.White,17,105);
                }
            }
            string Angle(string key)=>p.Metrics.TryGetValue(key,out var value) && value.HasValue?
                value.Value.ToString("F1")+"°":"—";
            Text(482,269,"背屈 "+Angle("ankleDeg")+"     内翻 "+Angle("inversionDeg"),Canvas.White,17,330);
            Text(482,299,"趾骨 "+(p.HasToe?Angle("toeDeg"):"无独立输入"),Canvas.Blue,16,330);
            // Reuse the original pedal and contact geometry. The full size view
            // remains available even if the skin, texture or pose is unavailable.
            var previous=GUI.matrix;
            GUI.matrix=previous*Matrix4x4.TRS(new Vector3(465-24*.44f,342-104*.44f,0),Quaternion.identity,Vector3.one*.44f);
            foreach(var mark in canvas.Items) if (mark.Type!="text") Paint(mark);
            GUI.matrix=previous;
            Text(551,503,"左",Canvas.White,17,40);
            Text(727,503,"右",Canvas.White,17,40);
            Text(850,407,"接触高度驱动坐姿示意",Canvas.Mint,17,330);
            Text(850,437,p.Front[0].HeightM.HasValue?"绿灯表示对应部位已接触":"待输入，当前为静态坐姿",Canvas.Blue,16,330);
            return true;
        }

        // A private, collider-free presentation. The recorded contact heights
        // determine ankle lift and pitch. Hip and knee locations are estimates,
        // never written to the input, report, or contact decision.
        sealed class M01Display : IDisposable
        {
            internal Pedals Trial {get;private set;}
            internal RenderTexture Image {get;private set;}
            const int Layer=30;
            const float Deck=.065f;
            const float ShoeSpan=.252f;
            readonly Leg[] legs=new Leg[2];
            readonly MaterialPropertyBlock tint=new MaterialPropertyBlock();
            GameObject root;
            Camera eye;
            Mesh box;
            Material finish;
            int previousCue=-1;

            sealed class Leg
            {
                internal Transform hip,knee,ankle;
                internal Quaternion hipRest,kneeRest,ankleRest;
                internal Vector3 foot;
                internal Renderer fore,heel,edge;
                internal double? lastFront,lastHeel;
                internal bool toeContact,heelContact;
            }

            internal void Build()
            {
                var atlas=Resources.Load<GameObject>("Motion/AtlasRider");
                var hands=Resources.Load<GameObject>("ElenaDriveHands");
                var skin=Resources.Load<Material>("Motion/AtlasSkin");
                finish=Resources.Load<Material>("Motion/Panel");
                box=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                if (!atlas || !hands || !skin || !finish || !box)
                    throw new InvalidOperationException("Missing Atlas, hand, or support assets.");
                root=new GameObject("M01 seated preview");
                root.SetActive(false);
                var rider=Instantiate(atlas,root.transform,false).transform;
                var palms=Instantiate(hands,root.transform,false);
                if (root.GetComponentInChildren<Collider>(true) || root.GetComponentInChildren<Rigidbody>(true))
                    throw new InvalidOperationException("Preview must contain only render geometry.");
                foreach(var a in root.GetComponentsInChildren<Animator>(true)) a.enabled=false;
                foreach(var s in rider.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    s.enabled=s.name=="Performance" || s.name=="Portrait" || s.name=="Gaze";
                    if (!s.enabled) continue;
                    s.updateWhenOffscreen=true;
                    var paints=s.sharedMaterials;
                    for(int i=0;i<paints.Length;i++)
                    {
                        if (!paints[i]) continue;
                        string name=paints[i].name;
                        if(name=="Skin" || name=="Jersey" || name=="Lips") name="Atlas"+name;
                        if(name=="Iris") name="Pupil";
                        var paint=Resources.Load<Material>("Motion/"+name);
                        if(paint) paints[i]=paint;
                    }
                    s.sharedMaterials=paints;
                }
                foreach(var r in palms.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterial=skin;
                    if(r is SkinnedMeshRenderer s && s.sharedMesh)
                    {
                        s.updateWhenOffscreen=true;
                        if(s.sharedMesh.blendShapeCount>0) s.SetBlendShapeWeight(0,100);
                    }
                }
                var nodes=root.GetComponentsInChildren<Transform>(true);
                Transform Find(string key)
                {
                    foreach(var t in nodes) if(t.name==key) return t;
                    throw new InvalidOperationException("Missing "+key);
                }
                rider.rotation=Quaternion.Euler(0,180,0)*rider.rotation;
                rider.position+=new Vector3(0,.545f,0)-(Find("thigh_l").position+Find("thigh_r").position)*.5f;
                Box("Seat",new Vector3(0,.413f,.005f),new Vector3(.48f,.056f,.41f),"345573");
                Box("Back",new Vector3(0,.718f,.193f),new Vector3(.46f,.59f,.052f),"345573");
                Box("Base",new Vector3(0,-.012f,-.18f),new Vector3(.70f,.022f,1.05f),"192E43");
                for(int i=0;i<2;i++)
                {
                    string side=i==0?"_l":"_r";
                    float sign=i==0?1:-1;
                    var arm=Find("upperarm"+side);
                    var elbow=Find("lowerarm"+side);
                    var wrist=Find("hand"+side);
                    var rest=wrist.rotation;
                    Solve(arm,elbow,wrist,new Vector3(sign*.27f,i==0?.745f:.758f,-.17f),new Vector3(sign*.3f,-1,.7f));
                    wrist.rotation=rest;
                    var hand=Find(i==0?"Elena_L":"Elena_R");
                    hand.position+=wrist.position-new Vector3(sign*.27f,i==0?.745f:.758f,-.17f);
                    Box("Armrest",new Vector3(sign*.27f,.686f,-.06f),new Vector3(.08f,.035f,.40f),"304964");
                    foreach(float z in new[]{-.154f,.157f})
                        Box("Frame",new Vector3(sign*.214f,.194f,z),new Vector3(.036f,.388f,.036f),"556E83");
                    Box("Support",new Vector3(sign*.252f,.543f,.079f),new Vector3(.032f,.29f,.04f),"556E83");

                    var leg=legs[i]=new Leg{hip=Find("thigh"+side),knee=Find("calf"+side),ankle=Find("foot"+side)};
                    leg.hipRest=leg.hip.localRotation;
                    leg.kneeRest=leg.knee.localRotation;
                    leg.ankleRest=leg.ankle.rotation;
                    leg.foot=new Vector3(sign*.143f,Deck,-.514f);
                    Box("Tread",leg.foot+Vector3.down*(Deck*.5f),new Vector3(.212f,Deck,.343f),"334D63");
                    leg.edge=Box("Cue",leg.foot+Vector3.back*.173f+Vector3.down*.023f,new Vector3(.21f,.031f,.006f),"455A72");
                    leg.fore=Box("Forefoot",leg.foot+Vector3.back*.083f+Vector3.up*.001f,new Vector3(.201f,.002f,.148f),"546C84");
                    leg.heel=Box("Heel",leg.foot+Vector3.forward*.083f+Vector3.up*.001f,new Vector3(.201f,.002f,.148f),"546C84");
                }
                var view=Child("M01 offscreen view");
                eye=view.AddComponent<Camera>();
                eye.enabled=false;
                eye.orthographic=true;
                eye.orthographicSize=.79f;
                eye.clearFlags=CameraClearFlags.SolidColor;
                eye.backgroundColor=ColorOf("112639");
                eye.nearClipPlane=.03f;eye.farClipPlane=7;
                eye.cullingMask=1<<Layer;
                eye.transform.position=new Vector3(-1.70f,1.48f,-2.44f);
                eye.transform.LookAt(new Vector3(0,.685f,-.20f));
                Light Lamp(string name,Vector3 forward,float power)
                {
                    var l=Child(name).AddComponent<Light>();
                    l.type=LightType.Directional;
                    l.cullingMask=1<<Layer;
                    l.transform.rotation=Quaternion.LookRotation(forward);
                    l.intensity=power;
                    return l;
                }
                Lamp("Key",new Vector3(.33f,-.68f,1),1f);
                Lamp("Fill",new Vector3(-.82f,-.21f,-.11f),.51f);
                foreach(var node in root.GetComponentsInChildren<Transform>(true)) node.gameObject.layer=Layer;
                root.transform.position=new Vector3(0,20,0);
                Image=new RenderTexture(768,768,24){name="M01 contact pose",antiAliasing=2};
                if(!Image.Create()) throw new InvalidOperationException("Render texture creation failed.");
                eye.targetTexture=Image;
                root.SetActive(true);
            }

            GameObject Child(string name)
            {
                var obj=new GameObject(name);
                obj.transform.SetParent(root.transform,false);
                return obj;
            }

            Renderer Box(string name,Vector3 pos,Vector3 size,string color)
            {
                var obj=Child(name);
                obj.transform.localPosition=pos;
                obj.transform.localScale=size;
                obj.AddComponent<MeshFilter>().sharedMesh=box;
                var r=obj.AddComponent<MeshRenderer>();
                r.sharedMaterial=finish;
                Colorize(r,color);
                return r;
            }

            void Colorize(Renderer r,string color)
            {
                tint.SetColor("_Color",ColorOf(color));
                r.SetPropertyBlock(tint);
            }

            static void Solve(Transform a,Transform b,Transform c,Vector3 target,Vector3 pole)
            {
                var d=target-a.position;
                float u=Vector3.Distance(a.position,b.position),v=Vector3.Distance(b.position,c.position);
                float span=d.magnitude;
                if(!(span>Mathf.Abs(u-v) && span<u+v))
                    throw new InvalidOperationException("Target outside seated preview reach.");
                float along=(span*span+u*u-v*v)/(2*span);
                var mid=d.normalized*along+Vector3.ProjectOnPlane(pole,d).normalized*Mathf.Sqrt(Mathf.Max(0,u*u-along*along));
                a.rotation=Quaternion.FromToRotation(b.position-a.position,mid)*a.rotation;
                b.rotation=Quaternion.FromToRotation(c.position-b.position,target-b.position)*b.rotation;
            }

            internal void Refresh(Pedals p)
            {
                bool changed=Trial!=p || previousCue!=p.Expected || !Image.IsCreated();
                for(int i=0;i<2;i++)
                {
                    var leg=legs[i];
                    var front=p.Front[i];var heel=p.Heel[i];
                    if(!changed && front.HeightM==leg.lastFront && heel.HeightM==leg.lastHeel &&
                        front.Down==leg.toeContact && heel.Down==leg.heelContact) continue;
                    changed=true;
                    // Center the shoe between the two sampled contact points.
                    // Use the same 72.5 mm sole height and 69 mm offset as SeatedRider.
                    // Before the first sample match Pedals.Act's raised foot.
                    // A first press must not also move the untouched side.
                    float f=(float)(front.HeightM??.06),h=(float)(heel.HeightM??.03);
                    float sine=(f-h)/ShoeSpan;
                    if(!(Mathf.Abs(sine)<=1)) throw new InvalidOperationException("Invalid foot slope.");
                    var pitch=Quaternion.AngleAxis(Mathf.Asin(sine)*Mathf.Rad2Deg,Vector3.right);
                    var center=root.transform.position+leg.foot+Vector3.up*(.002f+(f+h)*.5f);
                    var ankle=center+pitch*new Vector3(0,.0725f,.069f);
                    leg.hip.localRotation=leg.hipRest;
                    leg.knee.localRotation=leg.kneeRest;
                    Solve(leg.hip,leg.knee,leg.ankle,ankle,Vector3.back+Vector3.up);
                    leg.ankle.rotation=pitch*leg.ankleRest;
                    Colorize(leg.edge,p.Expected==i?"FFC272":"526D89");
                    Colorize(leg.fore,front.Down?"50E2BA":"546C84");
                    Colorize(leg.heel,heel.Down?"50E2BA":"546C84");
                    leg.lastFront=front.HeightM;leg.lastHeel=heel.HeightM;
                    leg.toeContact=front.Down;leg.heelContact=heel.Down;
                }
                if(!changed) return;
                Trial=p;previousCue=p.Expected;
                eye.Render();
            }

            public void Dispose()
            {
                if(eye) eye.targetTexture=null;
                if(Image){Image.Release();Destroy(Image);}
                if(root){root.SetActive(false);Destroy(root);}
            }
        }
    }
}
