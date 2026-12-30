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
        int seen,pose;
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
        int style=2,station,portion;
        float fit=1,arm;
        bool inspect,drive=true;
        readonly bool[] areas={true,true,true};
        static readonly string[] Looks={"裸手","旧代理","五指","整臂","实件食指"};
        static readonly string[] Cameras={"正侧","手背","掌心","拇侧","小指侧","全臂","肘外","坐姿","握杯"};
        public void SelectSide(bool left)
        {
            if(preview.Left==left)return;
            var next=new BWearPreview(left);
            preview.Dispose();preview=next;
        }
        public void Draw(float[] input,Quaternion wrist,int side,bool replay)
        {
            seen=Time.frameCount;
            if(preview==null)return;
            using(new GUILayout.VerticalScope(GUI.skin.box))
            {
                try{SelectSide(side!=0);}
                catch(System.Exception e){GUILayout.Label("无法载入该侧装配 · "+e.Message);return;}
                GUILayout.Label($"ELENA  /  {(preview.Left?"左":"右")}臂     只读显示   ·   肩肘合成   ·   示意绳路   ·   未连接设备");
                using(new GUILayout.HorizontalScope())
                {
                    style=GUILayout.Toolbar(style,Looks);
                    inspect=GUILayout.Toolbar(inspect?1:0,new[]{"外观","机构检查"})==1;
                }
                station=GUILayout.Toolbar(station,Cameras);
                if(!replay)
                {
                    int choice=GUILayout.Toolbar(manual?2:autoPlay?1:0,new[]{"定格","逐指循环","跟随下方手动通道"});
                    manual=choice==2;autoPlay=choice==1;
                    if(!manual)
                    {
                        int pick=GUILayout.SelectionGrid(pose,H39Motion.Poses,8);
                        if(pick!=pose){autoPlay=false;pose=pick;seconds=pose+.85f;}
                    }
                    arm=BView.Slider("合成肩肘",arm,0,1);
                }
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(tracking?"模拟失追":"恢复预览",GUILayout.Width(105)))tracking=!tracking;
                    drive=GUILayout.Toggle(drive,"随动修形");
                    areas[0]=GUILayout.Toggle(areas[0],"上臂");
                    areas[1]=GUILayout.Toggle(areas[1],"前臂");
                    areas[2]=GUILayout.Toggle(areas[2],"手背");
                    portion=GUILayout.Toolbar(portion,new[]{"100%","50%","0%"});
                    fit=1-portion*.5f;
                }
                if(!tracking){GUILayout.Label("已失追 · 停止显示旧姿态");return;}
                int mode=style==0?0:(style==1?1:style==2?5:style==3?7:3)+(inspect?1:0);
                var r=GUILayoutUtility.GetRect(160,1100,170,Mathf.Min(540,Screen.height*.5f),GUILayout.ExpandWidth(true));
                if(Event.current.type==EventType.Repaint)
                {
                    float lift=replay?0:arm;
                    float roll=0;
                    if(replay||manual)preview.Animate(lift,lift,0,input,wrist);
                    else
                    {
                        if(autoPlay)
                        {
                            seconds=(seconds+Mathf.Min(Time.unscaledDeltaTime,.1f)*.7f)%16;
                            pose=H39Motion.Cycle(seconds,controls,from,to,out _);
                            float w=Mathf.SmoothStep(0,1,Mathf.Repeat(seconds,1)*1.55f);
                            lift=Mathf.Max(lift,pose==15?w:pose==0?1-w:0);
                            roll=142*(pose==14?w:pose==15?1-w:0);
                        }
                        else{H39Motion.Pose(pose,controls);if(pose==15)lift=1;if(pose==14)roll=142;}
                        preview.Animate(lift,lift,roll,controls,Quaternion.identity);
                    }
                    preview.ShapeByPose(fit,areas,drive,replay||manual?input:controls,roll);
                    preview.Station=station==0&&style==3?4:station-1;
                    preview.Prop=replay||manual?0:pose==9?1:pose==11?2:0;
                    preview.Linkage.ShowRuler=inspect&&style!=3;
                    preview.Render(mode,false);
                    GUI.DrawTexture(r,preview.Image,ScaleMode.ScaleToFit);
                    GUI.Label(new Rect(r.x+12,r.y+6,r.width-24,25),Looks[style]+"    /    "+
                        (replay?"同源复盘":manual?"手动通道":H39Motion.Poses[pose])+(preview.Prop!=0?"   ·   道具示意":""));
                }
                if(mode>=3)
                {
                    var m=preview.Linkage;
                    GUILayout.Label(string.IsNullOrEmpty(m.Fault)?
                        $"食指 {m.Chains[0].Angle:F1}°    滑座 {m.Chains[0].Stroke:F1} mm    残差 {m.Chains[0].Residual:F1}°    净空见离线检查":m.Fault);
                }
                var b=preview.Brace;
                if(mode==1||mode==2)GUILayout.Label($"旧代理   食指 {b.Angle:F1}°   代理净空 {b.GapMm:F2} mm   腕托定位误差 {b.DriftMm:F3} mm");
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
