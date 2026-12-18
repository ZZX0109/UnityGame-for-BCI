using System.IO;
using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.RehabGlove
{
    public class PressPad : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public Action<bool> change;
        int? owner;
        public void OnPointerDown(PointerEventData e)
        {
            if (!GetComponent<Button>().interactable || owner.HasValue) return;
            owner = e.pointerId;
            change(true);
        }
        public void OnPointerUp(PointerEventData e) { if (e.pointerId == owner) OnDisable(); }
        public void OnPointerExit(PointerEventData e) => OnPointerUp(e);
        void OnDisable()=>Cancel();
        public void Cancel() { owner = null; change?.Invoke(false); }
    }

    public sealed partial class GloveHud
    {
        Font font;
        Transform canvas;
        Sprite rounded;
        static Color Ink => Col("19304A");
        static Color Blue => Col("205AE1");
        static Color Pale => Col("E7EEF9");
        static Color Col(string hex) { ColorUtility.TryParseHtmlString("#" + hex, out var c); return c; }
        Text title, subtitle, status, progress, clock, badge, alert, details, hint, analysis;
        Image ring;
        Text[] fingers = new Text[5];
        Image[] bars = new Image[5];
        GameObject menu, live, results, playback, diagnostics;
        Button taskMode, thumbOnly, slow, modelButton;
        Image rail;
        Text trialView;
        readonly Button[] tasks=new Button[5];
        GameObject dial;
        Button nextTask, nextMode, nextSide, disconnect, pause, hold, other, stopReplay, exportLocation, goal;
        static readonly string[] names = { "握球训练", "单指训练", "拇食指协同", "持杯训练", "双手协作" };
        static readonly string[] modes = { "手动模拟", "标准示范", "自由波形", "镜像目标", "只读设备" };
        static readonly string[] fingersCN = { "拇指", "食指", "中指", "无名指", "小指" };
        static Sprite Shape(bool disc)
        {
            var tex = new Texture2D(96, 96, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < 96; y++) for (int x = 0; x < 96; x++)
            {
                float a = Mathf.Abs(x - 47.5f), b = Mathf.Abs(y - 47.5f);
                float d = new Vector2(a, b).magnitude;
                float alpha = disc ? Mathf.Clamp01(Mathf.Min(47.5f - d, d - 40)) :
                    Mathf.Clamp01(15 - new Vector2(Mathf.Max(0, a - 32), Mathf.Max(0, b - 32)).magnitude);
                tex.SetPixel(x, y, new Color(1, 1, 1, alpha));
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 96, 96), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect, Vector4.one * 16);
        }
        RectTransform Box(Transform parent, string id, float x, float y, float w, float h)
        {
            var r = new GameObject(id, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false); r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h);
            return r;
        }
        Image Panel(Transform p, float x, float y, float w, float h, Color c)
        {
            var im = Box(p, "Surface", x, y, w, h).gameObject.AddComponent<Image>();
            im.sprite = rounded; im.type = Image.Type.Sliced; im.color = c; im.raycastTarget = false;
            return im;
        }
        Text Label(Transform p, string s, float x, float y, float w, float h, int size, Color c, bool center = false)
        {
            var t = Box(p, "Label", x, y, w, h).gameObject.AddComponent<Text>();
            t.font = font; t.text = s; t.fontSize = size; t.color = c; t.raycastTarget = false;
            t.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            t.resizeTextForBestFit = true; t.resizeTextMinSize = Math.Min(13, size); t.resizeTextMaxSize = size;
            return t;
        }
        Button ActionButton(Transform p, string id, string s, float x, float y, float w, float h, Action call, bool main = false)
        {
            var im = Panel(p, x, y, w, h, main ? Blue : Pale);
            im.name = id; im.raycastTarget = true;
            var b = im.gameObject.AddComponent<Button>(); b.targetGraphic = im;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = b.colors; colors.pressedColor = Col("A9C5F2"); b.colors = colors;
            Label(b.transform, s, 4, 0, w - 8, h, main ? 20 : 17, main ? Color.white : Ink, true);
            b.onClick.AddListener(() => call());
            return b;
        }
        GameObject Group(string name) => Box(canvas, name, 0, 0, 1280, 720).gameObject;
        void BuildUI()
        {
            if (!EventSystem.current) new GameObject("Input", typeof(EventSystem), typeof(StandaloneInputModule));
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC" }, 24);
            rounded = Shape(false);
            var c = new GameObject("Practice UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = c.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            canvas = Box(c.transform, "Workspace", 0, 0, 1280, 720);
            var anchor = (RectTransform)canvas;
            anchor.anchorMin = anchor.anchorMax = anchor.pivot = Vector2.one * .5f;
            Panel(canvas, 24, 24, 1232, 66, Color.white);
            Label(canvas, "NEURALIFE", 50, 30, 178, 51, 26, Blue);
            modelButton = ActionButton(canvas, "Model", "模型 · 裸手", 229, 36, 164, 42, ChangeModel);
            badge = Label(canvas, "", 405, 30, 384, 51, 17, Ink, true);
            ActionButton(canvas, "View", "切换视角", 810, 36, 128, 42, stage.View);
            goal = ActionButton(canvas, "Goal", "目标提示", 948, 36, 132, 42, () => stage.Guide = !stage.Guide);
            ActionButton(canvas, "Debug", "数据与标定", 1090, 36, 148, 42, ToggleDiagnostics);
            Panel(canvas, 24, 110, 312, 586, Color.white);
            status = Label(canvas, "", 50, 131, 268, 32, 17, Blue);
            title = Label(canvas, "", 50, 166, 264, 52, 32, Ink);
            subtitle = Label(canvas, "", 50, 222, 260, 66, 18, Ink);
            dial=Group("Dial");
            var circle = Shape(true);
            foreach (var color in new[] { Pale, Blue })
            {
                ring = Panel(dial.transform, 106, 302, 148, 148, color);
                ring.sprite = circle; ring.type = Image.Type.Filled; ring.fillMethod = Image.FillMethod.Radial360;
                ring.fillOrigin = (int)Image.Origin360.Top;
            }
            progress = Label(dial.transform, "", 104, 338, 152, 53, 34, Ink, true);
            clock = Label(dial.transform, "", 104, 388, 152, 32, 15, Ink, true);
            alert = Label(canvas, "", 355, 99, 875, 44, 19, Col("9C381A"), true);
            Panel(canvas, 356, 609, 900, 87, Color.white);
            hint = Label(canvas, "", 380, 619, 852, 36, 20, Ink, true);
            details = Label(canvas, "", 371, 655, 870, 30, 16, Blue, true);

            menu = Group("Prepare");
            var p = menu.transform;
            for(int i=0;i<5;i++)
            {
                int index=i;
                tasks[i]=ActionButton(p,"Task"+i,names[i],48,298+34*i,264,30,()=>{info.task=(Exercise)index;info.contact=false;ResetPage();});
            }
            taskMode=ActionButton(p,"Contact","",48,474,264,44,()=>{info.contact=!info.contact;ResetPage();});
            nextTask=ActionButton(p,"Task","下一项",48,474,264,44,()=>{info.task=(Exercise)(((int)info.task+1)%5);ResetPage();});
            nextMode = ActionButton(p, "Mode", "", 48, 528, 160, 44, () => { info.kind = (InputKind)(((int)info.kind + 1) % (sensor == null ? 4 : 5)); ResetPage(); });
            nextSide = ActionButton(p, "Side", "", 218, 528, 94, 44, () => { info.hand = GloveMirror.Other(info.hand); ResetPage(); });
            ActionButton(p, "Start", "开始训练", 48, 584, 264, 52, Begin, true);
            ActionButton(p, "History", "历史回放", 48, 646, 130, 36, History);
            ActionButton(p, "Example", "合成样例", 186, 646, 126, 36, Example);
            live = Group("Session"); p = live.transform;
            hold = ActionButton(p, "Hold", "按住握合", 48, 472, 264, 58, () => { }, true);
            hold.gameObject.AddComponent<PressPad>().change = x => Pressing = x;
            other = ActionButton(p, "Other", "按住另一侧", 48, 537, 264, 38, () => { });
            other.gameObject.AddComponent<PressPad>().change = x => Second = x;
            disconnect = ActionButton(p, "Link", "模拟断线", 48, 537, 264, 38, ToggleLink);
            thumbOnly=ActionButton(p,"Thumb","仅弯拇指",359,552,149,42,()=>{});
            thumbOnly.gameObject.AddComponent<PressPad>().change=x=>thumbPress=x;
            pause = ActionButton(p, "Pause", "暂停", 48, 584, 126, 42, Pause);
            ActionButton(p, "Reset", "重置", 186, 584, 126, 42, ResetPage);
            ActionButton(p, "End", "结束并查看结果", 48, 638, 264, 42, () => Finish("ended"));
            results = Group("Results"); p = results.transform;
            ActionButton(p, "Export", "导出记录", 48, 472, 130, 43, Export, true);
            exportLocation = ActionButton(p, "Location", "", 186, 472, 126, 43, () => useDesktop = !useDesktop);
            ActionButton(p, "Replay", "回放本次", 48, 525, 264, 43, () => Play(Folder));
            ActionButton(p, "Baseline", "保存基线", 48, 578, 130, 43, () => Compare(true));
            ActionButton(p, "Compare", "前后对比", 186, 578, 126, 43, () => Compare(false));
            ActionButton(p,"Pick","选择基线",48,633,130,47,SelectBaseline);
            ActionButton(p, "Again", "再次训练", 186, 633, 126, 47, ResetPage, true);
            trialView=Label(p,"",375,146,325,245,17,Ink);
            var report=Panel(p,356,151,360,254,new Color(1,1,1,.96f));
            report.transform.SetAsFirstSibling();
            playback = Group("Review"); p = playback.transform;
            stopReplay = ActionButton(p, "StopReplay", "暂停", 48, 480, 126, 45, Pause);
            ActionButton(p, "Restart", "重播", 186, 480, 126, 45, () => Play(Folder));
            ActionButton(p, "Previous", "历史记录", 48, 538, 126, 45, History);
            ActionButton(p, "NextExample", "下一样例", 186, 538, 126, 45, Example);
            slow=ActionButton(p,"Speed","慢放",48,590,126,40,()=>speed=speed==1?.5f:1);
            ActionButton(p,"GoGap","跳到中断",186,590,126,40,JumpGap);
            Panel(p,385,596,840,6,Col("CAD9ED"));
            rail=Panel(p,385,596,0,6,Blue);
            ActionButton(p, "Back", "返回训练", 48, 639, 264, 42, ResetPage, true);

            diagnostics = Group("Data"); p = diagnostics.transform;
            Panel(p, 960, 120, 296, 479, Color.white);
            Label(p, "弯曲均值   0–1", 978, 128, 159, 34, 15, Ink);
            BuildTiming(p);
            chart = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            var graph = Box(p, "RawProcessed", 984, 165, Width, Height).gameObject.AddComponent<RawImage>();
            graph.texture = chart; graph.raycastTarget = false;
            Label(p, "原始信号", 990, 210, 90, 24, 14, Col("AC5816"));
            Label(p, "处理信号", 1110, 210, 90, 24, 14, Blue);
            for (int i = 0; i < 5; i++)
            {
                fingers[i] = Label(p, "", 980, 235 + i * 29, 240, 26, 15, Ink);
                bars[i] = Panel(p, 981, 259 + i * 29, 230, 5, Blue);
                bars[i].sprite = null;
            }
            analysis = Label(p, "", 978, 381, 260, 80, 15, Ink);
            ActionButton(p, "OpenFit", "采集张开", 978, 466, 120, 40, () => StartFit(false));
            ActionButton(p, "CloseFit", "采集握合", 1108, 466, 124, 40, () => StartFit(true));
            ActionButton(p, "Reload", "重载标定", 978, 512, 120, 40, LoadFit);
            ActionButton(p, "Close", "收起", 1108, 512, 124, 40, ToggleDiagnostics);
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var route = new[] { "NeuralifeRehabTrainingLab", "NeuralifeGloveLab", "NeuralifeHandAssessmentLab" }[i];
                ActionButton(p, "Route" + index, new[] { "训练", "标定", "评估" }[i], 978 + index * 86, 558, 80, 32, () =>
                {
                    if (State != Page.Ready) { notice = "请在准备页切换工作区"; return; }
                    if (Application.CanStreamedLevelBeLoaded(route)) SceneManager.LoadScene(route);
                    else notice = "编辑器中请打开 " + route;
                });
            }
        }
        string RowsText()
        {
            int total=score.Ledger.Rows.Count;
            string rows=total==0?"暂无尝试":$"完成 {Count} / {total} 次尝试    {(float)Count/total:P0}";
            foreach(var t in score.Ledger.Rows.GetRange(Math.Max(0,total-6),Math.Min(6,total)))
            {
                string reason=t.outcome switch {
                    "complete"=>"已完成","disconnect"=>"模拟断线","pause"=>"暂停","below_target"=>"未达到要求","short_hold"=>"保持不足",
                    "slip"=>"松脱超时","ended"=>"提前结束","reset"=>"复位","contact_lost"=>"接触失效",_=>"输入中断"};
                if(t.target<0) rows+=$"\n{t.id:00}    {reason}     保持 {t.held:F2} 秒";
                else rows+=$"\n{fingersCN[t.target]}  {reason}   "+(t.qualified>=0?$"{t.qualified-t.begin:F2}s 达标":$"{t.held:F2}s 保持")+$"   联动 {t.spill:P0}";
            }
            return rows;
        }
        static void Set(Button b, string value) => b.GetComponentInChildren<Text>(true).text = value;
        const int Width = 242, Height = 44;
        Texture2D chart;
        readonly Color32[] pixels = new Color32[Width * Height];
        readonly float[] rawHistory = new float[Width], smoothHistory = new float[Width];
        int cursor;
        long gaps;
        bool hadFrame;
        double lastStamp;
        float frequency;
        void ResetTrace()
        {
            Array.Fill(rawHistory, -1); Array.Fill(smoothHistory, -1);
            cursor = 0; gaps = 0; lastStamp = -1; hadFrame = false; frequency = 0;
        }
        void Plot(float[] values)
        {
            rawHistory[cursor] = values == null ? -1 : ExerciseSession.Mean(values);
            smoothHistory[cursor] = values == null ? -1 : ExerciseSession.Mean(pose[Side]);
            cursor = (cursor + 1) % Width;
            Array.Fill(pixels, (Color32)Col("F1F5FB"));
            void Trace(float[] history, Color32 color)
            {
                int prev = -1;
                for (int i = 0; i < Width; i++)
                {
                    float f = history[(cursor + i) % Width];
                    if (f < 0) { prev = -1; continue; }
                    int y = 1 + Mathf.RoundToInt(f * (Height - 3));
                    if (prev < 0) prev = y;
                    for (int j = Math.Min(prev, y); j <= Math.Max(prev, y) + 1; j++) pixels[j * Width + i] = color;
                    prev = y;
                }
            }
            Trace(rawHistory, Col("E58523")); Trace(smoothHistory, Blue);
            chart.SetPixels32(pixels); chart.Apply(false);
        }
        void ObserveRate(GloveFrame frame)
        {
            if (frame == null) { if (runtime.Status[Side] == SampleStatus.Missing) return; if (hadFrame) gaps++; hadFrame = false; lastStamp = -1; return; }
            if (lastStamp >= 0 && frame.TimeS > lastStamp)
            {
                float hz = (float)(1 / (frame.TimeS - lastStamp));
                frequency = frequency == 0 ? hz : Mathf.Lerp(frequency, hz, .1f);
            }
            lastStamp = frame.TimeS; hadFrame = true;
        }
        float nextDraw;
        Page lastPage;
        (bool lost,int left,int right,int support) displayedSignal;
        void Refresh()
        {
            bool ready = State == Page.Ready, playing = State == Page.Playback, paused = State == Page.Paused,
                done = State == Page.Result, both = info.task == Exercise.Both;
            menu.SetActive(ready); live.SetActive(State == Page.Live || paused); results.SetActive(done);
            playback.SetActive(playing); diagnostics.SetActive(debug);
            dial.SetActive(!ready);
            bool selectable=(info.task==Exercise.Ball||info.task==Exercise.Opposition)&&info.kind!=InputKind.Mirror;
            taskMode.gameObject.SetActive(selectable);nextTask.gameObject.SetActive(!selectable);
            thumbOnly.gameObject.SetActive(info.contact&&info.kind==InputKind.Manual);
            thumbOnly.interactable=!paused&&!lost;
            // Keep the normal HUD throttle for percentages, never for contact or validity edges.
            var signal=(lost,Validity(0),Validity(1),Support(Side));
            if (Time.unscaledTime < nextDraw && lastPage==State && displayedSignal==signal) return;
            displayedSignal=signal;
            lastPage=State;
            nextDraw = Time.unscaledTime + .045f;
            string hand = Side == 1 ? "右手" : "左手";
            bool warning = !done && lost || playing && replay.Reason == "disconnect";
            bool signalFault = Measured && (playing ? replay.Reason == "device_lost" || replay.Reason == "invalid" || replay.Reason == "stale" :
                !sensor.IsConnected || score?.Reason == "device_lost" || score?.Reason == "stale" || score?.Reason == "invalid");
            string target = info.task == Exercise.Finger ? fingersCN[Math.Min(Count, 4)] :
                info.task == Exercise.Opposition ? "拇指和食指" : both ? "双手" : hand;
            string prompt = Current switch
            {
                Phase.Open => "请张开" + target,
                Phase.Hold => "保持姿势",
                Phase.Release => "请松开",
                Phase.Confirm => "保持张开",
                Phase.Complete => "本轮完成",
                _ => info.task == Exercise.Ball ? "慢慢握住球" : info.task == Exercise.Cup ? "轻握水杯" : "弯曲" + target
            };
            title.text = ready ? names[(int)info.task] : done ? "训练结果" : paused ? "已暂停" : warning || signalFault ? "输入中断" : prompt;
            badge.text = Measured ? (playing ? "只读回放   /   设备记录" : sensor.IsConnected ? "设备只读   /   已连接" : "设备只读   /   未连接") : (playing ? "只读回放  /  " : "模拟输入  /  ") + (info.source!=null && info.source.StartsWith("R2-")?info.source+(playing?"":" "+practice.Command):modes[(int)info.kind]) + "    ·    未连接设备";
            string room = gameObject.scene.name == "NeuralifeGloveLab" ? "标定工作区" : gameObject.scene.name == "NeuralifeHandAssessmentLab" ? "评估工作区" : "训练准备";
            status.text = (ready ? room : playing ? "记录回放" : names[(int)info.task]) + "    /    " + (both ? "双手" : hand);
            int goalCount = info.task == Exercise.Finger ? 5 : 3;
            subtitle.text = done ? $"有效 {Count} 次    中断 {score.Interruptions} 次\n用时 {elapsed:F1} 秒   ·   {result.samples} 帧" :
                warning ? "当前保持已取消\n恢复后请重新张开" : paused ? "计时已停止，继续后重新张开" :
                info.task switch { Exercise.Finger => "依次弯曲五指至 55% 以上\n其余手指保持在 20% 以内", Exercise.Opposition => "拇食指协同弯曲\n不代表真实指尖接触", Exercise.Cup => "固定持杯   ·   弯曲 45–85%\n偏离宽限 0.3 秒", Exercise.Both => "两手同时握合与松开\n平均弯曲差不超过 15%", _ => "握合与张开各保持 1 秒\n完成一次握放循环" };
            ring.fillAmount = done ? (float)Count / goalCount : score?.Fraction ?? 0;
            progress.text = Count + " / " + goalCount;
            clock.text = Current == Phase.Hold || Current == Phase.Confirm ? $"{score.Held:F1} 秒" : $"{(int)elapsed / 60:00}:{(int)elapsed % 60:00}";
            if(ready)
            {
                Set(subject,"对象  "+info.subject);
                for(int i=0;i<5;i++)
                {
                    bool current=i==(int)info.task;
                    tasks[i].image.color=current?Col("D4E7FA"):Col("F3F6FB");
                    Set(tasks[i],(current?"●  ":"")+names[i]);
                }
                Set(taskMode,info.contact?"虚拟接触训练   ›":info.task==Exercise.Ball?"屈伸训练   ›":"协同弯曲   ›");
            }
            Set(nextTask,"切换下一项  ›"); Set(nextMode, modes[(int)info.kind] + "  ›"); Set(nextSide, hand + "  ›");
            Set(pause, paused ? "继续" : "暂停"); Set(disconnect, lost ? "恢复模拟输入" : "模拟断线");
            Set(stopReplay, freeze ? "继续" : "暂停"); Set(exportLocation, useDesktop ? "位置：桌面" : "位置：本地");
            Set(goal, stage.Guide ? "关闭提示" : "目标提示");
            hold.interactable = !paused && !lost && (info.kind == InputKind.Manual || info.kind == InputKind.Mirror);
            other.interactable = hold.interactable && info.kind == InputKind.Manual;
            Set(hold, hold.interactable ? (both ? "按住弯曲" + hand : "按住弯曲" + target) : info.kind == InputKind.Standard ? "标准示范中" : "等待输入");
            other.gameObject.SetActive(both && !Measured); disconnect.gameObject.SetActive(!both && !Measured);
            alert.text = error != "" ? error : signalFault ? "设备信号中断或无效，请重新张开" : warning ? "模拟断线  ·  本次保持无效" : notice;
            hint.text = done ? "模拟训练仅记录动作进度，无法评估实际握力与主动贡献" :
                playing ? "只读回放   ·   " + Path.GetFileName(Folder) :
                info.kind == InputKind.Mirror ? "对侧未测量  ·  镜像仅供参考，双手不计分" :
                info.kind != InputKind.Manual ? "自动模拟曲线   ·   不作为实测成绩" :
                both ? "按住空格和左 Shift 分别控制两手，松开后保持张开" :
                "按住空格或蓝色按钮弯曲，松开后保持张开   ·   数字 1–5 独立控制五指";
            details.text = both ? $"幅度差 {score?.Difference ?? 0:P0}    配对时差 {(score?.Skew ?? 0) * 1000:F0} ms" :
                $"当前弯曲 {ExerciseSession.Mean(pose[Side]):P0}     /     " + stage.Contact;
            if (Measured && !playing) hint.text = done ? "设备只读，未采集握力或主动贡献" : "按提示移动已标定手侧   ·   键盘模拟输入关闭";
            if (info.task == Exercise.Finger && !done)
                details.text = $"拇指 {pose[Side][0]:P0}    食指 {pose[Side][1]:P0}    中指 {pose[Side][2]:P0}    无名指 {pose[Side][3]:P0}    小指 {pose[Side][4]:P0}";
            if (info.task == Exercise.Cup && !done && !playing && info.kind == InputKind.Manual)
                hint.text = "按住空格轻握水杯，松开后保持张开   ·   按 X 可测试过度握合";
            if(ready)details.text="选择训练与输入方式   ·   当前对象 "+info.subject;
            if (!ready && both && (score == null || !score.HasPair)) details.text = "等待双侧新样本   /   配对时差不可用";
            if (both && info.kind == InputKind.Mirror) details.text = "对侧未测量   /   配对时差不可用";
            if(!ready && !done && !paused && !playing && score!=null)
            {
                if(info.task==Exercise.Cup)details.text=score.Feedback+"   /   弯曲 "+ExerciseSession.Mean(pose[Side]).ToString("P0")+"   ·   未测握力";
                if(info.task==Exercise.Finger && score.Feedback!="")hint.text=score.Feedback+"   ·   按 1–5 独立控制";
                if(info.task==Exercise.Both && score.HasPair)details.text+=$"    共同保持 {score.Ledger.JointHold:F2} 秒    有效配对 {Math.Min(1,score.Ledger.Paired/Math.Max(.001,elapsed)):P0}";
            }
            if (warning || signalFault)
            {
                details.text = "保留最后姿态   /   没有新观测，不计时长";
                if (!playing) hint.text = Measured ? "请检查输入源与标定" : "点击「恢复模拟输入」，重新张开后再握合";
            }
            if (playing && replay.Ended) hint.text = "回放结束   /   已按原始时间轴复核阶段和次数";
            if (playing)
            {
                Set(slow,speed==1?"慢放 0.5x":"恢复 1x");
                rail.rectTransform.sizeDelta=new Vector2(840*Mathf.Clamp01((float)(elapsed/Math.Max(.001,replay.Result.seconds))),6);
                if(replay.Ended)hint.text="回放结束   /   "+replay.Grade+(info.contact&&!replay.GeometryVerified?"，仅复算已记录的接触证据":"");
                else hint.text=$"回放  {elapsed:F1} / {replay.Result.seconds:F1} 秒     {speed:F1}x     数据页可看原始、处理及第 1 关节显示通道";
            }
            if(info.contact && !done && !warning && !signalFault && !paused)
            {
                title.text=ready?"虚拟接触训练":prompt;
                subtitle.text=info.task==Exercise.Ball?"拇指与至少两指对向接触\n稳定后保持 1 秒，再分离":"拇指、食指从两侧触球\n稳定后保持 1 秒，再分离";
                if(!playing && info.kind==InputKind.Manual)
                    hint.text=ready?"选择模式后开始训练   ·   固定托架上的虚拟接触，不测量握力":
                        score?.Support.Reason switch
                        {
                            "opposition"=>"触到球了，还需要从不同方向支撑。松开后按住握合按钮。",
                            "thumb"=>"请让拇指和其他手指一起接近球面",
                            "supported"=>Current==Phase.Release?"已达标，请松开，等指腹与球面分离":"多点支撑已形成，请继续保持",
                            "settling"=>"保持接触，正在确认稳定性",
                            _=>"按住蓝色按钮对握   ·   可先试「仅弯拇指」，观察距离变化"
                        };
                if(!ready)
                {
                    details.text=stage.Contact+"   /   "+(score.Support.Stable?"对向支撑":"固定球面");
                    if(info.task==Exercise.Opposition && stage.Pads[0].valid && stage.Pads[1].valid)
                        details.text+=$"   指间 {stage.TipDistance:F1} mm   稳定 {score.Support.StableSeconds:F2} 秒";
                }
            }
            else if(ready&&selectable)hint.text="点击左侧模式按钮切换屈伸与接触   ·   半透明球只作动作参照";
            if(done)
            {
                trialView.text=RowsText();
                hint.text=Checking?"正在复核长记录，请稍候…":!verified?"未完成核验，暂不可用于对照":result.exclusionPolicy!=""?"记录已保留   ·   "+result.exclusionPolicy:"已记录   ·   可查看回放，或选择同条件基线进行对照";
                details.text=$"屈伸 {result.flexCount} 次   ·   虚拟接触 {result.contactCount} 次   ·   "+(verified?"原始重算一致":"未完成核验")+"   ·   握力未测";
                if(info.task!=Exercise.Ball&&!info.contact)details.text=$"{names[(int)info.task]}  {Count} 次   ·   "+(verified?"原始重算一致":"未完成核验");
            }
            if(done && info.task==Exercise.Both && info.kind!=InputKind.Mirror)
                details.text=$"共同保持 {result.jointHold:F2} 秒   ·   配对覆盖 {Math.Min(1,result.pairedSeconds/Math.Max(.001,result.seconds)):P0}   ·   "+(Measured?"只读观测":"模拟输入");
            if (done && info.task==Exercise.Finger) details.text = $"有效指对 {result.pairs} / 10    ·    " + (result.pairs == 0 ? "无法评估独立性，" + result.exclusion : "弯曲独立指数 " + result.independence) + "    /    设备助力未知";
            if(done && info.kind==InputKind.Mirror)details.text="镜像示意   ·   无独立对侧观测，不能作为主动运动成绩";
            if(Model==GloveView.Diagnostic&&!done&&!warning&&!signalFault){
                string Line(int i)=>GloveVisualBinder.Diagnostics(i,pose[i],Validity(i),Support(i));
                details.text=both?Line(0)+"    /    "+Line(1):Line(Side)+(info.kind==InputKind.Mirror?"    ·    对侧镜像示范":"");
            }
            if (debug)
            {
                float[] raw = playing ? (Side == 0 ? replay.RawL : replay.RawR) : runtime.Processed[Side] != null ? runtime.Raw[Side]?.Bend : null;
                if (!paused && !done && (!playing || !freeze && !replay.Ended)) Plot(raw);
                for (int i = 0; i < 5; i++)
                {
                    var value = pose[Side][i];
                    var c=playing?(Side==0?replay.ChannelsL:replay.ChannelsR):runtime.Channels(Side);
                    string N(float? n)=>n.HasValue?n.Value.ToString("F2"):"—";
                    fingers[i].text=$"{fingersCN[i]}  原 {N(raw?[i])}  处理 {(raw==null?"—":N(value))}  显示 {N(c?[4*i])}";
                    bars[i].rectTransform.sizeDelta = new Vector2(226 * value, 4);
                }
                string state = playing ? "回放" : lost ? "已断开" : runtime.Status[Side] switch { SampleStatus.Fresh => "新样本", SampleStatus.Stale => "样本过期", SampleStatus.Disconnected => "已断开", SampleStatus.Invalid => "无效", _ => "等待数据" };
                string age = playing ? "记录时间 " + elapsed.ToString("F2") + " s" : "最近 " + (lastStamp < 0 ? "—" : lastStamp.ToString("F2") + " s") + "   中断 " + gaps + (Measured && sensor != null ? "  覆盖 " + sensor.Overwrites : "");
                analysis.text = $"{hand}   ·   标定 {info.calibration}\n{state}   {frequency:F0} Hz    {1 / Time.smoothDeltaTime:F0} FPS\n{age}\n{(Measured ? "准备页：张开 → 握合" : "准备页：张开 → 按住空格握合")}";
            }
        }
    }
}
