using UnityEngine;
using System.IO;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        int armTab;
        double missingTime;
        void ArmCamera(int i)
        {
            view.cameraMode=i;view.close=false;
            view.yaw=i==0?-62:i==1?-46:-21;
            view.pitch=i==0?17:i==1?12:19;
            view.distance=i==0?.414f:i==1?.226f:.132f;
        }
        public void TakeArm(bool joint=false)
        {
            if(!setup.arm||shown?.solid?.arm==null)return;
            StopAdaptive("已从当前反馈接管");
            setup.armEpoch++;setup.armJoint=joint;
            setup.attitude=neutral;
            setup.armQ=(float[])shown.solid.arm.actual.Clone();
            setup.armLocks=0;CompletedTransfer=false;
        }
        public void SetFingerChannels(float[] command)
        {
            if(!setup.arm||AutoActive||!model.Legal(command))throw new System.ArgumentException("13 hand channels required");
            independent=true;knobs=(float[])command.Clone();
        }
        public void ArmGap()
        {
            if(!setup.arm||shown==null)return;
            missingTime+=.275;
        }
        void ArmFault(int k)
        {
            TakeArm();
            if(k==0)setup.handGoal+=Vector3.right*1.4f;
            if(k==1){setup.armLocks=127;setup.handGoal+=Vector3.right*.065f;}
            if(k==2){setup.armPlate=true;setup.handGoal+=Vector3.up*.13f;}
            if(k==3){setup.friction=0;AutoPick();}
            if(k==4)ArmGap();
            if(k==5){TakeArm(true);setup.armLocks=1;setup.armQ[0]+=.12f;}
            paused=false;
        }
        void ArmPanel()
        {
            bool live=setup.arm;
            var s=live?setup:shown.setup;
            var f=shown?.solid;var a=f?.arm;
            T(23,75,"天工行者 DEX    /    右臂",17,teal);
            T(23,104,view.meshes?"7 轴   +   RH5DG2   ·   原始臂网格":"7 轴   +   RH5DG2   ·   简化连杆",14,muted);
            string[] tabs={"末端","臂轴","手指","故障"};
            for(int i=0;i<4;i++)if(Btn(22+i*70,141,66,tabs[i],armTab==i))armTab=i;
            GUI.enabled=live&&a!=null;
            if(Btn(22,179,144,AutoActive?"中途接管":"一键抓取",AutoActive))
            {
                if(AutoActive)TakeArm();
                else if(independent)notice="请先恢复五指协同";
                else {TakeArm();if(AutoPick())paused=false;}
            }
            if(Btn(171,179,127,"反馈接管"))TakeArm(armTab==1);
            bool edit=live&&a!=null&&!AutoActive;
            GUI.enabled=edit;
            if(armTab==0)
            {
                if(Btn(22,217,133,"抓取中心",!s.aboutWrist&&!s.armJoint))
                    TakeArm();
                if(Btn(159,217,139,"手根位置",s.aboutWrist&&!s.armJoint))
                {TakeArm();setup.aboutWrist=true;setup.wristGoal=f.wrist;}
                GUI.enabled=edit&&!s.armJoint;
                var p=s.aboutWrist?s.wristGoal:s.handGoal;
                for(int i=0;i<6;i++)
                {
                    int y=252+i*34;
                    var v=i<3?p[i]*1000:angles[i-3];
                    T(23,y,new[]{"X","Y","Z","Rx","Ry","Rz"}[i]+"   "+v.ToString("F1"),13);
                    var n=Slider(111,y,182,v,i<3?-420:-160,i<3?420:160);
                    if(n!=v){if(i<3)p[i]=n*.001f;else angles[i-3]=n;}
                }
                // Screen-space target dragging on a plane through the current goal.
                if(GUI.enabled&&Event.current.type==EventType.MouseDrag&&Event.current.button==0&&
                    new Rect(325,105,610,474).Contains(Event.current.mousePosition))
                {
                    Vector2 d=Event.current.delta;
                    if(Event.current.shift)angles=Vector3.ClampMagnitude(angles+new Vector3(d.y,d.x,0)*.45f,160);
                    else
                    {
                        var v=stand.InverseTransformVector(cam.transform.TransformVector(new Vector3(d.x,-d.y,0)))*view.distance/360;
                        p=Vector3.ClampMagnitude(p+new Vector3(-v.z,v.x,v.y),.55f);
                    }
                    Event.current.Use();
                }
                if(GUI.enabled){if(s.aboutWrist)s.wristGoal=p;else s.handGoal=p;}
                T(23,462,"位置 mm    /    相对接管姿态 °",13,muted);
                T(23,488,"左拖平移    ·    Shift + 左拖旋转",13,muted);
                GUI.enabled=edit;
                T(23,519,$"宽 {nextDiameter*1000:F1}",13);
                nextDiameter=Slider(91,519,111,nextDiameter,.032f,.050f);
                T(23,551,$"角 {nextHeading:F0}°",13);
                nextHeading=Slider(91,551,111,nextHeading,-90,90);
                if(Btn(212,533,85,"应用复位"))
                {StartAdaptive(s.profile,nextDiameter,nextHeading,s.barrier,true);GUI.enabled=true;return;}
            }
            else if(armTab==1)
            {
                if(Btn(22,214,276,"从实际角度进入逐轴模式",s.armJoint))TakeArm(true);
                GUI.enabled=edit&&s.armJoint;
                for(int i=0;i<7;i++)
                {
                    var j=ArmModel.Config.joints[i];int y=245+49*i;
                    var v=s.armQ[i]*Rad2Deg;
                    string title=new[]{"肩俯仰","肩侧摆","肩旋转","肘俯仰","肘旋转","腕俯仰","腕侧摆"}[i];
                    T(22,y,$"J{i+1} {title}    {a?.actual[i]*Rad2Deg:F1}°   [{j.lo*Rad2Deg:F0}, {j.hi*Rad2Deg:F0}]",13);
                    var n=Slider(23,y+23,222,v,j.lo*Rad2Deg,j.hi*Rad2Deg);
                    if(GUI.enabled&&n!=v)s.armQ[i]=Clamp(n*Deg2Rad,j.lo,j.hi);
                    if(Btn(253,y+19,45,"锁",(s.armLocks&(1<<i))!=0))s.armLocks^=1<<i;
                }
            }
            else if(armTab==2)
            {
                if(Btn(22,217,276,independent?"恢复五指协同":"接管手指",independent))
                {
                    independent=!independent;
                    if(independent)SetFingerChannels(lastQ);
                }
                GUI.enabled=edit&&independent;
                for(int i=0;i<13;i++)
                {
                    int y=249+26*i;
                    T(22,y,labels[i]+"   "+(lastQ[i]*Rad2Deg).ToString("F0")+"°",12);
                    var v=Slider(139,y,154,knobs[i],model.lo[i],model.hi[i]);
                    if(GUI.enabled)knobs[i]=v;
                }
            }
            else
            {
                string[] faults={"超出臂展","全臂锁止","路径挡板","零摩擦抓取","断档 300 ms","锁止 J1"};
                for(int i=0;i<6;i++)if(Btn(22,224+39*i,276,faults[i]))ArmFault(i);
                T(22,469,"保持停步后可接管后撤，或复位",13,muted);
                if(Btn(22,545,276,"孔框试次",s.barrier))
                {StartAdaptive(s.profile,s.diameter,s.heading,!s.barrier,true);GUI.enabled=true;return;}
                if(Btn(22,506,276,"撤掉挡板并接管")){setup.armPlate=false;TakeArm();}
            }
            GUI.enabled=edit&&!independent;
            if(Btn(22,594,132,"张开"))gripper.closing=false;
            if(Btn(159,594,139,"五指合拢",gripper?.closing==true))gripper.closing=true;
            GUI.enabled=true;
            if(Btn(22,627,131,"复位本试次")){StartAdaptive(s.profile,s.diameter,s.heading,s.barrier,true);return;}
            if(Btn(158,627,140,"自由腕对照")){StartAdaptive(s.profile,s.diameter,s.heading,s.barrier);return;}
            for(int i=0;i<5;i++)if(Btn(22+56*i,665,54,new[]{"圆柱","椭圆","方柱","细腰","八棱"}[i],s.profile==i))
            {StartAdaptive(i,.044f,0,false,true);return;}

            Box(322,66,615,40,ink);
            T(335,73,$"{Shapes[s.profile]}   {s.diameter*1000:F0} mm     /     {(live?Stages[stage]:s.request)}",16,teal);
            T(668,73,$"{shown?.input.time:F2} s     {source}     {(paused?"已暂停":"运行中")}",14,muted);
            Box(322,587,615,125,ink);
            string[] cameras={"整臂","腕侧","近景"};
            for(int i=0;i<3;i++)if(Btn(332+78*i,596,73,cameras[i],view.cameraMode==i))ArmCamera(i);
            if(Btn(567,596,76,"轴线",view.showAxes))view.showAxes=!view.showAxes;
            if(Btn(648,596,98,"碰撞代理",view.showProxies))view.showProxies=!view.showProxies;
            if(Btn(752,596,81,"目标影",ghost))ghost=!ghost;
            if(Btn(838,596,87,speed+" ×"))speed=speed==1?2:speed==2?.5f:1;
            if(Btn(332,632,78,paused?"继续":"暂停"))paused=!paused;
            if(Btn(415,632,75,"单步"))Step();
            GUI.enabled=live;
            if(Btn(495,632,128,RecordingActive?"停止录制":"复位并录制",RecordingActive))
            {if(RecordingActive)StopLog();else BeginLog();GUI.enabled=true;return;}
            GUI.enabled=!RecordingActive&&File.Exists(inputPath);
            if(Btn(628,632,88,"导出 CSV"))
            {
                try{var logRows=Recording.Load(inputPath,model);
                    if(logRows[0].version!=7)notice="请选择联动录制";
                    else {ArmRecord.Csv(Path.ChangeExtension(inputPath,"csv"),logRows);notice="CSV 已写入录制目录";}}
                catch(System.Exception e){notice=e.Message;}
            }
            if(Btn(721,632,96,"原样回放")){Switch(Feed.Original);GUI.enabled=true;return;}
            if(Btn(822,632,103,"目标重算")){Switch(Feed.Recompute);GUI.enabled=true;return;}
            GUI.enabled=true;
            T(333,670,!string.IsNullOrEmpty(a?.stop)?"停步    "+a.stop:
                notice!=""?notice:"离线软件仿真    ·    右键环绕    /    滚轮缩放    ·    无设备连接",14,amber,587);
            if(a==null)return;
            T(962,75,"反馈    /    五指接触",17,teal);
            T(962,108,f.ground?"桌面支撑":HasFive?"五指空中承载":"未形成五指支撑",16,HasFive?teal:amber);
            T(962,139,"触区法向冲量    mN·s",13,muted);
            for(int i=0;i<5;i++)
            {
                int y=168+i*28;
                T(962,y,new[]{"拇","食","中","环","小"}[i]);
                Box(1000,y+8,152,9,muted*.35f);
                Box(1000,y+8,152*Clamp01(f.loads[i]/.06f),9,teal);
                T(1166,y,(1000*f.loads[i]).ToString("F2"),13,null,85);
            }
            T(962,315,"八区有效位",14,muted);
            for(int i=0;i<8;i++)Box(1060+23*i,321,15,15,shown.feedback.zones[i].valid?teal:amber);
            T(962,358,"末端跟踪    /    mm",16,teal);
            string Mm(Vector3 v)=>(v*1000).ToString("F1");
            T(962,390,"目标手根   "+Mm(a.goal),14);
            T(962,418,"实际手根   "+Mm(f.wrist),14);
            T(962,446,$"中心偏差   {a.positionError*1000:F3}      角差   {a.angleError:F2}°",14);
            T(962,474,$"最小间隙   {a.distance*1000:F2}    {a.nearest}",13,muted);
            T(962,502,"工件中心   "+Mm(f.item.p));
            var dest=AdaptiveGrip.Position(s)+new Vector3(.036f,.089f,0);
            T(962,530,$"中心升高   {(f.item.p.z-dest.z)*1000:F2}    落点差   {(f.item.p-dest).magnitude*1000:F2}");
            T(962,558,$"五指悬空   {loadedFrames} 帧     穿入   {f.pen*1000:F2}");
            T(962,599,"实际臂角    /    °",16,teal);
            for(int i=0;i<7;i++)T(962+i%4*74,631+29*(i/4),$"{i+1}  {a.actual[i]*Rad2Deg:F1}",13,muted,73);
        }
    }
}
