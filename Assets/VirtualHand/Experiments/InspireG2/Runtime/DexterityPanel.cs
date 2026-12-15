using System;
using System.IO;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        DexterousPose padIK;
        float wantShift,wantTurn,shift,turn,opening,linearStart,spinStart;
        bool unpack,jointInput,showPath=true;
        SolidPose datum;
        readonly Vector3[] path=new Vector3[144],secondPath=new Vector3[144];
        int seen,wallHits,peerHits;
        float sweep,travel;
        SolidFrame priorSolid;
        static readonly string[] experiments={"","掌内球体","球体滚动","圆柱滚动","双球碰撞","斜盒落地","掌内圆柱","掌内方块"};
        void ResetSolids()
        {
            shift=turn=opening=wantShift=wantTurn=0;
            jointInput=unpack=false;priorSolid=null;seen=wallHits=peerHits=0;
            travel=sweep=0;
            if(setup.arena==Arena.None)return;
            padIK=new DexterousPose(model);
            knobs=DexterityWorld.HandScene(setup.arena)?DexterousPose.Neutral():new float[13];
            linearStart=setup.launch;spinStart=setup.spin;
        }
        public void StartArena(Arena mode,bool launchAgain=false)
        {
            if(mode==Arena.None)throw new ArgumentException();
            var cfg=DexterityWorld.Config(mode);
            if(launchAgain&&mode==setup.arena)
            {
                cfg.launch=linearStart;cfg.spin=spinStart;cfg.friction=setup.friction;
            }
            setup=cfg;carryPanel=debug=calib=false;speed=1;
            Switch(Feed.Manual);SolidCamera(mode);
        }
        void SolidCamera(Arena mode)
        {
            bool palm=DexterityWorld.HandScene(mode);
            ResetView(palm?34:-6,false);
            view.pitch=palm?12:42;view.distance=palm?.228f:.39f;
        }
        public void SetFingerGoal(float mm,float degrees,bool release=false)
        {
            if(source!=Feed.Manual||!DexterityWorld.HandScene(setup.arena)||!float.IsFinite(mm+degrees))
                throw new InvalidOperationException("Manual in-hand input required");
            wantShift=Clamp(mm,-4,6);wantTurn=Clamp(degrees,-18,18);unpack=release;
        }
        void AdvanceFingers()
        {
            if(jointInput)return;
            shift=MoveTowards(shift,wantShift,.125f);turn=MoveTowards(turn,wantTurn,.375f);
            opening=MoveTowards(opening,unpack?.010f:0,.001f);
            knobs=padIK.Command(Vector3.up*(shift*.001f),Quaternion.AngleAxis(turn,padIK.TurnAxis(setup.arena)),opening);
        }
        void ObserveSolid()
        {
            var body=shown.solid;
            if(priorSolid==null)
            {
                datum=body.item;
                if(source!=Feed.Manual)SolidCamera(shown.setup.arena);
            }
            else
            {
                travel+=(body.item.p-priorSolid.item.p).magnitude;
                var d=body.item.q*Quaternion.Inverse(priorSolid.item.q);
                sweep+=2*Atan2(new Vector3(d.x,d.y,d.z).magnitude,Abs(d.w))*Rad2Deg;
            }
            if(body.wall&&priorSolid?.wall!=true)wallHits++;
            if(body.peer&&priorSolid?.peer!=true)peerHits++;
            secondPath[seen%path.Length]=body.other.p;
            path[seen++%path.Length]=body.item.p;priorSolid=body;
        }
        void DynamicsPanel()
        {
            var cfg=shown?.setup??setup;
            var mode=cfg.arena;var body=shown?.solid;
            bool palm=DexterityWorld.HandScene(mode);
            bool live=source==Feed.Manual;
            T(25,76,"实验选择    /    R4",16,teal);
            bool Lab(int x,int y,int w,Arena id)=>Btn(x,y,w,experiments[(int)id],mode==id);
            if(Lab(22,112,87,Arena.Palm)){StartArena(Arena.Palm);return;}
            if(Lab(115,112,87,Arena.PalmDrum)){StartArena(Arena.PalmDrum);return;}
            if(Lab(208,112,87,Arena.PalmBox)){StartArena(Arena.PalmBox);return;}
            if(Lab(22,146,134,Arena.Roll)){StartArena(Arena.Roll);return;}
            if(Lab(162,146,133,Arena.Drum)){StartArena(Arena.Drum);return;}
            if(Lab(22,180,134,Arena.Impact)){StartArena(Arena.Impact);return;}
            if(Lab(162,180,133,Arena.Box)){StartArena(Arena.Box);return;}
            GUI.enabled=live;
            if(!live)
            {
                T(24,230,"历史输入    /    仅读取轨迹",15,teal);
                T(24,270,"回放使用存档中的 13 路指令",14,muted);
                T(24,307,"暂停后可逐帧查看受力与位姿",14,muted);
            }
            else if(palm)
            {
                T(24,223,"腕位固定    /    三指起始持物",15,teal);
                GUI.enabled=live&&!jointInput;
                T(24,257,"指腹平移   Y   "+wantShift.ToString("F1")+" mm");
                wantShift=Slider(25,284,269,wantShift,-4,6);
                if(Btn(24,311,86,"−4 mm"))SetFingerGoal(-4,wantTurn);
                if(Btn(116,311,86,"居中"))SetFingerGoal(0,wantTurn);
                if(Btn(208,311,86,"+6 mm"))SetFingerGoal(6,wantTurn);
                T(24,352,"指腹转动   "+(mode==Arena.PalmBox?"面法向":"Z 轴")+"   "+wantTurn.ToString("F1")+"°");
                wantTurn=Slider(25,379,269,wantTurn,-18,18);
                if(Btn(24,406,86,"−18°"))SetFingerGoal(wantShift,-18);
                if(Btn(116,406,86,"回正"))SetFingerGoal(wantShift,0);
                if(Btn(208,406,86,"+18°"))SetFingerGoal(wantShift,18);
                GUI.enabled=live;
                if(Btn(24,449,132,"张开 · 释放",unpack)){jointInput=false;SetFingerGoal(wantShift,wantTurn,true);}
                if(Btn(162,449,132,"手指归位")){jointInput=false;SetFingerGoal(0,0);}
                T(24,484,"目标为指腹运动，物体受力响应",13,muted);
                T(24,509,"脱手后请重置。右侧可切换逐关节输入",13,muted);
            }
            else
            {
                T(24,223,"自由物体    /    下次发射初值",15,teal);
                T(24,262,"初始线速度   "+linearStart.ToString("F2")+" m/s");
                linearStart=Slider(24,292,270,linearStart,0,.8f);
                T(24,336,"初始角速度   "+spinStart.ToString("F1")+" rad/s");
                spinStart=Slider(24,365,270,spinStart,-25,25);
                if(Btn(24,406,131,"重置并发射",true)){StartArena(mode,true);return;}
                if(Btn(162,406,132,"默认初值")){StartArena(mode);return;}
                T(24,460,"角速度绕 X 轴，球与轮轴可正反自旋",13,muted);
                T(24,485,"台面刻度间距 50 mm，挡板可反弹",13,muted);
                T(24,510,"切换到掌内模式可用手指驱动物体",13,muted);
            }
            T(24,552,"摩擦系数    "+(live?setup:cfg).friction.ToString("F2"),14);
            if(live)setup.friction=Slider(24,579,270,setup.friction,0,1.5f);
            if(Btn(24,612,130,"重置实验")){StartArena(mode);return;}
            GUI.enabled=true;
            if(Btn(162,612,132,"第三轮搬运")){StartCarry();return;}
            if(Btn(24,657,270,"返回固定夹具")){setup=new Setup();SetPinch(.2f);Switch(Feed.Manual);ResetView(24,false);return;}
            Box(322,66,610,32,ink);
            T(334,69,experiments[(int)mode]+"    /    "+(live?"手动 · 离线仿真":source==Feed.Original?"历史回放":"按指令重算"),15,teal,387);
            T(734,69,(paused?"Ⅱ  ":"")+"帧 "+cursor+"    "+(shown?.input.time??0).ToString("F2")+" s",14);
            if(body==null)return;
            if(showPath&&seen>1&&Event.current.type==EventType.Repaint)
            {
                float scale=GUI.matrix.m00;
                Vector2 OnCanvas(Vector3 v)
                {
                    var p=view.ScreenPoint(v);
                    return new Vector2((p.x-(Screen.width-1280*scale)*.5f)/scale,
                        (Screen.height-p.y-(Screen.height-720*scale)*.5f)/scale);
                }
                bool Inside(Vector2 p)=>p.x>318&&p.x<940&&p.y>100&&p.y<531;
                var prev=OnCanvas(path[Max(0,seen-path.Length)%path.Length]);
                var second=OnCanvas(secondPath[Max(0,seen-path.Length)%path.Length]);
                for(int j=Max(1,seen-path.Length+1);j<seen;j++)
                {
                    var point=OnCanvas(path[j%path.Length]);
                    if(Inside(point)&&Inside(prev)&&(point-prev).sqrMagnitude>.002f)Line(prev,point,amber,2);
                    if(mode==Arena.Impact)
                    {
                        var ball=OnCanvas(secondPath[j%path.Length]);
                        if(Inside(second)&&Inside(ball)&&(ball-second).sqrMagnitude>.002f)Line(second,ball,teal,2);
                        second=ball;
                    }
                    prev=point;
                }
            }
            Box(324,532,608,33,ink);
            if(Btn(330,535,102,"追踪近景",view.close)){ResetView(palm?31:-15,true);view.pitch=palm?16:45;view.distance=.073f;}
            if(Btn(439,535,101,"全景"))SolidCamera(mode);
            if(Btn(547,535,101,"轨迹",showPath))showPath=!showPath;
            if(Btn(655,535,125,"慢放 0.1×",speed==.1f))speed=speed==.1f?1:.1f;
            if(Btn(787,535,130,"暂停后单帧"))Step();
            Box(324,570,608,142,ink);
            var delta=body.item.p-datum.p;
            string eventText=body.peer?"双球碰撞":body.wall?"挡板碰撞":body.mask==7?"三指持物":
                body.mask!=0?"手部接触":body.ground?"台面接触":"自由运动";
            T(335,576,eventText,16,amber);
            T(469,576,$"净位移  {delta.magnitude*1000:F2} mm     姿态变化  {Quaternion.Angle(datum.q,body.item.q):F2}°",15,Color.white,451);
            T(335,606,$"累计路程  {travel*1000:F1} mm       累计转角  {sweep:F1}°       计算  {ms:F2} ms",14,muted,576);
            if(Btn(335,640,86,paused?"继续":"暂停"))TogglePause();
            if(Btn(428,640,70,"1×"))speed=1;
            GUI.enabled=live;
            if(Btn(505,640,140,log==null?"复位并录制":"结束保存",log!=null))
            {if(log==null)BeginLog();else StopLog();}
            GUI.enabled=true;
            if(Btn(652,640,112,"导出 CSV"))try{var f=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".csv");
                Recording.Csv(f,Recording.Load(inputPath,model));notice=Path.GetFileName(f);}catch(Exception e){notice=e.Message;}
            if(Btn(771,640,143,"记录目录"))Application.OpenURL(new Uri(Folder).AbsoluteUri);
            T(335,677,notice==""?"右键旋转视角，滚轮缩放    /    提示数值均来自离线仿真":notice,13,muted,578);
            if(live&&palm&&Btn(963,76,287,jointInput?"切回指腹 IK":"切换逐关节输入",jointInput))jointInput=!jointInput;
            if(live&&palm&&jointInput)
            {
                for(int i=0;i<13;i++)
                {
                    T(962,117+41*i,labels[i],13);
                    knobs[i]=Slider(1055,117+41*i,126,knobs[i],model.lo[i],model.hi[i]);
                    T(1189,117+41*i,(knobs[i]*Rad2Deg).ToString("F1")+"°",13,teal);
                }
                T(962,663,"逐关节输入中，指腹目标暂不生效",13,amber);return;
            }
            if(Btn(1149,119,101,"读数归零")){datum=body.item;sweep=travel=0;seen=wallHits=peerHits=0;}
            T(962,120,"刚体反馈  /  URDF",16,teal);
            T(962,157,$"位置 mm     {body.item.p.x*1000:F1}   {body.item.p.y*1000:F1}   {body.item.p.z*1000:F1}");
            T(962,192,$"线速度       {body.v.magnitude*1000:F1} mm/s");
            T(962,226,$"角速度       {body.omega.magnitude:F2} rad/s");
            T(962,260,$"碰撞压入峰值     {body.pen*1000:F3} mm");
            T(962,296,$"触壁   {wallHits} 次     球间碰撞   {peerHits} 次",14,muted);
            if(palm)
            {
                T(962,350,"模拟指端载荷   /   帧均值",15,teal);
                for(int j=0;j<5;j++)
                {
                    float load=body.loads[j]/.025f;float y=390+j*34;
                    T(962,y,digits[j],14);
                    Box(1016,y+8,152,9,new Color(.16f,.23f,.3f));
                    Box(1016,y+8,152*Clamp01(load/2),9,amber);
                    T(1180,y,load.ToString("F2")+" N",14);
                }
                T(962,570,$"手腕位移   {body.wrist.magnitude*1000:F3} mm");
                T(962,606,$"手腕转角   {Quaternion.Angle(Quaternion.identity,body.wristQ):F3}°");
                if(live&&!jointInput)T(962,646,$"指腹 IK 最大残差   {padIK.Residual*1000:F3} mm",14,padIK.Residual>.00025f?amber:teal);
            }
            else
            {
                T(962,350,"运动状态",15,teal);
                T(962,392,body.ground?"主物体与台面接触":"主物体已离开台面");
                if(mode!=Arena.Box)
                {
                    float slip=(body.v+Vector3.Cross(body.omega,Vector3.back*body.item.half.x)).magnitude;
                    T(962,430,$"底面速差    {slip*1000:F2} mm/s",14,teal);
                }
                if(mode==Arena.Impact)T(962,468,$"第二球速度    {body.otherV.magnitude*1000:F1} mm/s");
                T(962,550,$"初始速度    {cfg.launch:F2} m/s");
                T(962,586,$"初始自旋    {cfg.spin:F2} rad/s");
                T(962,645,"标记线随物体的实际四元数旋转",13,muted);
            }
        }
    }
}
