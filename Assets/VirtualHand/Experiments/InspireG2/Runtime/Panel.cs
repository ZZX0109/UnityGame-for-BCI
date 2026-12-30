using System;
using System.IO;
using UnityEngine;
using static UnityEngine.Mathf;
namespace Neuralife.G2
{
    public partial class InspireLab
    {
        readonly Color teal=new Color(.28f,.92f,.86f),amber=new Color(1,.69f,.36f),ink=new Color(.065f,.102f,.16f),muted=new Color(.65f,.74f,.83f);
        GUIStyle text,button;
        Font font;
        bool calib;
        int probe;
        string[] labels={"小指 MCP","无名 MCP","中指 MCP","中指侧摆","食指 MCP","食指侧摆","小指 PIP","无名 PIP","中指 PIP","食指 PIP","拇指侧摆","拇指 MCP","拇指 DIP"};
        void Box(float x,float y,float w,float h,Color c){GUI.color=c;GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);GUI.color=Color.white;}
        void T(float x,float y,string s,int size=14,Color? col=null,float w=300)
        {text.fontSize=size;text.normal.textColor=col??Color.white;GUI.Label(new Rect(x,y,w,26),s,text);}
        bool Btn(float x,float y,float w,string s,bool on=false)
        {
            GUI.backgroundColor=on?new Color(.06f,.76f,.71f):new Color(.31f,.43f,.59f);
            bool hit=GUI.Button(new Rect(x,y,w,26),s,button);GUI.backgroundColor=Color.white;return hit;
        }
        float Slider(float x,float y,float w,float v,float a,float b)=>GUI.HorizontalSlider(new Rect(x,y+6,w,19),v,a,b);
        void Line(Vector2 a,Vector2 b,Color c,float width=2)
        {
            var matrix=GUI.matrix;
            GUI.matrix=matrix*Matrix4x4.TRS(a,Quaternion.Euler(0,0,Atan2(b.y-a.y,b.x-a.x)*Rad2Deg),Vector3.one);
            Box(0,-width*.5f,Vector2.Distance(a,b),width,c);GUI.matrix=matrix;
        }
        void Trace(float[] values,float y,float scale,Color col)
        {
            int len=Min(history,160);
            for(int i=1;i<len;i++)
            {
                float a=values[(history-len+i-1)%160],b=values[(history-len+i)%160];
                if(a<=-99||b<=-99)continue;
                Line(new Vector2(962+(i-1)*1.84f,y-Clamp01(a/scale)*62),new Vector2(962+i*1.84f,y-Clamp01(b/scale)*62),col);
            }
        }
        void Skeleton()
        {
            var s=shown?.input;bool raw=s?.points?.Length==26;
            var p=raw?s.points:Inputs.Human(0,0,0).points;
            if(!raw)
            {
                var q=shown?.target.valid==true?shown.target.q:knobs;
                for(int i=0;i<4;i++)
                {
                    int j=7+5*i;
                    float a=q[new[]{4,2,1,0}[i]];
                    for(int k=1;k<4;k++)
                    {
                        float v=a+q[9-i]*(k-1);
                        p[j+k]=p[j+k-1]+new Vector3(i<2?-q[5-2*i]*.028f:0,.027f*Cos(v),-.027f*Sin(v));
                    }
                }
                for(int k=2;k<=5;k++)p[k]=Vector3.Lerp(new Vector3((k-1)*.024f,.015f*k,0),p[k],Clamp01(q[10]));
                p[5]+=Vector3.up*q[11]*.12f;
            }
            T(24,70,raw?"人手  /  XR 26 关键点":"人手示意  /  非测量",15,teal);
            if(shown?.target.valid!=true){T(40,140,"暂无有效输入",16,amber);return;}
            var right=(p[7]-p[22]).normalized;var up=Vector3.ProjectOnPlane(p[12]-p[0],right).normalized;
            Vector2 Pos(int k){var a=p[k]-p[0];return new Vector2(133+Vector3.Dot(right,a)*885,242-Vector3.Dot(up,a)*840);}
            for(int i=2;i<26;i++)
            {
                int parent=i==2||i==6||i==11||i==16||i==21?0:i-1;
                var a=Pos(i);Line(Pos(parent),a,muted,2.4f);Box(a.x-3,a.y-3,7,7,i==5||i==10?amber:teal);
            }
        }
        void OnGUI()
        {
            if(headset||view==null)return;
            if(text==null)
            {
                font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Arial"},16);
                text=new GUIStyle(GUI.skin.label){font=font,alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip,wordWrap=false};
                button=new GUIStyle(GUI.skin.button){font=font,fontSize=13};
            }
            float sc=Min(Screen.width/1280f,Screen.height/720f);
            GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1280*sc)*.5f,(Screen.height-720*sc)*.5f,0),Quaternion.identity,new Vector3(sc,sc,1));
            Box(0,0,1280,57,ink);Box(10,66,303,646,ink);Box(946,66,324,646,ink);
            T(18,15,"NEURALIFE  /  RH5DG2",17,teal);
            string[] modes={"手动","关键点","DB8 左→右","PICO","原样回放","重新计算","旧录制"};
            for(int i=0;i<7;i++)if(Btn(322+80*i,15,77,modes[i],i==(int)source))
            {if(i==2)LoadDB(db,true);else if(i==0&&DexterityWorld.Transfer(setup.arena)){setup=new Setup();ResetView(24,false);Switch(Feed.Manual);}else Switch((Feed)i);}

            T(245,15,view.detailed?"原始网格":"网格未加载",13,amber,79);
            bool arm=setup.arm||shown?.version==7;
            if(!view.detailed||arm&&!view.meshes){
                string missing=arm&&!view.meshes?(view.detailed?"ArmGeometry.bytes":"ArmGeometry.bytes 和 G2Geometry.bytes"):"G2Geometry.bytes";
                Box(340,112,580,66,ink);
                T(355,116,missing+" 缺失或版本不符",15,amber,550);
                T(355,142,@"请检查本机 %LOCALAPPDATA%\Neuralife\Models，仿真计算仍在运行。",14,Color.white,550);
            }
            bool five=setup.arena==Arena.Adaptive&&!arm||shown?.version==6;
            bool handling=FingerWalk.Active(setup.arena)||shown?.version==5;
            if(Btn(882,15,85,"掌内碰撞",!arm&&!five&&!handling&&setup.arena!=Arena.None)){StartArena(Arena.Palm);return;}
            if(Btn(970,15,85,"自由操作",handling)){StartHandling(false,Vector3.zero);return;}
            if(Btn(1058,15,88,"五指抓取",five)){StartAdaptive(0,.044f,0,false);return;}
            if(Btn(1150,15,117,"机械臂联动",arm)){StartAdaptive(0,.044f,0,false,true);return;}
            if(arm){ArmPanel();return;}
            if(five){AdaptivePanel();return;}
            if(handling){SequencePanel();return;}
            if(setup.arena!=Arena.None||shown?.version==4){DynamicsPanel();return;}
