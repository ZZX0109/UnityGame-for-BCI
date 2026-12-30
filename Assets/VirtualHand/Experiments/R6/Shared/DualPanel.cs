using System;
using System.IO;
using System.Collections.Generic;
using Neuralife.G2;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.Integration
{
    // A read-only view of independent desk integrations and a separate, local G2 bench.
    // No commands or state are transferred between the two.
    public sealed class DualPanel
    {
        [Serializable] public class Frame {
            public int ms,mask;
            public float[] p,target,item;
            public bool held,table;
            public float active,aid;
        }
        [Serializable] public class Track {
            public Frame[] rows;
            public string reason,policy,hash,trial;
            public int fault;
            public bool done;
            public Frame At(int ms) {
                int i=0;
                while(i+1<rows.Length && rows[i+1].ms<=ms)i++;
                return rows[i];
            }
        }
        [Serializable] public class Pair {public string name; public int first; public Track R,T;}
        [Serializable] public class Pack {public string version,revision;public Pair[] cases;}
        [Serializable] public class InputRow {
            public int seq,ms,side;
            public float[] wrist,controls,rotation;
            public string command;
        }
        [Serializable] public class Snapshot {
            public string schema="dual-hand/1";
            public string[] channels=HandSyncTrial.Channels;
            public List<InputRow> recorded=new List<InputRow>();
            public bool sealedPath;
            public string revision,source,session;
            public int page,index,ms,side,size;
            public bool stopped,missing,clutch;
            public float tilt,shift,strap;
            public float[] controls,target,sim;
            public Pair pair;
        }
        public static readonly string[] Titles={"输入与标定","康复助力 · 机构适配","康复助力 · 伸手抓杯",
            "遥操作 · RH5 跟随","遥操作 · 七轴臂搬运","同输入对照","故障与复盘"};
        static readonly string[] Trials={"自主","弱输入","固定","按需","限速按需","示教","断流","停止","离合","错侧","早放"};
        public readonly int Page;
        public readonly Pack Data;
        public readonly Snapshot State;
        public Pair Current=>Data.cases[State.index];
        public bool Playing {get;private set;}
        readonly Mechanism model;
        readonly Retarget map;
        readonly Bench bench;
        readonly Setup setup=new Setup();
        readonly float[] offset=new float[13];
        int tick,digit=1;
        float clock,accum;
        public bool Recording {get;private set;}
        public readonly float[] Wrist={-.07f,.05f,.03f};
        readonly BPractice practice;
        double elapsed;
        public void BeginCapture(){
            if(Page!=0||Recording||State.stopped||State.sealedPath||State.missing)return;
            elapsed=0;Recording=true;
            Capture(0);
        }
        void Capture(int ms){
            if(State.missing||State.recorded.Count>0&&State.recorded[0].side!=State.side){
                Stop();message="标定或手侧已失效，请 F5 重开";return;
            }
            float curl=0;
            for(int i=0;i<20;i+=4)curl=Mathf.Max(curl,State.controls[i]);
            State.recorded.Add(new InputRow{seq=State.recorded.Count,ms=ms,side=State.side,
                controls=(float[])State.controls.Clone(),wrist=(float[])Wrist.Clone(),
                command=curl>.05f?"CLOSE":"OPEN"});
            practice.Rotation(State.recorded[State.recorded.Count-1]);
        }
        public void Seal(){
            if(!Recording||State.recorded.Count<2)return;
            Recording=false;State.sealedPath=true;message="已结束采样，导出后可在本地离线重算";
        }
        void AdvanceCapture(float seconds){
            if(!Recording)return;
            if(!(seconds>=0&&seconds<=.25f)){Stop();message="采样时基无效";return;}
            elapsed+=seconds;
            int ms=(int)Math.Round(1000*elapsed);
            int gap=ms-State.recorded[State.recorded.Count-1].ms;
            if(gap>250||seconds<0||State.missing){Stop();message="采样中断，请 F5 重开";return;}
            if(ms>=60000){Seal();return;}
            if(gap>=25)Capture(ms);
        }
        Vector2 scroll;
        string message="";
        public DualPanel(int page,string revision) {
            if(page<0||page>=Titles.Length||page==4)throw new ArgumentOutOfRangeException();
            Page=page;practice=new BPractice(this);
            var resource=Resources.Load<TextAsset>("DualExamples");
            if(!resource)throw new InvalidDataException("缺少 DualExamples");
            Data=JsonUtility.FromJson<Pack>(resource.text);
            if(Data.version!="dual/1"||Data.cases.Length!=Trials.Length)throw new InvalidDataException("试次版本不匹配");
            foreach(var pair in Data.cases)
                if(pair.R.hash!=pair.T.hash||pair.R.rows.Length==0||pair.T.rows.Length==0)
                    throw new InvalidDataException("输入或帧不匹配");
            State=new Snapshot{revision=revision,source=Data.revision,session=Guid.NewGuid().ToString("N"),
                page=page,size=1,strap=.58f,controls=new float[20]};
            for(int j=3;j<20;j+=4)State.controls[j]=.5f;
            if(page==3) {
                model=Mechanism.Load();map=new Retarget(model);map.ResetCalibration("MANUAL");
                bench=new Bench(model);
            }
            Choose(page==6?6:page==2?4:0);
        }
        public void Choose(int index) {
            if(State.stopped||index<0||index>=Trials.Length)return;
            Playing=false; State.index=index; State.pair=Current; Seek(0);
        }
        public int End=>Mathf.Max(Current.R.rows[Current.R.rows.Length-1].ms,Current.T.rows[Current.T.rows.Length-1].ms);
        public void Seek(int ms){if(State.stopped)return;State.ms=Mathf.Clamp(ms,0,End); clock=State.ms;}
        public void Stop(){practice.Stop();Recording=false;Playing=false;State.stopped=true;message="停止锁定 · F5 新建试次";}
        public void Toggle(){if(!State.stopped)Playing=!Playing;}
        float[] Commands()=>HandSyncTrial.Map(model,SeatedHandSide.Right,HandSyncTrial.Channels,State.controls);
        public void Clutch(){
            if(State.stopped||Page!=3||State.sim==null)return;
            if(!State.clutch){
                State.clutch=true;bench.ResetSegment();map.Reset();
            }else{
                var q=Commands();
                for(int i=0;i<13;i++)offset[i]=State.sim[i]-q[i];
                State.clutch=false;
            }
        }
        public void Advance(float seconds){
            if(State.stopped)return;
            practice.Advance(seconds);
            AdvanceCapture(seconds);
            if(Playing){
                clock+=seconds*1000;
                State.ms=Mathf.Min(End,(int)clock); if(State.ms==End)Playing=false;
            }
            if(Page!=3||State.clutch)return;
            if(seconds>.15f&&tick>0){Stop();return;}
            accum+=seconds;
            while(accum>=.025f){
                accum-=.025f;
                var q=Commands();
                for(int i=0;i<13;i++)q[i]+=offset[i];
                model.Limit(q);
                double now=++tick*.025;
                var target=map.Map(new Sample{frame=tick,time=now,side="Right",source="MANUAL",manual=q},now,false);
                if(!target.valid){Stop();message=target.reason;return;}
                State.target=target.q;
                var fb=bench.Tick(target,now,setup);
                State.sim=fb.valid?(float[])fb.q.Clone():null;
                message=fb.valid?target.limits:"缺少反馈 "+fb.reason;
            }
        }
        public string Export(string root){
            var dir=Path.Combine(root,"NeuralifeDual",State.session);
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,Guid.NewGuid().ToString("N")+".json");
            File.WriteAllText(path,JsonUtility.ToJson(State));
            var check=JsonUtility.FromJson<Snapshot>(File.ReadAllText(path));
            if(check.session!=State.session||check.pair.R.hash!=Current.R.hash||check.ms!=State.ms)
                throw new InvalidDataException("导出回读失败");
            if(root==Application.persistentDataPath)BPractice.SaveCapture(check,File.ReadAllBytes(path));
            return path;
        }
        static void Bar(float value,float max,Color color){
            var r=GUILayoutUtility.GetRect(40,10,GUILayout.ExpandWidth(true));var old=GUI.color;
            GUI.color=Color.gray;GUI.DrawTexture(r,Texture2D.whiteTexture);
            r.width*=Mathf.Clamp01(Mathf.Abs(value)/max);GUI.color=color;
            GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;
        }
        static void Line(Vector2 a,Vector2 b,Color c){
            var old=GUI.matrix;var tint=GUI.color;GUI.color=c;
            GUIUtility.RotateAroundPivot(Vector2.SignedAngle(Vector2.right,b-a),a);
            GUI.DrawTexture(new Rect(a.x,a.y-2,(b-a).magnitude,4),Texture2D.whiteTexture);
            GUI.matrix=old;GUI.color=tint;
        }
        static float Slider(string label,float v,float a,float b){
            GUILayout.BeginHorizontal();
            GUILayout.Label(label+"  "+v.ToString("0.000"),GUILayout.Width(185));
            float result=GUILayout.HorizontalSlider(v,a,b);GUILayout.EndHorizontal();return result;
        }
        void Hand(){
            if(Page!=3){
                GUI.enabled=!State.stopped&&!State.sealedPath&&!Recording;
                State.side=GUILayout.Toolbar(State.side,new[]{"右手","左手"});
                GUI.enabled=!State.stopped&&!State.sealedPath;
            }
            digit=GUILayout.Toolbar(digit,new[]{"拇指","食指","中指","环指","小指"});
            if(Page==0)State.missing=GUILayout.Toggle(State.missing,"模拟该指缺测");
            for(int j=0;j<4;j++){
                int k=digit*4+j;
                State.controls[k]=Slider(HandSyncTrial.Channels[k],State.controls[k],0,1);
            }
            if(Page==0){
                GUILayout.Label(State.missing?"原始缺测 · 禁止估算和派发":"手动归一化 0–1 · 无实测 · 估算角与限位 rad");
                if(!State.missing)for(int j=0;j<4;j++){
                    float a=State.controls[digit*4+j];
                    float max=(digit==0?new[]{1.05f,1.18f,1.25f,1.2f}:new[]{1.35f,1.6f,1.16f,.55f})[j];
                    GUILayout.Label($"通道 {digit*4+j+1}     {a:F3}      {(j==3?a-.5f:a)*max:F3} rad     上限 {(j==3?.5f:1)*max:F2}");
                }
                if(State.side==1)GUILayout.Label("仅右手 RH5 · 左侧输入不能接管");
                GUILayout.Label("手动腕位 · m     起点 (0, 0, 0)    目标 (0.096, 0, 0)    不操作实体");
                Wrist[0]=Slider("横移",Wrist[0],-.08f,.18f);
                Wrist[1]=Slider("离桌",Wrist[1],0,.10f);
                Wrist[2]=Slider("深度",Wrist[2],-.05f,.05f);
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("对准起点")){Wrist[0]=0;Wrist[1]=0;Wrist[2]=0;}
                if(GUILayout.Button("合拢模板"))Template(.79f);
                if(GUILayout.Button("张开模板"))Template(0);
                GUILayout.EndHorizontal();
                practice.WristRotation();
                GUILayout.Label($"采样 {State.recorded.Count} 帧    {elapsed:F2} s    限时 60 s · 不补帧");
                if(Recording){
                    if(GUILayout.Button("结束采样"))Seal();
                }else if(!State.sealedPath&&GUILayout.Button("开始记录手动路径"))BeginCapture();
            }else if(Page==1)Fit();
            else {
                if(GUILayout.Button(State.clutch?"重新定中心并接管":"离合 · 保持模拟位置"))Clutch();
                GUILayout.Label("目标 / 模拟反馈 / 绝对误差    rad      "+model.version);
                if(State.sim==null){GUILayout.Label("反馈缺失");return;}
                for(int i=0;i<13;i++){
                    float q=State.target[i],p=State.sim[i];
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{model.names[i]}    {q:F3} / {p:F3} / {Mathf.Abs(q-p):F3}",GUILayout.Width(470));
                    Bar(q,2,Color.cyan); Bar(p,2,Color.green);GUILayout.EndHorizontal();
                }
            }
        }
        public void Template(float value){
            if(State.stopped||State.sealedPath)return;
            for(int i=0;i<20;i+=4){
                State.controls[i]=value;State.controls[i+1]=.8f*value;
                State.controls[i+2]=.76f*value;State.controls[i+3]=i==0?.5f-.15f*value:.5f;
            }
        }
        void Fit(){
            State.size=GUILayout.Toolbar(State.size,new[]{"S","M","L"});
            State.shift=Slider("错轴 mm",State.shift,-35,35);
            State.tilt=Slider("安装偏转 rad",State.tilt,-.45f,.45f);
            State.strap=Slider("绑点比例",State.strap,.25f,.9f);
            var r=GUILayoutUtility.GetRect(300,280,GUILayout.ExpandWidth(true));
            float scale=new[]{.86f,1f,1.16f}[State.size];
            float sign=State.side==0?1:-1;
            Vector2 a=r.center+new Vector2(-sign*65,-30),b=a+new Vector2(0,-24+2*State.shift);
            float angle=0,worst=0;
            float[,] lengths={{38,28,21},{45,25,20},{49,30,21},{46,28,20},{36,21,17}};
            for(int i=0;i<3;i++){
                angle+=State.controls[4*digit+i]*(digit==0?new[]{1.05f,1.18f,1.25f}[i]:new[]{1.35f,1.6f,1.16f}[i]);
                Vector2 axis(float t)=>new Vector2(sign*Mathf.Cos(t),Mathf.Sin(t));
                float length=lengths[digit,i]*scale*2;
                var x=a+axis(angle)*length;var y=b+axis(angle+State.tilt)*length;
                var u=Vector2.Lerp(a,x,State.strap);var v=Vector2.Lerp(b,y,State.strap);
                worst=Mathf.Max(worst,(u-v).magnitude*.5f);
                Line(a,x,Color.cyan);Line(b,y,Color.yellow);Line(u,v,Color.white);
                a=x;b=y;
            }
            GUILayout.Label($"青 · 人体    黄 · 背侧机构    白 · 绑点    本姿态最大绑距 {worst:F1} mm   "+(worst>22?"过伸风险":worst<6?"夹点风险":"需三维复核"));
        }
        void ShowTrack(string mode,Track track){
            var f=track.At(State.ms);
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(mode+"   "+track.policy+"   "+track.trial.Substring(0,8));
            GUILayout.Label("手指模型值    "+f.ms+" ms");
            for(int i=3;i<8;i++)Bar(f.p[i],1,mode=="R"?Color.cyan:Color.green);
            GUILayout.Label($"杯位置 mm   {1000*f.item[0]:F1}   {1000*f.item[1]:F1}   {1000*f.item[2]:F1}");
            GUILayout.Label($"接触 {f.mask}   持有 {f.held}   支撑 {f.table}");
            GUILayout.Label($"主动代理 {f.active:F3}   辅助 {f.aid:F3}");
            GUILayout.Label("实测、人体功与代偿未提供");
            GUILayout.Label((track.done?"完成":"未完成")+"   "+track.reason+"   首异常 "+track.fault+" ms");
            GUILayout.EndVertical();
        }
        void Playback(){
            int next=GUILayout.SelectionGrid(State.index,Trials,6);
            if(next!=State.index)Choose(next);
            GUILayout.Label($"共同输入 {Current.R.hash.Substring(0,12)}    首差 {Current.first} ms    异常 -1 表示未记录");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Playing?"暂停":"播放"))Toggle();
            if(GUILayout.Button("后退 50 ms"))Seek(State.ms-50);
            if(GUILayout.Button("单步 50 ms"))Seek(State.ms+50);
            if(GUILayout.Button("首差"))Seek(Current.first);
            if(GUILayout.Button("首异常"))Seek(Current.R.fault<0?Current.T.fault:Current.R.fault);
            GUILayout.EndHorizontal();
            int n=(int)Slider("回放 ms",State.ms,0,End); if(n!=State.ms)Seek(n);
            GUILayout.BeginHorizontal();ShowTrack("R",Current.R);if(Page!=2)ShowTrack("T",Current.T);GUILayout.EndHorizontal();
        }
        public Arm7Desk OpenArm7()=>practice.OpenArm7();
        public void Draw(){
            if(practice.Board){practice.Board.Draw();return;}
            float w=Mathf.Min(940,Screen.width-20);
            GUILayout.BeginArea(new Rect((Screen.width-w)/2,10,w,Screen.height-20),GUI.skin.box);
            scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Label("外骨骼与遥操作    /    "+Titles[Page]+"    •    F1 返回    F5 重开    请先导出");
            bool replay=Page==2||Page>=5;
            GUILayout.Label(State.revision+"    "+State.session.Substring(0,8));
            GUILayout.Label((practice.Visible?(Page==5?"离线重算 · 只读":Page==6?"离线重算 · 故障副本":"手动仿真 · 逐关节"):replay?"样例回放 · 右手 · 五指聚合 · desk-proxy/1 · "+Data.revision.Substring(0,8)+" · "+Current.R.policy:"手动 · 模拟反馈 · 辅助关")+"   仅限本地模拟");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("停止并锁定"))Stop();
            if(GUILayout.Button("导出并回读")){
                try{message=Export(Application.persistentDataPath);}catch(Exception ex){message=ex.Message;}
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(message);
            GUI.enabled=!State.stopped;
            if(!practice.Draw()){if(replay)Playback();else Hand();}
            GUI.enabled=true;GUILayout.EndScrollView();GUILayout.EndArea();
        }
    }
}
