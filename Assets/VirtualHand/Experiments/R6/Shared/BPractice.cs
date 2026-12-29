using System;
using System.IO;
using UnityEngine;

namespace Neuralife.Integration
{
    // All writes below are local evidence. EX06 reads a finished comparison only.
    public sealed class BPractice
    {
        readonly DualPanel p;
        readonly BView view=new BView();
        BFit fit=new BFit();
        BCup.Comparison pair;
        DualPanel.Snapshot record;
        BCup a,b;
        BCup.Tick x,y;
        bool active,play,need=true;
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
        public static string SaveCapture(DualPanel.Snapshot doc){
            if(!doc.sealedPath||doc.stopped||doc.missing||doc.page!=0)return "";
            string path=NewFile(".capture.json");
            File.WriteAllText(path,JsonUtility.ToJson(doc));
            return path;
        }
        public BPractice(DualPanel parent){p=parent;}
        public void Stop(){active=play=false;record=null;}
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
            a=new BCup(fit,strength,false);b=new BCup(fit,strength,true);x=y=null;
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
            var data=BCup.Compare(File.ReadAllBytes(path),fit,strength,p.State.revision);
            var target=NewFile(".pair.json");
            File.WriteAllText(target,JsonUtility.ToJson(data));
            Load(target);
            if(pair.sha256!=data.sha256)throw new IOException("记录摘要不符");
        }
        void Load(string path){
            var data=JsonUtility.FromJson<BCup.Comparison>(File.ReadAllText(path));
            if(data==null||data.schema!="joint-cup/1"||data.need.Count==0||data.none.Count==0||
                data.sha256.Length!=64)throw new IOException("无效对照");
            data.fit.Check();
            pair=data;view.Reset();Seek(0);message=path;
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
            m.strap=.58f;m.brace=.025f;m.returning=false;m.follow=true;
            return n;
        }
        void Extra(){
            GUILayout.BeginHorizontal();
            config=GUILayout.TextField(config,GUILayout.MinWidth(250));
            if(GUILayout.Button("载入 static.csv 配置编号")){
                frame=Configuration(config,fit,p.State.controls);
                glove=false;priorSize=fit.size;p.State.side=fit.side;calibrated="";view.Reset();
            }
            GUILayout.EndHorizontal();
            glove=GUILayout.Toggle(glove,"ZRH300 虚拟五指 · 无设备读写 · 节段为推断");
            if(!glove)return;
            hypothesis=GUILayout.Toolbar(hypothesis,new[]{"等弯曲","近端先行","不同回程"});
            GUILayout.BeginHorizontal();
            reverse=GUILayout.Toggle(reverse,"回程");drop=GUILayout.Toggle(drop,"单指缺测");
            mirror=GUILayout.Toggle(mirror,"镜像示范");GUILayout.EndHorizontal();
            if(drop){GUILayout.Label("缺测 · 暂停估计 · 不作为张开");return;}
            latency=BView.Slider("滞后时间 s",latency,.01f,.5f);
            cross=BView.Slider("邻指串扰",cross,0,.3f);
            for(int j=0;j<5;j++)fingers[j]=BView.Slider("拇食中环小"[j]+"  目标 / "+lagged[j].ToString("F2"),fingers[j],0,1);
        }
        void Profile(bool details){
            int old=fit.side;
            fit.side=GUILayout.Toolbar(fit.side,new[]{"右手","左手"});
            int size=GUILayout.Toolbar(fit.size,new[]{"S","M","L"});
            if(size!=priorSize||old!=fit.side){fit.Resize(size);priorSize=size;calibrated="";view.Reset();}
            p.State.side=fit.side;
            if(details){
                fit.mechanism=GUILayout.Toolbar(fit.mechanism,new[]{"连杆","腱索","纯采集"});
                GUILayout.BeginHorizontal();
                fit.follow=GUILayout.Toggle(fit.follow,"随动导向");
                fit.returning=GUILayout.Toggle(fit.returning,"回程差");
                if(GUILayout.Button("清除首碰"))view.Reset();
                GUILayout.EndHorizontal();
                Extra();
                float Mm(string label,float v,float low,float high)=>.001f*BView.Slider(label,v*1000,low,high);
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
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("新使用者")){fit.subject=Guid.NewGuid().ToString("N");calibrated="";}
            if(GUILayout.Button("保存装配")){
                fit.Check();message=NewFile(".fit.json");File.WriteAllText(message,JsonUtility.ToJson(fit));
            }
            if(GUILayout.Button("读回装配")){
                var next=JsonUtility.FromJson<BFit>(File.ReadAllText(Latest(".fit.json")));
                next.Check();fit=next;p.State.side=fit.side;priorSize=fit.size;calibrated="";view.Reset();
            }
            if(GUILayout.Button(Valid?"已标定":"确认本次标定")){fit.Check();calibrated=JsonUtility.ToJson(fit);}
            GUILayout.EndHorizontal();
        }
        void Show(BCup.Tick t,string title){
            if(t==null)return;
            string Mask(int mask){
                string s="";for(int j=0;j<5;j++)if((mask&(1<<j))!=0)s+="拇食中环小"[j];
                return s.Length>0?s:"无";
            }
            GUILayout.BeginVertical(GUI.skin.box,GUILayout.Width(381));
            GUILayout.Label($"{title}    {t.ms} ms    {BCup.Stages[t.phase]}    {(t.complete?"代理完成":t.fault)}");
            GUILayout.Label($"支撑 {Mask(t.pads)}    丢失 {Mask(t.lost)}    抓次 {t.holdId}    主动张手 {(t.open?"是":"否")}");
            GUILayout.Label($"离桌 {t.item.y*1000:F1} mm    滑移 {1000*t.slip:F1} mm    稳定 {t.settled} ms    {t.reason}");
            GUILayout.EndVertical();
        }
        void Replay(){
            GUILayout.Label($"只读 · {pair.revision} · {pair.sourceSession} · {pair.strength:F2}");
            GUILayout.Label($"SHA-256  {pair.sha256}    首差 {pair.first} ms    首错 {pair.failure} ms");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(play?"暂停":"播放"))play=!play;
            if(GUILayout.Button("前一帧"))Seek(cursor-1);
            if(GUILayout.Button("后一帧"))Seek(cursor+1);
            if(GUILayout.Button("速度 "+speed+"×"))speed=speed==1?.25f:1;
            if(GUILayout.Button("首差")&&pair.first>=0)Seek(pair.first/10);
            if(GUILayout.Button("首错")&&pair.failure>=0)Seek(pair.failure/10);
            GUILayout.EndHorizontal();
            int next=Mathf.RoundToInt(BView.Slider("仿真步 10 ms",cursor,0,End,"F0"));
            if(next!=cursor)Seek(next);
            x=pair.none[Math.Min(cursor,pair.none.Count-1)];
            y=pair.need[Math.Min(cursor,pair.need.Count-1)];
        }
        public bool Draw(){
            if(p.Page!=1&&p.Page!=2&&p.Page!=5)return false;
            if(GUILayout.Button(Visible?"返回原入口 · 保留旧例":"专项  /  "+(p.Page==1?"三维装配与逐关节":p.Page==2?"手动仿真与重算":"载入本机同源对照"))){
                Stop();Visible=!Visible;
                if(p.Playing)p.Toggle();
            }
            if(!Visible)return false;
            GUILayout.Label("joint-cup/1   ·   逐关节   ·   解析接触代理   ·   原生抓取未测   ·   无实体输出");
            try{
                if(p.Page==5){
                    if(GUILayout.Button("载入最近一次重算 · 只读"))Load(Latest(".pair.json"));
                }else if(!active){
                    Profile(p.Page==1);
                    if(p.Page==2){
                        strength=BView.Slider("合成强度",strength,0,1);
                        GUILayout.BeginHorizontal();
                        if(GUILayout.Button("开始手动仿真"))Begin();
                        if(GUILayout.Button("重算最近 EX01 / EX03 输入"))Recompute(Latest(".capture.json"));
                        GUILayout.EndHorizontal();
                    }
                }else if(GUILayout.Button("结束记录 · 重算本次输入"))Finish();
                GUILayout.Label(message);
                if(pair!=null&&!active)Replay();
                if(active||pair!=null){
                    GUILayout.BeginHorizontal();Show(x,"无助力");Show(y,"按需");GUILayout.EndHorizontal();
                    need=GUILayout.Toolbar(need?1:0,new[]{"显示无助力","显示按需"})==1;
                }
                var t=need?y:x;
                if(t!=null)view.Inspect(pair!=null?pair.fit:fit,t.q,t.hand,t.wrist,t.item,t.ms/10);
                else if(p.Page!=5 && !(glove&&drop)){
                    var preview=fit;
                    if(glove&&mirror){preview=JsonUtility.FromJson<BFit>(JsonUtility.ToJson(fit));preview.side=1-fit.side;}
                    view.Inspect(preview,p.State.controls,new Vector3(p.Wrist[0],p.Wrist[1],p.Wrist[2]),
                        Quaternion.Euler(view.Euler),Vector3.zero,frame);
                }
                if(p.Page!=5&&pair==null&&!glove){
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
