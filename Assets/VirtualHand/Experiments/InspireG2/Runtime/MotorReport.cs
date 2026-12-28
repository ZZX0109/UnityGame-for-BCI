using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Neuralife.Sdk;

namespace Neuralife.G2
{
    // No Unity dependencies. Each simulation tick owns a snapshot of each lane.
    public sealed class MotorLane
    {
        public string state;
        public float[] requested, actual;
        public double closure;
        public double? penetrationMm, wristMm;
        public bool? grip, released, dropped, geometry;
        public int? responseMs, completeMs;

        internal MotorLane Snapshot()
        {
            var copy=(MotorLane)MemberwiseClone();
            copy.requested=(float[])requested?.Clone();
            copy.actual=(float[])actual?.Clone();
            return copy;
        }
    }

    public sealed class MotorTick
    {
        public int ms;
        public int? sourceMs, seq, dispatchMs, rejectedMs;
        public string target, prediction, command, reason, quality;
        public bool decision;
        public double? score, deviation, wristRequestMm;
        public bool? gazeConfirmed;
        public MotorLane[] lanes;

        internal MotorTick Snapshot()
        {
            var copy=(MotorTick)MemberwiseClone();
            if(lanes!=null)
            {
                copy.lanes=new MotorLane[lanes.Length];
                for(int i=0;i<lanes.Length;i++) copy.lanes[i]=lanes[i]?.Snapshot();
            }
            return copy;
        }
    }

    public sealed class MotorSummary
    {
        public string version="neuralife.motor.results/1", session, origin, model, task, termination, targets;
        public string feedback="virtual", hardwareFeedback, historyRun, unit;
        public string pairedSession;
        public double?[] pairedGraspRate;
        public int?[] pairedDrops, pairedMissingFrames, pairedMissingGripFrames;
        public bool assisted;
        public int? hz, channels, falseTriggers;
        public int decisions, rejects;
        public int?[] drops = new int?[3];
        // Only complete lane absences on recorded active frames. No active
        // frames means no coverage denominator, so counts remain unknown.
        public int?[] missingFrames = new int?[3], longestMissingRun = new int?[3];
        public int?[] missingGripFrames = new int?[3];
        public int[] attempts = new int[3], successes = new int[3];
        public double?[] graspRate = new double?[3], peakPenetrationMm = new double?[3];
    }

    public sealed class MotorReport
    {
        public static readonly string[] Names = {"Elena", "ZRH300", "RH5DG2"};
        public readonly MotorSummary Summary = new MotorSummary();
        public readonly List<MotorTick> Ticks = new List<MotorTick>();
        public readonly List<MotorTick> Events = new List<MotorTick>();
        public int ElapsedMs => Ticks.Count==0?0:Ticks[Ticks.Count-1].ms;
        readonly Queue<(int ms,string cmd)> cues = new Queue<(int,string)>();
        readonly LaneTracker[] trackers = {new LaneTracker(), new LaneTracker(), new LaneTracker()};
        string target, previous;
        int? completedAt, previousMotionSince;
        readonly ReplayBatch preempted = new ReplayBatch();
        public MotorReport(MotorSession m)
        {
            Summary.session=m.Id; Summary.origin=m.Gate.Origin; Summary.task=m.Task.ToString();
            Summary.assisted=m.Assisted; Summary.historyRun=m.HistoryRun;
            if (Summary.origin=="preset") Summary.targets="preset";
        }

        // Optional evaluation-only sidecar. No reference from the control path to this queue.
        public void ReadTargets(string file)
        {
            int last=-1;
            foreach (var line in File.ReadLines(file))
            {
                var pair=line.Split(',');
                if (pair.Length!=2 || !int.TryParse(pair[0],NumberStyles.None,CultureInfo.InvariantCulture,out int t)
                    || t<=last || t>600000 || !(pair[1] is "OPEN" or "CLOSE" or "REST"))
                    throw new InvalidDataException("target_schedule");
                cues.Enqueue((t,pair[1]));
                last=t;
            }
            Summary.targets="evaluation_sidecar";
        }

        sealed class LaneTracker
        {
            double? baseline, prior;
            int missingRun, lastFrameMs;
            int? onset;
            bool priorGrip, inheritedGrip;
            bool closing, responded, complete, awaitingGrip, attempt, releasing, held, invalid, wasDropped, released;

