using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed partial class GloveHud
    {
        GameObject timing;
        Text eventRows, verdict;
        string eventCsv;
        void BuildTiming(Transform data)
        {
            ActionButton(data, "Timing", "多源事件", 1140, 129, 102, 32, () => {
                if (State != Page.Ready || Measured) { notice = "请在模拟准备页查看合成时间轴"; return; }
                capture = null;
                timing.SetActive(true);
                PreviewEvents(false);
            });
            timing = Group("Timeline");
            var backdrop = Panel(timing.transform, 0, 0, 1280, 720, new Color(.04f,.09f,.2f,.55f));
            backdrop.raycastTarget = true;
            var p = timing.transform;
            Panel(p, 230, 88, 820, 544, Color.white);
            Label(p, "多源时间轴    /    合成示例", 270, 109, 630, 46, 26, Ink);
            Label(p, "独立软件时钟   ·   未连接设备   ·   不写入训练成绩", 270, 157, 670, 30, 17, Blue);
            Label(p, "到达时间                事件                                处理结果", 270, 203, 730, 32, 17, Blue);
            eventRows = Label(p, "", 270, 238, 734, 225, 19, Ink);
            verdict = Label(p, "", 270, 464, 730, 54, 19, Blue);
            ActionButton(p, "Ack", "模拟回执", 270, 544, 157, 50, () => PreviewEvents(false));
            ActionButton(p, "CancelRequest", "模拟撤销", 441, 544, 157, 50, () => PreviewEvents(true));
            ActionButton(p, "SaveTiming", "导出事件表", 612, 544, 190, 50, ExportEvents, true);
            ActionButton(p, "ReturnData", "返回", 816, 544, 191, 50, () => timing.SetActive(false));
            timing.SetActive(false);
        }
        void PreviewEvents(bool cancel)
        {
            using var csv = new StringWriter();
            var stream = new ObservationTimeline(csv);
            var lines = new System.Text.StringBuilder();
            void Emit(SignalType kind, int ms, string label, string action, bool clock = true)
            {
                double t = ms / 1000d;
                bool accepted = stream.Receive(1, kind, t, t, 1, GloveProvenance.Preset, clock ? 0d : (double?)null);
                lines.AppendLine($"{ms:0000} ms              {label}                  " + (accepted ? action : "已拒绝"));
            }
            Emit(SignalType.Intent, 0, "脑电候选", "记录，未对钟", false);
            Emit(SignalType.Emg, 80, "肌电事件", "记录，未对钟", false);
            Emit(SignalType.Permission, 150, "软件许可", "等待回执");
            Emit(SignalType.Permission, 180, "重复许可", "");
            if (cancel) Emit(SignalType.Cancel, 210, "撤销请求", "已撤销");
            Emit(SignalType.Acknowledgement, 240, "模拟回执", "未观测运动");
            Emit(SignalType.Display, 1250, "界面更新", stream.State == RequestState.Cancelled ? "已撤销" : "已超时");
            eventRows.text = lines.ToString();
            verdict.text = (stream.State == RequestState.Cancelled ? "已撤销，晚到回执不生效" : "收到回执后超时，运动结果未知") + "   ·   设备写入 0 次";
            eventCsv = csv.ToString();
        }
        void ExportEvents()
        {
            try
            {
                Directory.CreateDirectory(Root);
                File.WriteAllText(Path.Combine(Root, "sync-demo.csv"), eventCsv);
                verdict.text = "合成事件已导出到本地 PracticeG1 / sync-demo.csv";
            }
            catch (Exception e) { Fail(e); verdict.text = error; }
        }
    }
}
