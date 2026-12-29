using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        AdaptiveGrip gripper;
        bool independent;
        static readonly string[] Shapes={"圆柱","椭圆柱","圆角方柱","细腰轴","八棱柱"};
        static readonly string[] Stages={"手动","上方对齐","下探","五指闭合","抬升","横移","搬运","绕 X 轴","绕 Y 轴","绕 Z 轴","回正","触桌","松指","撤离"};
        int stage,ticks,steady,loadedFrames,gateCount;
        Vector3 pick,place,angles;
        float nextDiameter,nextHeading;
        Quaternion neutral;
        public bool AutoActive=>stage>0;
        public bool CompletedTransfer {get;private set;}
        public bool HasFive=>shown?.solid?.padMask==31;
        public void StartAdaptive(int profile,float diameter,float heading,bool barrier,bool arm=false,bool planSweep=false)
        {
            setup=AdaptiveGrip.Config(profile,diameter,new Vector3(-.016f,-.042f,0),heading);
            setup.planSweep=arm&&planSweep;setup.arm=arm;if(arm)setup.armQ=DexArm.Seed();
            setup.barrier=barrier;carryPanel=debug=calib=false;speed=1;
            Switch(Feed.Manual);AdaptiveCamera(false);if(arm)ArmCamera(0);
        }
        void AdaptiveCamera(bool near)
        {
            ResetView(near?-22:-30,near);view.pitch=near?21:16;view.distance=near?.115f:.255f;
        }
        void ResetAdaptive()
        {
            independent=false;gripper=null;stage=ticks=steady=loadedFrames=gateCount=0;CompletedTransfer=false;
            if(setup.arena!=Arena.Adaptive)return;
            gripper=new AdaptiveGrip(model,setup);setup.aboutWrist=false;setup.wristGoal=Vector3.zero;
            nextDiameter=setup.diameter;nextHeading=setup.heading;
            setup.handGoal=AdaptiveGrip.Park(setup);
            setup.attitude=neutral=AdaptiveGrip.Yaw(setup.heading);angles=Vector3.zero;setup.request="rest";
        }
        static Vector3 ToolPoint(SolidFrame f,Setup s)=>f.wrist+f.wristQ*AdaptiveGrip.Center(s);
        void ObserveAdaptive()
        {
            var f=shown.solid;
            if(f.padMask==31&&!f.ground)loadedFrames++;
            gateCount+=f.meshImpacts;
            if(setup.arm&&f.arm.stop=="input gap")
            {
                // Discard stale arm AND finger targets, even outside automatic operation.
                StopAdaptive("输入断档，请从反馈接管");
                setup.armJoint=false;
                setup.armQ=(float[])f.arm.actual.Clone();
                independent=true;
                knobs=(float[])(shown.feedback.q??lastQ).Clone();
            }
        }
        public bool AutoPick()
        {
            var f=shown?.solid;
            if(gripper==null||setup.arm&&(setup.armJoint||f?.arm?.stop!="")||AutoActive||f==null||!f.ground||f.mask!=0||gripper.closing||
                ToolPoint(f,setup).z<f.item.p.z+.04f||Abs(f.item.p.x)>.11f||Abs(f.item.p.y)>.17f)
            {notice="需先张手、抬到物体上方，等物体在工作区内落稳";return false;}
            // Estimate the long axis from the actual pose after a previous placement.
            var axis=f.item.q*Vector3.up;
            if(Abs(axis.z)>.08f){notice="工件倾倒，请复位工件";return false;}
            neutral=AdaptiveGrip.Yaw(Atan2(-axis.x,axis.y)*Rad2Deg);
            setup.aboutWrist=false;pick=f.item.p;
            place=pick+new Vector3(pick.x>0?-.036f:.036f,pick.y>0?-.089f:.089f,0);
            stage=1;ticks=steady=0;CompletedTransfer=false;notice="";
            return true;
        }
        public void ManualGoal(Vector3 position,Vector3 degrees,bool close)
        {
            if(gripper==null||(!setup.arm?!DexterityWorld.Workspace(position):!Retarget.Finite(position)||position.sqrMagnitude>=9)||!Retarget.Finite(degrees)||
                Max(Abs(degrees.x),Max(Abs(degrees.y),Abs(degrees.z)))>180)throw new System.ArgumentException("Invalid wrist input");
            stage=0;setup.aboutWrist=false;angles=degrees;setup.handGoal=position;gripper.closing=close;CompletedTransfer=false;
        }
        public void WristGoal(Vector3 position,Vector3 degrees)
        {
            if(gripper==null||shown?.solid==null||!Retarget.Finite(position)||position.sqrMagnitude>=.36f||
                !Retarget.Finite(degrees)||Max(Abs(degrees.x),Max(Abs(degrees.y),Abs(degrees.z)))>180)
                throw new System.ArgumentException("Invalid base command");
            stage=0;angles=degrees;setup.aboutWrist=true;setup.wristGoal=position;CompletedTransfer=false;
        }

        void StopAdaptive(string message)
        {
            stage=0;notice=message;
            var f=shown.solid;
            setup.aboutWrist=false;setup.handGoal=ToolPoint(f,setup);
            neutral=f.wristQ*Quaternion.Inverse(AdaptiveGrip.Basis);angles=Vector3.zero;
        }
        bool AtRotation(SolidFrame f)=>!setup.arm||f.arm.positionError<.00015f&&f.arm.angleError<.05f;
        void AdvanceAdaptive()
        {
            var f=shown?.solid;
            if(stage>0)
            {
                ticks++;
                bool At(Vector3 p,int wait)
                {
                    setup.handGoal=p;
                    return ticks>=wait&&(!setup.arm||f.arm.angleError<.05f)&&Vector3.Distance(ToolPoint(f,setup),p)<.00015f;
                }
                void Next(string key,bool ok)
                {
                    setup.request=key;
                    if(ok){stage++;ticks=0;}
                }
                Vector3 dz=Vector3.forward,up=dz*.082f;
                if(setup.arm&&f.arm.stop!="")StopAdaptive(f.arm.stop);
                else if(setup.arm&&stage>=4&&stage<=11&&((f.padMask&1)==0||(f.padMask&30)==0))
                    StopAdaptive("失去对向支撑，已停止搬运");
                else if(ticks>150)StopAdaptive("未达到接触或位置要求，已停止自动操作");
                else if(f.wall||f.conservativeStops>0)StopAdaptive("网格阻挡，请后撤");
                else if(stage>=5&&stage<=10&&(f.ground||(f.padMask&1)==0||(f.padMask&30)==0))
                    StopAdaptive("失去对向支撑，已停止搬运");
                else switch(stage)
                {
                    case 1:angles=Vector3.zero;Next("align",At(pick+up*.55f,44));break;
                    case 2:Next("approach",At(pick,48));break;
                    case 3:
                        gripper.closing=true;
                        steady=f.padMask==31?steady+1:0;
                        Next("close",steady>=12&&ticks>=52);break;
                    case 4:Next("lift",At(pick+up,58)&&!f.ground&&f.padMask==31);break;
                    case 5:Next("carry",At(new Vector3(place.x,pick.y,pick.z)+up,40));break;
                    case 6:Next("carry",At(place+up,60));break;
                    case 7:case 8:case 9:
                        angles=(stage==7?Vector3.right:stage==8?Vector3.up:Vector3.forward)*26;
                        Next("rotate",ticks>=44&&AtRotation(f));break;
                    case 10:angles=Vector3.zero;Next("restore",ticks>=48&&AtRotation(f));break;
                    case 11:
                        At(place-dz*Min(.0014f,.00055f+Max(0,ticks-62)*.00002f),1);
                        Next("lower",ticks>=62&&f.ground&&f.padMask==31);break;
                    case 12:steady=0;gripper.closing=false;Next("release",ticks>=50&&f.mask==0&&f.ground);break;
                    case 13:
                        setup.request="retreat";
                        steady=f.mask==0&&f.ground?steady+1:0;
                        if(At(place+up,65)&&(!setup.arm||steady>=20))
                        {
                            CompletedTransfer=f.mask==0&&f.ground&&Vector3.Distance(f.item.p,place)<.01f;
                            stage=0;notice=CompletedTransfer?"工件已放稳，可再次自主抓取":"请检查实际落点";
                        }
                        break;
                }
            }
            else setup.request=gripper.closing?"manual-close":"manual-open";
            setup.attitude=(Quaternion.AngleAxis(angles.z,Vector3.forward)*Quaternion.AngleAxis(angles.y,Vector3.up)*
                Quaternion.AngleAxis(angles.x,Vector3.right)*neutral).normalized;
            if(!setup.arm||!independent)knobs=gripper.Next(f);
        }

        void AdaptivePanel()
        {
            bool live=gripper!=null;
            var s=live?setup:shown.setup;
            var f=shown?.solid;
            T(22,74,"01   /   选择工件",16,teal);
            for(int i=0;i<5;i++)
                if(Btn(21+94*(i%3),108+31*(i/3),89,Shapes[i],s.profile==i))
                {StartAdaptive(i,nextDiameter,nextHeading,s.barrier);return;}
            if(Btn(209,139,89,"网格挡板",s.barrier))
            {StartAdaptive(s.profile,nextDiameter,nextHeading,!s.barrier);return;}
            float Bar(string key,float y,float v,float lo,float hi,float scale=1)
            {
                T(23,y,key+"   "+(v*scale).ToString("F1"),13);
                return Slider(111,y,184,v,lo,hi);
            }
            GUI.enabled=live;
            nextDiameter=Bar("宽 mm",174,nextDiameter,.032f,.050f,1000);
            nextHeading=Bar("朝向 °",202,nextHeading,-90,90);
            if(Btn(22,236,103,"应用并复位")){StartAdaptive(s.profile,nextDiameter,nextHeading,s.barrier);return;}
            GUI.enabled=live&&f!=null;
            if(Btn(131,236,168,AutoActive?"停止并接管":"五指自主抓取",AutoActive))
            {if(AutoActive)StopAdaptive("已接管");else if(AutoPick())paused=false;}
            T(23,278,"02   /   腕部六自由度",16,teal);
            GUI.enabled=live&&f!=null&&!AutoActive;
            if(Btn(22,305,135,"抓取中心  mm",!s.aboutWrist)&&s.aboutWrist)
            {s.aboutWrist=false;s.handGoal=ToolPoint(f,s);}
            if(Btn(162,305,136,"腕部基座  mm",s.aboutWrist)&&!s.aboutWrist)WristGoal(f.wrist,angles);
            var g=s.aboutWrist?s.wristGoal:s.handGoal;
            g.x=Bar("X",339,g.x,s.aboutWrist?-.33f:-.12f,s.aboutWrist?.33f:.12f,1000);
            g.y=Bar("Y",369,g.y,s.aboutWrist?-.41f:-.2f,s.aboutWrist?.41f:.2f,1000);
            g.z=Bar("Z",399,g.z,s.aboutWrist?-.20f:.011f,s.aboutWrist?.395f:.184f,1000);
            if(GUI.enabled)
            {
                if(!s.aboutWrist)setup.handGoal=g;
                else if(g.sqrMagnitude<.36f)setup.wristGoal=g;
            }
            angles.x=Bar("绕 X",438,angles.x,-180,180);
            angles.y=Bar("绕 Y",468,angles.y,-180,180);
            angles.z=Bar("绕 Z",498,angles.z,-180,180);
            if(Btn(22,538,87,"上方对齐"))
            {
                var aimPoint=f.item.p+Vector3.forward*.065f;
                if(DexterityWorld.Workspace(aimPoint)){setup.aboutWrist=false;setup.handGoal=aimPoint;}
            }
            if(Btn(114,538,87,"回正")){angles=Vector3.zero;neutral=AdaptiveGrip.Yaw(s.heading);}
            if(Btn(206,538,92,"抬升")){setup.aboutWrist=false;setup.handGoal=ToolPoint(f,s);setup.handGoal.z=.106f;}
            if(Btn(22,570,87,"下探")){setup.aboutWrist=false;setup.handGoal=ToolPoint(f,s);setup.handGoal.z=gripper.closing?
                MeshWorkpiece.Extent(s.profile,s.diameter).z-.00055f:Clamp(f.item.p.z,.011f,.18f);}
            if(Btn(114,570,87,"合拢",gripper?.closing==true))gripper.closing=true;
            if(Btn(206,570,92,"松开"))gripper.closing=false;
            GUI.enabled=live;
            var mu=Bar("摩擦",615,s.friction,0,1.5f);
            if(live)setup.friction=mu;
            GUI.enabled=true;
            T(22,652,"调整宽度与朝向后点「应用并复位」",13,muted);
            T(22,678,"开启挡板后，沿 +Y 接近孔框",13,muted);
            Box(322,66,612,35,ink);
            T(335,71,$"{Shapes[s.profile]}   /   {1000*s.diameter:F1} mm     ·     {(s.barrier?"网格孔框":"自由台面")}",15,teal,380);
            T(758,71,live?Stages[stage]:"回放  "+s.request,14,amber,166);
            Box(322,616,612,96,ink);
            if(Btn(334,625,91,"全景"))AdaptiveCamera(false);
            if(Btn(430,625,91,"接触近景"))AdaptiveCamera(true);
            if(Btn(526,625,88,"单帧"))Step();
            if(Btn(619,625,88,paused?"继续":"暂停"))TogglePause();
            if(Btn(712,625,87,speed+" ×"))speed=speed==1?2:speed==2?.5f:1;
            GUI.enabled=live;
            if(Btn(804,625,117,RecordingActive?"停止录制":"复位并录制",RecordingActive))
            {if(RecordingActive)StopLog();else BeginLog();GUI.enabled=true;return;}
            GUI.enabled=true;
            T(334,653,"五指闭合 → 连续承载 → 抬升搬运 → 三轴转腕 → 放稳 → 释放撤离",14,muted,580);
            T(334,679,notice==""?"离线仿真    /    右键环绕    ·    滚轮缩放":notice,14,amber,585);
            T(961,75,"五指承载    /    SIM",17,teal);
            if(f==null)return;
            T(961,108,$"第 {shown.input.frame} 帧      {shown.input.time:F2} s      {source}",14,muted);
            T(961,144,HasFive?(f.ground?"五指已接触":"五指空中承载"):f.ground?"桌面支撑":f.mask==0?"无接触":"部分接触",19,HasFive?teal:amber);
            T(961,180,"法向冲量   /   mN·s       亮色表示指腹受载",13,muted);
            for(int i=0;i<5;i++)
            {
                int y=214+34*i;
                T(961,y,new[]{"拇指","食指","中指","无名指","小指"}[i]);
                Box(1025,y+8,148,10,muted*.35f);
                Box(1025,y+8,148*Clamp01(f.loads[i]/.06f),10,(f.padMask&(1<<i))!=0?teal:muted);
                T(1186,y,(f.loads[i]*1000).ToString("F2"),14,null,76);
            }
            T(961,394,"位姿与碰撞    /    世界坐标",16,teal);
            string Mm(Vector3 v)=>(1000*v).ToString("F1");
            T(961,428,"腕部    "+Mm(f.wrist));
            T(961,456,"工件    "+Mm(f.item.p));
            T(961,484,"腕姿    "+f.wristQ.ToString("F2"),13);
            T(961,515,$"五指悬空承载    {loadedFrames} 帧");
            T(961,546,$"指腹扫掠    {f.sweepQueries}      命中    {f.sweepHits}");
            T(961,574,$"三角面测试    {f.triangleChecks}      穿入    {f.pen*1000:F2} mm",13);
            T(961,610,s.barrier?$"网格碰撞累计   {gateCount}   限步   {f.conservativeStops}":"挡板关闭   /   工件网格持续参与接触",14,muted);
            T(961,643,$"与目标角差   {Quaternion.Angle(f.item.q,s.attitude):F2}°    质量   {s.mass*1000:F0} g");
            T(961,675,s.aboutWrist&&Vector3.Distance(s.wristGoal,f.wrist)>.001f?"基座移动中或已达工作区边界":"腕姿四元数顺序   x, y, z, w",13,muted);
        }
    }
}