            public void Add(int i, MotorSummary s, MotorTick row, MotorLane lane, bool newMotion,
                            (int? sourceMs, int? appliedMs) motion, bool wrap)
            {
                bool adjacent=row.ms-lastFrameMs==25;
                if (!adjacent)
                {
                    missingRun=0;
                    // Do not fabricate frames, but a gap breaks the evidence
                    // required to certify an uninterrupted grasp.
                    if (attempt || awaitingGrip) invalid=true;
                }
                lastFrameMs=row.ms;
                missingRun=lane==null ? missingRun+1 : 0;
                s.missingFrames[i]=(s.missingFrames[i]??0)+(lane==null?1:0);
                s.longestMissingRun[i]=Math.Max(s.longestMissingRun[i]??0,missingRun);
                // Missing model and missing grip are disjoint. Only tasks with
                // a virtual object expect grip readings from a present lane.
                if (wrap && lane!=null)
                    s.missingGripFrames[i]=(s.missingGripFrames[i]??0)+(lane.grip.HasValue?0:1);
                bool close=row.command=="CLOSE" || row.command=="HOLD";
                // Use the gate's motion boundary, even if an intervening
                // rejection and the next CLOSE were both missed by the report.
                if (newMotion)
                {
                    onset=row.command=="REJECT" ? null : motion.sourceMs;
                    // A movement across a blind interval before this command
                    // cannot be attributed to it. Preserve a measured zero.
                    baseline=adjacent?prior:null;
                    closing=close; responded=complete=false;
                    if (attempt && !close)
                    {
                        releasing=true;
                        invalid |= row.command=="REJECT";
                    }
                    awaitingGrip=close;
                    if (close)
                    {
                        // Reversing an opening or a rejection can leave the old
                        // support intact. Require observed separation before
                        // that lane can certify a new grip.
                        inheritedGrip=priorGrip;
                        attempt=false;
                        releasing=held=released=false;
                        // A gap entirely before this request does not taint
                        // it. A dispatch delay alone is not a missing callback.
                        invalid=motion.appliedMs<row.ms;
                    }
                }
                prior=lane?.closure;
                // Count only requests with observations. If the lane recovers
                // late, incomplete evidence cannot certify a successful grasp.
                if (awaitingGrip && lane?.grip!=null)
                {
                    awaitingGrip=false;
                    attempt=true;
                    s.attempts[i]++;
                }
                if (lane==null || !lane.grip.HasValue || !lane.dropped.HasValue)
                {
                    if (attempt || awaitingGrip) invalid=true;
                    if (lane==null) return;
                }
                if (lane.grip.HasValue)
                {
                    priorGrip=lane.grip.Value;
                    if (!priorGrip) inheritedGrip=false;
                }
                // A grip bit can coexist with loss or invalid geometry. Time
                // the first supported frame independently of round validity.
                bool supported=lane.grip==true && !inheritedGrip && lane.geometry==true && lane.dropped==false;
                // These are one-shot outputs even if the caller reuses its lane buffer.
                lane.responseMs=lane.completeMs=null;
                if (onset.HasValue && row.command!="STOP")
                {
                    // With no adjacent pre-command measurement the first
                    // available sample establishes the reference only.
                    baseline ??= lane.closure;
                    double change=(closing?1:-1)*(lane.closure-baseline.Value);
                    if (!responded && change>=.02)
                    {
                        lane.responseMs=row.ms-onset;
                        responded=true;
                    }
                    bool done=!closing ? lane.closure<=.1 :
                              wrap ? supported : !inheritedGrip && (lane.grip ?? lane.closure>=.9);
                    if (!complete && done && responded)
                    {
                        lane.completeMs=row.ms-onset;
                        complete=true;
                    }
                }
                // Missing drop feedback is neither a measured zero nor a
                // falling edge. A reported loss can outlive the grip sample.
                if (lane.dropped.HasValue)
                {
                    s.drops[i] ??= 0;
                    if (lane.dropped.Value && !wasDropped) s.drops[i]++;
                    wasDropped=lane.dropped.Value;
                }
                // A missing grip flag cannot erase an independently measured
                // penetration, just as it cannot erase a reported drop.
                if (lane.penetrationMm.HasValue)
                    s.peakPenetrationMm[i]=Math.Max(s.peakPenetrationMm[i]??0,lane.penetrationMm.Value);
                if (!lane.grip.HasValue || !attempt) return;
                invalid |= wasDropped || lane.geometry!=true;
                held |= supported && !releasing;
                // Support can return before the opening finishes. A release
                // confirmed before that grip cannot certify its separation.
                if (lane.grip.Value) released=false;
                else if (releasing && lane.released==true) released=true;
                if (released && !lane.grip.Value && lane.closure<=.1)
                {
                    if (held && !invalid) s.successes[i]++;
                    attempt=false;
                }
                s.graspRate[i]=(double)s.successes[i]/s.attempts[i];
            }
        }

