using System;
using System.Linq;
using System.IO;
using UnityEngine;
namespace Neuralife.G2
{
    public sealed partial class EEGStudio
    {
        const string Mint="50e2c2",White="edf5fc",Dim="9face0",Panel="152437",Dark="0c1726",Blue="64b9ff",Gold="ffbb67";
        static Color C(string hex){ColorUtility.TryParseHtmlString("#"+hex,out var c);return c;}
        static void Fill(float x,float y,float w,float h,string color)
        {
            GUI.color=C(color);GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);GUI.color=Color.white;
        }
        GUIStyle Style(int size,string color,bool center=false,bool bold=false)
        {
            var s=new GUIStyle(GUI.skin.label){font=font,fontSize=size,alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft,fontStyle=bold?FontStyle.Bold:FontStyle.Normal,clipping=TextClipping.Clip,wordWrap=false};
            s.normal.textColor=C(color);return s;
        }
        void Text(float x,float y,float w,string text,int size=16,string color=White,bool bold=false)=>GUI.Label(new Rect(x,y,w,32),text,Style(size,color,false,bold));
        bool Button(float x,float y,float w,string title,bool chosen=false,int h=36)
        {
            var rect=new Rect(x,y,w,h);var over=rect.Contains(Event.current.mousePosition);
            Fill(x,y,w,h,chosen?Mint:over?"324863":"21354b");
            GUI.Label(rect,title,Style(16,chosen?Dark:White,true,chosen));
            return GUI.Button(rect,GUIContent.none,GUIStyle.none);
        }
        void Slider(int y,string title,ref float value,float max,float min=0)
        {
            Text(921,y,120,title,15);Text(1354,y,57,value.ToString("0.0"),17,Mint,true);
            Rect rect=new Rect(1048,y,282,32);var e=Event.current;
            if(rect.Contains(e.mousePosition)&&(e.type==EventType.MouseDown||e.type==EventType.MouseDrag)){
                value=Mathf.Round(Mathf.Lerp(min,max,(e.mousePosition.x-rect.x)/rect.width)*10)*.1f;e.Use();}
            float dx=Mathf.InverseLerp(min,max,value)*282;
            Fill(1048,y+14,282,4,"34536c");Fill(1048,y+14,dx,4,Mint);Fill(1043+dx,y+7,10,18,Mint);
        }
        void Plot(float y,float h,float[] values,bool spectrum)
        {
            if(Event.current.type!=EventType.Repaint)return;
            Fill(920,y,475,h,Dark);
            if(spectrum)Fill(920+475*8/60,y,475*5/60,h,"174343");
            for(int j=1;j<10;j++)Fill(920+47.5f*j,y,1,h,"20354c");
            for(int j=1;j<4;j++)Fill(920,y+j*h/4,475,1,"20354c");
            if(values==null||values.Length<2){Text(935,y+h/2-16,420,"等待新样本",15,"879cb3");return;}
            float mid=spectrum?0:values.Average(),peak=Mathf.Max(.000001f,values.Max(v=>Mathf.Abs(v-mid)));
            float prev=0;
            for(int i=0;i<475;i++){
                var a=(values[(values.Length-1)*i/474]-mid)/peak;
                var z=y+h*(spectrum?1-.9f*a:.5f-.44f*a);
                if(i>0)Fill(920+i,Mathf.Min(prev,z),1.55f,Mathf.Abs(prev-z)+1.6f,spectrum?Blue:Mint);prev=z;
            }
        }
        static string Numbers(float[] v)=>v==null?"—":string.Join("   ",v.Select(x=>x.ToString("0.00")));
        string Advice()
        {
            if(proc==null)return state=="未开始"?(history?"粘贴本机 S02 MI 文件路径，点击开始。":"点击开始，依次选 9、5、2.7、5 μV，各保持 2 秒。"):state;
            if(row==null)return state;
            if(result!="Received")return "SDK 未通过 · "+result;
            if(row.command=="REJECT")return row.reason switch {"WAIT"=>"正在积累完整新窗，保持不动", "BAND"=>"主峰不在适用频带，尝试 10 Hz", "LOW"=>"未校准得分低于 0.60，保持不动", "FLAT"=>"平线 · 已撤销运动", _=>"质量拒绝 · "+row.reason};
            if(!string.IsNullOrEmpty(motion.limit))return "保持 · "+motion.limit;
            return row.command=="REST"?"REST  保持当前位置":row.command=="CLOSE"?"CLOSE  沿所选轴增加 / 握合":"OPEN  沿所选轴减少 / 张开";
        }
        void OnGUI()
        {
            GUI.matrix=Matrix4x4.Scale(new Vector3(Screen.width/1440f,Screen.height/900f,1));
            Fill(0,0,1440,171,Dark);Fill(0,171,26,491,Dark);Fill(869,171,571,491,Dark);Fill(0,662,1440,238,Dark);
            Text(28,16,440,"NEURALIFE   /   EEG Studio",25,White,true);
            Text(470,17,398,view!=null&&route!=0&&!view.detailed?"RH5 网格未加载   ·   仅软件仿真":
                view!=null&&route==2&&!view.meshes?"七轴臂网格未加载   ·   仅软件仿真":"软件仿真   ·   实体输出关闭",17,Mint,true);
            Text(912,17,492,error!=""?error:state,17,Gold,true);Fill(28,62,1384,1,"263a50");
            if(error!=""||motion==null||feedback==null)return;
            string[] tabs={"人体双臂","RH5   DG2","七轴臂 + RH5"};
            for(int i=0;i<3;i++)if(Button(27+i*178,78,170,tabs[i],route==i)&&route!=i)Select(i,i==2?2:0,1);
            if(Button(747,78,120,"视角复位"))ResetView();
            if(route==0){
                for(int i=0;i<3;i++)if(Button(28+143*i,124,135,new[]{"左臂","右臂","同意图镜像"}[i],side==i)&&side!=i)Select(0,axis,i);
                for(int i=0;i<2;i++)if(Button(560+155*i,124,149,i==0?"肘屈伸":"手指开合",axis==i)&&axis!=i)Select(0,i,side);
            }else if(route==2){
                for(int i=0;i<4;i++)if(Button(28+93*i,124,86,new[]{"X","Y","Z","夹手"}[i],axis==i)&&axis!=i)Select(2,i,1);
                for(int i=0;i<7;i++)if(Button(413+45*i,124,40,"J"+(i+1),(locks&(1<<i))!=0)){locks^=1<<i;motion.setup.armLocks=locks;motion.Halt("切换轴锁");}
                if(Button(738,124,130,locks==127?"全部解锁":"锁定七轴",locks==127)){locks=locks==127?0:127;motion.setup.armLocks=locks;motion.Halt("切换轴锁");}
            }else Text(28,124,795,"右手    /    13 个主动关节    +    5 个估算联动关节                                    拖动旋转   ·   滚轮缩放",16,"9eb6cc");
            var e=Event.current;
            if(new Rect(26,171,842,491).Contains(e.mousePosition)){
                if(e.type==EventType.MouseDrag){yaw+=e.delta.x*.4f;pitch=Mathf.Clamp(pitch-e.delta.y*.35f,-85,85);e.Use();}
                if(e.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom*Mathf.Exp(.05f*e.delta.y),.045f,2);e.Use();}
            }
            var f=feedback;Fill(26,662,842,118,Panel);
            string info=route==1?$"指尖间距    {f.gap*1000:F1} mm     /     联动估算 rad    {Numbers(f.followers)}":route==2?$"末端 m   {f.tcp:F3}    目标   {f.goal:F3}   误差 {Vector3.Distance(f.goal,f.tcp)*1000:F1} mm":"左 / 右    ·    "+motion.Axis+"    "+f.units;
            Text(40,670,818,info,17,Mint,true);Text(40,707,810,"当前    "+Numbers(f.actual),15);Text(40,739,810,"目标    "+Numbers(f.target),15,"a5bed6");
            Fill(894,76,523,704,Panel);
            for(int i=0;i<2;i++)if(Button(920+241*i,91,234,i==0?"合成信号":"历史原始 GDF",history==(i==1))&&history!=(i==1)){Stop("未开始");history=i==1;names=null;}
            Text(920,136,370,(row?.channel??"C3")+"   /   "+(history?"512 Hz    2 s    原单位未指定":"250 Hz    1 s    μV    C3 判别 · C4 质检"),15);
            if(Button(1303,136,42,"<",false,29)&&names!=null)knobs.ch=(knobs.ch+names.Length-1)%names.Length;
            if(Button(1352,136,42,">",false,29)&&names!=null)knobs.ch=(knobs.ch+1)%names.Length;
            Plot(174,96,row?.wave,false);Text(920,271,450,"单边幅值谱   ·   0 — 60 Hz      /      绿色 8 至 <13 Hz",14,"9fb8d1");Plot(304,70,row?.spectrum,true);
            var value=history?row?.score:row?.mu;string feature=value>=0?value.Value.ToString("0.000"):"—";
            Text(920,385,480,(history?"模型得分   ":"C3 μ RMS    ")+feature+(history?"    未校准   /   门限 0.60":" μV     /     2.3  ·  4.3"),19,Gold,true);
            if(!history){
                Fill(922,425,470,5,"35516b");Fill(922,425,Mathf.Clamp01((row?.mu??0)/8)*470,5,Mint);
                foreach(float v in new[]{2.3f,4.3f})Fill(922+470*v/8,419,2,18,Gold);
                for(int i=0;i<3;i++){float v=new[]{9f,5f,2.7f}[i];if(Button(920+i*103,448,97,v+" μV",Mathf.Abs(knobs.amp-v)<.01f)){knobs.amp=v;knobs.hz=10;knobs.noise=.35f;knobs.flat=false;knobs.line=0;}}
                if(Button(1230,448,165,knobs.flat?"恢复波形":"平线注入",knobs.flat)){knobs.flat=!knobs.flat;if(knobs.flat)motion.Halt("平线");}
                Slider(493,"μ 峰值 μV",ref knobs.amp,14);Slider(528,"频率 Hz",ref knobs.hz,18,4);Slider(563,"噪声 μV",ref knobs.noise,12);Slider(598,"50 Hz 干扰",ref knobs.line,160);
            }else{
                Text(920,431,470,"Ofner S02   ·   运动想象   ·   R07 至 R10",18,Mint,true);
                Text(920,473,475,"复制获授权的本地 GDF 文件路径，点击粘贴。",16);
                if(Button(920,521,144,"粘贴路径")){Stop("未开始");file=GUIUtility.systemCopyBuffer.Trim().Trim('"');}
                Text(1072,525,322,file.Substring(file.LastIndexOf((char)92)+1),14);Text(920,572,475,"原始通道 → 8–30 Hz → 2 s 滑窗，每 128 样本更新",15);
                Text(920,605,475,"本地计算   /   自由滑窗得分不能表示控制准确率",15,Gold);
            }
            Text(920,641,477,Advice(),16,Mint,true);
            if(Button(920,684,110,proc==null?"开始":"重新开始",true))Begin();
            if(Button(1040,684,110,"暂停"))Stop("已暂停 · 重新开始将积新窗");
            if(Button(1160,684,110,"停止"))Stop("已停止");
            if(Button(1280,684,115,"断流"))Stop("断流 · 已撤销运动");
            if(Button(920,732,152,record?"录制已开启":"录制关闭",record,34)){record=!record;Stop(record?"点击开始录制新会话":"录制关闭");}
            if(Button(1080,732,150,"重算最近录制",false,34))Begin(true);
            if(Button(1238,732,157,"打开记录目录",false,34)){Directory.CreateDirectory(recordings);System.Diagnostics.Process.Start("explorer.exe","\""+recordings+"\"");}
            string span=row==null?"—":$"[{row.first}, {row.end})";
            string[] items={span,feature,row?.command??"—",result,route==1?$"{f.gap*1000:F1} mm":route==2?f.tcp.ToString("F3"):Numbers(f.actual)};
            for(int i=0;i<5;i++){
                int x=26+280*i;Fill(x,796,271,86,Panel);Text(x+14,801,247,(i+1).ToString("00")+"    "+new[]{"样本区间","特征 / 得分","解码类别","SDK 接收","模型回读"}[i]+(i==4?"":"   →"),15,"a6bed4");
                Text(x+14,836,249,items[i],18,i==2?Mint:White,true);if(GUI.Button(new Rect(x,796,271,86),GUIContent.none,GUIStyle.none))detail=detail==i?-1:i;
            }
            if(detail>=0){Fill(45,516,804,119,"22374f");Text(61,531,770,"会话 "+session+"    /    epoch "+epoch+"    /    seq "+row?.seq,16,Mint);
                Text(61,568,754,new[]{span+"  ·  fs "+row?.fs,"实算 "+feature+"    解码 ms "+row?.ms,Advice(),"SDK "+motion.current?.sdk+"   "+result,info}[detail],16);
                Text(61,599,750,"再次点击底栏收起",14,"a4b9d0");}
        }
    }
}
