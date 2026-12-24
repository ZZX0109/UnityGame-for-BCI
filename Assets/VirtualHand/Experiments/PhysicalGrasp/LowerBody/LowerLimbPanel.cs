using UnityEngine;

namespace Neuralife.LowerLimb
{
    public sealed partial class LowerLimbLab
    {
        float Height=>Screen.height/Scale;
        static Color Hex(int c)=>new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,255);
        static readonly Color Left=Hex(0x006C71),Right=Hex(0x4251B2),Alert=Hex(0xAD480D),White=Color.white;
        GUIStyle text;
        Texture2D disc;
        static readonly string[] Names={"髋","髋","髋","膝","踝","踝足","前掌"};
        static readonly string[] Sides={"左腿","右腿"};
        static readonly string[] Modes={"关节控制","足部 IK","步态"};
        static readonly string[] Views={"全身","双腿","足部"};

        void InitStyles()
        {
            text=new GUIStyle(GUI.skin.label){font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},18),padding=new RectOffset(),wordWrap=false,clipping=TextClipping.Clip};
            disc=new Texture2D(32,32,TextureFormat.RGBA32,false);
            for(int y=0;y<32;y++)for(int x=0;x<32;x++)
                disc.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(15.8f-Vector2.Distance(new Vector2(x,y),new Vector2(15.5f,15.5f)))));
            disc.Apply();
        }
        void Box(float x,float y,float w,float h,Color c)
        {
            GUI.color=c;GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);GUI.color=White;
        }
        void Dot(Vector2 p,float r,Color c)
        {
            GUI.color=c;GUI.DrawTexture(new Rect(p.x-r,p.y-r,r*2,r*2),disc);GUI.color=White;
        }
        void Line(Vector2 a,Vector2 b,float size,Color c)
        {
            var matrix=GUI.matrix;
            float angle=Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg;
            GUI.matrix=matrix*Matrix4x4.TRS(a,Quaternion.AngleAxis(angle,Vector3.forward),Vector3.one);
            Box(0,-size*.5f,(b-a).magnitude,size,c);GUI.matrix=matrix;
        }
        void Label(float x,float y,float w,float h,string s,int font,Color c,bool bold=false,TextAnchor align=TextAnchor.MiddleLeft)
        {
            text.fontSize=font;text.normal.textColor=c;text.alignment=align;text.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            GUI.Label(new Rect(x,y,w,h),s,text);
        }
        Vector2 Project(Transform t)
        {
            return Project(t.position);
        }
        Vector2 Project(Vector3 point)
        {
            Vector3 p=view.WorldToScreenPoint(point);
            return new Vector2(p.x/Scale,(Screen.height-p.y)/Scale);
        }
        void Anatomy(int i)
        {
            var l=legs[i];
            var c=i==0?Left:Right;
            void Axis(Transform joint,Vector3 direction,Color tint){
                var a=Project(joint);var b=Project(joint.position+direction*.09f);
                Line(a,b,3,tint);Dot(b,3,tint);
            }
            var x=Hex(0xff816a);var y=Hex(0x73efab);var z=Hex(0x70caff);
            Axis(l.hip,-(l.ThighFrame*Vector3.right),x);
            Axis(l.hip,l.ThighFrame*l.RestAxis*l.sign,y);Axis(l.hip,Vector3.forward*l.sign,z);
            Axis(l.knee,l.ThighFrame*Vector3.right,x);
            Axis(l.ankle,-(l.CalfFrame*Vector3.right),x);Axis(l.ankle,l.FootFrame*Vector3.back*l.sign,z);
            Axis(l.toe,-(l.FootFrame*Vector3.right),x);
            soles.Measure(i,out var contact);
            var point=Project(contact);
            Dot(point,7,l.floor<-.001f?Color.red:l.floor<.001f?y:Color.gray);
            var a=Project(l.knee);var b=Project(legs[1-i].knee);
            float sign=Mathf.Abs(a.x-b.x)<50?(i==0?1:-1):a.x>b.x?1:-1;
            void Value(Transform joint,string msg,float dy){
                Vector2 from=Project(joint),to=from+new Vector2(82*sign,dy);
                float left=to.x+(sign<0?-126:0);
                Line(from,to,1.5f,Color.white);Box(left,to.y-13,126,26,c);
                Label(left,to.y-13,126,26,(i==0?"L  ":"R  ")+msg,14,White,true,TextAnchor.MiddleCenter);
            }
            Value(l.hip,$"髋 {Vector3.SignedAngle(Vector3.down,l.knee.position-l.hip.position,Vector3.left):F1}°",-36);
            Value(l.knee,$"膝 {l.KneeFlexion:F1}°",-12);
            Value(l.ankle,$"足底 {l.floor*1000:F1} mm",-42);
        }
        void Skeleton(int i)
        {
            LegChain leg=legs[i];Color color=i==0?Left:Right;
            Vector2[] p={Project(leg.hip),Project(leg.knee),Project(leg.ankle),Project(leg.toe)};
            for(int j=0;j<4;j++)
            {
                if(j<3){Line(p[j],p[j+1],5,White);Line(p[j],p[j+1],2.7f,color);}
                Dot(p[j],8,White);Dot(p[j],6,color);
                int joint=axis<3?0:axis==3?1:axis<6?2:3;
                if(i==selected && j==joint && mode==0)Dot(p[j],3,White);
            }
            if(display==HumanView.Anatomy){Anatomy(i);return;}
            bool onRight=p[1].x>Project(legs[1-i].knee).x;
            float side=onRight?1:-1;
            Vector2 tag=focus==2?p[2]:p[1];
            if(tag.y<80||tag.y>Height-95)return;
            tag.y+=i==0?-15:15;
            float x=tag.x+(onRight?55:-135);
            Line(focus==2?p[2]:p[1],tag+Vector2.right*55*side,1.6f,color);
            Box(x,tag.y-15,80,30,color);
            Label(x,tag.y-15,80,30,(i==0?"L   ":"R   ")+Sides[i],14,White,true,TextAnchor.MiddleCenter);
        }
        Vector2 scroll;
        bool collapsed;
        float Panel=>collapsed?0:Mathf.Min(405,Screen.width*.46f);
        const float Scale=1;
        float Field(string title,float v,float min,float max,string unit="°",int index=-1)
        {
            GUILayout.BeginHorizontal();
            if(index>=0){
                if(GUILayout.Toggle(index==axis,title,"Button",GUILayout.Width(124)) && index!=axis){axis=index;demo=false;}
            }else GUILayout.Label(title,GUILayout.Width(124));
            float delta=unit=="°"?1:.01f;
            if(GUILayout.Button("−",GUILayout.Width(24)))v-=delta;
            v=GUILayout.HorizontalSlider(v,min,max);
            if(GUILayout.Button("+",GUILayout.Width(24)))v+=delta;
            v=Mathf.Clamp(v,min,max);
            GUILayout.Label((unit=="°"?v:v*100).ToString("0.0")+unit,GUILayout.Width(64));
            GUILayout.EndHorizontal();
            return v;
        }
        void OnGUI()
        {
            if(onHeadset)return;
            if(overlay||display==HumanView.Anatomy){
                if(text==null)InitStyles();
                Skeleton(1-selected);Skeleton(selected);
                if(display==HumanView.Anatomy){
                    Line(Project(pelvis),Project(spine),3,White);
                    if(Avatar)Line(Project(spine),Project(Avatar.head),3,White);
                    Label(recording?18:Panel+12,8,650,30,"模型参考系   /   红：屈伸   绿：旋转   蓝：侧向   ·   髋为大腿相对垂线夹角",14,White);
                }
            }
            if(recording)return;
            if(collapsed){
                if(GUI.Button(new Rect(12,12,145,28),"显示下肢控制面板"))collapsed=false;
                return;
            }
            GUILayout.BeginArea(new Rect(12,12,Mathf.Max(240,Panel-16),Screen.height-62),GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("LL01   /   双侧下肢控制",GUI.skin.box,GUILayout.ExpandWidth(true));
            if(GUILayout.Button("收起面板",GUILayout.Width(86)))collapsed=true;
            GUILayout.EndHorizontal();
            scroll=GUILayout.BeginScrollView(scroll);
            AppearancePanel();
            int next=GUILayout.Toolbar(mode,Modes);
            if(next!=mode){Switch(next);GUILayout.EndScrollView();GUILayout.EndArea();return;}
            GUILayout.Space(6);
            if(mode!=2){
                GUILayout.BeginHorizontal();
                int side=GUILayout.Toolbar(selected,Sides);
                if(side!=selected){demo=false;selected=side;if(focus==2)SetFocus(2);}
                if(mode==0){
                    bool sync=GUILayout.Toggle(linked,"双侧同步",GUILayout.Width(93));
                    if(sync!=linked){linked=sync;if(linked)Current.angles.CopyTo(legs[1-selected].angles,0);}
                }else if(GUILayout.Button("单足归位"))Current.offset=Vector3.zero;
                GUILayout.EndHorizontal();
            }
            if(mode==0){
                for(int i=0;i<7;i++){
                    float v=Field(Names[i]+" "+LegChain.Axis[i],Current.angles[i],LegChain.Min[i],LegChain.Max[i],"°",i);
                    if(!Mathf.Approximately(v,Current.angles[i])){axis=i;demo=false;motion=0;transition=false;SetAngle(i,v);}
                }
                GUILayout.Label($"当前轴   {Names[axis]} {LegChain.Axis[axis]}    {LegChain.Min[axis]}° 至 {LegChain.Max[axis]}°");
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(demo?"停止演示":"演示当前轴 · 空格"))StartAxis();
                if(GUILayout.Button("单轴归零")){demo=false;SetAngle(axis,0);}
                GUILayout.EndHorizontal();
                GUILayout.Label("自由调角允许越过地面，贴地请用足部 IK。");
            }else if(mode==1){
                var p=Current.offset;
                p.z=Field("向后 / 向前",p.z,-.30f,.42f,"cm");
                p.x=Current.sign*Field("向内 / 向外",Current.sign*p.x,-.1f,.25f,"cm");
                p.y=Field("提脚高度",p.y,0,.32f,"cm");
                Current.offset=p;
                squat=Field("骨盆下沉",squat,0,.25f,"cm");
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("足底贴地"))Current.offset.y=0;
                if(GUILayout.Button("向前抬脚"))Current.offset=new Vector3(0,.18f,.18f);
                GUILayout.EndHorizontal();
                GUILayout.Label($"膝屈角 {Current.KneeFlexion:0.0}°    踝误差 {Current.error*1000:0.0} mm "+(Current.limited?"到达边界":""));
            }else{
                speed=Field("行走速度",speed,.15f,1.2f,"cm/s");
                stride=Field("跨步长",stride,.45f,.9f,"cm");
                lift=Field("抬脚高度",lift,.02f,.15f,"cm");
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(paused?"继续":running?"平稳停止":"开始行走"))TogglePlay();
                if(GUILayout.Button("暂停定格")&&blend>0)paused=true;
                GUILayout.EndHorizontal();
                GUILayout.Label($"设定步频 {120*speed/stride:0} 步 / 分");
                for(int i=0;i<2;i++)GUILayout.Label(Sides[i]+"   "+(blend==0?"站立":Mathf.Repeat(phase+i*.5f,1)<.5f?"支撑":"摆动"));
            }
            GUILayout.Space(10);
            GUILayout.Label("观察视角",GUI.skin.box);
            int f=GUILayout.Toolbar(focus,Views);
            if(f!=focus)SetFocus(f);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("正面")){yaw=0;pitch=5;zoom=1;}
            if(GUILayout.Button("侧面")){yaw=selected==0?-85:85;pitch=3;zoom=1;}
            if(GUILayout.Button("斜视")){yaw=23;pitch=8;zoom=1;}
            overlay=GUILayout.Toggle(overlay,"显示骨架");
            GUILayout.EndHorizontal();
            for(int i=0;i<2;i++){
                float mm=legs[i].floor*1000;
                GUILayout.Label(Sides[i]+"  /  "+(Mathf.Abs(mm)<1?"贴地":mm>0?$"离地 {mm:0} mm":$"低于平面 {-mm:0} mm"));
            }
            GUILayout.Label("右键旋转  ·  滚轮缩放  ·  Tab 骨架");
            if(GUILayout.Button("双腿复位  /  Home"))ResetPose();
            CalibrationPanel();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}