        public void Add(MotorSession m, MotorTick row)
        {
            // A delayed callback from the previous run must not consume
            // this run's cues or close its report. Replays of one input
            // share a source session but have independent local IDs.
            if (m.Id!=Summary.session || previous=="STOP") return;
            var p=m.Gate.Last;
            // A source packet spans multiple 25 ms simulation steps. Keep
            // their motion samples but commit the same step and source once.
            // STOP can legitimately follow an action at the same millisecond.
            bool stopped=m.Gate.Stopped;
            if (!stopped && (row.ms!=m.LastStepMs || row.ms<ElapsedMs)) return;
            bool duplicate=!stopped && Ticks.Count>0 && row.ms==ElapsedMs &&
                Ticks[Ticks.Count-1].seq==p?.seq;
            row.rejectedMs=m.RejectedStepMs;
            if (row.rejectedMs.HasValue) row.ms=m.LastStepMs;
            if (stopped) row.ms=Math.Max(row.ms,Math.Max(ElapsedMs,m.LastStepMs));
            row.command=m.Gate.Command;
            // The SDK consumes its STOP directly. Gate.Last still describes
            // the preceding command, even when both land in the same tick.
            int? historyStop=m.HistoryStopSequence;
            row.seq=historyStop ?? p?.seq;
            row.sourceMs=historyStop.HasValue ? m.Duration : p?.tMs;
            row.decision=m.Decision && !stopped && !duplicate;
            row.reason=m.Gate.Termination??p?.reason;
            row.quality=stopped && p?.command!="STOP" ? "stopped" : p?.quality;
            row.prediction=m.ActiveEstimate?.prediction;
            row.score=m.ActiveEstimate?.score;
            row.gazeConfirmed=m.Task==MotorTask.Gaze && row.decision?m.Fusion:null;
            row.dispatchMs=duplicate?null:m.DelayMs;
            if (duplicate) return;
            // The caller provides positional model feedback, never a compacted
            // list. Omitted trailing lanes are absent. Check the shape before
            // advancing any tracker, counters or target annotations.
            if (!stopped && row.lanes!=null)
            {
                if (row.lanes.Length>trackers.Length) throw new ArgumentException("extra_model_lane",nameof(row));
                if (row.lanes.Length<trackers.Length) Array.Resize(ref row.lanes,trackers.Length);
            }
            var s=Summary;
            s.model=p?.model; s.hz=p?.hz; s.channels=p?.channels; s.unit=p?.unit;
            s.termination=m.Gate.Termination;
            while (cues.Count>0 && cues.Peek().ms<=row.ms) target=cues.Dequeue().cmd;
            row.target=m.Target??target;
            row.deviation=null;
            if (stopped)
            {
                if (m.ReachedInputStop)
                {
                    completedAt=m.LastStepMs;
                    m.CopyPreemptedTo(preempted);
                }
                row.lanes=null;
                row.wristRequestMm=null;
            }
            if (row.decision)
            {
                s.decisions++;
                if (row.command=="REJECT") s.rejects++;
                if (row.target!=null)
                {
                    s.falseTriggers ??= 0;
                    if ((row.command=="CLOSE" || row.command=="OPEN") && row.command!=row.target)
                        s.falseTriggers++;
                }
            }
            bool newMotion=previous==null || m.Gate.MotionSince!=previousMotionSince;
            bool edge=row.command!=previous || newMotion;
            if (row.lanes!=null && row.lanes.All(l=>l!=null))
                row.deviation=row.lanes.Max(l=>l.closure)-row.lanes.Min(l=>l.closure);
            if (!stopped)
            {
                var motion=(m.Gate.MotionSince,m.MotionAppliedMs);
                for (int i=0;i<3;i++) trackers[i].Add(i,s,row,row.lanes?[i],newMotion,motion,m.Wrap);
            }
            // Never retain caller-owned buffers. In particular, using one
            // again for manual STOP must not overwrite the preceding action.
            var snapshot=row.Snapshot();
            if (edge || row.decision || row.lanes?.Any(l=>l?.completeMs!=null || l?.responseMs!=null)==true)
                Events.Add(snapshot);
            previous=row.command;
            previousMotionSince=m.Gate.MotionSince;
            Ticks.Add(snapshot);
        }