#if UNITY_EDITOR
            if(!DrawReference())
#endif
                Skeleton();
            if(Btn(21,250,66,"关节",!carryPanel&&!calib&&!debug))carryPanel=calib=debug=false;
            if(Btn(91,250,66,"标定",calib)){calib=true;carryPanel=debug=false;}
            if(Btn(161,250,66,"几何",debug)){debug=true;calib=carryPanel=false;}
            if(Btn(231,250,69,"搬运",carryPanel))
            {
                if(!setup.movable)StartCarry();else {carryPanel=true;calib=debug=false;}
            }
            if(carryPanel)TransportPanel();
            else if(debug)GeometryPanel(sc);
            else if(calib)
            {
                T(24,284,"每姿势需连续 8 帧稳定右手关键点",14,muted);
                string[] names={"自然张手","半握","舒适屈曲","侧摆","拇食对指"};
                GUI.enabled=source==Feed.Points||source==Feed.OpenXR||source==Feed.Contact;
                for(int i=0;i<5;i++)if(Btn(24,322+i*38,264,"采集 "+(i+1)+"   "+names[i]))
                    engine.map.TryCapture(i,out notice);
                if(Btn(24,522,264,"恢复默认标定"))engine.map.ResetCalibration(source.ToString());
                var path=Path.Combine(Folder,"profile.json");
                if(Btn(24,558,264,"保存生效标定至本机"))
                    try{File.WriteAllText(path,JsonUtility.ToJson(engine.map.cal,true));notice="已保存 profile.json";}catch(Exception e){notice=e.Message;}
                if(Btn(24,594,264,"读取标定"))
                    try{engine.map.TryLoad(JsonUtility.FromJson<Calibration>(File.ReadAllText(path)),source.ToString(),out notice);}catch(Exception e){notice=e.Message;}
                GUI.enabled=true;
                T(24,634,"本帧版本   "+(shown?.calibration?.version??"—"),14,teal);
            }
            else for(int i=0;i<13;i++)
            {
                float y=286+31*i;
                if(Btn(21,y,96,(i+1)+" "+labels[i],i==selected))selected=i;
                float v=shown?.target.valid==true?shown.target.q[i]:0;
                GUI.enabled=source==Feed.Manual && shown?.input.intentSource==null;
                float q=Slider(121,y,117,GUI.enabled?knobs[i]:v,model.lo[i],model.hi[i]);
                if(GUI.enabled&&q!=knobs[i]){knobs[i]=q;selected=i;setup.request="";}
                GUI.enabled=true;T(246,y,(v*Rad2Deg).ToString("F1")+"°",13,teal);
            }
            if(!debug&&!carryPanel && shown?.glove!=null)
            {
                var y=shown.glove.simulatedBend;
                T(22,680,y?.Length==5?
                    $"手套仿真 %   {y[0]*100:F0}   {y[1]*100:F0}   {y[2]*100:F0}   {y[3]*100:F0}   {y[4]*100:F0}":
                    "手套仿真已停 "+shown.glove.fault,13,teal);
            }
            else if(!debug&&!carryPanel)T(22,680,source==Feed.Manual?"拖动滑块调节，点击编号查看反馈":"当前由输入驱动，可点击编号",13,muted);
            var x=shown?.target;var fdb=shown?.feedback;
            Box(322,64,610,debug?53:27,ink);
            if(debug)GeometryHeader();
            T(330,65,(paused?"Ⅱ  ":"")+(shown?.input.intentSource!=null?"仿真 "+shown.input.intentSource+" "+shown.input.intentCommand:shown?.input.source??source.ToString())+"   /   "+(x?.valid==true?x.algorithm:"失效 "+x?.reason),14,x?.valid==true?teal:amber,400);
            T(733,65,"帧 "+cursor+"   "+(shown?.input.time??0).ToString("F2")+" s",13,muted);
            Box(324,532,608,33,ink);
            if(Btn(328,535,72,"掌面"))ResetView(0,false);
            if(Btn(404,535,72,"侧面"))ResetView(86,false);
            if(Btn(480,535,82,"指尖近景"))ResetView(60,true);
            if(Btn(566,535,70,"复位"))ResetView(24,false);
            if(Btn(640,535,99,"目标叠加",ghost))ghost=!ghost;
            GUI.enabled=source==Feed.Points||source==Feed.OpenXR||source==Feed.Contact||source==Feed.Recompute;
            if(shown?.setup.movable==true)
            {
                GUI.enabled=true;
                if(Btn(743,535,179,"滑移慢放   0.05×",speed==.05f))speed=speed==.05f?1:.05f;
            }
            else if(Btn(743,535,179,optimize?"B  指腹约束修正":"A  连续关节角",optimize))optimize=!optimize;
            GUI.enabled=true;
            Box(324,570,608,142,ink);
            if(shown?.setup.movable==true)CarryReadout(shown.motion);
            else if(source==Feed.Manual)
            {
                bool custom=shown?.setup.request=="Wrap"||shown?.setup.request=="Tripod"||shown?.setup.request=="PinchIK";
                T(337,577,"连续捏合",15,teal);
                float v=Slider(423,578,411,pinch,0,1);
                if(v!=pinch){SetPinch(v);setup.request="";}
                T(847,577,custom?"几何 IK":(pinch*100).ToString("F0")+" %");
                if(Btn(336,607,80,"张手")){knobs=new float[13];pinch=0;setup.request="";}
                if(Btn(420,607,80,"半握")){Grip(.5f);setup.request="";}
                if(Btn(504,607,80,"两指捏")){SetPinch(1);setup.request="Pinch";}
                if(Btn(588,607,80,"三指捏"))Trial("Tripod");
                if(Btn(672,607,96,"圆柱包握"))Trial("Wrap");
                if(Btn(782,607,133,"进入搬运实验",true))StartCarry();
            }
            else
            {
                if(source==Feed.DB8){for(int i=0;i<6;i++)if(Btn(335+98*i,578,95,new[]{"静息","拇指","食指","圆柱","侧握","三指"}[i],i==db))LoadDB(i,true);}
                else T(334,576,"文件路径 · 先粘贴完整路径，再点击顶部回放或旧录制",13,muted,560);
                inputPath=GUI.TextField(new Rect(335,607,580,24),inputPath);
            }
            if(Btn(336,641,75,paused?"继续":"暂停"))TogglePause();
            if(Btn(415,641,57,"单帧")&&source!=Feed.OpenXR)Step();
            if(Btn(476,641,65,"回开头"))Switch(source);
            if(Btn(545,641,60,speed+"×"))speed=speed>=2?.5f:speed<.5f?1:speed*2;
            if(Btn(609,641,91,log==null?"录制新段":"结束保存",log!=null)){if(log==null)BeginLog();else StopLog();}
            if(Btn(704,641,89,"导出 CSV"))try{var file=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".csv");Recording.Csv(file,Recording.Load(inputPath,model));notice=Path.GetFileName(file);}catch(Exception e){notice=e.Message;}
            if(Btn(797,641,118,"记录目录"))Application.OpenURL(new Uri(Folder).AbsoluteUri);
            T(335,678,paused&&source!=Feed.Original&&source!=Feed.Recompute&&notice==""?"已暂停，参数更改下一帧生效":notice==""&&shown?.setup.movable==true?"离线模拟  /  平移载荷 · 重力 · 有限摩擦":notice==""?"青色目标  /  橙色接触  /  灰色缺测     ·     固定夹具，不判定抓起":notice,13,muted,580);
            RightPanel(x,fdb);
        }
        void ResetView(float angle,bool close){view.yaw=angle;view.pitch=0;view.distance=close?.089f:.228f;view.close=close;}
        void Grip(float t){for(int i=0;i<13;i++)knobs[i]=i==3||i==5?0:model.hi[i]*t;}
        void RightPanel(Target x,Feedback y)
        {
            bool ok=y?.valid==true;
            T(959,73,(source==Feed.Original?"历史 / ":"")+(y?.source??"SIM")+"   "+(ok?"有效":y?.reason??"等待")+"    "+(y?.stamp>=0?Max(0,(float)(shown.input.time-y.stamp)*1000).ToString("F0")+" ms":"—"),15,ok?teal:amber);
            T(959,100,labels[selected]+"   目标 / 反馈 / 差值",14,muted);
            string D(float v)=>(v*Rad2Deg).ToString("F1")+"°";
            T(959,128,(x?.valid==true?D(x.q[selected]):"—")+"   /   "+(ok?D(y.q[selected]):"—")+"   /   "+(ok&&x.valid?D(x.q[selected]-y.q[selected]):"—"),19);
            T(959,162,"指腹间距 mm     "+(x?.valid==true?(aim.Gap*1000).ToString("F1"):"—")+"   /   "+(ok?(fk.Gap*1000).ToString("F1"):"—"),14);
            Box(960,191,295,68,new Color(.04f,.07f,.11f));Trace(lineA,256,100,teal);Trace(lineB,256,100,amber);
            T(959,263,(shown?.setup.movable==true?"触觉 · 点选查看   ":"触觉 · 点选探头   ")+(ok&&y.zones[probe].valid?y.zones[probe].seconds.ToString("F2")+" s":"—"),14);
            Trace(touch,349,1,amber);
            for(int j=0;j<8;j++)
            {
                var z=y?.zones[j];float p=959+37*j;
                Box(p,354,34,27,!ok||z==null||!z.valid?Color.gray:z.level>0?amber:new Color(.09f,.29f,.35f));
                T(p+2,354,new[]{"拇","食","中","环","小","掌1","掌2","掌3"}[j],13);
                if(GUI.Button(new Rect(p,354,34,46),"",GUIStyle.none))
                {
                    probe=j;Array.Clear(touch,0,touch.Length);
                    if(source==Feed.Manual&&!setup.movable){setup.probe=j;setup.fixture=Fixture.Probe;setup.request=setup.selfTest?"Self test":"Probe";setup.wrap=false;notice="接触几何页可切换单区自检与几何探头";}
                }
                T(p,382,ok&&z!=null&&z.valid?z.level.ToString("F1"):"—",12);
            }
            var config=shown?.setup??setup;
            string status=!ok?"反馈失效":config.fixture==Fixture.Probe?(config.selfTest?"单区自检":"几何探头")+" / "+(probe+1)+"  "+y.zones[probe].state:
                y.wrapContact?"包覆接触":y.tripod?"三指接触":y.bilateral?"两指对夹":y.arrived?"已到目标":"运动中 / 单侧受阻";
            T(959,410,status+(ok&&y.supported?(config.movable?"  ·  台面":"  ·  夹具支撑"):"")+(paused?"  Ⅱ":""),15,amber);
            GUI.enabled=source!=Feed.Original && source!=Feed.Recompute;
            var edit=GUI.enabled?setup:config.Copy();
            var controlsEnabled=GUI.enabled;
            GUI.enabled=controlsEnabled&&!config.movable;
            string[] objects={"空载","泡棉","单侧","缺测","圆柱"};
            for(int i=0;i<5;i++)if(Btn(958+60*i,444,57,objects[i],(int)config.fixture==i))
            {
                if(edit.wrap)edit.thickness=.026f;
                edit.fixture=(Fixture)i;edit.wrap=edit.selfTest=false;edit.eccentricity=0;edit.diameter=.038f;
                edit.request="";probe=0;notice=paused?"已排队，单帧或继续后生效":i==0?"":"先将捏合调至 0%，再慢慢合拢";
            }
            GUI.enabled=controlsEnabled;
            float Adjust(int yPos,string s,float v,float a,float b,string fmt)
            {T(960,yPos,s+" "+v.ToString(fmt),13);return Slider(1090,yPos,160,v,a,b);}
            if(config.movable)T(960,478,config.wrap?"移动圆柱   /   直径 38 mm":"移动泡棉   /   厚度 26 mm",14,teal);
            else if(edit.wrap)T(960,478,"圆柱长 100 mm   /   直径 "+(edit.diameter*1000).ToString("F0")+" mm",14,teal);
            else edit.thickness=.001f*Adjust(478,"厚度 mm",edit.thickness*1000,12,42,"F1");
            edit.delay=.001f*Adjust(510,"延迟 ms",edit.delay*1000,0,450,"F0");
            edit.rate=Adjust(542,"速度 rad/s",edit.rate,.3f,10,"F1");
            edit.baseline=Adjust(574,"触觉基线",edit.baseline,0,.4f,"F2");
            if(Btn(959,609,94,"半程卡住",edit.stall))edit.stall=!edit.stall;
            if(Btn(1058,609,94,"每三帧丢一",edit.dropEvery>0))edit.dropEvery=edit.dropEvery==0?3:0;
            if(Btn(1157,609,94,"断联",edit.offline))edit.offline=!edit.offline;
            GUI.enabled=true;
            string Avg(float sum,int n)=>n>0?(sum/n).ToString("F2"):"—";
            T(959,643,"平均差 mm   空载 "+Avg(freeSum,freeN)+"  受阻 "+Avg(stopSum,stopN),13,muted);
            T(959,674,"软件 "+ms.ToString("F3")+" ms   /   失效 "+losses+" 次",13,muted);
        }
    }
}
