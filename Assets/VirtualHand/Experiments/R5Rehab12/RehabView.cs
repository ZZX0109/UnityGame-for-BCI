using System;
using System.IO;
using UnityEngine;

namespace Neuralife.Rehab
{
    // No scene asset, input setting or global physics setting is changed.
    public sealed partial class RehabView : MonoBehaviour
    {
        public string module="M02";
        public Lab Current { get; private set; }
        public bool SaveReports=true;
        string session, file, warn="", last="";
        int trial, cursor;
        string[] playlist;
        double due, began;
        Font font;
        Texture2D circle;
        readonly Canvas canvas=new Canvas();
        double Now => Time.realtimeSinceStartupAsDouble;
        void Start()
        {
            session=Guid.NewGuid().ToString("N");
            file=Path.Combine(Application.persistentDataPath,"R5-"+session+".jsonl");
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","Noto Sans CJK SC","PingFang SC","Droid Sans Fallback"},22);
            if (!font) font=Resources.Load<Font>("Fonts/RehabUiSC");
            circle=new Texture2D(64,64);
            for(int i=0;i<64;i++) for(int j=0;j<64;j++)
                circle.SetPixel(i,j,new Color(1,1,1,Mathf.Clamp01(32-Vector2.Distance(new Vector2(i,j),new Vector2(31.5f,31.5f)))));
            circle.Apply();
            ResetTrial();
        }
        public void ResetTrial()
        {
            if(Current!=null && !Current.Done && !Current.Locked) Send("exit");
            playlist=null; trial++; began=Now;
            if (pedals!=null && module!="M01") ReleasePedals();
            unavailable=false;
            Current=Catalog.All[module](); last=""; ResetDevice();
        }
        partial void ResetDevice();
        partial void AfterInput();
        partial void AdapterTick();
        partial void ExtraUI();
        public void Send(string key)
        {
            if(Current==null || Current.Done || Current.Locked) return;
            Current.Frame=Time.frameCount;
            Current.ProcessMs=(int)((Now-began)*1000);
            Current.Step(key,Current.Playback?Current.Time+100:Math.Max(Current.Time,Current.ProcessMs.Value));
            Log();
        }
        public int ElapsedMs=>(int)((Now-began)*1000);
        public void RecordSample()
        {
            Current.Frame=Time.frameCount;Current.ProcessMs=ElapsedMs;Log();
        }
        void Log()
        {
            last=Current.Event+"  "+Current.Reason;
            AfterInput();
            if(Current.Locked || Current.Done) playlist=null;
            if(!SaveReports) return;
            try { File.AppendAllText(file,Current.Json(session,trial)+"\n"); }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
            { warn="日志未保存 / "+ex.GetType().Name; SaveReports=false; }
        }
        void Play(bool example)
        {
            ResetTrial(); Current.Playback=true; playlist=Catalog.Keys(example?Current.Demo:Current.Fault); cursor=0; due=Now;
        }
        void OnApplicationFocus(bool focus) { if (!focus && Current!=null) Send("loss"); }
        void OnDisable() { ReleaseHands(); ReleasePedals(); if(Current!=null) Send("exit"); }
        void OnDestroy() { if(circle) Destroy(circle); ReleaseDevice(); }
        void Update()
        {
            if(Current==null || Current.Locked || Current.Done) return;
            if(Input.GetKeyDown(KeyCode.Escape)) { Send("stop");return; }
            if(playlist!=null && Now>=due)
            {
                string next=playlist[cursor++];
                if(cursor>=playlist.Length) playlist=null;
                due=Now+(Current.Condition=="slow" || Current.Condition=="replay"?.95:.45); Send(next); return;
            }
            if(playlist==null && !Current.Playback) AdapterTick();
        }
        static Color ColorOf(string hex) => ColorUtility.TryParseHtmlString("#"+hex,out var color)?color:Color.white;
        static void RectFill(Rect rect,string color,Texture2D tex=null)
        {
            Color old=GUI.color; GUI.color=ColorOf(color);
            GUI.DrawTexture(rect,tex?tex:Texture2D.whiteTexture);
            GUI.color=old;
        }
        GUIStyle label,button;
        void Text(float x,float y,string value,string color=Canvas.White,int size=18,float width=760)
        {
            label.fontSize=size; label.normal.textColor=ColorOf(color);
            GUI.Label(new Rect(x,y,width,size+12),value,label);
        }
        void Paint(Canvas.Mark m)
        {
            float x=(float)m.X+24,y=(float)m.Y+104,w=(float)m.W,h=(float)m.H;
            switch(m.Type)
            {
                case "box": RectFill(new Rect(x,y,w,h),m.Tint);break;
                case "dot": RectFill(new Rect(x-w,y-w,2*w,2*w),m.Tint,circle);break;
                case "text": Text(x,y,m.Text,m.Tint,(int)m.Size,824-x);break;
                case "hand": PaintHand(m,x,y);break;
                case "line":
                    var original=GUI.matrix;
                    Vector2 v=new Vector2(w+24-x,h+104-y);
                    // Keep the line in canvas coordinates, including nested
                    // diagram scales. RotateAroundPivot uses a screen pivot.
                    if (v.sqrMagnitude < .000001f) break;
                    try
                    {
                        GUI.matrix=original * Matrix4x4.TRS(new Vector3(x,y,0),
                            Quaternion.AngleAxis(Mathf.Atan2(v.y,v.x)*Mathf.Rad2Deg,Vector3.forward),Vector3.one);
                        RectFill(new Rect(0,-(float)m.Size/2,v.magnitude,(float)m.Size),m.Tint);
                    }
                    finally { GUI.matrix=original; }
                    break;
            }
        }
        void OnGUI()
        {
            if(Current==null) return;
            if(label==null)
            {
                label=new GUIStyle(GUI.skin.label){font=font,wordWrap=false,clipping=TextClipping.Clip};
                button=new GUIStyle(GUI.skin.button){font=font,fontSize=18};
            }
            var old=GUI.matrix;
            float scale=Math.Min(Screen.width/1200f,Screen.height/720f);
            GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1200*scale)/2,(Screen.height-720*scale)/2,0),Quaternion.identity,Vector3.one*scale);
            RectFill(new Rect(0,0,1200,720),"091622");
            RectFill(new Rect(24,104,800,440),"112639");
            Text(24,16,Current.Id+"    "+Current.Title,Canvas.White,30);
            Text(24,60,"R5    /    "+Current.Source+"    /    "+Current.Condition+"    /    "+Current.State+"    #"+trial,Canvas.Mint);
            Text(850,22,"操作    /    模拟研究",Canvas.Gold,24,330);
            canvas.Items.Clear(); BeginHands(Event.current.type==EventType.Repaint); Current.Draw(canvas);
            if (!(Current is Pedals p) || !DrawPedals(p))
                foreach(var mark in canvas.Items) Paint(mark);
            Text(24,562,last,Current.Reason==null?Canvas.Mint:Canvas.Red,21);
            Text(24,600,Current.Locked?"已停止 · 复位后才能重新开始":Current.Done?"本轮结束 · 可复位重试":"目标  "+(Current.Target??"—")+"    |    Esc 停止",Canvas.White);
            Text(24,650,warn.Length>0?warn:file,Canvas.Blue,14);
            int i=0;
            GUI.enabled=playlist==null && !Current.Locked && !Current.Done;
            foreach(var item in Current.Controls.Split('|'))
            {
                var pair=item.Split('=');
                if(GUI.Button(new Rect(850+i%3*110,76+i/3*48,104,42),pair[1],button))
                {
                    Send(pair[0]);
                    if(Current is Face && pair[0]=="slow")
                    { playlist=Catalog.Keys(Current.Demo);cursor=0;due=Now+1;Current.Playback=true; }
                }
                i++;
            }
            ExtraUI();
            GUI.enabled=true;
            if(GUI.Button(new Rect(850,556,155,45),"示例",button)) Play(true);
            if(GUI.Button(new Rect(1015,556,155,45),"反例",button)) Play(false);
            if(GUI.Button(new Rect(850,614,102,50),"停止",button)) Send("stop");
            if(GUI.Button(new Rect(960,614,102,50),"复位",button)) ResetTrial();
            if(GUI.Button(new Rect(1070,614,102,50),"退出",button))
            {
                Send("exit");
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying=false;
#else
                Application.Quit();
#endif
            }
            GUI.matrix=old;
        }
    }
}
