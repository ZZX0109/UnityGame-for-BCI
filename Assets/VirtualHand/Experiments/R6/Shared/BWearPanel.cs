using UnityEngine;

namespace Neuralife.Integration
{
    // The desk replaces DualPanel on F1/F5. Dispose this independent render target
    // on the following frame even if the old panel never receives another callback.
    public sealed class BWearPanel : MonoBehaviour
    {
        BWearPreview preview;
        UnifiedDesk desk;
        DualPanel owner;
        static readonly string[] ViewNames={"侧面","坐姿第一人称"};
        static readonly string[] PlayNames={"定格","循环 20 s","跟随下方手动通道"};
        int seen,mode=1,cam,pose;
        float seconds;
        bool autoPlay=true,tracking=true,manual;
        readonly float[] controls=new float[20];
        readonly float[] from=new float[20],to=new float[20];
        public static BWearPanel Open(DualPanel owner)
        {
            var panel=new GameObject("B · 穿戴预览").AddComponent<BWearPanel>();
            panel.owner=owner;
            foreach(var host in FindObjectsOfType<UnifiedDesk>())
                if(host.Panel==owner){panel.desk=host;break;}
            try{panel.preview=new BWearPreview();panel.seen=Time.frameCount;return panel;}
            catch{BWearPreview.Release(panel.gameObject);throw;}
        }
        public void Close()
        {
            if(preview==null)return;
            preview.Dispose();preview=null;
            BWearPreview.Release(gameObject);
        }
        void OnDestroy(){preview?.Dispose();preview=null;}
        void LateUpdate()
        {
            if(owner.State.stopped||(desk?desk.Panel!=owner:Time.frameCount>seen+1))Close();
        }
        public void Draw(float[] input,Quaternion wrist,int side,bool replay)
        {
            seen=Time.frameCount;
            if(preview==null)return;
            using(new GUILayout.VerticalScope(GUI.skin.box))
            {
                GUILayout.Label(BWearPreview.Label+"    |    原手骨架与计分只读    ·    无设备连接");
                using(new GUILayout.HorizontalScope())
                {
                    mode=GUILayout.Toolbar(mode,BWearPreview.Modes);
                    cam=GUILayout.Toolbar(cam,ViewNames);
                }
                if(side!=0){GUILayout.Label("缺少左侧支具映射。请选择右手，左手仍可使用原装配面板。");return;}
                if(!replay)
                {
                    int choice=GUILayout.Toolbar(manual?2:autoPlay?1:0,PlayNames);
                    manual=choice==2;autoPlay=choice==1;
                    if(!manual)
                    {
                        int pick=GUILayout.Toolbar(pose,BWearPreview.Gestures);
                        if(pick!=pose){autoPlay=false;pose=pick;seconds=pose*4;}
                    }
                }
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(tracking?"模拟失追":"恢复预览",GUILayout.Width(115)))tracking=!tracking;
                    GUILayout.Label("坐姿视角仅供桌面预览。失追暂停显示，原始记录保持只读。");
                }
                if(!tracking){GUILayout.Label("已失追 · 停止显示旧姿态");return;}
                // A vertical scroll view otherwise negotiates only the minimum
                // height, leaving most of the 960 x 520 preview unused.
                float height=Mathf.Clamp(Screen.height*.41f,192,448);
                var r=GUILayoutUtility.GetRect(160,920,height,height,GUILayout.ExpandWidth(true));
                if(Event.current.type==EventType.Repaint)
                {
                    if(replay||manual)preview.Pose(input,wrist);
                    else if(autoPlay)
                    {
                        seconds=(seconds+Mathf.Min(Time.unscaledDeltaTime,.1f))%20;
                        pose=(int)(seconds/4);
                        int previous=(pose+4)%5;
                        int Gesture(int n)=>n==2?7:n==3?3:0;
                        BHandRig.Gesture(Gesture(previous),from);BHandRig.Gesture(Gesture(pose),to);
                        float t=Mathf.SmoothStep(0,1,Mathf.Clamp01((seconds-pose*4)/1.8f));
                        for(int i=0;i<20;i++)controls[i]=Mathf.Lerp(from[i],to[i],t);
                        float tilt=Mathf.Lerp(previous==1?1:0,pose==1?1:0,t);
                        preview.Pose(controls,Quaternion.Euler(-25*tilt,0,15*tilt));
                    }
                    else preview.Sample(pose);
                    preview.Render(mode,cam==1);
                    GUI.DrawTexture(r,preview.Image,ScaleMode.ScaleToFit);
                    GUI.Label(new Rect(r.x+12,r.y+8,r.width-24,26),
                        "ELENA   /   右手   ·   代理件    "+(replay?"同源复盘":manual?"手动通道":BWearPreview.Gestures[pose]));
                }
                var b=preview.Brace;
                GUILayout.Label($"食指近端指间角 {b.Angle:F1}°     连杆代理净空 {b.GapMm:F2} mm     腕托定位误差 {b.DriftMm:F3} mm     皮肤精确净空未知");
                if(mode==2)
                {
                    b.HeightMm=BView.Slider("指背孔偏置 mm",b.HeightMm,12,24,"F1");
                    b.CuffOffsetMm=BView.Slider("腕托轴向 mm",b.CuffOffsetMm,-12,8,"F1");
                    if(GUILayout.Button("恢复预览零位")){b.HeightMm=23;b.CuffOffsetMm=0;}
                }
            }
        }
    }
}
