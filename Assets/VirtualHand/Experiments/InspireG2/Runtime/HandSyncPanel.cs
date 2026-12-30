using UnityEngine;
using System;
using System.IO;

namespace Neuralife.G2
{
    public partial class HandSyncLab
    {
        static readonly Color cyan=new Color(.28f,.90f,.78f), blue=new Color(.44f,.76f,1),
            gold=new Color(1,.74f,.40f), muted=new Color(.65f,.74f,.82f), bg=new Color(.05f,.094f,.14f);
        static readonly string[] labels={"张手","握拳","捏合","圆柱抓取","故障回放","意图回放","连续调节"};
        static readonly string[] digits={"拇","食","中","环","小"};
        static readonly string[] axes={"MCP","PIP","DIP","侧摆"};
        static readonly string[] thumbAxes={"CMC","MCP","IP","对掌"};
        int finger;
        GUIStyle label,button;
        Font font;
        bool save;
        string saved="";
        static void Fill(Rect r,Color c){GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=Color.white;}
        void Text(float x,float y,string value,int size,Color color,float w=380)
        {
            label.fontSize=size;label.normal.textColor=color;
            GUI.Label(new Rect(x,y,w,30),value,label);
        }
        bool Key(float x,float y,float w,string name,bool on=false)
        {
            Rect r=new Rect(x,y,w,34);
            Fill(r,on?new Color(.08f,.38f,.39f):r.Contains(Event.current.mousePosition)?
                new Color(.18f,.28f,.37f):new Color(.105f,.17f,.24f));
            return GUI.Button(r,name,button);
        }
        void Bars(int lane,float x,float[] values,float[] desired)
        {
            if(values==null)return;
            float width=362f/values.Length;
            float Fraction(int i,float value)=>lane==2?Mathf.InverseLerp(model.lo[i],model.hi[i],value):value;
            for(int i=0;i<values.Length;i++)
            {
                float h=31*Fraction(i,values[i]);
                float left=x+i*width;
                Fill(new Rect(left,513,width-4,31),bg);
                Fill(new Rect(left,544-h,width-4,h),lane==0?blue:lane==1?gold:cyan);
                if(desired!=null)Fill(new Rect(left,543-31*Fraction(i,desired[i]),width-4,2),Color.white);
            }
        }
        static string State(LoadTrace v)=>v.dropped?"掉落":v.released?"已释放":v.lifted?"抬起":v.grip?"稳定持有":
            !v.contact?"未接触":!v.palm_support?"缺掌托":(v.opposed_mask&1)==0?
            (v.thumb_end_contact?"拇指抵端沿":"拇指未对侧"):!v.side_wrap?"侧向支撑不足":"确认支撑中";
        void Lane(int i,float x,string name,string sub,Color accent,float[] values,float[] goal,LoadTrace load)
        {
            Fill(new Rect(x,125,394,483),new Color(.077f,.139f,.197f));
            Fill(new Rect(x,125,394,3),accent);
            Text(x+16,138,name,21,Color.white);
            if(values!=null)
            {
                if(i==2&&!Detailed)Text(x+44,316,"RH5 详细模型未加载 · 仅显示仿真数据",16,gold);
                else GUI.DrawTexture(new Rect(x+29,170,336,336),targets[i]);
                Bars(i,x+18,values,goal);
            }
            else
            {
                Text(x+25,294,Trial.Stopped?"回放停止":Trial.Issue=="channel"?"通道失效 · 已锁存":"捏合不可用",23,gold);
                Text(x+25,334,Trial.Stopped?"请重新开始":Trial.Issue=="channel"?"其余模型仍按统一时钟推进":"五路弯曲缺少独立拇指对掌自由度",16,muted);
            }
            Text(x+16,549,sub,15,accent);
            if(load!=null)
            {
                string slip=!load.slip_mm.HasValue?"—":load.slip_mm.Value.ToString("F2")+" mm";
                Text(x+16,575,$"{(load.geometry_valid?State(load):"几何无效")}    高度 {load.height_mm:F1} mm    滑移 {slip}",15,Color.white);
            }
            else Text(x+16,575,i==0?"拇 → 小指，每指四路":i==1?"图片拟合 · 压力和传感器读回未提供":
                Detailed?"原始网格 · 8 区模拟触觉":"无网格 · 8 区模拟触觉",14,muted);
        }
#if UNITY_STANDALONE && !UNITY_EDITOR
        System.Collections.IEnumerator Start()
        {
            bool views=Array.IndexOf(Environment.GetCommandLineArgs(),"--hs21-views")>=0;
            if(!views && Array.IndexOf(Environment.GetCommandLineArgs(),"--hs03-preview")<0)yield break;
            Application.runInBackground=true;
            Restart(SyncClip.Cylinder);
            Seek(160);
            yield return new WaitForSecondsRealtime(4);
            RenderViews();
            if(views){
                // Offscreen player verification is independent from the IMGUI repaint check.
                bool ok=Detailed && Row.RH.grip && Row.EL.grip;
                try{
                    for(int i=0;i<3;i++)ok &= SaveView(i,"wrap");
                    foreach(string id in new[]{"R09","R10"}){
                        Restart(SyncClip.Replay,sdk:SdkHistory.Read(SourcePath(id),id));
                        while(!Trial.Stopped && Row.EL?.grip!=true && Trial.Index<LastFrame)Advance();
                        RenderViews();
                        ok &= Row.source=="history" && Row.EL?.grip==true && SaveView(0,id);
                        Debug.Log("HS21 "+id+" "+Row.intent+" tick="+Trial.Index+" held="+Row.EL?.grip);
                        while(!Trial.Stopped && Row.EL?.grip==true && !Row.EL.lifted && Trial.Index<LastFrame)Advance();
                        RenderViews();
                        ok &= Row.EL?.lifted==true && Row.EL.geometry_valid && SaveView(0,id+"-lift");
                        Debug.Log("HS21 "+id+" lift tick="+Trial.Index+" height_mm="+Row.EL?.height_mm);
                        AbortHistory("test_stop");
                    }
                }catch(Exception ex){Debug.LogException(ex);ok=false;}
                Application.Quit(ok?0:4);
                yield break;
            }
            previewRequested=true;
            float deadline=Time.realtimeSinceStartup+12;
            while(!shot && Time.realtimeSinceStartup<deadline)yield return null;
            if(!shot){Application.Quit(3);yield break;}
            string file=Path.Combine(Application.persistentDataPath,"HS03-"+Guid.NewGuid().ToString("N")+".png");
            try{File.WriteAllBytes(file,shot.EncodeToPNG());}
            catch(Exception ex){Debug.LogException(ex);Application.Quit(5);yield break;}
            bool rendered=Array.Exists(shot.GetPixels32(),v=>v.g>150 && v.b>140);
            Destroy(shot);
            Debug.Log("HS03 PREVIEW "+file+" detailed="+Detailed+" held="+Row.RH.grip);
            Application.Quit(rendered && Detailed && Row.RH.grip?0:2);
        }
        bool SaveView(int i,string clip)
        {
            var source=targets[i];
            var tex=new Texture2D(source.width,source.height,TextureFormat.RGB24,false);
            var prev=RenderTexture.active;
            try{
                RenderTexture.active=source;
                tex.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
                tex.Apply();
                var dir=Path.Combine(Application.persistentDataPath,"HS21-"+GetInstanceID());
                Directory.CreateDirectory(dir);
                var file=Path.Combine(dir,clip+"-"+i+"-"+Guid.NewGuid().ToString("N")+".png");
                File.WriteAllBytes(file,tex.EncodeToPNG());
                Debug.Log("HS21 VIEW "+clip+"-"+i+" "+file);
                return Array.FindAll(tex.GetPixels32(),c=>c.r>128 && c.g>70).Length>1000;
            } finally {RenderTexture.active=prev;Destroy(tex);}
        }
#endif
        bool previewRequested;
        Texture2D shot;
        void OnGUI()
        {
            if(Trial==null||Row==null)return;
            if(!previewRequested || Event.current.type!=EventType.Repaint){DrawPanel();return;}
            // Hidden Windows swap chains may be stale. Capture the same IMGUI
            // repaint in a fresh target, without changing the interactive path.
            previewRequested=false;
            var prior=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            GL.PushMatrix();
            try
            {
                RenderTexture.active=rt;
                GL.Clear(true,true,new Color(.035f,.067f,.103f));
                GL.LoadPixelMatrix(0,rt.width,rt.height,0);
                DrawPanel();
                shot=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                shot.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                shot.Apply();
            }
            finally
            {
                RenderTexture.active=prior;
                GL.PopMatrix();
                RenderTexture.ReleaseTemporary(rt);
            }
        }
        string historyError;
        bool checkedPack;
        static string SourcePath(string run)=>Path.GetFullPath(Path.Combine(Application.dataPath,"..","Replays",run+".csv"));
        void LoadPack(string run=null)
        {
            checkedPack=true;
            try{
                var path=SourcePath(run??"R09");
                var history=SdkHistory.Read(path,run??"R09");
                historyError=null;
                if(run==null)history.Dispose();
                else{Restart(SyncClip.Replay,path,false,history);Playing=true;}
            }catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException){
                AbortHistory("invalid_file");
                historyError=ex is InvalidDataException?ex.Message:"文件被占用或不可读";
            }
        }
        void DrawPanel()
        {
            if(label==null)
            {
                font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","PingFang SC","Noto Sans CJK SC","Arial"},18);
                label=new GUIStyle(GUI.skin.label){font=font,alignment=TextAnchor.MiddleLeft,wordWrap=false};
                button=new GUIStyle(label){alignment=TextAnchor.MiddleCenter,fontSize=16};
                button.normal.textColor=button.hover.textColor=button.active.textColor=Color.white;
            }
            if(motorPanel)
            {
                DrawMotorPanel();
                return;
            }
            float scale=Mathf.Min(Screen.width/1280f,Screen.height/800f);
            var matrix=GUI.matrix;
            GUI.matrix=Matrix4x4.TRS(new Vector2((Screen.width-1280*scale)*.5f,(Screen.height-800*scale)*.5f),
                Quaternion.identity,Vector3.one*scale);
            Text(32,16,"NEURALIFE    /    三模型同步实验台",25,Color.white,650);
            if(Key(475,15,233,"BCI 运动控制实验台",true))
            {
                Playing=false;
                AbortHistory("switch");
                EndRecord();
                motorPanel=true;
                motorReady=false;
                motorStatus="选择信号来源和实验任务，点击开始";
                if(Chosen=="preset" && Results==null)PrepareMotor(false);
                GUI.matrix=matrix;
                return;
            }
            Text(757,16,"R3 B    ·    右手    /    40 Hz    ·    离线仿真    ·    实体控制关闭",17,cyan,515);
            for(int i=0;i<labels.Length;i++)
                if(Key(32+i*145,67,135,labels[i],i==(int)Trial.Clip)){Restart((SyncClip)i);Playing=true;}
            if(!(Trial.History!=null&&Trial.Stopped) && Key(1080,67,164,save?"结束记录":"记录后续帧"))ToggleRecord();
            Lane(0,32,"01   Elena","20 路姿态控制  /  0 – 1",blue,Row.elena,Row.elena_goal,Row.EL);
            if(Trial.Clip!=SyncClip.Free){
                if(!checkedPack)LoadPack();
                if(Key(32,721,156,"历史 EEG · R09",Trial.History?.Run=="R09"))LoadPack("R09");
                if(Key(197,721,156,"历史 EEG · R10",Trial.History?.Run=="R10"))LoadPack("R10");
                Text(367,722,historyError==null?"两轮校验通过  ·  S02  /  各 18 条":"两轮停用  ·  "+historyError,15,historyError==null?cyan:gold,692);
                if(Key(1080,721,164,"重新校验"))LoadPack();
            }

            if(Trial.History!=null)
            {
                var h=Trial.History;
                Fill(new Rect(444,125,806,483),bg);
                Text(480,160,"Ofner 2017    /    S02    /    "+h.Run+"    ·    右手",24,Color.white);
                Text(480,216,"公开历史运动想象预测    ·    仅驱动虚拟 Elena",19,blue);
                Text(480,279,"SDK  #"+h.Sequence+"      "+h.SampleMs+" ms      "+h.Command,26,cyan);
                Text(480,351,"100 ms 心跳，最多 2 秒。抓稳后按固定路径抬腕（模拟）。",17,muted);
                Text(480,397,"保持需要先合手。松开或拒判会撤销合手请求。",17,muted);
                Text(480,443,"显示时钟与源采样时间分开。此处不计实时延迟或人员成绩。",17,muted);
                Text(480,512,h.Termination??"SDK 1.0.0   /   history   ·   estimated",18,gold);
                if(!Trial.Stopped && Key(32,628,156,"停止并清空"))AbortHistory("manual_stop");
                Text(205,628,$"演示时钟 {Trial.TimeS:F2} s   /   {h.EndMs*.001:F2} s",18,Color.white);
                Text(32,681,"点 R09 / R10 重新开始，切换上方模式会结束当前会话。",17,muted);
                Text(32,755,saved,15,cyan,1100);
                GUI.matrix=matrix;return;
            }
            Lane(1,444,"02   ZRH300",Trial.Clip==SyncClip.Pinch?"五路模拟 · 无独立对掌，不能验证捏合":WrapMode==3&&Trial.Clip==SyncClip.Cylinder?"辅助预摆位 · 无实测压力及弯曲":"五路模拟 · 无实测压力及弯曲",gold,Row.glove,Row.glove_goal,Row.G);
            Lane(2,856,"03   RH5 DG2","13 主动  +  5 从动推算  /  按关节范围显示",cyan,Row.rh5,Row.rh5_goal,Row.RH);
            if(Key(32,628,106,Playing?"暂停":"播放",Playing))
            {
                if(Trial.Stopped||Trial.Index>=LastFrame && Trial.Clip!=SyncClip.Replay)Restart(Trial.Clip,archivePath,Reviewing);
                Playing=!Playing;
            }
            if(Key(148,628,106,"从头开始")){Restart(Trial.Clip,archivePath,Reviewing);Playing=true;}
            if(Trial.Clip==SyncClip.Free && !Reviewing)
            {
                if(Key(282,628,165,"回放本次调节")){Restart(SyncClip.Free,null,true);Playing=true;}
                Text(462,629,"最多保留 120 秒   ·   切换模式清空临时回放",15,muted,460);
            }
            else
            {
                var cursor=GUI.HorizontalSlider(new Rect(286,640,638,22),Trial.Index,0,Math.Max(1,LastFrame));
                if(Mathf.RoundToInt(cursor)!=Trial.Index){EndRecord();Seek(Mathf.RoundToInt(cursor));}
            }
            Text(955,629,$"{Trial.TimeS:F3} s    #{Trial.Index:D3}     {Trial.Command}",18,Color.white);
            if(Reviewing)Text(32,688,"正在复播手动输入。再次点「连续调节」开始新试次。",17,blue,900);
            else if(Trial.Clip==SyncClip.Free)
            {
                for(int j=0;j<5;j++)if(Key(32+53*j,699,48,digits[j],j==finger))finger=j;
                for(int j=0;j<4;j++)
                {
                    int index=4*finger+j;float x=325+j*237;
                    Text(x,684,(finger==0?thumbAxes:axes)[j]+"   "+InputPose[index].ToString("F2"),15,blue);
                    InputPose[index]=GUI.HorizontalSlider(new Rect(x,722,202,20),InputPose[index],0,1);
                }
            }
            else
            {
                if(Trial.Clip==SyncClip.Cylinder && Key(932,683,304,WrapMode==3?"手套预摆位辅助 · 开":"手套预摆位辅助 · 关",WrapMode==3)){
                    WrapMode=WrapMode==3?2:3;
                    Restart(SyncClip.Cylinder);Playing=true;
                }
                Text(32,688,Trial.Clip==SyncClip.Cylinder?"同规格圆柱  ·  直径 38 mm  /  长 100 mm  /  60 g     各模型独立解算接触、抬起、滑移与释放":
                    Trial.Clip==SyncClip.Fault?"第 72 帧注入手套通道缺失，锁存至重启。第 80 帧拒判，第 96 帧停止。":
                    "选择手势或拖动时间轴对照各模型。连续调节可独立修改每指四路输入。",17,muted,1200);
            }
            Text(32,755,"来源   "+Row.source+"     /     "+Row.quality+"     /     模拟反馈不代表设备测量",15,muted,630);
            Text(664,755,saved,14,cyan,586);
            GUI.matrix=matrix;
        }
        StreamWriter output;
        string recording;
        void WriteFrame()
        {
            if(output==null)return;
            Row.session=recording;
            output.WriteLine(Row.ToLine());
        }
        void ToggleRecord()
        {
            if(save){EndRecord();return;}
            if(Trial.Stopped || Trial.Index>=LastFrame && Trial.Clip!=SyncClip.Replay)
            {Restart(Trial.Clip,archivePath,Reviewing);Playing=true;}
            var dir=Path.Combine(Application.persistentDataPath,"HandSync");
            Directory.CreateDirectory(dir);
            recording=Guid.NewGuid().ToString("N");
            var path=Path.Combine(dir,Trial.Clip+"-"+recording+".sync.ndjson");
            output=File.CreateText(path);
            save=true;WriteFrame();
            saved="记录中  "+Path.GetFileName(path);
            Debug.Log("HS03 "+path);
        }
        void EndRecord()
        {
            if(!save)return;
            output.Dispose();output=null;save=false;
            saved="已保存到 persistentDataPath/HandSync";
        }
    }
}
