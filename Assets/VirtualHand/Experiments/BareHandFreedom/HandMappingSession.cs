using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    // Explicit developer launch flags only. Never write to the source recording.
    internal sealed class HandMappingSession : IDisposable
    {
        internal static readonly string[] Tasks =
        {
            "五指伸直并拢，保持静止", "五指张开，再并拢", "只弯曲食指，再伸直",
            "半握拳", "完全握拳，拇指贴住食指和中指，再张手", "拇指和食指捏合成 OK",
            "拇指依次轻触其余四指", "双手食指指尖相碰", "双掌合十", "十指交叉，再分开",
            "连续翻转双掌", "快速张合双手", "手保持静止，头部左右移动", "双手离开视野，再移回来"
        };
        const int SecondsPerTask = 5;
        readonly BareHandDualArmRig rig;
        readonly bool overlay, guided;
        readonly StreamReader replay;
        readonly BareHandJointFrame left = new BareHandJointFrame(), right = new BareHandJointFrame();
        StreamWriter writer;
        double lastActiveAt = -1, activeSeconds;
        int count;
        bool finished;
        internal string Label { get; private set; }

        internal HandMappingSession(BareHandDualArmRig rig, string folder, bool playback, bool record,
                                    bool guided, bool overlay)
        {
            this.rig = rig;
            this.overlay = overlay;
            this.guided = guided;
            if (playback)
            {
                string input = Path.Combine(folder, "hand-contact.jsonl");
                if (!File.Exists(input))
                {
                    finished = true;
                    Label = "找不到回放文件";
                    Debug.LogError("[HandMapping] No hand-contact.jsonl");
                    return;
                }
                replay = File.OpenText(input);
            }
            if (playback || record || guided)
            {
                string path = Path.Combine(folder, (playback ? "mapped-replay-" : "live-hands-") +
                    DateTime.UtcNow.Ticks + ".jsonl");
                writer = new StreamWriter(path);
                Debug.Log("[HandMapping] output " + path);
            }
        }

        internal void SuspendCapture()
        {
            if (writer == null || replay != null || lastActiveAt < 0) return;
            lastActiveAt = -1;
            writer.Flush();
            Debug.Log($"[HandMapping] capture suspended after {count} pairs at {activeSeconds:F3}s");
        }

        internal bool Step(BareHandJointFrame a, BareHandJointFrame b, double now, bool focused)
        {
            if (replay != null)
            {
                if (finished) return false;
                string first = replay.ReadLine(), second = replay.ReadLine();
                if (first == null && second == null)
                {
                    Finish("设备回放结束");
                    return false;
                }
                if (second == null) { Finish("回放帧不完整"); return false; }
                var l = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(first);
                var r = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(second);
                if (l.side != "Left" || r.side != "Right" || l.frame != r.frame ||
                    !Read(l, left) || !Read(r, right))
                {
                    Finish("回放数据格式错误");
                    return false;
                }
                rig.Apply(left, right, l.head);
                rig.WriteContactFrame(writer, left, right, l.time, l.frame, l.head, l.activeSeconds, l.taskNumber);
                if (overlay) rig.DrawOverlay(left, right);
                if (++count % 90 == 1) Label = "设备回放  ·  第 " + l.frame + " 帧";
                return false;
            }

            if (writer != null && !focused)
            {
                SuspendCapture();
                Label = "采集暂停  ·  返回应用后继续";
                return false;
            }
            rig.Apply(a, b);
            if (overlay) rig.DrawOverlay(a, b);
            if (writer == null || finished) return true;
            if (count == 0)
            {
                if (guided && (a.ValidJointCount != 26 || b.ValidJointCount != 26 ||
                    a.Classify(false) != HandGestureType.Open || b.Classify(false) != HandGestureType.Open))
                {
                    Label = "测试准备  ·  双手掌心相对，五指伸直并拢";
                    return true;
                }
                if (!a.IsTracked && !b.IsTracked)
                {
                    Label = "采集准备  ·  把手移入视野";
                    return true;
                }
            }
            // Only charge intervals between consecutive focused frames. T14 deliberately
            // loses both hands, so tracking validity cannot serve as the focus signal.
            bool resumed = lastActiveAt < 0;
            int previousSecond = (int)activeSeconds;
            if (!resumed) activeSeconds += Math.Max(0, now - lastActiveAt);
            else if (count > 0) Debug.Log($"[HandMapping] capture resumed at {activeSeconds:F3}s");
            lastActiveAt = now;
            int seconds = (int)activeSeconds;
            if (seconds >= (guided ? Tasks.Length * SecondsPerTask : 15))
            {
                Finish("采集结束");
                return true;
            }
            int task = seconds / SecondsPerTask;
            if (resumed || seconds != previousSecond)
                Label = guided ? $"T{task+1:00}  {Tasks[task]}  ·  {SecondsPerTask - seconds%SecondsPerTask} 秒"
                               : $"采集中  ·  剩余 {15-seconds} 秒";
            rig.WriteContactFrame(writer, a, b, now, activeSeconds: activeSeconds, taskNumber: guided ? task + 1 : 0);
            if (++count % 45 == 0) writer.Flush();
            return true;
        }

        static bool Read(BareHandDualArmRig.ContactFrame sample, BareHandJointFrame frame)
        {
            if (sample.valid?.Length != BareHandJointFrame.JointCount ||
                sample.tracked?.Length != BareHandJointFrame.JointCount) return false;
            frame.BeginFrame(sample.time);
            for (int i = 0; i < sample.valid.Length; i++)
                if (sample.valid[i]) frame.SetJoint(XRHandJointIDUtility.FromIndex(i), sample.tracked[i]);
            return true;
        }

        void Finish(string reason)
        {
            finished = true;
            Label = reason + "  ·  " + count + " 帧";
            Dispose();
            Debug.Log("[HandMapping] " + Label);
        }

        public void Dispose()
        {
            replay?.Dispose();
            writer?.Dispose();
            writer = null;
        }
    }
}
