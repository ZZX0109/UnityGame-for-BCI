using System;
using UnityEngine;

namespace Neuralife.Integration
{
    // Project the full 3D solutions into an orbitable diagnostic viewport. No scene camera or colliders.
    public sealed class BView
    {
        readonly BHandRig rig=new BHandRig();
        static readonly Color Bone=new Color(.49f,.94f,.92f,.65f), Link=new Color(1,.75f,.32f),
            Highlight=new Color(.98f,.43f,.43f), Pale=new Color(.75f,.84f,.94f);
        bool body=true,device=true,arm,section;
        float yaw=-27,pitch=16;
        int digit=1,segment,first=-1;
        public Vector3 Euler;
        public static float Slider(string label,float v,float a,float b,string format="F2"){
            GUILayout.BeginHorizontal();
            GUILayout.Label(label,GUILayout.Width(146));
            v=GUILayout.HorizontalSlider(v,a,b,GUILayout.MinWidth(70));
            GUILayout.Label(v.ToString(format),GUILayout.Width(65));
            GUILayout.EndHorizontal();return v;
        }
        static void Line(Vector2 a,Vector2 b,Color color,float width){
            Vector2 v=b-a;float length=v.magnitude;
            if(length<.1f)return;
            Matrix4x4 old=GUI.matrix;Color previous=GUI.color;
            GUI.color=color;GUIUtility.RotateAroundPivot(Mathf.Atan2(v.y,v.x)*Mathf.Rad2Deg,a);
            GUI.DrawTexture(new Rect(a.x,a.y-width*.5f,length,width),Texture2D.whiteTexture);
            GUI.matrix=old;GUI.color=previous;
        }
        static void Dot(Vector2 p,Color c,float radius){
            var color=GUI.color;GUI.color=c;
            GUI.DrawTexture(new Rect(p.x-radius,p.y-radius,radius*2,radius*2),Texture2D.whiteTexture);
            GUI.color=color;
        }
        public void Inspect(BFit m,float[] controls,Vector3 grip,Quaternion rot,Vector3 item,int frame){
            rig.Update(m,controls,grip,rot);
            if(rig.clearance<0&&first<0)first=frame;
            GUILayout.BeginHorizontal();
            body=GUILayout.Toggle(body,"人体");device=GUILayout.Toggle(device,"机构");
            arm=GUILayout.Toggle(arm,"肩肘");section=GUILayout.Toggle(section,"局部截面");
            if(GUILayout.Button("正面")){yaw=0;pitch=0;}
            if(GUILayout.Button("侧面")){yaw=-90;pitch=0;}
            if(GUILayout.Button("回位")){yaw=-27;pitch=16;arm=section=false;}
            GUILayout.EndHorizontal();
            var r=GUILayoutUtility.GetRect(300,300,GUILayout.ExpandWidth(true));
            if(r.Contains(Event.current.mousePosition)&&Event.current.type==EventType.MouseDrag&&GUI.enabled){
                yaw+=Event.current.delta.x*.65f;pitch=Mathf.Clamp(pitch-Event.current.delta.y*.65f,-89,89);
                Event.current.Use();
            }
            if(Event.current.type==EventType.Repaint){
                GUI.BeginGroup(r);
                var mid=new Vector2(r.width*.50f,r.height*.50f);
                Dot(mid,new Color(.055f,.105f,.16f),Mathf.Max(r.width,r.height));
                var camera=Quaternion.Inverse(Quaternion.Euler(pitch,yaw,0));
                float zoom=section?6800:arm?480:1270;
                var center=section?(rig.closest+rig.other)*.5f:arm?(rig.shoulder+grip)*.5f:
                    new Vector3(.035f,.03f,.015f);
                Vector2 P(Vector3 v){var p=camera*(v-center);return mid+new Vector2(p.x,-p.y)*zoom;}
                void Edge(Vector3 a,Vector3 b,Color c,float w)=>Line(P(a),P(b),c,w);
                for(int j=-8;j<=8;j++){
                    float x=j*.04f;
                    Edge(new Vector3(x,-.06875f,-.32f),new Vector3(x,-.06875f,.32f),new Color(.2f,.3f,.4f),1);
                    Edge(new Vector3(-.32f,-.06875f,x),new Vector3(.32f,-.06875f,x),new Color(.2f,.3f,.4f),1);
                }
                Vector3 Ring(int i,float y)=>item+new Vector3(.04f*Mathf.Cos(i*Mathf.PI/16),y,.04f*Mathf.Sin(i*Mathf.PI/16));
                for(int i=0;i<32;i++){
                    Edge(Ring(i,.06875f),Ring(i+1,.06875f),Pale,2);
                    Edge(Ring(i,-.06875f),Ring(i+1,-.06875f),Pale,1);
                    if(i%8==0)Edge(Ring(i,-.06875f),Ring(i,.06875f),Pale,1);
                }
                if(body){
                    Edge(rig.shoulder,rig.elbow,Bone,9);Edge(rig.elbow,rig.human[0],Bone,8);
                    Edge(rig.human[0],rig.human[1],Bone,13);
                }
                if(device){
                    var offset=rot*Vector3.right*.03f;
                    Edge(rig.shoulder+offset,rig.elbow+offset,Link,4);
                    Edge(rig.elbow+offset,rig.guide[0],Link,4);
                    Edge(rig.guide[0],rig.braceEnd,Link,6);
                }
                for(int i=0;i<5;i++){
                    int start=BHandRig.Root[i];
                    if(body)Edge(rig.human[1],rig.human[start],Bone,5);
                    if(device)Edge(rig.guide[0],rig.guide[start],Link,1);
                    for(int k=0;k<3;k++){
                        int a=start+k;
                        if(body)Edge(rig.human[a],rig.human[a+1],digit==i&&(k==segment||segment==3)?Highlight:Bone,Mathf.Min(42,.012f*zoom));
                        if(device){
                            Edge(rig.guide[a],rig.guide[a+1],Link,m.mechanism==1?2:4);
                            var t=rig.ties[i*3+k];
                            Edge(Vector3.Lerp(rig.exo[a],rig.exo[a+1],m.strap),t,Pale,2);
                            Dot(P(t),Link,3);
                        }
                    }
                    if(body)Dot(P(rig.human[start+3]),i==digit?Highlight:Pale,i==digit?5:2);
                }
                if(device&&body){
                    Edge(rig.closest,rig.other,Highlight,3);Dot(P(rig.closest),Highlight,4);
                }
                GUI.Label(new Rect(12,8,r.width-20,24),"青色人体   金色机构   红色选择与最近点    拖动旋转");
                GUI.Label(new Rect(12,r.height-28,r.width-20,24),$"最近  {rig.pair}    {rig.clearance*1000:F2} mm    当前 {frame}    首碰 {(first<0?"无":first.ToString())}");
                GUI.EndGroup();
            }
            if(rig.armError>.00001f)GUILayout.Label($"腕位超出臂长范围 {1000*rig.armError:F1} mm · 手部单独预览");
        }
        public void Input(DualPanel p){
            digit=GUILayout.Toolbar(digit,new[]{"拇指","食指","中指","环指","小指"});
            segment=GUILayout.Toolbar(segment,digit==0?new[]{"CMC","MCP","IP","对掌"}:new[]{"MCP","PIP","DIP","侧展"});
            int j=digit*4+segment;
            p.State.controls[j]=Slider(p.State.channels[j],p.State.controls[j],0,1,"F3");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("张开"))p.Template(0);
            if(GUILayout.Button("半握"))p.Template(.5f);
            if(GUILayout.Button("柱握"))p.Template(.79f);
            if(GUILayout.Button("停在起点"))p.Wrist[0]=p.Wrist[1]=p.Wrist[2]=0;
            if(GUILayout.Button("对准目标"))p.Wrist[0]=.096f;
            GUILayout.EndHorizontal();
            p.Wrist[0]=Slider("横移 m",p.Wrist[0],-.08f,.18f,"F3");
            p.Wrist[1]=Slider("离桌 m",p.Wrist[1],0,.10f,"F3");
            p.Wrist[2]=Slider("深度 m",p.Wrist[2],-.05f,.05f,"F3");
            Euler.x=Slider("腕部 X °",Euler.x,-90,90);
            Euler.y=Slider("腕部 Y °",Euler.y,-90,90);
            Euler.z=Slider("腕部 Z °",Euler.z,-90,90);
        }
        public void Reset(){first=-1;}
    }
}