        // Compare complete opposite-assistance runs only after matching the entire
        // input timeline. Never use an observed output to select the other run.
        public bool PairWith(MotorReport prior)
        {
            var a=prior?.Summary;
            var b=Summary;
            // A failed replacement must not leave the previous comparison
            // visible in either the summary or its HTML/JSON exports.
            b.pairedSession=null;
            b.pairedGraspRate=null;
            b.pairedDrops=null;
            b.pairedMissingFrames=b.pairedMissingGripFrames=null;
            if (a==null || completedAt!=ElapsedMs || prior.completedAt!=prior.ElapsedMs ||
                !preempted.SequenceEqual(prior.preempted) ||
                b.task!="Assistance" || a.task!=b.task || a.assisted==b.assisted ||
                b.origin=="live" || a.origin!=b.origin || a.historyRun!=b.historyRun ||
                a.model!=b.model || a.hz!=b.hz || a.channels!=b.channels || a.unit!=b.unit ||
                a.termination!=b.termination || !(b.termination is "stop" or "file_stop" or "end") ||
                Ticks.Count==0 || prior.Ticks.Count!=Ticks.Count || Ticks[Ticks.Count-1].command!="STOP" ||
                Ticks[Ticks.Count-1].quality=="lost" || !Ticks.Any(t=>t.command=="CLOSE"))return false;
            for(int i=0;i<Ticks.Count;i++)
            {
                var x=prior.Ticks[i]; var y=Ticks[i];
                // Identical omissions in both reports are still gaps. A terminal
                // marker alone can share the preceding action's clock tick.
                bool terminal=i==Ticks.Count-1;
                if ((y.command=="STOP")!=terminal ||
                    (y.ms!=25*i && !(terminal && i>0 && y.ms==Ticks[i-1].ms))) return false;
                if(x.ms!=y.ms || x.seq!=y.seq || x.sourceMs!=y.sourceMs || x.target!=y.target ||
                   x.prediction!=y.prediction || x.score!=y.score || x.command!=y.command ||
                   x.decision!=y.decision || x.quality!=y.quality || x.reason!=y.reason)return false;
            }
            b.pairedSession=a.session;
            b.pairedGraspRate=(double?[])a.graspRate.Clone();
            b.pairedDrops=(int?[])a.drops.Clone();
            b.pairedMissingFrames=(int?[])a.missingFrames.Clone();
            b.pairedMissingGripFrames=(int?[])a.missingGripFrames.Clone();
            return true;
        }

        static string N(object value) => Convert.ToString(value,CultureInfo.InvariantCulture);
        static string H(object x) => x==null ? "—" : WebUtility.HtmlEncode(N(x));
        static string Csv(object value)
        {
            if (value==null) return "";
            string text=value is float[] a ? string.Join(" ", a.Select(v=>N(v))) : N(value);
            if (value is string && text.Length>0 && "=+-@\t\r\n".Contains(text[0])) text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }

