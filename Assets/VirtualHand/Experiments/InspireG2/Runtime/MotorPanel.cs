using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Neuralife.G2
{
    public partial class HandSyncLab
    {
        static readonly string[] MotorSources={"preset","synthetic","recorded","history","history","external","live"};
        static readonly string[] SourceLabels={"预设指令","合成 EEG","历史原始 EEG","历史预测 R09","历史预测 R10","外部意图","实时只读"};
        static readonly string[] TaskLabels={"意图控制","三手同步","圆柱抓放","错判与断流","辅助对照","眼动融合预览"};
        static readonly string[] LaneLabels={"Elena","ZRH300","RH5DG2"};
        static readonly string[] LaneDetails={"虚拟手   /   20 路","气动手套   /   5 路","灵巧手   /   13 路"};
        static readonly Color panel=new Color(.061f,.123f,.177f),grid=new Color(.11f,.205f,.27f);
        bool motorPanel, motorReady, assistEnabled;
        int sourceIndex;
        MotorTask task=MotorTask.Sync;
        string motorStatus="", inputPath="";
        string Chosen => MotorSources[sourceIndex];
        bool FileInput => Chosen is "synthetic" or "recorded" or "external";
        bool HasLoad => task is MotorTask.Cylinder or MotorTask.Assistance or MotorTask.Gaze;

        void InvalidateMotor()
        {
            StopMotor("configuration_changed");
            Playing=false;
            motorReady=false;
            motorStatus="配置已更新   ·   请加载或开始新的试次";
        }

        void PrepareMotor(bool start)
        {
            StopMotor("restart");
            Playing=false;
            motorReady=false;
            MotorSession session=null;
            try
            {
                motorFile=FileInput?Path.GetFullPath(inputPath.Trim().Trim('"')):null;
                string run=sourceIndex==3?"R09":"R10";
                var history=Chosen=="history"?SdkHistory.Read(SourcePath(run),run):null;
                session=new MotorSession(task,assistEnabled,Chosen,motorFile,history);
                Restart(SyncClip.Motor,motor:session);
                motorReady=true;
                Playing=(start || session.Live) && !Trial.Stopped;
                motorStatus=session.Live?"本机 UDP 17540   ·   复制会话号至只读适配器":"已加载   ·   "+SourceLabels[sourceIndex];
            }
            catch(Exception ex)
            {
                session?.Dispose();
                if(session!=null && Trial?.Motor==session)StopMotor("invalid_input");
                motorStatus="无法启动   ·   "+ex.Message;
            }
        }

        void DrawMotorPanel()
        {
            var savedMatrix=GUI.matrix;
            float scale=Mathf.Min(Screen.width/1600f,Screen.height/944f);
            GUI.matrix=Matrix4x4.TRS(new Vector2((Screen.width-1600*scale)/2,(Screen.height-944*scale)/2),
                Quaternion.identity,Vector3.one*scale);
            try
            {
                Fill(new Rect(0,0,1600,944),bg);
                Text(24,16,"NEURALIFE    /    BCI 运动控制实验台",25,Color.white,680);
                Text(985,17,"右手    ·    40 Hz  仿真    ·    无硬件输出",17,cyan,370);
                if(Key(1375,14,200,"返回三模型实验台"))
                {
                    StopMotor("leave");motorPanel=false;
                    Restart(SyncClip.Fist);Playing=false;
                    return;
                }
                for(int i=0;i<SourceLabels.Length;i++)
                    if(Key(24+i*148,64,139,SourceLabels[i],i==sourceIndex))
                    {
                        InvalidateMotor();sourceIndex=i;
                        if(task==MotorTask.Fault && i!=0)task=MotorTask.Sync;
                        if(Chosen=="live")MotorSpeed=1;
                    }
                if(Key(1082,64,116,"加载"))
                    PrepareMotor(false);
                if(Key(1208,64,110,"开始",motorReady && Playing))
                {
                    if(motorReady && !Trial.Stopped)Playing=true;else PrepareMotor(true);
                }
                if(Key(1328,64,75,"暂停") && motorReady)
                {
                    if(Trial.Motor.Live)StopMotor("live_paused");else Playing=false;
                }
                if(Key(1413,64,75,"停止"))StopMotor("manual_stop");
                if(Key(1498,64,77,"重播"))
                {
                    if(Chosen!="live")PrepareMotor(true);else motorStatus="实时流不可重播，停止后请重新开始";
                }
                if(FileInput)
                {
                    Text(24,111,"意图文件",16,muted,85);
                    var path=GUI.TextField(new Rect(115,109,794,33),inputPath,
                        new GUIStyle(GUI.skin.textField){font=font,fontSize=16,alignment=TextAnchor.MiddleLeft});
                    if(path!=inputPath){InvalidateMotor();inputPath=path;}
#if UNITY_EDITOR
                    if(Key(919,109,120,"浏览 …"))
                    {
                        InvalidateMotor();
                        var name=UnityEditor.EditorUtility.OpenFilePanel("加载本地意图流",Application.dataPath,"jsonl");
                        if(name.Length>0)inputPath=name;
                    }
#else
                    Text(919,110,"JSONL 路径",15,muted,122);
#endif
                }
                else if(Chosen=="live" && motorReady)
                {
                    Text(24,110,"只读会话    "+Trial.Motor.Id,16,blue,675);
                    if(Key(715,109,150,"复制会话号"))GUIUtility.systemCopyBuffer=Trial.Motor.Id;
                }
                else
                    Text(24,110,Chosen=="preset"?"预设动作   /   不含脑电或分类结果":"信号来源   /   "+SourceLabels[sourceIndex],17,muted,910);
                var p=motorReady?Trial.Motor.Gate.Last:null;
                Text(1082,109,p?.hz!=null?$"{p.hz} Hz    ·    {p.channels} 通道":"采样率   —",17,blue,240);
                if(Key(1328,109,247,$"播放速度    {MotorSpeed:0.0} ×") && Chosen!="live")
                    MotorSpeed=MotorSpeed==1?2:MotorSpeed==2?.5f:1;
                for(int i=0;i<TaskLabels.Length;i++)
                    if(Key(24+i*177,162,168,TaskLabels[i],i==(int)task))
                    {
                        InvalidateMotor();task=(MotorTask)i;
                        if(task==MotorTask.Fault)sourceIndex=0;
                    }
                if(Key(1100,162,235,HasLoad?(assistEnabled?"固定抬腕辅助   开":"固定抬腕辅助   关"):"自主开合   ·   手腕静止",HasLoad && assistEnabled) && HasLoad)
                {InvalidateMotor();assistEnabled=!assistEnabled;}
                if(Key(1345,162,230,"手动接管"))
                {
                    StopMotor("manual_takeover");
                    motorPanel=false;Restart(SyncClip.Free);Playing=true;return;
                }
                DrawScope(p);
                var m=motorReady?Trial.Motor:null;
                bool valid=m!=null && !Trial.Stopped;
                var latest=valid && Results.Ticks.Count>0?Results.Ticks[Results.Ticks.Count-1]:null;
                if(m!=null)m.Looking=false;
                for(int i=0;i<3;i++)MotorView(i,latest?.lanes?[i],m);
                DrawTelemetry(m,p,latest);
                DrawTimeline(m);
            }
            finally { GUI.matrix=savedMatrix;GUI.color=Color.white; }
        }

        void MotorView(int i,MotorLane lane,MotorSession m)
        {
            float x=323+i*312;
            Color tint=i==1?cyan:blue;
            Fill(new Rect(x,220,304,480),panel);
            Fill(new Rect(x,220,304,3),tint);
            Text(x+14,236,LaneLabels[i],23,Color.white,270);
            Text(x+14,269,LaneDetails[i],15,muted,276);
            var viewRect=new Rect(x+5,304,294,294);
            if(lane!=null)
            {
                GUI.DrawTexture(viewRect,targets[i]);
                if(m.Task==MotorTask.Gaze && i==1)
                {
                    var box=new Rect(x+92,391,120,120);
                    m.Looking=box.Contains(Event.current.mousePosition);
                    if(Event.current.type==EventType.Repaint)looking=m.Looking;
                    m.Looking=looking;
                    GUI.Box(box,m.Looking?"驻留":"目标");
                }
                Text(x+14,608,lane.state,18,tint,145);
                Text(x+179,608,$"{lane.closure:P0}  闭合",16,Color.white,118);
                Fill(new Rect(x+14,650,276,7),grid);
                Fill(new Rect(x+14,650,(float)lane.closure*276,7),tint);
                Text(x+14,662,lane.penetrationMm.HasValue?$"代理穿透  {lane.penetrationMm:F3} mm":"独立模拟响应",15,muted,276);
            }
            else Text(x+80,424,m==null?"等待载入":"已停止并清空",20,muted,210);
        }

        bool looking;
        void DrawTelemetry(MotorSession m,MotorPacket p,MotorTick latest)
        {
            Fill(new Rect(1260,220,315,480),panel);
            Text(1278,237,"运动意图",17,muted);
            Text(1278,284,m?.Gate.Command??"—",27,m?.Gate.Stopped==true?gold:cyan,280);
            void Field(int y,string name,string value,Color color)
            {
                Text(1278,y,name,16,muted,94);
                Text(1372,y,value??"—",16,color,195);
            }
            Field(338,"分数",m?.ActiveEstimate?.score?.ToString("F3"),blue);
            Field(373,"模型",p?.model,Color.white);
            Field(408,"目标",latest?.target,Color.white);
            Field(443,"控制",m==null?"就绪":m.Gate.Stopped?"已锁止":m.Waiting?"等待本机信号":Playing?"运行中":"暂停",cyan);
            Field(478,"反馈","独立仿真",Color.white);
            Field(513,"派发延迟",m?.DelayMs is int lag?lag+" ms":null,blue);
            var response=Results?.Events.FindLast(r=>r.lanes?.Any(l=>l?.responseMs!=null)==true);
            Field(548,"最近响应",m!=null && response!=null?
                response.lanes.First(l=>l?.responseMs!=null).responseMs+" ms":null,blue);
            Field(583,"三手偏差",latest?.deviation?.ToString("P1"),Color.white);
            Field(618,"抬腕请求",latest?.wristRequestMm is double wrist?$"{wrist:F0} mm":null,Color.white);
            Text(1278,656,m?.Gate.Termination??p?.reason??"—",16,gold,280);
        }

        void DrawTimeline(MotorSession m)
        {
            Fill(new Rect(24,717,1551,204),panel);
            Text(42,729,"事件时间轴",19,Color.white,176);
            Text(230,729,m==null?"—":$"{Results.ElapsedMs*.001:F3}  /  {m.Duration*.001:F2} s",16,blue,263);
            if(task==MotorTask.Gaze)Text(485,729,"鼠标模拟眼动   ·   中央目标驻留 800 ms + CLOSE，仅预览",16,gold,660);
            else if(m!=null)Text(485,729,$"决策 {Results.Summary.decisions}    拒判 {Results.Summary.rejects}    错误触发 {Results.Summary.falseTriggers?.ToString()??"—"}",16,muted,610);
            if(Key(1220,726,335,m==null && Results!=null?"导出上次试次":"导出   CSV   /   JSON   /   HTML") && Results!=null)
            {
                if(m!=null && !m.Gate.Stopped && m.Live)
                { motorStatus="先停止实时输入再导出本次试次";return; }
                Playing=false;
                try
                {
                    var path=Results.Export(Path.Combine(Application.persistentDataPath,"BCIMotorLab"));
                    motorStatus="已导出并复制路径    "+path;GUIUtility.systemCopyBuffer=path;
                }
                catch(Exception ex){motorStatus="导出失败   "+ex.Message;}
            }
            Fill(new Rect(42,778,1511,4),grid);
            if(m!=null)
            {
                float X(int ms)=>42+1511*Mathf.Clamp01((float)ms/Math.Max(1,m.Duration));
                Fill(new Rect(42,778,X(Results.ElapsedMs)-42,4),cyan);
                var events=Results.Events;
                if(Event.current.type==EventType.Repaint)
                    foreach(var e in events)
                        if(e.decision)Fill(new Rect(X(e.ms),771,2,17),e.command=="REJECT"?gold:blue);
                for(int j=0;j<Math.Min(3,events.Count);j++)
                {
                    var e=events[events.Count-j-1];
                    string note=e.gazeConfirmed==true?"目标匹配":e.reason;
                    Text(42,793+26*j,$"{e.ms,6} ms     {e.command,-9}   {note}    {string.Join("    ",e.lanes?.Select(l=>l?.state??"—")??Array.Empty<string>())}",15,j==0?cyan:muted,1482);
                }
            }
            Text(42,881,motorStatus,15,gold,1495);
        }
    }
}
