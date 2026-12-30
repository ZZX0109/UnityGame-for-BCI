using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.LowerLimb
{
    [RequireComponent(typeof(Camera))]
    public sealed class H02Studio : MonoBehaviour
    {
        public AvatarRigAdapter[] prefabs;
        public Light key, fill, rim;
        public AvatarRigAdapter Avatar { get; private set; }
        public int Body { get; private set; }
        public int Trial { get; private set; }
        public float Phase { get; private set; }
        public bool Right { get; private set; }

        static readonly string[] names={"自然站立","坐姿","坐站转换","单腿抬起","髋屈伸","髋外展内收",
            "髋旋转","膝屈伸","踝背屈跖屈","足部内外翻","深蹲","步行","双腿交叉","限位检查"};
        static readonly string[] bodies={"女 / 01","男 / 02"}, lights={"中性","医疗","环境"};
        static readonly string[] levels={"自动","LOD 0","LOD 1","LOD 2"}, sides={"左侧","右侧"};
        static readonly string[] views={"全身","面部","手部","膝部","踝足"};
        Camera eye;
        bool running,collapsed,manual;
        int illumination,level,focus;
        float yaw=18,pitch=5,distance=1,blink,smile,rate=1;
        float height,ratio;
        Vector2 scroll;
        Font font;
        GUIStyle label,title,small,button;
        GUIStyle panel;
        static readonly Color ink=new Color32(30,52,59,255),muted=new Color32(92,106,110,255),
            mint=new Color32(176,226,212,255),paper=new Color32(249,250,245,255);
        readonly float[,] commands=new float[2,7];

        void Awake()
        {
            eye=GetComponent<Camera>();
            Select(0);
            Lighting(0);
            if(Application.platform!=RuntimePlatform.Android)Frame();
        }

        public void Select(int index)
        {
            if(index<0 || index>=prefabs.Length || !prefabs[index])throw new System.ArgumentOutOfRangeException(nameof(index));
            if(Avatar)
            {
                Avatar.gameObject.SetActive(false);
                Destroy(Avatar.gameObject);
            }
            Body=index;
            Avatar=Instantiate(prefabs[index]);
            Avatar.Initialize();
            height=Avatar.Height;
            ratio=Avatar.LegFactor;
            Avatar.detail.ForceLOD(level-1);
            blink=smile=0;
            Show(Trial,Phase,Right);
        }

        public void Show(int trial,float t,bool right=false)
        {
            Trial=trial; Phase=Mathf.Clamp01(t); Right=right;
            Avatar.ApplyTrial(Trial,Phase,right);
        }

        public void Lighting(int index)
        {
            illumination=index;
            RenderSettings.ambientMode=AmbientMode.Trilight;
            RenderSettings.reflectionIntensity=.24f;
            var sky=index==2?new Color32(169,190,212,255):new Color32(219,228,231,255);
            RenderSettings.ambientSkyColor=sky;
            RenderSettings.ambientEquatorColor=index==1?new Color32(176,184,192,255):new Color32(139,150,161,255);
            RenderSettings.ambientGroundColor=index==2?new Color32(122,97,81,255):new Color32(103,101,94,255);
            eye.backgroundColor=index==0?new Color32(214,220,221,255):index==1?
                new Color32(239,244,246,255):new Color32(166,179,175,255);
            key.intensity=index==1?.98f:index==2?.85f:.78f;
            key.color=index==2?new Color32(255,218,186,255):new Color32(255,247,239,255);
            key.transform.rotation=Quaternion.Euler(index==2?28:44,index==2?116:145,0);
            fill.color=new Color32(200,225,255,255);
            fill.intensity=index==1?.47f:index==2?.22f:.32f;
            rim.intensity=index==1?.3f:.52f;
        }

        void Update()
        {
            if(Application.platform==RuntimePlatform.Android || !Avatar || Avatar.InputSource!=null)return;
            if(Input.GetKeyDown(KeyCode.Space)&&!manual)running=!running;
            if(Input.GetKeyDown(KeyCode.Tab))collapsed=!collapsed;
            if(Input.GetKeyDown(KeyCode.Home))
            {
                running=manual=false;
                System.Array.Clear(commands,0,commands.Length);
                focus=0; yaw=18; pitch=5; distance=1;
                Show(0,0);
            }
            if(Input.mousePosition.x>(collapsed?0:Width))
            {
                if(Input.GetMouseButton(1))
                {
                    yaw+=Input.GetAxisRaw("Mouse X")*2;
                    pitch=Mathf.Clamp(pitch-Input.GetAxisRaw("Mouse Y")*2,-25,60);
                }
                distance=Mathf.Clamp(distance*Mathf.Exp(-.09f*Input.mouseScrollDelta.y),.55f,2f);
            }
            if(running && !manual)
            {
                float t=Phase+Mathf.Min(Time.deltaTime,.06f)*rate/(Trial==11?1.12f:3.2f);
                if(t>=1 && (Trial==2 || Trial==13)){t=1;running=false;}
                Show(Trial,t>1?t-1:t,Right);
            }
        }

        void LateUpdate()
        {
            if(Application.platform!=RuntimePlatform.Android && Avatar)Frame();
        }

        float Width=>Mathf.Min(362,Screen.width*.43f);
        void Frame()
        {
            Transform joint=focus==1?Avatar.skin.head:focus==2?(Right?Avatar.rightArm.wrist:Avatar.leftArm.wrist):
                focus==3?Avatar.Leg(Right?1:0).knee:Avatar.Leg(Right?1:0).ankle;
            Vector3 target=focus==0?Vector3.up*Avatar.Height*.5f:joint.position;
            if(focus==1)target+=new Vector3(0,.069f,.025f);
            if(focus==2)target+=Vector3.down*.055f;
            if(focus==4)target+=new Vector3(0,-.015f,.05f);
            var rotation=Quaternion.Euler(pitch,180+yaw,0);
            float left=collapsed?0:Width/Mathf.Max(1,Screen.width);
            float subject=focus==0?Avatar.Height*.576f:focus==1?.187f:focus==2?.21f:.30f;
            eye.orthographicSize=subject*distance*Mathf.Max(1,.86f/(eye.aspect*(1-left)));
            var center=target-rotation*Vector3.right*(left*eye.aspect*eye.orthographicSize);
            eye.transform.SetPositionAndRotation(center-rotation*Vector3.forward*4,rotation);
        }

        void Style()
        {
            if(label!=null)return;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Arial"},18);
            label=new GUIStyle(GUI.skin.label){font=font,fontSize=15,alignment=TextAnchor.MiddleLeft};
            label.normal.textColor=ink;
            title=new GUIStyle(label){fontSize=22,fontStyle=FontStyle.Bold};
            small=new GUIStyle(label){fontSize=13};
            small.normal.textColor=muted;
            button=new GUIStyle(label){fontSize=14,alignment=TextAnchor.MiddleCenter,fixedHeight=31,
                padding=new RectOffset(4,4,2,2),margin=new RectOffset(2,2,2,2)};
            button.normal.background=Texture2D.whiteTexture;
            button.hover.background=button.active.background=Texture2D.whiteTexture;
            button.hover.textColor=button.active.textColor=ink;
            panel=new GUIStyle{padding=new RectOffset(14,14,15,15)};
        }

        bool Button(string text,bool selected=false)
        {
            var old=GUI.backgroundColor;
            GUI.backgroundColor=selected?mint:new Color32(230,235,232,255);
            bool clicked=GUILayout.Button(text,button,GUILayout.ExpandWidth(true));
            GUI.backgroundColor=old;
            return clicked;
        }

        int Row(string[] labels,int value)
        {
            GUILayout.BeginHorizontal();
            for(int i=0;i<labels.Length;i++)if(Button(labels[i],value==i))value=i;
            GUILayout.EndHorizontal();
            return value;
        }

        float Slider(string text,float value,float low,float high,string format)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(text,small,GUILayout.Width(99));
            float v=GUILayout.HorizontalSlider(value,low,high);
            GUILayout.Label(v.ToString(format),small,GUILayout.Width(52));
            GUILayout.EndHorizontal();
            return v;
        }

        LimbCommand Command(int i)=>new LimbCommand{
            flex=commands[i,0],abduct=commands[i,1],external=commands[i,2],knee=commands[i,3],
            dorsiflex=commands[i,4],invert=commands[i,5],forefoot=commands[i,6]};

        void OnGUI()
        {
            if(Application.platform==RuntimePlatform.Android || !Avatar)return;
            Style();
            if(collapsed)
            {
                if(GUI.Button(new Rect(15,15,116,34),"控制台  Tab",button))collapsed=false;
                return;
            }
            var rect=new Rect(0,0,Width,Screen.height);
            GUI.color=paper;GUI.DrawTexture(rect,Texture2D.whiteTexture);GUI.color=Color.white;
            GUILayout.BeginArea(rect,panel);
            GUILayout.Label("LL01    /    H02",small);
            GUILayout.Label("人体运动观察",title);
            GUILayout.Space(8);
            int body=Row(bodies,Body);
            if(body!=Body)Select(body);
            scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if(Button("动作序列",!manual)&&manual){manual=false;Show(Trial,Phase,Right);}
            if(Button("关节调节",manual)){manual=true;running=false;}
            GUILayout.EndHorizontal();
            int side=Row(sides,Right?1:0);
            if((side==1)!=Right)Show(Trial,Phase,side==1);
            if(manual)
            {
                for(int i=0;i<7;i++)
                    commands[side,i]=Slider(LegChain.Axis[i],commands[side,i],LegChain.Min[i],LegChain.Max[i],"0.0°");
                if(Button("双腿复位"))System.Array.Clear(commands,0,commands.Length);
                if(Avatar.InputSource==null)Avatar.Apply(new H02Frame{command=new BodyCommand{left=Command(0),right=Command(1)}});
            }
            else
            {
                for(int i=0;i<names.Length;i+=2)
                {
                    GUILayout.BeginHorizontal();
                    for(int j=i;j<i+2;j++)if(Button(names[j],Trial==j))
                    { running=false; Show(j,j==2?0:.5f,Right); }
                    GUILayout.EndHorizontal();
                }
                GUILayout.Space(4);
                float phase=Slider("进度",Phase,0,1,"0%");
                if(!Mathf.Approximately(phase,Phase)){running=false;Show(Trial,phase,Right);}
                rate=Slider("播放速度",rate,.15f,1.5f,"0.00");
                if(Button(running?"暂停    Space":"播放    Space",true))
                {
                    if(Phase>=1)Show(Trial,0,Right);
                    running=!running;
                }
            }
            GUILayout.Space(8);
            GUILayout.Label($"足底高度    左 {Avatar.Measure(0,out _)*1000:F1}    右 {Avatar.Measure(1,out _)*1000:F1} mm",label);
            GUILayout.Label("自由调角可越过地面，步行采用双足 IK",small);
            GUILayout.Space(8);
            int next=Row(views,focus);
            if(next!=focus){focus=next;distance=1;}
            next=Row(lights,illumination);
            if(next!=illumination)Lighting(next);
            next=Row(levels,level);
            if(next!=level){level=next;Avatar.detail.ForceLOD(level-1);}
            GUILayout.Space(8);
            GUILayout.Label("比例标定",label);
            height=Slider("身高 (m)",height,1.40f,2.05f,"0.00");
            ratio=Slider("相对腿长",ratio,.94f,1.06f,"0.0%");
            if(Button("应用标定"))
            {
                Avatar.Calibrate(height,ratio);
                if(!manual)Show(Trial,Phase,Right);
            }
            if(Avatar.ShapeCount>Avatar.CorrectiveCount)
            {
                blink=Slider("眨眼",blink,0,1,"0%");
                smile=Slider("微笑",smile,0,1,"0%");
                Avatar.SetExpression("Blink.L",blink);Avatar.SetExpression("Blink.R",blink);
                Avatar.SetExpression("Blink",blink); Avatar.SetExpression("Smile",smile);
            }
            GUILayout.EndScrollView();
            GUILayout.Label("右键旋转   滚轮缩放   Tab 隐藏面板",small);
            GUILayout.EndArea();
        }

        void OnDestroy()
        {
            if(font) Destroy(font);
            if(Avatar)Destroy(Avatar.gameObject);
        }
    }
}