        public string Export(string root)
        {
            var s=Summary;
            string folder=Path.Combine(root,s.session+"-"+Ticks.Count+"-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            using var csv=new StreamWriter(Path.Combine(folder,"frames.csv"),false,new UTF8Encoding(true));
            using var json=new StreamWriter(Path.Combine(folder,"results.json"),false,new UTF8Encoding(false));
            csv.WriteLine("session,origin,task,model,feedback,hardware,assisted,ms,seq,sourceMs,target,prediction,score,command,decision,reason,quality,dispatchMs,gazeConfirmed,lane,state,request,actual,closure,responseMs,completeMs,grip,released,dropped,geometry,penetrationMm,wristRequestMm,wristMm,deviation,falseTriggers,rejects,graspRate,dropCount,rejectedMs");
            json.Write("{\"summary\":"+Wire.Encode(s)+",\"frames\":[");
            bool first=true;
            foreach (var r in Ticks)
            {
                if (!first) json.Write(',');
                first=false;
                json.Write(Wire.Encode(r));
                for (int i=0;i<3;i++)
                {
                    var l=r.lanes?[i];
                    csv.WriteLine(string.Join(",",new object[]{s.session,s.origin,s.task,s.model,s.feedback,
                        s.hardwareFeedback,s.assisted,r.ms,r.seq,r.sourceMs,r.target,r.prediction,r.score,
                        r.command,r.decision,r.reason,r.quality,r.dispatchMs,r.gazeConfirmed,Names[i],l?.state,
                        l?.requested,l?.actual,l?.closure,l?.responseMs,l?.completeMs,l?.grip,l?.released,l?.dropped,
                        l?.geometry,l?.penetrationMm,r.wristRequestMm,l?.wristMm,r.deviation,s.falseTriggers,
                        s.rejects,s.graspRate[i],s.drops[i],r.rejectedMs}.Select(Csv)));
                }
            }
            json.Write("]}");
            using var html=new StreamWriter(Path.Combine(folder,"report.html"),false,new UTF8Encoding(false));
            html.Write(@"<!doctype html><html lang=zh-CN><meta charset=utf-8><title>Neuralife · 运动控制实验</title>
<style>body{background:#081827;color:#dcf3ff;max-width:1140px;margin:5% auto;font:16px/1.65 system-ui}
h2,b{color:#50e1c8}small{color:#93bdd6}table{width:100%;border-collapse:collapse;font-variant-numeric:tabular-nums}
td,th{border-bottom:1px solid #284453;text-align:left;padding:8px}th{color:#75caff}a{color:#50e1c8}</style>
<h1>Neuralife　运动控制实验</h1><small>仅右手虚拟仿真　·　无硬件反馈　·　— 表示缺测　·　时间单位 ms</small>");
            html.Write($"<p>{H(s.session)}　{H(s.task)}　{H(s.origin)} {H(s.historyRun??"")} / {H(s.model)}　腕部辅助 {H(s.assisted)}　结束 {H(s.termination)}</p>");
            html.Write($"<p>决策 <b>{s.decisions}</b>　拒判 <b>{s.rejects}</b>　错误触发 <b>{H(s.falseTriggers)}</b>　目标来源 {H(s.targets)}</p>");
            html.Write("<h2>独立模拟反馈</h2><table><tr><th>模型<th>抓握成功 / 请求<th>成功率<th>脱手<th>最大代理穿透 mm<th>整路缺测步数<th>最长连续缺测步数<th>抓持缺测步数");
            for(int i=0;i<3;i++)
            {
                string ratio=s.attempts[i]>0?$"{s.successes[i]} / {s.attempts[i]}":"—";
                html.Write($"<tr><td>{Names[i]}<td>{ratio}<td>{H(s.graspRate[i]?.ToString("P1"))}<td>{H(s.drops[i])}<td>{H(s.peakPenetrationMm[i]?.ToString("F3"))}<td>{H(s.missingFrames[i])}<td>{H(s.longestMissingRun[i])}<td>{H(s.missingGripFrames[i])}");
            }
            html.Write("</table><p>成功要求稳定抓持后按指令释放并回到张手区间，全程无脱手和几何失效。未完成请求计入分母。</p><p>缺测只统计活动帧。抓持缺测仅计有模型反馈但缺少抓持读数的物体任务帧，与整路缺测分开。</p>");
            if(s.pairedSession!=null)
            {
                html.Write($"<h2>同一输入序列的辅助对照</h2><small>配对试次 {H(s.pairedSession)} · 成功率 / 脱手次数　·　缺测步数按整路 / 抓持列出</small><table><tr><th>模型<th>上次辅助 {H(!s.assisted)}<th>本次辅助 {H(s.assisted)}<th>上次缺测<th>本次缺测");
                for(int i=0;i<3;i++)
                    html.Write($"<tr><td>{Names[i]}<td>{H(s.pairedGraspRate[i]?.ToString("P1"))} / {H(s.pairedDrops[i])}<td>{H(s.graspRate[i]?.ToString("P1"))} / {H(s.drops[i])}<td>{H(s.pairedMissingFrames[i])} / {H(s.pairedMissingGripFrames[i])}<td>{H(s.missingFrames[i])} / {H(s.missingGripFrames[i])}");
                html.Write("</table>");
            }
            html.Write("<h2>事件与响应</h2><small>各手列为状态与首次响应 / 完成耗时。偏差为三路归一化闭合度极差。派发为仿真时钟差。</small><table><tr><th>时间<th>目标<th>预测 / 分数<th>执行<th>派发<th>抬腕请求 mm<th>Elena<th>ZRH300<th>RH5DG2<th>偏差<th>原因");
            foreach(var r in Events)
            {
                string time=r.rejectedMs.HasValue?$"{r.ms}（拒绝回退至 {r.rejectedMs}）":N(r.ms);
                html.Write($"<tr><td>{time}<td>{H(r.target)}<td>{H(r.prediction)} / {H(r.score?.ToString("F3"))}<td>{H(r.command)}<td>{H(r.dispatchMs)}<td>{H(r.wristRequestMm)}");
                for(int i=0;i<3;i++)
                {
                    var l=r.lanes?[i];
                    html.Write($"<td>{H(l?.state)} {H(l?.responseMs)}/{H(l?.completeMs)}");
                }
                html.Write($"<td>{H(r.deviation?.ToString("F3"))}<td>{H(r.reason)}");
            }
            html.Write("</table></html>");
            return folder;
        }
    }
}
