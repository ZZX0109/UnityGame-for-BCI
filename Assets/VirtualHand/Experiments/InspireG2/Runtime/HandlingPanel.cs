using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        FingerWalk walk;
        int phase,age,exchanges,lastMask;
        float angleTotal,slideRequest,bendRequest;
        SolidFrame previousFrame;
        Vector3 anchor,drop,spawn;
        public bool Guided=>phase!=0;
        public float SignedRotation=>angleTotal;
        public int Reloads=>exchanges;
        public void StartHandling(bool spool,Vector3 location)
        {
            StartHandling(spool?Arena.Spool:Arena.Transfer,location);
        }
        public void StartHandling(Arena arena,Vector3 location)
        {
            if(!FingerWalk.Active(arena))throw new System.ArgumentException("Not a handling arena");
            var cfg=DexterityWorld.Config(arena);
            cfg.spawn=location;cfg.handGoal=FingerWalk.Park(cfg);
            if(!DexterityWorld.Legal(cfg))throw new System.ArgumentOutOfRangeException(nameof(location));
            setup=cfg;spawn=location;carryPanel=debug=calib=false;speed=1;
            Switch(Feed.Manual);HandlingCamera(false);
        }
        void HandlingCamera(bool detail)
        {
            ResetView(detail?-24:-32,detail);
            view.pitch=detail?28:19;view.distance=detail?.076f:.209f;
        }
        void ResetSequence()
        {
            walk=null;phase=age=exchanges=lastMask=0;previousFrame=null;
            angleTotal=slideRequest=bendRequest=0;
            if(!FingerWalk.Active(setup.arena))return;
            walk=new FingerWalk(model,setup.arena);
            setup.handGoal=FingerWalk.Park(setup);setup.request="rest";
        }
        void ObserveSequence()
        {
            var f=shown.solid;
            if(previousFrame!=null)
            {
                var d=f.item.q*Quaternion.Inverse(previousFrame.item.q);
                float projected=shown.setup.arena==Arena.Spool?d.z:d.x;
                angleTotal+=2*Atan2(projected*Sign(d.w),Abs(d.w))*Rad2Deg;
                if((lastMask==3||lastMask==5)&&(f.mask&7)==7&&!f.ground&&!previousFrame.ground)exchanges++;
            }
            previousFrame=f;lastMask=f.mask&7;
        }
        static Vector3 HandCenter(SolidFrame f)=>f.wrist+f.wristQ*FingerWalk.Center;
        public bool Guide()
        {
            var f=shown?.solid;
            if(Guided||walk==null||f==null||!f.ground||f.mask!=0||!walk.Open||
                Abs(f.item.p.x)>.11f||Abs(f.item.p.y)>.19f||Abs(HandCenter(f).z-f.item.p.z)<.034f)
            {notice="请张手并撤到物体上方，再引导抓取";return false;}
            anchor=f.item.p;
            drop=anchor+new Vector3(anchor.x>0?-.01f:.01f,anchor.y>0?-.085f:.085f,0);
            SetInHand(0,0);notice="";phase=1;age=0;return true;
        }
        void SetInHand(float slide,float bend)
        {
            walk.Goal(slide,bend);slideRequest=slide;bendRequest=bend;
        }
        void Interrupt(string reason)
        {
            phase=0;walk.Stop();notice=reason;setup.request="manual";
            setup.handGoal=HandCenter(shown.solid);bendRequest=walk.Stroke;slideRequest=walk.Shift;
        }
        // The optional guide issues exactly the same actuator references as the controls.
        // Advance only on measured wrist/contact feedback. An unsuccessful grasp can fall.
        void AdvanceSequence()
        {
            var f=shown?.solid;
            bool automatic=Guided;
            if(automatic)
            {
                age++;
                bool At(Vector3 p,int wait)
                {
                    setup.handGoal=p;
                    return age>=wait&&Vector3.Distance(p,HandCenter(f))<.00015f;
                }
                void Stage(string label,bool done)
                {
                    setup.request=label;
                    if(done){phase++;age=0;}
                }
                bool loaded=(f.mask&7)==7;
                var up=Vector3.forward;
                if(age>(phase==9?2610:200))Interrupt("动作超时，请检查接触");
                else if(phase>=5&&phase<=10&&(f.ground||!(loaded||(f.mask&7)==3||(f.mask&7)==5)))
                    Interrupt("支撑中断，可张手撤离后重抓");
                else switch(phase)
                {
                    case 1:Stage("align",At(anchor+up*.034f,45));break;
                    case 2:Stage("approach",At(anchor,50));break;
                    case 3:
                        walk.Grip(true);Stage("grasp",age>=48&&loaded);break;
                    case 4:Stage("lift",At(anchor+up*.070f,58)&&!f.ground&&loaded);break;
                    case 5:Stage("carry",At(drop+up*.070f,70));break;
                    case 6:SetInHand(5,0);Stage("shift",age>=60);break;
                    case 7:SetInHand(0,0);Stage("center",age>=54);break;
                    case 8:SetInHand(0,15);Stage("turn",age>=48);break;
                    case 9:
                        if(age==1&&!walk.Walk(setup.arena==Arena.Spool?2:12,1)){Interrupt("未闭合");break;}
                        Stage("walk",!walk.Walking);break;
                    case 10:
                        if(setup.arena==Arena.Spool)SetInHand(0,0);
                        else bendRequest=walk.Stroke;
                        Stage("hold",setup.arena!=Arena.Spool||age>=60);break;
                    case 11:Stage("lower",At(drop,66));break;
                    case 12:walk.Grip(false);Stage("release",age>=45&&f.mask==0&&f.ground);break;
                    case 13:
                        setup.request="retreat";
                        if(At(drop+up*.08f,66))
                        {
                            phase=0;notice=f.ground&&f.mask==0?"已撤离，可在落点再次抓取":"请检查落点";
                        }
                        break;
                }
            }
            bool exchanging=walk.Walking;
            knobs=walk.Next(f);
            if(exchanging&&!walk.Walking)
            {
                bendRequest=walk.Stroke;slideRequest=walk.Shift;
                if(Guided&&walk.fault.Length>0)Interrupt(walk.fault);
            }
            if(!automatic&&f!=null)
                setup.request=walk.Walking?"walk":walk.Open?"open":!walk.Closed?"grip-change":
                    (setup.handGoal-HandCenter(f)).sqrMagnitude>1e-8f?"manual-move":"manual-hold";
        }

        void SequencePanel()
        {
            bool live=walk!=null;
            var cfg=live?setup:shown.setup;
            var f=shown?.solid;
            bool mesh=cfg.arena==Arena.Spool,bead=cfg.arena==Arena.Bead;
            float height=FingerWalk.Height(cfg.arena);
            T(24,73,"01    /    自由操作台",17,teal);
            if(Btn(22,107,87,"标记球",!mesh&&!bead)){StartHandling(false,spawn);return;}
            if(Btn(114,107,90,"通孔球",bead)){StartHandling(Arena.Bead,spawn);return;}
            if(Btn(209,107,91,"凹面线轴",mesh)){StartHandling(true,spawn);return;}
            T(24,139,"新起点  X / Y   mm     按重置生效",13,muted);
            float Axis(string axis,float y,float v,float lo,float hi)
            {
                T(23,y,axis+"  "+(v*1000).ToString("F1"),13);
                return Slider(102,y,194,v,lo,hi);
            }
            spawn.x=Axis("X",166,spawn.x,-.07f,.07f);
            spawn.y=Axis("Y",192,spawn.y,-.12f,.12f);
            if(Btn(22,222,104,"重置场景")){StartHandling(cfg.arena,spawn);return;}
            GUI.enabled=live&&f!=null;
            if(Btn(131,222,169,Guided?"接管 / 停止引导":"引导全流程 · 可重抓",Guided))
            {
                if(Guided)Interrupt("切回手动");else if(Guide())paused=false;
            }
            GUI.enabled=live&&f!=null&&!Guided;
            T(24,264,"02    /    抓取中心   mm",16,teal);
            var goal=cfg.handGoal;
            goal.x=Axis("X",298,goal.x,-.12f,.12f);
            goal.y=Axis("Y",327,goal.y,-.20f,.20f);
            goal.z=Axis("Z",356,goal.z,height,.184f);
            if(Btn(22,389,88,"上方对齐"))goal=f.item.p+Vector3.forward*.055f;
            if(Btn(115,389,88,"降至台面"))goal.z=walk.Open&&f.ground?Max(height,f.item.p.z):height;
            if(Btn(208,389,91,"抬升 / 撤离"))goal.z=height+.07f;
            if(Btn(22,422,134,"三指合拢",walk?.Closed==true))walk.Grip(true);
            if(Btn(162,422,137,"释放",walk?.Open==true))walk.Grip(false);
            if(GUI.enabled)
            {
                if(DexterityWorld.Workspace(goal))setup.handGoal=goal;
                else notice="超出工作区";
            }
            T(24,466,"03    /    固腕掌内操作",16,teal);
            GUI.enabled=GUI.enabled&&!walk.Walking;
            T(23,502,$"平移 {slideRequest:F1}");
            float slide=Slider(102,502,194,slideRequest,-4,5);
            T(23,532,$"转角 {bendRequest:F1}°");
            float bend=Slider(102,532,194,bendRequest,-15,15);
            if(GUI.enabled&&(slide!=slideRequest||bend!=bendRequest))SetInHand(slide,bend);
            if(Btn(22,568,88,"掌内归中"))SetInHand(0,0);
            GUI.enabled=GUI.enabled&&walk.Closed&&!f.ground&&(f.mask&7)==7;
            if(Btn(115,568,88,"单次换指"))walk.Walk(1,1);
            GUI.enabled=live&&!Guided&&walk.Walking;
            if(Btn(208,568,91,"停换指"))Interrupt("已停止");
            GUI.enabled=live&&!Guided&&walk.Closed&&!walk.Walking&&f!=null&&!f.ground&&(f.mask&7)==7;
            if(Btn(22,601,134,mesh?"往复换指 × 2":"正向换指 × 12"))walk.Walk(mesh?2:12,1);
            if(Btn(162,601,137,mesh?"反向往复 × 2":"反向换指 × 12"))walk.Walk(mesh?2:12,-1);
            GUI.enabled=live;
            T(23,646,$"摩擦 {cfg.friction:F2}");
            float mu=Slider(102,646,194,cfg.friction,0,1.5f);
            if(live)setup.friction=mu;
            GUI.enabled=true;
            T(24,675,"旋转由指腹摩擦驱动，低摩擦可能掉落",13,muted);
            Box(322,66,612,36,ink);
            T(335,71,bead?"通孔球    /    5,120 三角面    ·    绕 X 轴旋转":mesh?"凹网格线轴    /    5,120 三角面    ·    绕孔轴往复":"标记球    /    三指连续换指    ·    绕 X 轴旋转",15,teal,400);
            T(768,71,(Guided?"引导  ":"")+cfg.request,14,amber,162);
            Box(322,611,612,101,ink);
            if(Btn(334,623,95,"全景"))HandlingCamera(false);
            if(Btn(435,623,95,"跟随物体"))HandlingCamera(true);
            if(Btn(536,623,95,"单帧"))Step();
            if(Btn(637,623,95,paused?"继续":"暂停"))TogglePause();
            if(Btn(738,623,82,speed+" ×"))speed=speed==1?2:speed==2?.5f:1;
            GUI.enabled=live;
            if(Btn(826,623,96,RecordingActive?"停止录制":"重置并录制",RecordingActive))
            {if(RecordingActive)StopLog();else BeginLog();GUI.enabled=true;return;}
            GUI.enabled=true;
            T(335,652,"手动顺序    上方对齐 → 降至台面 → 合拢 → 抬升 → 搬运 → 换指 → 落桌释放",13,muted,590);
            T(335,677,walk?.fault.Length>0?walk.fault:notice!=""?notice:"右键旋转视角   /   滚轮缩放   /   离线仿真",14,amber,585);
            T(963,75,"运动观测    /    SIM",17,teal);
            if(f==null)return;
            string Vec(Vector3 p)=>(p*1000).ToString("F1");
            var c=HandCenter(f);
            T(963,113,$"帧   {shown.input.frame}        {shown.input.time:F2} s        {source}",14,muted);
            T(963,146,"抓取中心   "+Vec(c));
            T(963,174,"物体中心   "+Vec(f.item.p));
            T(963,202,"相对位移   "+Vec(f.item.p-c));
            T(963,239,$"累计有向角     {angleTotal:F1}°",21,amber);
            T(963,276,$"空中再接触    {exchanges}       速度   {f.v.magnitude*1000:F1} mm/s");
            T(963,308,f.ground?"桌面支撑":f.mask!=0?"空中接触":"自由飞行",16,f.mask==0?amber:teal);
            T(963,347,"法向冲量   /   模拟值   mN·s",15,muted);
            for(int i=0;i<3;i++)
            {
                T(963,381+35*i,new[]{"拇指","食指","中指"}[i]);
                Box(1024,387+35*i,134,10,muted*.36f);
                Box(1024,387+35*i,134*Clamp01(f.loads[i]/.06f),10,teal);
                T(1173,381+35*i,(f.loads[i]*1000).ToString("F2"),14,(f.mask&(1<<i))!=0?teal:muted,78);
            }
            T(963,495,$"最大侵入   {1000*f.pen:F3} mm");
            T(963,527,mesh||bead?$"三角测试   {f.triangleChecks}     命中   {f.meshContacts}":"解析球面    /    桌面滚阻",14,muted);
            T(963,559,live?$"换指周期   {walk.Completed}     指尖误差   {walk.Error*1000:F2} mm":"录制回看    /    仅查看");
            T(963,610,"轴向累计角含落桌后的余转。",13,muted);
            T(963,638,"手腕位置由速限控制，姿态固定。",13,muted);
            T(963,666,"手指与网格接触均为软件仿真。",13,muted);
        }
    }
}
