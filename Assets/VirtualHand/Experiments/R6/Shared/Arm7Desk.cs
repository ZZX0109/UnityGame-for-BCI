using System;
using System.IO;
using System.Linq;
using System.Collections;
using UnityEngine;

namespace Neuralife.Integration
{
    // Only an explicit B entry or the standalone Arm7 scene creates a board.
    public sealed class Arm7Desk : MonoBehaviour
    {
        public int tab,index,axis,metric,quality,fit=1,side,view,gesture=11,mode=3,policy=2;
        public bool playing,groups=true,skin=true,inspect,explode,labels,bare,zoom,experimental,padMarks;
        public Arm7Run run;
        public Arm7Run LeftRun{get;private set;}
        public int MissingSide{get;private set;}
        public int RightTick=>Mathf.Min(index,50)*2+Mathf.Max(0,index-100);
        public int LeftTick=>Mathf.Clamp(index-50,0,50)*2+Mathf.Max(0,index-100);
        public void Tracking(int lost)
        {
            if(lost<0||lost>2||side!=2||tab!=1)throw new InvalidOperationException("dual tracking");
            if(lost==MissingSide)return;
            MissingSide=lost;
            // Recreate just the affected rig before its next valid observation.
            if(lost==1&&partner!=null){partner.Dispose();partner=null;}
            if(lost==2&&preview!=null){preview.Dispose();preview=null;}
        }
        readonly float[] leftQ=new float[20];
        void Independent(BWearPreview p,bool left)
        {
            int n=left?LeftTick:RightTick;
            var f=left?LeftRun.Rows[n]:run.Rows[n];
            var dst=left?leftQ:q;
            H39Motion.Demonstration(left?7:gesture,to);H39Motion.Pose(0,from);
            float blend=Mathf.SmoothStep(0,1,Mathf.Min(n,200-n)*2.65f/200);
            for(int i=0;i<20;i++)dst[i]=Mathf.Lerp(from[i],to[i],blend);
            p.ReplayArm(f,dst);
            if(!left&&gesture==8)p.Oppose(blend);
            p.ShapeByPose(1,areas,true,dst,0);
        }
        public ArmTrials trial;
        public BWearPreview preview,partner;
        public string note="";
        string importPath="",kind="pause";
        readonly ArmCapacity capacity=new ArmCapacity{task="cup",side=0,ability="synthetic-055",posture="seat"};
        LearningMode learning;
        int example;
        bool learned,fineHand=true;
        H39Mount.Zone zones=H39Mount.Zone.All;
        static readonly string[] ZoneNames={"肩架","上臂","肘轴","前臂","腕托","手指"};
        void Learn()
        {
            var unaided=trial.paths[0];
            if(kind!="normal"||learned||learning!=LearningMode.Adaptive)return;
            var result=trial.scores[0];
            var last=unaided.Last();
            float prior=capacity.cap;
            var reason=capacity.Commit(learning,capacity.Key,last.fault=="",true,last.ms==5500,result.complete,result.peakMm<25,false);
            learned=true;
            note=$"仅无助力副本   /   {reason}   /   v{capacity.version}   {prior:F3} → {capacity.cap:F3}    下一试次生效";
        }
        float time,rate=1;
        int seen=-1;
        int[] views={4,0,1,2,3,8,9,5,6};
        readonly float[] q=new float[20],from=new float[20],to=new float[20];
        readonly bool[] areas={true,true,true};
        UnifiedDesk host;
        DualPanel owner;
        Font font;
        bool disposed;
        public static string Output=>Path.Combine(Application.persistentDataPath,"Arm7");
        static readonly string[] Joint={"肩屈伸","肩外展","肩轴旋","肘屈伸","前臂旋转","腕屈伸","腕偏斜"};
        static readonly Color Ink=new Color(.047f,.079f,.122f),Card=new Color(.086f,.133f,.188f),
            Aqua=new Color(.29f,.87f,.82f),Gold=new Color(1,.69f,.27f),Pale=new Color(.77f,.84f,.91f),
            Dim=new Color(.54f,.66f,.78f),Red=new Color(1,.5f,.4f);
        public int Count=>tab==2?trial.paths[policy].Count:run.Rows.Length;
        public Arm7.Frame Frame=>(bare?run.Bare:run.Rows)[Mathf.Clamp(index,0,run.Rows.Length-1)];
        public void Seek(int n){index=Mathf.Clamp(n,0,Count-1);time=tab==2?index*.01f:(float)(Frame.t_s-run.Rows[0].t_s);playing=false;}
        public void Close()
        {
            if(disposed)return;
            Debug.Log("[Arm7] closed / frame "+Time.frameCount);
            disposed=true;playing=false;ReleaseRig();if(font)BWearPreview.Release(font);font=null;
            if(gameObject)BWearPreview.Release(gameObject);
        }
        void ReleaseRig(){preview?.Dispose();partner?.Dispose();preview=partner=null;}
        void OnDestroy(){if(!disposed){ReleaseRig();if(font)BWearPreview.Release(font);disposed=true;}}
        public static Arm7Desk Show(DualPanel p,UnifiedDesk desk)
        {
            var lab=new GameObject("B Arm7 review").AddComponent<Arm7Desk>();
            lab.owner=p;lab.host=desk;
            try{lab.Init();return lab;}catch{lab.Close();throw;}
        }
        void Start(){if(run==null)Init();}
        public void Init()
        {
            if(run!=null)return;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},16);
            importPath=Path.Combine(Output,"results.json");
            Source(0);Compare(1);Tab(owner!=null&&owner.Page==5?2:0);Seek(tab==2?235:100);
        }
        public void Source(int s)
        {
            var key=s==1?"left":"right";
            var next=Arm7Run.Solve(key,Arm7Run.Resource(key),Arm7Run.Resource("profile"),experimental);
            LeftRun=s==2?Arm7Run.Solve("left",Arm7Run.Resource("left"),Arm7Run.Resource("profile"),experimental):null;
            MissingSide=0;if(s==2){explode=labels=false;if(mode==1)mode=2;}side=s;run=next;quality=0;bare=false;ReleaseRig();Seek(0);note="";
        }
        public void Import(string path)
        {
            var next=Arm7Run.Import("import",path);
            LeftRun=null;MissingSide=0;run=next;side=Arm7.BSide(run.Side);quality=0;bare=experimental=false;ReleaseRig();Seek(0);
            note="L1   "+Path.GetFileName(path)+"     "+run.SourceHash.Substring(0,16);
        }
        public void Tab(int value)
        {
            MissingSide=0;tab=value;mode=tab==1?2:3;view=tab==0?0:1;quality=0;explode=labels=inspect=false;
            if(tab==2){mode=2;side=trial.Side;fit=trial.Size;ReleaseRig();}
            else if(side!=2&&side!=Arm7.BSide(run.Side))Source(side);
            Seek(tab==2?235:100);
        }
        public void SetVerified(ArmTrials next){
            trial=next;kind="verified";Tab(2);policy=2;Seek(0);
        }
        public void Compare(int scenario)
        {
            if(tab==2&&(side!=0||fit!=1)){side=0;fit=1;ReleaseRig();}
            kind=new[]{"normal","pause","release","timeout","tracking","side","stop","zero"}[scenario];
            example=scenario;learned=false;
            var raw=BWearSample.Capture(scenario==2);
            if(scenario==3||scenario==5||scenario==6){
                var d=JsonUtility.FromJson<DualPanel.Snapshot>(System.Text.Encoding.UTF8.GetString(raw));
                if(scenario==3)d.recorded.RemoveAll(x=>x.ms>=2080);
                foreach(var r in d.recorded)if(r.ms>=2340){if(scenario==5)r.side=1;if(scenario==6)r.command="STOP";}
                raw=System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(d));
            }
            trial=ArmTrials.Run(raw,scenario==7?0:.55f,kind,scenario==1?2170:2340,2480,null,capacity.Start(learning));
        }
        public void BuildPose()
        {
            if(quality==2||disposed)return;
            if(preview==null){
                preview=new BWearPreview(side==1,0,fit,true);preview.Linkage.Detail=true;
            }
            if(side==2&&partner==null){partner=new BWearPreview(true,0,fit,true);partner.Linkage.Detail=true;}
            var p=preview;
            p.FineHand(fineHand);partner?.FineHand(fineHand);
            p.Linkage.VisibleZones=tab==1&&!explode&&mode==3?zones:H39Mount.Zone.All;
            if(partner!=null)partner.Linkage.VisibleZones=p.Linkage.VisibleZones;
            if(tab==1&&side==2)
            {
                p.HideSkin=partner.HideSkin=!skin;
                p.Linkage.ShowRuler=partner.Linkage.ShowRuler=inspect;
                if(MissingSide!=2)Independent(p,false);
                if(MissingSide!=1)Independent(partner,true);
                p.PairView(partner,mode>=2,MissingSide!=2,MissingSide!=1);
                return;
            }
            float opposition=0;
            if(tab==2){
                var t=trial.paths[policy][index];
                p.Animate(0,0,0,t.q,t.wrist);
                p.ShapeByPose(1,areas,true,t.q,0);
            }else{
                H39Motion.Demonstration(gesture,to);H39Motion.Pose(0,from);
                float u=Mathf.SmoothStep(0,1,Mathf.Min(index,Count-1-index)*2.65f/Mathf.Max(1,Count-1));
                for(int i=0;i<20;i++)q[i]=Mathf.Lerp(from[i],to[i],u);
                if(tab==0)p.ReplayArm(Frame,q);else p.Animate(0,0,0,q,H39Motion.Wrist(gesture));
                if(gesture==8){opposition=u;p.Oppose(u);}
                p.ShapeByPose(1,areas,true,q,0);
            }
            p.Station=views[view];p.Exploded=explode;p.OnlyStock=explode;p.HideSkin=!skin;
            p.Linkage.ShowRuler=inspect&&tab==1;
            p.Linkage.SupportFraction=(float)run.Profile.support_fraction;
            p.Groups=tab==0&&quality==0&&groups?Frame:null;p.GroupChannel=metric;
            if(partner!=null){
                if(tab==0){
                    var f=(bare?LeftRun.Bare:LeftRun.Rows)[index];
                    partner.ReplayArm(f,q);
                }else partner.Animate(0,0,0,q,Quaternion.identity);
                if(opposition>0)partner.Oppose(opposition);
                partner.HideSkin=p.HideSkin;p.PairView(partner,mode>=2);return;
            }
            int render=mode==0?0:mode==1?1:mode==2?(inspect?6:5):(inspect?8:7);
            p.Render(render,view==8);
        }
        void LateUpdate()
        {
            if(disposed)return;
            if(owner!=null&&(owner.State.stopped||!host||host.Panel!=owner)){Close();return;}
            if(!playing||run==null)return;
            time+=Time.unscaledDeltaTime*rate;
            if(tab==2){index=(int)(time*100)%Count;if(time>=Count*.01f)time=0;}
            else{
                if(time>run.Rows[Count-1].t_s-run.Rows[0].t_s+.02){time=0;index=0;}
                while(index+1<Count&&run.Rows[index+1].t_s-run.Rows[0].t_s<=time)index++;
            }
        }
        public string Export()
        {
            string dir=Path.Combine(Output,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            if(tab==2){
                Directory.CreateDirectory(dir);
                for(int k=0;k<4;k++)File.WriteAllLines(Path.Combine(dir,ArmTrials.Policies[k]+".ndjson"),trial.paths[k].Select(t=>JsonUtility.ToJson(t)));
                File.WriteAllText(Path.Combine(dir,"source.txt"),trial.Hash+"\n"+kind+"\nSIM ONLY\nstrength="+trial.Strength+" side="+trial.Side+" size="+trial.Size);
            }else{
                if(quality!=0)throw new InvalidOperationException("请先恢复有效工况");
                if(run.Mode.StartsWith("L3"))Arm7Export.Write(run,dir);else Directory.CreateDirectory(dir);
                run.Audit(Path.Combine(dir,"audit.ndjson"));
            }
            return dir;
        }
        void OnGUI(){if(owner==null&&run!=null)Draw();}
        Arm7Canvas capture;
        void Box(Rect r,Color c){if(capture!=null){capture.Fill(r,c);return;}var old=GUI.color;GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;}
        GUIStyle Style(int size,Color c,bool bold=false){
            var style=new GUIStyle(GUI.skin.label){font=font,fontSize=size,fontStyle=bold?FontStyle.Bold:FontStyle.Normal,alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip,wordWrap=false};
            style.normal.textColor=c;return style;
        }
        void T(float x,float y,string s,int size=15,Color? c=null,float w=1220,bool strong=false)
        {
            var rect=new Rect(x,y,w,27);
            if(capture!=null)capture.Label(rect,s,size,c??Pale,false,strong);
            else GUI.Label(rect,s,Style(size,c??Pale,strong));
        }
        bool B(float x,float y,float w,string s,bool on=false)
        {
            var rect=new Rect(x,y,w,30);
            if(capture!=null){
                capture.Fill(rect,on?Aqua:new Color(.133f,.204f,.28f));
                capture.Label(rect,s,14,on?Ink:Color.white,true,on);return false;
            }
            Box(rect,on?Aqua:rect.Contains(Event.current.mousePosition)?new Color(.2f,.32f,.45f):new Color(.133f,.204f,.28f));
            var st=Style(14,on?Ink:Color.white,on);st.alignment=TextAnchor.MiddleCenter;
            GUI.Label(rect,s,st);return GUI.Button(rect,"",GUIStyle.none);
        }
        void Line(Vector2 p,Vector2 q,float width,Color col){
            var d=q-p;
            if(capture!=null){capture.Fill(new Rect(p.x,p.y,d.magnitude,width),col,null,-Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg);return;}
            var old=GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,p);
            Box(new Rect(p.x,p.y,d.magnitude,width),col);GUI.matrix=old;
        }
        void Chart()
        {
            int last=Count-1,lo=zoom?Mathf.Max(0,index-40):0,hi=zoom?Mathf.Min(last,index+40):last;
            float X(int i)=>38+1194f*(i-lo)/Mathf.Max(hi-lo,1);
            float Y(double val)=>622-44*Mathf.Clamp((float)val,-1,1);
            for(int i=0;i<=4;i++)Box(new Rect(38,578+i*22,1194,1),new Color(.15f,.21f,.28f));
            var frames=bare?run.Bare:run.Rows;
            double Value(int i,int k){
                if(tab==2){var t=trial.paths[policy][i];return k==0?Vector3.Distance(t.hand,t.goal)*20:t.slip*250;}
                var f=frames[i];int n=axis*2+k;
                return metric==0?f.activation[n]:metric==1?f.fatigue[n]:metric==2?f.force_n[n]/400:
                    k==0?f.unassisted_nm[axis]/12:f.required_nm[axis]/12;
            }
            if(capture==null&&Event.current.type!=EventType.Repaint)return;
            for(int k=0;k<2;k++)for(int i=lo+1;i<=hi;i++)
                Line(new Vector2(X(i-1),Y(Value(i-1,k))),new Vector2(X(i),Y(Value(i,k))),2,k==0?Gold:Aqua);
            Box(new Rect(X(index),574,2,95),Color.white);
        }
        void Loads()
        {
            var f=Frame;int j=axis;
            T(782,111,$"{(run.Side==1?"左":"右")}臂    {f.payload_kg:F2} kg    前臂支撑 ↑ {f.support_n:F2} N    {(bare?"零支撑":"指定支撑")}",17,Color.white);
            T(782,141,"关节             角度 °        T            h m        需求      残差",14,Dim);
            for(int i=0;i<7;i++){
                int y=173+i*32;
                if(B(782,y,89,Joint[i],i==j))axis=i;
                T(879,y,$"{f.q_rad[i]*180/Math.PI,6:F1}",14);
                T(943,y,$"{f.unassisted_nm[i],7:F3}",14,Gold);
                T(1017,y,$"{f.h[i],7:F3}",14);
                T(1098,y,$"{f.required_nm[i],7:F3}",14,Aqua);
                T(1177,y,$"{f.residual_nm[i],7:F3}",14,Math.Abs(f.residual_nm[i])>.05?Red:Pale);
            }
            T(782,398,"T − h × F    /    N·m      简化肌群估计     EMG 未采集",14,Dim);
            for(int k=0;k<2;k++){
                int n=2*j+k;var c=k==0?Gold:Aqua;
                T(782,428+k*27,$"{(k==0?"正向 +":"反向 −")}    激活 {f.activation[n]:F3}     张力 {f.force_n[n]:F2} N     疲劳 {f.fatigue[n]:F4}",15,c);
            }
            int peak=Array.IndexOf(f.residual_nm.Select(Math.Abs).ToArray(),f.residual_nm.Max(Math.Abs));
            T(782,486,(f.feasible?"容量足够":"静态超载")+"   /   "+(f.balanced?"七轴残差合格":$"肌群估计未满足力矩要求 · {Joint[peak]}"),15,f.balanced?Aqua:Red);
        }
        void Assembly()
        {
            T(784,115,"独立装配   /   固定尺寸机械件",20,Color.white);
            if(B(1090,110,148,fineHand?"手部 · 精细":"手部 · 原版",fineHand))fineHand=!fineHand;
            for(int i=0;i<4;i++)if(!(side==2&&i==1)&&B(783+115*i,152,108,new[]{"裸手","旧食指","五指","整臂"}[i],mode==i))mode=i;
            for(int i=0;i<3;i++)if(B(783+76*i,192,70,new[]{"S","M","L"}[i],fit==i)){fit=i;ReleaseRig();}
            if(side!=2&&B(1019,192,106,"显示编号",labels))labels=!labels;
            if(side!=2&&B(1133,192,106,"拆解复位",explode)){explode=!explode;labels=explode;}
            T(783,230,side==2?"右手选动作    /    左手拇中捏    ·    独动后协同":"合成动作    /    切换手势后播放，查看正程与回程",14,Dim);
            for(int i=0;i<16;i++)if(B(783+i%4*115,264+i/4*37,108,i==9?"侧捏":H39Motion.Poses[i],gesture==i)){
                gesture=i;Seek(100);
            }
            if(preview==null||(side==2&&partner==null))return;
            if(mode<2){T(783,420,"对照模式    /    选择五指或整臂查看机械读数",15,Dim);return;}
            if(side==2){
                for(int i=0;i<2;i++){
                    bool off=MissingSide==i+1;
                    var f=i==0?LeftRun.Rows[LeftTick]:run.Rows[RightTick];
                    var m0=i==0?partner.Linkage:preview.Linkage;
                    string label=i==0?"左":"右";
                    T(783,421+32*i,off?label+"   失追    /    无输出":
                        $"{label}   第 {f.index:D3} 帧    肘力矩 {f.required_nm[3]:F2} N·m    "+(m0.Fault==""?(f.balanced?"可用":"残差超限"):m0.Fault),15,off?Red:Aqua);
                }
                T(783,486,"各自源帧的模型估计    /    仅合成展示",14,Dim);return;
            }
            var m=preview.Linkage;
            T(783,420,$"滑座  mm      {string.Join("     ",m.Chains.Select(x=>x.Valid?x.Stroke.ToString("F2"):"超限"))}");
            T(783,448,$"拇指  °        CMC {m.ThumbSpread:F1}     MCP {m.ThumbMcp:F1}     IP {m.ThumbFlex:F1}");
            T(783,476,"示意绳路  mm    "+string.Join("    ",m.CableMm.Select(x=>x.ToString("F1"))),15,Gold);
        }
        void Policies()
        {
            T(783,112,$"EX06    /    {kind}     ·     {(kind=="verified"?"本机核验":"合成输入")}     {trial.Hash.Substring(0,10)}",16,Color.white);
            T(783,144,"策略                 结果          干预并集       峰值偏差",14,Dim);
            for(int i=0;i<4;i++){
                var s=trial.scores[i];int y=176+i*41;
                if(B(783,y,116,ArmTrials.Policies[i],policy==i)){policy=i;Seek(index);}
                T(916,y,s.complete?"完成":"未完成",15,s.complete?Aqua:Red);
                T(1002,y,s.interventionMs+" ms");T(1125,y,s.peakMm.ToString("F3")+" mm");
            }
            var path=trial.paths[policy];var tick=path[index];var m=trial.scores[policy];
            T(783,340,$"第 {index} 步     {BCup.Stages[tick.phase]}     滑移 {tick.slip*1000:F2} mm    ID {tick.holdId}");
            T(783,369,$"腕主动 Δ {tick.active.magnitude*180:F2} mm    辅助 Δ {tick.aid.magnitude*180:F2} mm    {tick.reason}",15,Gold);
            T(783,398,$"终止   {m.outcome}      辅助 {m.totalMs} ms     限速 {m.limitMs} ms");
            // Simulated item coordinates, independent of the pose-only hand above.
            var cup=new Vector2(118+tick.item.x*670,409-tick.item.y*670);
            var wrist=new Vector2(118+tick.hand.x*670,409-tick.hand.y*670);
            Box(new Rect(48,284,190,167),Ink);
            T(56,287,tick.held?"持杯  /  XY":"未持有  /  XY",14,Aqua);
            Box(new Rect(58,427,168,2),Dim);
            Box(new Rect(cup.x-12,cup.y-18,24,36),tick.held?Aqua:Dim);
            Box(new Rect(wrist.x-5,wrist.y-5,10,10),Gold);
            T(48,727,$"实际输入  {tick.sourceMs} ms     腕目标 X {tick.goal.x*1000:F1} mm    主动量 {tick.active.x*180:F3} mm    辅助量 {tick.aid.x*180:F3} mm    限速 {(tick.reason=="recovery_limit"?"启用":"关闭")}    {tick.fault}",14,Dim);
            string[] scenario={"正常","停滞","提前张手","断流","失追","错侧","STOP","零能力"};
            for(int i=0;i<8;i++)if(B(783+i%4*115,435+i/4*37,108,scenario[i])){Compare(i);Seek(235);}
        }
        void Guard(Action task){try{task();}catch(Exception e){quality=1;playing=false;note=e.Message;}}
        public void Draw()
        {
            if(disposed||run==null)return;
            var matrix=capture!=null?Matrix4x4.identity:GUI.matrix;
            float scale=Mathf.Min(Screen.width/1280f,Screen.height/800f);
            if(capture==null)GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-scale*1280)/2,(Screen.height-scale*800)/2,0),Quaternion.identity,Vector3.one*scale);
            try{
                Box(new Rect(0,0,1280,800),Ink);
                T(28,14,"NEURALIFE    /    ARM 7",21,Color.white,300,true);
                for(int i=0;i<3;i++)if(B(354+i*144,14,136,new[]{"负荷与肌群","穿戴与装配","四路助力"}[i],tab==i)){
                    if(i==2&&owner!=null&&owner.Page!=5){
                        host.OpenDual(5);host.Panel.OpenArm7();Close();return;
                    }
                    Tab(i);
                }
                T(830,15,"仅限软件仿真    ·    无实体输出",15,Aqua);
                if(B(1114,14,137,owner==null?"重置":"返回原页面")){
                    if(owner!=null){Close();return;}
                    Source(0);Tab(0);
                }
                if(tab!=2){
                    for(int i=0;i<3;i++)if(B(28+i*75,60,68,new[]{"右","左","双侧"}[i],side==i)){Source(i);Seek(100);}
                    if(B(265,60,90,"皮肤",skin))skin=!skin;
                    if(B(363,60,90,"轴线",inspect))inspect=!inspect;
                    if(tab==0){
                        if(B(461,60,90,"肌群",groups))groups=!groups;
                        if(B(559,60,110,"零支撑",bare))bare=!bare;
                        if(B(677,60,116,"因果 B",experimental)){int at=index;experimental=!experimental;Source(side);Seek(at);}
                        for(int i=0;i<3;i++)if(B(805+i*112,60,104,new[]{"有效","缺载荷","失追"}[i],quality==i)){quality=i;playing=false;}
                        if(B(1144,60,105,"首个超限"))Seek(Array.FindIndex(bare?run.Bare:run.Rows,f=>!f.balanced));
                    }else if(side==2){
                        for(int i=0;i<3;i++)if(B(480+i*122,60,112,new[]{"正常双侧","左侧失追","右侧失追"}[i],MissingSide==i))Tracking(i);
                        T(866,61,"0–1 秒右动    1–2 秒左动    2–4 秒协同",15,Dim);
                    }else T(480,61,"M 为原始角色   /   S 与 L 为合成比例，独立滑座",16,Dim);
                }else{
                    T(28,62,"EX06  /  10 ms",15,Aqua);
                    if(B(145,60,128,"仿真触点",padMarks))padMarks=!padMarks;
                    if(kind!="verified"){
                        if(B(285,60,145,"画像   "+new[]{"关闭","固定","可适应"}[(int)learning])){
                            learning=(LearningMode)(((int)learning+1)%3);
                            if(learning!=LearningMode.Off)capacity.Calibrate(BStudy.Example(0,60,.995f).paths[0],0,true,true);
                            Compare(example);Seek(235);
                        }
                        if(B(438,60,147,"记录正常无助力",learning==LearningMode.Adaptive&&kind=="normal"&&!learned))Learn();
                        if(B(593,60,85,"回退")){capacity.Undo();Compare(example);Seek(235);}
                        if(B(686,60,98,"重置画像")){capacity.Reset();learning=LearningMode.Off;Compare(example);Seek(235);}
                        T(793,61,$"上限 {capacity.cap:F3}",14,Dim);
                    }
                    if(B(909,60,155,"首次介入"))Seek(Math.Max(0,trial.scores[policy].enter));
                    if(B(1074,60,175,"跳到终止帧"))Seek(Count-1);
                }
                Box(new Rect(26,104,728,415),Card);Box(new Rect(766,104,486,415),Card);
                if(capture!=null)BuildPose();
                else if(Event.current.type==EventType.Repaint&&seen!=Time.frameCount){seen=Time.frameCount;Guard(BuildPose);}
                var region=new Rect(28,106,724,392);
                if(quality!=2&&preview!=null){
                    if(capture==null)GUI.DrawTexture(region,preview.Image);else capture.Fill(region,Color.white,preview.Image);
                    if(tab==2&&padMarks)
                    {
                        int mask=trial.paths[policy][index].pads;
                        for(int f=0;f<5;f++)
                        {
                            if((mask&(1<<f))==0)continue;
                            var v=preview.Lens.WorldToViewportPoint(preview.Linkage.Fingers[(f+4)%5,3].position);
                            if(v.z<=0||v.x<=.01f||v.x>=.99f||v.y<=.02f||v.y>=.98f)continue;
                            float x=region.x+v.x*region.width,y=region.y+(1-v.y)*region.height;
                            Box(new Rect(x-6,y-6,12,12),Ink);
                            Box(new Rect(x-4,y-4,8,8),Gold);
                        }
                        T(48,134,"金色方块   /   杯体近接代理 · 非力传感",14,Gold);
                    }
                    if(labels&&tab==1&&mode>=2&&side!=2){
                        int label=0;
                        foreach(var item in preview.Linkage.Items.OrderBy(pair=>pair.Key)){
                            if(!item.Key.StartsWith("H39_"))continue;
                            var v=preview.Lens.WorldToViewportPoint(item.Value.bounds.center);
                            if(v.z>0&&v.x>0&&v.x<1&&v.y>0&&v.y<1)
                            {
                                float x=label<18?52:695,y=182+16*(label%18);
                                Line(new Vector2(x+(label<18?21:-2),y+13),new Vector2(region.x+v.x*region.width,region.y+(1-v.y)*region.height),1,new Color(.9f,.74f,.44f,.5f));
                                T(x,y,item.Key.Substring(4),13,Gold,40,true);label++;
                            }
                        }
                    }
                }
                T(43,142,host?host.revision.Substring(0,Math.Min(host.revision.Length,14)):"B   /   Standalone",12,Dim);
                if(tab==2)Policies();
                else if(tab==1)Assembly();
                else if(quality==0)Loads();
                else{
                    T(789,184,quality==1?"缺少载荷  /  仅姿态":"追踪失效  /  机构已隐藏",22,Red);
                    T(789,230,"已停止显示力矩和驱动估计。恢复有效输入后重算。",15);
                }
                T(44,116,tab==2?"BCup    /    "+ArmTrials.Policies[policy]:run.Mode+"    /    "+run.Origin+"    /    "+(side==2?"R  +  L":side==1?"L":"R"),15,Aqua);
                if(preview!=null&&quality!=2&&!string.IsNullOrEmpty(preview.Linkage.Fault))T(45,174,preview.Linkage.Fault,15,Red);
                if(tab!=2&&side==2)T(48,477,tab==1?"双侧合成输入   /   各侧独立骨架、滑座和跟踪状态":"双侧合成输入    /    曲线与数值显示右侧",14,Dim);
                else if(tab!=2){
                    var names=new[]{"整臂","手背","掌侧","拇侧","小指","指端","斜上","肘侧","坐姿"};
                    for(int i=0;i<9;i++)if(B(38+79*i,477,73,names[i],view==i))view=i;
                }else T(45,472,"独立手姿回放    /    腕位与杯心见左侧 XY 示意    /    无肌力推断",14,Dim);
                Box(new Rect(26,530,1226,146),Card);
                if(tab==0){
                    for(int i=0;i<4;i++)if(B(38+i*110,538,104,new[]{"激活 0–1","疲劳 0–1","张力 400 N","力矩 ±12 N·m"}[i],metric==i))metric=i;
                    T(519,538,Joint[axis],17,Color.white);T(665,538,metric==3?"无支撑 T":"正向驱动 +",15,Gold);T(828,538,metric==3?"当前需求":"反向驱动 −",15,Aqua);
                }else if(tab==2){T(44,538,"腕目标偏差   /   50 mm",15,Gold);T(320,538,"滑移   /   4 mm",15,Aqua);}
                else T(44,538,"装配检查    /    模拟几何    ·    无负荷推断    ·    不驱动原生手",15,Dim);
                if(tab!=1&&quality==0)Chart();
                if(tab==1&&side==2&&mode>=2&&partner!=null&&preview!=null){
                    string Size(BWearPreview p,int id)=>MissingSide==id?"–":p.Linkage.Triangles.ToString("N0");
                    T(44,588,$"左侧机构  {Size(partner,1)} 面     ·     右侧机构  {Size(preview,2)} 面     ·     单侧失追时隐藏该侧，恢复后按当前帧重新绑定",16);
                }
                if(tab==1&&side!=2&&mode>=2&&preview!=null)T(44,596,$"当前网格  {preview.Linkage.Triangles:N0} 三角面     ·    {preview.Linkage.Draws} 渲染器     ·    点击拆解复位检查各独立部件",17);
                if(tab==1&&mode==3&&!explode){
                    for(int z=0;z<6;z++){
                        var zone=(H39Mount.Zone)(1<<z);
                        if(B(43+z*118,634,106,ZoneNames[z],(zones&zone)!=0))zones^=zone;
                    }
                    if(B(755,634,116,"显示全部"))zones=H39Mount.Zone.All;
                    T(892,635,"独立显示层    /    无设备输出",14,Dim);
                }
                if(tab!=1&&B(1122,538,114,zoom?"完整曲线":"选区放大",zoom))zoom=!zoom;
                if(B(28,685,82,playing?"暂停":"播放",playing))playing=!playing;
                if(B(119,685,53,"−1"))Seek(index-1);if(B(179,685,53,"+1"))Seek(index+1);
                if(B(240,685,85,"2.00 s"))Seek(tab==2?200:Array.FindIndex(run.Rows,f=>f.t_s>=2));
                float sec=tab==2?index*.01f:(float)Frame.t_s;
                T(347,686,$"{sec:F2} s   /   {index+1} · {Count}",15,Color.white);
                if(capture!=null){
                    Box(new Rect(523,698,504,3),Dim);
                    Box(new Rect(523+500f*index/(Count-1),693,5,14),Aqua);
                }
                int next=capture!=null?index:Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(523,693,504,22),index,0,Count-1));
                if(next!=index)Seek(next);
                if(B(1046,685,86,"截图")){Directory.CreateDirectory(Output);ScreenCapture.CaptureScreenshot(Path.Combine(Output,DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+".png"));}
                if(B(1141,685,109,"本机导出"))Guard(()=>note=Export());
                if(tab==0){
                    T(29,727,"L1 文件",14,Dim);
                    if(capture!=null)T(109,726,Path.GetFileName(importPath),14);else importPath=GUI.TextField(new Rect(109,726,639,28),importPath);
                    if(B(758,725,112,"导入结果"))Guard(()=>Import(importPath.Trim('"')));
                    if(B(879,725,130,"清空并复位")){Source(0);Seek(100);}
                    if(B(1018,725,230,"打开本地数据目录")){Directory.CreateDirectory(Output);Application.OpenURL(new Uri(Output).AbsoluteUri);}
                }
                T(28,762,string.IsNullOrEmpty(note)?"B    /    合成轨迹与工程参数    ·    上臂和前臂按角色重定向    ·    不代表实测肌电或康复效果":note,14,Dim);
            }finally{if(capture==null)GUI.matrix=matrix;}
        }
        public IEnumerator Film(string folder)
        {
            if(!Path.IsPathRooted(folder)||Directory.Exists(folder))throw new IOException("new capture directory required");
            Directory.CreateDirectory(folder);
            Debug.Log("[Arm7] recording "+folder);
            Application.runInBackground=true;
            yield return null;yield return null;
            using var recorder=new Arm7Canvas(font);
            IEnumerator Shot(string name){
                if(disposed){Debug.LogError("[Arm7] recording interrupted");Application.Quit(2);yield break;}
                // A minimized player has no usable swap-chain pixels. Render the same
                // controls and the live camera texture to a private Unity canvas instead.
                capture=recorder;
                try{
                    capture.Begin();Draw();
                    capture.Save(Path.Combine(folder,name+".png"));
                }finally{capture=null;}
                yield return null;
            }
            Source(0);Tab(0);Seek(100);
            yield return Shot("at-2s");
            if(!string.IsNullOrEmpty(preview.Linkage.Fault))throw new IOException(preview.Linkage.Fault);
            axis=3;yield return Shot("elbow");axis=5;yield return Shot("wrist");
            bare=true;yield return Shot("zero");bare=false;
            Seek(Array.FindIndex(run.Rows,f=>!f.balanced));yield return Shot("quality");
            quality=1;yield return Shot("missing");quality=2;yield return Shot("lost");quality=0;
            Seek(100);yield return Shot("restored");
            for(int i=0;i<63;i++){
                axis=i/9;metric=i/21;Seek((i*3)%201);
                yield return Shot($"groups-{i:D3}");
            }
            for(int i=0;i<40;i++){
                Seek(i*5);groups=i>=20;inspect=i>=30;mode=i/10;skin=i<30;
                yield return Shot($"layers-{i:D3}");
            }
            skin=true;Tab(1);view=1;Seek(100);
            mode=0;gesture=0;fineHand=false;yield return Shot("skin-original");
            fineHand=true;yield return Shot("skin-refined");
            gesture=8;mode=2;view=5;yield return Shot("saddle-tip");
            mode=0;yield return Shot("saddle-bare");
            gesture=11;view=6;
            foreach(int n in new[]{0,1,2,3}){mode=n;yield return Shot($"model-{n}");}
            view=0;
            for(int z=0;z<6;z++){zones=(H39Mount.Zone)(1<<z);yield return Shot($"zone-{z}");}
            zones=H39Mount.Zone.All;yield return Shot("arm-complete");
            view=6;labels=explode=true;yield return Shot("parts");
            labels=explode=false;mode=2;view=1;
            for(int i=0;i<96;i++){
                gesture=1+i/24;Seek(i%24*8);yield return Shot($"fingers-{i:D3}");
            }
            view=3;
            for(int i=0;i<96;i++){
                gesture=6+i/24;Seek(Mathf.RoundToInt((i%24)*200f/23));yield return Shot($"thumb-{i:D3}");
            }
            Source(2);Tab(1);mode=3;gesture=11;
            using(var log=new StreamWriter(Path.Combine(folder,"two-arms.csv"))){
                log.WriteLine("index,missingSide,leftSource,rightSource,leftNm,rightNm,leftFault,rightFault");
                for(int i=0;i<=80;i++){
                    Seek(Mathf.RoundToInt(i*2.5f));
                    Tracking(i>=48&&i<56?1:i>=64&&i<72?2:0);
                    yield return Shot($"pair-{i:D3}");
                    string Arm(bool left){
                        if(MissingSide==(left?1:2))return "";
                        var f=left?LeftRun.Rows[LeftTick]:run.Rows[RightTick];
                        return f.required_nm[3].ToString("R",System.Globalization.CultureInfo.InvariantCulture);
                    }
                    log.WriteLine($"{index},{MissingSide},{LeftTick},{RightTick},{Arm(true)},{Arm(false)},{partner.Linkage.Fault},{preview.Linkage.Fault}");
                }
            }
            Source(2);Tab(0);
            for(int i=0;i<42;i++){Seek(i*4);yield return Shot($"both-{i:D3}");}
            Source(0);Tab(0);axis=0;metric=0;
            for(int i=0;i<50;i++){Seek(i*4);yield return Shot($"arm-{i:D3}");}
            Seek(100);bare=false;yield return Shot("support");bare=true;yield return Shot("without");bare=false;
            var saved=Export();Debug.Log("[Arm7] fixed shoulder export "+saved);
            Tab(2);Compare(1);
            for(int k=0;k<4;k++){policy=k;Seek(Math.Min(235,Count-1));yield return Shot("policy-"+k);}
            policy=3;
            for(int i=0;i<56;i++){Seek(i*10);yield return Shot($"flow-{i:D3}");}
            int contact=trial.paths[policy].FindIndex(p=>p.pads!=0);
            if(contact>=0){
                Seek(contact);padMarks=false;yield return Shot("pads-off");
                padMarks=true;yield return Shot("pads-on");padMarks=false;
            }
            Seek(225);yield return Shot("v2");Debug.Log("[Arm7] trial export "+Export());
            Debug.Log("[Arm7] film complete");Application.Quit(0);
        }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void QuickStart()
        {
            var args=Environment.GetCommandLineArgs();
            if(!args.Contains("-arm7"))return;
            var desk=FindObjectOfType<UnifiedDesk>();if(!desk)return;
            Application.runInBackground=true;
            desk.StartCoroutine(Launch(desk,args));
        }
        static IEnumerator Launch(UnifiedDesk desk,string[] args)
        {
            // Initial focus and sceneLoaded notifications precede the independent review session.
            for(int i=0;i<4;i++)yield return null;
            desk.OpenDual(1);
            var board=desk.Panel.OpenArm7();
            Debug.Log("[Arm7] EX02 ready "+board.run.SourceHash+" / "+desk.revision);
            int n=Array.IndexOf(args,"-arm7Film");
            if(n>=0&&n+1<args.Length)yield return desk.StartCoroutine(board.Film(args[n+1]));
        }
#endif
    }
}
