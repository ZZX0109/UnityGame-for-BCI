using System;
using System.IO;
using UnityEngine;

namespace Neuralife.Integration
{
    // All writes below are local evidence. EX06 reads a finished comparison only.
    public sealed class BPractice
    {
        public Arm7Desk Board {get;private set;}
        public Arm7Desk OpenArm7(){
            Stop();if(p.Playing)p.Toggle();
            Board=Arm7Desk.Show(p,UnityEngine.Object.FindObjectOfType<UnifiedDesk>());
            return Board;
        }
        BWearPanel wearable;
        BStudy study;
        int example=1,method=2,dwell=60;
        bool experiments;
        byte[] synthetic;
        void WearButton()
        {
            if(GUILayout.Button(wearable?"关闭三维穿戴预览":"打开三维穿戴预览  ·  Elena  /  Hand39",GUILayout.Height(30)))
            {
                if(wearable){wearable.Close();wearable=null;}
                else
                {
                    try{wearable=BWearPanel.Open(p);}
                    catch(Exception ex){message="穿戴资源不可用 · "+ex.Message;}
                }
            }
        }
        void Demo()
        {
            var raw=BWearSample.Capture();
            var original=BCup.Compare(raw,new BFit{subject="B.demo.M"},.55f,"EX03 合成示例");
            verified=pair=BCup.ReadVerified(original,raw);
            synthetic=raw;inputPath="";study=null;view.Reset();Seek(0);
            message="内置合成抓杯 · 只读副本，未覆盖本机记录";
        }
        void Experiments()
        {
            experiments=GUILayout.Toggle(experiments,"助力策略实验  /  独立副本  ·  10 ms 每帧");
            if(!experiments)
            {
                if(study!=null)
                {
                    pair=verified;study=null;play=false;x=y=null;clock=0;cursor=0;
                    if(pair==null&&wearable){wearable.Close();wearable=null;}
                    message=pair==null?"已关闭实验":"已恢复原始对照";
                }
                return;
            }
            example=GUILayout.Toolbar(example,BStudy.Examples);
            dwell=10*Mathf.RoundToInt(BView.Slider("持续落后 ms",dwell,20,300,"F0")/10);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("重算所选合成场景"))
                {study=BStudy.Example(example,dwell);pair=study.View(method);Seek(0);message="只读实验 · 合成输入";}
                GUI.enabled=verified!=null&&synthetic==null&&!p.State.stopped;
                if(GUILayout.Button("重算已核对的本机输入"))
                {study=BStudy.FromVerified(verified,File.ReadAllBytes(inputPath),dwell);pair=study.View(method);Seek(0);message="只读实验 · 本机输入";}
                GUI.enabled=!p.State.stopped;
            }
            if(study==null)return;
            GUILayout.Label($"{study.Sample}   ·   已计算 {study.Dwell} ms   ·   标定 {study.FitHash.Substring(0,12)}   ·   右侧为选择的策略");
            GUILayout.Label("策略          首入 / 首退帧       助力 / 限速 ms    腕位峰差       丢指帧数（含张手）       结果");
            for(int k=0;k<3;k++)
            {
                var a=study.measures[k];
                GUILayout.Label($"{BStudy.Methods[k]}      {a.enter} / {a.exit}           {a.totalMs} / {a.limitMs}          {a.peakMm:F2} mm            {a.losses}             {a.outcome}");
            }
            int next=GUILayout.Toolbar(need?method:0,BStudy.Methods);
            if(next!=(need?method:0))
            {
                need=next>0;
                if(need){method=next;pair=study.View(method);}
                Seek(cursor);
            }
            using(new GUILayout.HorizontalScope())
            {
                var s=study.measures[method];
                GUILayout.Label($"同源 {study.Hash.Substring(0,10)}   ·   {BStudy.Methods[method]}   /   {cursor} 帧");
                if(GUILayout.Button(s.enter<0?"未介入":"首入 "+s.enter)&&s.enter>=0)Seek(s.enter);
                if(GUILayout.Button(s.exit<0?"无首退":"首退 "+s.exit)&&s.exit>=0)Seek(s.exit);
            }
        }
        readonly DualPanel p;
        readonly BView view=new BView();
        BFit fit=new BFit();
        BCup.Comparison pair;
        DualPanel.Snapshot record;
        BCup a,b;
        BCup.Tick x,y;
        bool active,play,need=true,observe;
        string inputPath="";
        BCup.Comparison verified;
        int faultMode;
        int cursor,simMs,frame,priorSize=1;
        float strength=.55f,speed=1;
        double clock;
        string message="",calibrated="";
        string config="";
        int hypothesis;
        readonly float[] fingers=new float[5],lagged=new float[5];
        float latency=.15f,cross;
        bool glove,drop,reverse,mirror;
        public bool Visible{get;private set;}
        static string Folder=>Path.Combine(Application.persistentDataPath,"NeuralifeDual","B");
        static string NewFile(string suffix){
            Directory.CreateDirectory(Folder);
            return Path.Combine(Folder,DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff")+"-"+Guid.NewGuid().ToString("N")+suffix);
        }
        static string Latest(string suffix){
            if(!Directory.Exists(Folder))throw new IOException("暂无已保存的记录");
            var list=Directory.GetFiles(Folder,"*"+suffix);Array.Sort(list,StringComparer.Ordinal);
            if(list.Length==0)throw new IOException("暂无 "+suffix);
            return list[list.Length-1];
        }
        public static string SaveCapture(DualPanel.Snapshot doc,byte[] original=null){
            if(!doc.sealedPath||doc.stopped||doc.missing||doc.page!=0)return "";
            string path=NewFile(".capture.json");
            File.WriteAllBytes(path,original??System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(doc)));
            return path;
        }
        public BPractice(DualPanel parent){p=parent;}
        public void Stop(){
            if(Board){Board.Close();Board=null;}
            active=play=false;record=null;
            if(wearable){wearable.Close();wearable=null;}
        }
        public void WristRotation(){
            view.Euler.x=BView.Slider("腕 X °",view.Euler.x,-90,90);
            view.Euler.y=BView.Slider("腕 Y °",view.Euler.y,-90,90);
            view.Euler.z=BView.Slider("腕 Z °",view.Euler.z,-90,90);
        }
        public void Rotation(DualPanel.InputRow row){
            var q=Quaternion.Euler(view.Euler);row.rotation=new[]{q.x,q.y,q.z,q.w};
        }
        public void Advance(float seconds){
            if(!Visible||p.State.stopped)return;
            if(!(seconds>=0&&seconds<=float.MaxValue)){p.Stop();return;}
            if(p.Page==1&&glove&&!drop){
                float k=1-Mathf.Exp(-Mathf.Max(0,seconds)/Mathf.Max(.01f,latency));
                for(int j=0;j<5;j++){
                    float goal=Mathf.Lerp(fingers[j],fingers[(j+4)%5],cross)+fit.sensor;
                    lagged[j]=Mathf.Lerp(lagged[j],Mathf.Clamp01(goal),k);
                }
                BHandRig.Glove(lagged,p.State.controls,hypothesis,reverse);
            }
            if(active){
                if(!(seconds>=0 && seconds<=.25f)){Stop();message="接收间断 · 此次不能计分";return;}
                clock+=seconds*1000;
                int now=(int)clock;
                var rows=record.recorded;
                if(now>60000){Finish();return;}
                if(now-rows[rows.Count-1].ms>=25)rows.Add(Input(now));
                try{
                    while(simMs<=now){
                        int index=rows.Count-1;
                        if(rows[index].ms>simMs)index--;
                        if(x==null||x.fault=="")x=a.Step(rows[index],simMs);
                        if(y==null||y.fault=="")y=b.Step(rows[index],simMs);
                        simMs+=10;
                    }
                }catch(Exception e){Stop();message=e.Message;}
            }else if(play && pair!=null){
                clock+=seconds*1000*speed;
                cursor=Math.Min((int)clock/10,End);
                if(cursor==End)play=false;
            }
        }
        DualPanel.InputRow Input(int now){
            var c=p.State.controls;
            var row=new DualPanel.InputRow{ms=now,seq=record.recorded.Count,side=fit.side,
                wrist=(float[])p.Wrist.Clone(),controls=(float[])c.Clone(),
                command=Mathf.Max(c[0],c[4],c[8],c[12],c[16])>.05f?"CLOSE":"OPEN"};
            Rotation(row);return row;
        }
        void Begin(){
            if(!Valid)throw new InvalidDataException("请重新标定");
            simMs=0;clock=0;active=true;play=false;pair=null;view.Reset();
            record=new DualPanel.Snapshot{session=Guid.NewGuid().ToString("N"),page=0,
                revision=p.State.revision,source="EX03.manual",side=fit.side};
            record.recorded.Add(Input(0));
            a=new BCup(fit,strength,false);b=new BCup(fit,strength,true,observe);x=y=null;
        }
        void Finish(){
            active=false;
            try{
                if(record.recorded.Count<2)throw new IOException("记录过短");
                record.sealedPath=true;Recompute(SaveCapture(record));
            }catch(Exception e){message=e.Message;}
        }
        void Recompute(string path){
            if(!Valid)throw new InvalidDataException("请先核对手侧并标定");
            var data=BCup.Compare(File.ReadAllBytes(path),fit,strength,p.State.revision,observe);
            data.inputName=Path.GetFileName(path);
            var target=NewFile(".pair.json");
            File.WriteAllText(target,JsonUtility.ToJson(data));
            Load(target);
            if(pair.sha256!=data.sha256)throw new IOException("记录摘要不符");
        }
        void Load(string path){
            var data=JsonUtility.FromJson<BCup.Comparison>(File.ReadAllText(path));
            if(data==null||data.schema!="joint-cup/1"||string.IsNullOrEmpty(data.sha256))
                throw new IOException("无效对照");
            string capture=null;
            if(!string.IsNullOrEmpty(data.inputName)){
                if(Path.GetFileName(data.inputName)!=data.inputName ||
                    !data.inputName.EndsWith(".capture.json",StringComparison.Ordinal))
                    throw new InvalidDataException("无效输入文件名");
                capture=Path.Combine(Folder,data.inputName);
            }else{
                foreach(var candidate in Directory.GetFiles(Folder,"*.capture.json"))
                    if(BCup.Digest(File.ReadAllBytes(candidate))==data.sha256){capture=candidate;break;}
            }
            if(capture==null)throw new IOException("缺少匹配的原始采样，未载入");
            var replay=BCup.ReadVerified(data,File.ReadAllBytes(capture));
            inputPath=capture;synthetic=null;study=null;
            verified=pair=replay;view.Reset();Seek(0);
            message="已核对原始输入并独立重算 · "+path;
        }
        void FaultPanel(){
            if(verified==null)return;
            faultMode=GUILayout.Toolbar(faultMode,new[]{"断流超时","错侧","主动停止","失去动力"});
            if(GUILayout.Button("在当前帧注入 · 独立副本")){
                var copy=BCup.ReadVerified(verified,synthetic??File.ReadAllBytes(inputPath));
                BCup.Interrupt(copy,cursor,faultMode);
                pair=copy;Seek(cursor);
                message="故障副本 · 停后新请求 0 · 不计完成 · 停后物体轨迹仅掉电时作自由落体估计";
            }
            if(GUILayout.Button("恢复原始对照")){pair=verified;Seek(0);message="已恢复已核对输入";}
        }
        int End=>Math.Max(pair.none.Count,pair.need.Count)-1;
        void Seek(int n){play=false;cursor=Mathf.Clamp(n,0,End);clock=cursor*10;}
        bool Valid=>calibrated==JsonUtility.ToJson(fit);
        public static int Configuration(string key,BFit m,float[] q){
            // Match b_fit.static.csv identifiers, including the signed tilt.
            var match=System.Text.RegularExpressions.Regex.Match(key.Trim(),
                @"^(right|left)-([SML])-(link|tendon|capture)-([A-Za-z_]+)-([+-][03])-([+-]0[.]0[04])$");
            if(!match.Success)throw new ArgumentException("请粘贴 static.csv 首列 ID");
            string Part(int i)=>match.Groups[i].Value;
            int n=Array.IndexOf(new[]{"open","half","fist","cylinder","opposition","lateral","pinch","index",
                "extend_Thumb","extend_Index","extend_Middle","extend_Ring","extend_Little"},Part(4));
            BHandRig.Gesture(n,q);
            m.side=Part(1)=="right"?0:1;m.Resize("SML".IndexOf(Part(2)));
            m.mechanism=Array.IndexOf(new[]{"link","tendon","capture"},Part(3));
            m.shift=int.Parse(Part(5))*.001f;
            m.tilt=float.Parse(Part(6),System.Globalization.CultureInfo.InvariantCulture);
            m.height=m.mechanism==1?.016f:.012f;m.plateY=0;m.thumb=.024f;
            m.sensor=0;m.strap=.58f;m.brace=.025f;m.returning=false;m.follow=true;
            return n;
        }
        void Extra(){
            using(new GUILayout.HorizontalScope()){
            config=GUILayout.TextField(config,GUILayout.MinWidth(250));
            if(GUILayout.Button("载入 static.csv 配置编号")){
                frame=Configuration(config,fit,p.State.controls);
                Array.Clear(fingers,0,5);Array.Clear(lagged,0,5);
                glove=false;priorSize=fit.size;p.State.side=fit.side;calibrated="";view.Reset();
            }
            }
            glove=GUILayout.Toggle(glove,"ZRH300 虚拟五指 · 无设备读写 · 节段为推断");
            if(!glove)return;
            hypothesis=GUILayout.Toolbar(hypothesis,new[]{"等弯曲","近端先行","不同回程"});
            using(new GUILayout.HorizontalScope()){
            reverse=GUILayout.Toggle(reverse,"回程");drop=GUILayout.Toggle(drop,"单指缺测");
            mirror=GUILayout.Toggle(mirror,"镜像示范");}
            if(drop){GUILayout.Label("缺测 · 暂停估计 · 不作为张开");return;}
            latency=BView.Slider("滞后时间 s",latency,.01f,.5f);
            cross=BView.Slider("邻指串扰",cross,0,.3f);
            for(int j=0;j<5;j++)fingers[j]=BView.Slider("拇食中环小"[j]+"  目标 / "+lagged[j].ToString("F2"),fingers[j],0,1);
        }
        void ClearGlove(){
            Array.Clear(fingers,0,5);Array.Clear(lagged,0,5);
            p.Template(0);glove=false;drop=false;
        }
        void Profile(bool details){
            int old=fit.side;
            fit.side=GUILayout.Toolbar(fit.side,new[]{"右手","左手"});
            int size=GUILayout.Toolbar(fit.size,new[]{"S","M","L"});
            if(size!=priorSize||old!=fit.side){ClearGlove();fit.Resize(size);priorSize=size;calibrated="";view.Reset();}
            p.State.side=fit.side;
            if(details){
                fit.mechanism=GUILayout.Toolbar(fit.mechanism,new[]{"连杆","腱索","纯采集"});
                using(new GUILayout.HorizontalScope()){
                fit.follow=GUILayout.Toggle(fit.follow,"随动导向");
                fit.returning=GUILayout.Toggle(fit.returning,"回程差");
                if(GUILayout.Button("清除首碰"))view.Reset();
                }
                Extra();
                float Mm(string label,float v,float low,float high)=>.001f*BView.Slider(label,v*1000,low,high);
                if(GUILayout.Button("装配对照 · 背板 −7 mm / 导向 20 mm（需另行校准）")){
                    fit.plateY=-.007f;fit.height=.020f;fit.follow=true;calibrated="";view.Reset();
                }
                fit.shift=Mm("横移 mm",fit.shift,-35,35);
                fit.tilt=BView.Slider("倾角 rad",fit.tilt,-.45f,.45f,"F3");
                fit.height=Mm("导向 mm",fit.height,0,40);
                fit.strap=BView.Slider("绑点比例",fit.strap,.25f,.9f);
                fit.thumb=Mm("拇指基座 mm",fit.thumb,12,40);
                fit.upper=Mm("上臂 mm",fit.upper,245,331);
                fit.forearm=Mm("前臂 mm",fit.forearm,223,302);
                fit.shoulderY=Mm("肩高 mm",fit.shoulderY,-300,300);
                fit.plateY=Mm("掌背板 mm",fit.plateY,-40,40);
                fit.brace=Mm("腕托 mm",fit.brace,10,40);
                fit.sensor=Mm("传感偏置 mm",fit.sensor,-50,50);
            }
            using(new GUILayout.HorizontalScope()){
            if(GUILayout.Button("新使用者")){ClearGlove();fit.subject=Guid.NewGuid().ToString("N");calibrated="";}
            if(GUILayout.Button("保存装配")){
                fit.Check();message=NewFile(".fit.json");File.WriteAllText(message,JsonUtility.ToJson(fit));
            }
            if(GUILayout.Button("读回装配")){
                var next=JsonUtility.FromJson<BFit>(File.ReadAllText(Latest(".fit.json")));
                next.Check();ClearGlove();fit=next;p.State.side=fit.side;priorSize=fit.size;calibrated="";view.Reset();
            }
            if(GUILayout.Button(Valid?"已标定":"确认本次标定")){fit.Check();calibrated=JsonUtility.ToJson(fit);}
            }
        }
        void Show(BCup.Tick t,string title){
            if(t==null)return;
            string Mask(int mask){
                string s="";for(int j=0;j<5;j++)if((mask&(1<<j))!=0)s+="拇食中环小"[j];
                return s.Length>0?s:"无";
            }
            using(new GUILayout.VerticalScope(GUI.skin.box,GUILayout.Width(381))){
            GUILayout.Label($"{title}    {t.ms} ms    {BCup.Stages[t.phase]}    {(t.complete?"代理完成":t.fault)}");
            GUILayout.Label($"支撑 {Mask(t.pads)}    丢失 {Mask(t.lost)}    抓次 {t.holdId}    主动张手 {(t.open?"是":"否")}");
            GUILayout.Label($"离桌 {t.item.y*1000:F1} mm    滑移 {1000*t.slip:F1} mm    稳定 {t.settled} ms    {t.reason}");
            }
        }
        void Replay(){
            GUILayout.Label($"只读 · {pair.revision} · {pair.sourceSession} · {pair.strength:F2} · {pair.policies}");
            GUILayout.Label($"SHA-256  {pair.sha256}    首差 {pair.first} ms    首错 {pair.failure} ms");
            using(new GUILayout.HorizontalScope()){
            if(GUILayout.Button(play?"暂停":"播放"))play=!play;
            if(GUILayout.Button("前一帧"))Seek(cursor-1);
            if(GUILayout.Button("后一帧"))Seek(cursor+1);
            if(GUILayout.Button("速度 "+speed+"×"))speed=speed==1?.25f:1;
            if(GUILayout.Button("首差")&&pair.first>=0)Seek(pair.first/10);
            if(GUILayout.Button("首错")&&pair.failure>=0)Seek(pair.failure/10);
            }
            int next=Mathf.RoundToInt(BView.Slider("仿真步 10 ms",cursor,0,End,"F0"));
            if(next!=cursor)Seek(next);
            x=pair.none[Math.Min(cursor,pair.none.Count-1)];
            y=pair.need[Math.Min(cursor,pair.need.Count-1)];
        }
        public bool Draw(){
            if(p.Page!=1&&p.Page!=2&&p.Page!=5&&p.Page!=6)return false;
            if((p.Page==1||p.Page==5)&&!p.State.stopped&&GUILayout.Button(p.Page==1?"ARM 7   /   七轴负荷 · 五指装配":"ARM 7   /   四路对照 · AdaptiveV2",GUILayout.Height(38))){
                OpenArm7();return true;
            }
            if(GUILayout.Button(Visible?"返回原入口 · 保留旧例":"专项  /  "+(p.Page==1?"三维装配与逐关节":p.Page==2?"手动仿真与重算":p.Page==6?"故障副本":"载入本机同源对照"))){
                Stop();Visible=!Visible;
                if(p.Playing)p.Toggle();
            }
            if(!Visible)return false;
            GUILayout.Label((study!=null?"B-study/1":"joint-cup/1")+"   ·   逐关节   ·   解析接触代理   ·   原生抓取未测   ·   无实体输出");
            try{
                if(p.Page>=5){
                    using(new GUILayout.HorizontalScope()){
                    if(GUILayout.Button("载入最近一次重算 · 只读"))Load(Latest(".pair.json"));
                    if(GUILayout.Button("内置合成抓杯 · 不覆盖记录"))Demo();
                    }
                    if(p.Page==5&&verified!=null&&!string.IsNullOrEmpty(inputPath)&&synthetic==null&&GUILayout.Button("核验本机采样并打开四路对照")){
                        var trial=ArmTrials.Verified(verified,File.ReadAllBytes(inputPath));
                        OpenArm7().SetVerified(trial);
                    }
                    if(p.Page==5)Experiments();
                    if(p.Page==6&&verified!=null&&GUILayout.Button("跳到双路离桌")){
                        int n=verified.none.FindIndex(t=>t.held&&!t.table&&t.item.y>.025f&&
                            t.ms/10<verified.need.Count&&verified.need[t.ms/10].held&&!verified.need[t.ms/10].table);
                        if(n>=0){pair=verified;Seek(n);}else message="未找到双路有效持杯离桌帧";
                    }
                    if(p.Page==6)FaultPanel();
                }else if(!active){
                    if(p.Page==1){
                        WearButton();
                        if(wearable)wearable.Draw(p.State.controls,Quaternion.Euler(view.Euler),fit.side,false);
                    }
                    Profile(p.Page==1);
                    if(p.Page==2){
                        strength=BView.Slider("合成强度",strength,0,1);
                        observe=GUILayout.Toggle(observe,"附加对照 · 根据上一拍无辅助进展退让（仿真）");
                        using(new GUILayout.HorizontalScope()){
                        if(GUILayout.Button("开始手动仿真"))Begin();
                        if(GUILayout.Button("重算最近 EX01 / EX03 输入"))Recompute(Latest(".capture.json"));
                        }
                    }
                }else if(GUILayout.Button("结束记录 · 重算本次输入"))Finish();
                GUILayout.Label(message);
                if(pair!=null&&!active){
                    Replay();
                    if(p.Page==2&&GUILayout.Button("结束复盘 · 新建试次")){
                        pair=verified=null;x=y=null;play=false;view.Reset();
                    }
                }
                if(active||pair!=null){
                    using(new GUILayout.HorizontalScope()){Show(x,"无助力");Show(y,study!=null?BStudy.Methods[method]:"按需");}
                    if(study==null)need=GUILayout.Toolbar(need?1:0,new[]{"显示无助力","显示按需"})==1;
                }
                var t=need?y:x;
                if(p.Page>=5&&t!=null&&pair!=null){
                    WearButton();
                    if(wearable)
                    {
                        if(t.fault=="timeout"||t.fault=="tracking_lost"||t.fault=="side"||t.fault=="STOP")
                            GUILayout.Label("输入失效 · 已停止显示，回到有效帧后可查看");
                        else wearable.Draw(t.q,t.wrist,pair.fit.side,true);
                    }
                }
                if(t!=null)view.Inspect(pair!=null?pair.fit:fit,t.q,t.hand,t.wrist,t.item,t.ms/10);
                else if(p.Page<5 && !(glove&&drop)){
                    var preview=fit;
                    if(glove&&mirror){preview=JsonUtility.FromJson<BFit>(JsonUtility.ToJson(fit));preview.side=1-fit.side;}
                    view.Inspect(preview,p.State.controls,new Vector3(p.Wrist[0],p.Wrist[1],p.Wrist[2]),
                        Quaternion.Euler(view.Euler),Vector3.zero,frame);
                }
                if(p.Page<5&&pair==null&&!glove){
                    if(p.Page==1){
                        int n=Mathf.RoundToInt(BView.Slider("开合帧",frame,0,40,"F0"));
                        if(n!=frame){frame=n;p.Template(1-Math.Abs(20-frame)/20f);fit.returning=frame>20;}
                    }
                    view.Input(p);
                }
            }catch(Exception e){message=e.Message;GUILayout.Label(e.Message);}
            return true;
        }
    }
}
