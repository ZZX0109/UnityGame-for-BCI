using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Text;
using Neuralife.Sdk;

namespace Neuralife.G2
{
    public enum MotorTask { Intent, Sync, Cylinder, Fault, Assistance, Gaze }

    // The only sockets here receive versioned data from localhost. No hardware client.
    public sealed class MotorSession : IDisposable
    {
        public readonly MotorTask Task;
        public readonly bool Assisted;
        public readonly MotorGate Gate;
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly int Duration;
        public readonly GazePreview Gaze = new GazePreview();
        public bool Fusion { get; private set; }
        public bool Looking;
        public bool Wrap => Task is MotorTask.Cylinder or MotorTask.Assistance or MotorTask.Gaze;
        public string HistoryRun => history?.Run;
        public bool Live => Gate.Origin == "live";
        public bool Waiting => Live && Gate.Last == null && !Gate.Stopped;
        public bool Decision { get; private set; }
        public string Target { get; private set; }
        // Last retains source evidence after STOP. Only the active estimate
        // can supply a displayed prediction or a score in a report.
        public MotorPacket ActiveEstimate => Gate.Stopped ? null : Gate.Last;
        // A local stop reason is not proof that the source reached its STOP.
        // The SDK consumes the final marker itself, without sending it to Gate.
        internal int? HistoryStopSequence => history?.Termination=="file_stop" &&
            Gate.Termination=="file_stop" && history.SampleMs==Duration ? history.Sequence : null;
        internal bool ReachedInputStop => !Live && Gate.Stopped && LastStepMs==(Duration+24)/25*25 &&
            (history!=null ? HistoryStopSequence.HasValue :
             rows!=null ? ReferenceEquals(Gate.Last,rows[rows.Count-1]) :
             Gate.Last?.command=="STOP" && Gate.Last.tMs==Duration);
        public int LastStepMs { get; private set; }
        public int? RejectedStepMs { get; private set; }
        public int AppliedMs { get; private set; }
        // AppliedMs follows each packet, including heartbeats. The first
        // applied step of the current motion is the coverage boundary.
        int motionAppliedMs;
        internal int? MotionAppliedMs => Gate.MotionSince.HasValue ? motionAppliedMs : null;
        public int? DelayMs => !Decision || Gate.Stopped || Gate.Last == null || Gate.Last.tMs>AppliedMs
            ? null : AppliedMs-Gate.Last.tMs;
        readonly List<MotorPacket> rows;
        readonly SdkHistory history;
        UdpClient receiver;
        readonly Func<byte[]> readLive;
        readonly Func<long> utcNowMs;
        long? lastLiveUtcMs;
        int next, batchStart;

        // Called only after source completion. The SDK can consume several
        // packets during one Pump. File playback consumes STOP as the last row.
        internal void CopyPreemptedTo(ReplayBatch batch)
        {
            if (history!=null) batch.AddRange(history.Batch);
            else if (rows!=null)
                for(int i=batchStart;i<next-1;i++)
                {
                    var p=rows[i];
                    batch.Add((p.seq,p.tMs,p.command,p.decision,p.prediction,p.score,p.reason));
                }
        }

        readonly Queue<MotorPacket> pending = new Queue<MotorPacket>();

        public MotorSession(MotorTask task, bool assist, string origin, string path = null, SdkHistory sdk = null)
            : this(task,assist,origin,path,sdk,null,null) { }

        internal MotorSession(MotorTask task,bool assist,string origin,string path,SdkHistory sdk,
                              Func<byte[]> readLive,Func<long> utcNowMs)
        {
            Task = task;
            Assisted = assist && Wrap;
            if (task == MotorTask.Fault && origin != "preset")
                throw new InvalidDataException("fault_requires_preset");
            if (origin == "history")
            {
                history = sdk ?? throw new InvalidDataException("missing_sdk_history");
                Duration = history.EndMs;
            }
            else if (origin == "preset") Duration = task == MotorTask.Fault ? 3300 : 9000;
            else if (origin == "live")
            {
                Duration = 600000;
                if (readLive == null) receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 17540));
                this.readLive = readLive ?? ReadDatagram;
                this.utcNowMs = utcNowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
            else
            {
                rows = MotorGate.Read(path, origin);
                Duration = rows[rows.Count-1].tMs;
            }
            Gate = new MotorGate(rows?[0].session ?? Id, origin);
        }

        byte[] ReadDatagram()
        {
            // Poll distinguishes an empty datagram from an empty socket.
            if (!receiver.Client.Poll(0,SelectMode.SelectRead)) return null;
            IPEndPoint endpoint = null;
            return receiver.Receive(ref endpoint);
        }

        bool ReadLiveTime(out long now)
        {
            now=utcNowMs();
            if (now<lastLiveUtcMs) return Gate.Stop("live_clock_reversed");
            lastLiveUtcMs=now;
            return true;
        }

        void Poll(int ms)
        {
            // Inspect even the packets after a not-yet-due sample. STOP preempts
            // every queued confirmation, including an earlier CLOSE in this tick.
            while (readLive() is byte[] data)
            {
                if (!ReadLiveTime(out long received)) return;
                void Reject(string reason) => Gate.CheckLiveBatch(pending,ms,received,reason);
                MotorPacket p;
                try { p = Wire.Decode<MotorPacket>(new UTF8Encoding(false, true).GetString(data)); }
                catch (Exception ex) when (ex is DecoderFallbackException || ex is SerializationException)
                { Reject("invalid_live"); return; }
                if (p.session != Gate.Session || p.origin != "live" || p.side != "right" ||
                    p.v != MotorPacket.Version || p.tMs > ms + MotorGate.Timeout)
                { Reject("session_or_clock"); return; }
                if (p.command == "STOP")
                {
                    Gate.PreemptLiveStop(pending,p,ms,received);
                    return;
                }
                if (pending.Count >= 3 || p.seq != (Gate.Last?.seq ?? -1)+1+pending.Count)
                { Reject("live_sequence"); return; }
                pending.Enqueue(p);
                // A future send time must not become valid by waiting in the queue.
                if (!Gate.CheckLiveBatch(pending,ms,received)) return;
            }
            // Once the stream starts, even an idle poll is a UTC observation.
            // It cannot refresh the source clock or create a decision.
            if (pending.Count==0 && Gate.Last==null) return;
            if (!ReadLiveTime(out long now) || pending.Count==0) return;
            // Recheck the complete prefix on the dispatch clock. Do not let
            // a newly arrived decision reset an already expired watchdog.
            if (!Gate.CheckLiveBatch(pending,ms,now) || pending.Peek().tMs>ms) return;
            var due=pending.Dequeue();
            if (pending.Count>0 && pending.Peek().tMs<=ms)
            { Gate.Stop("late_packet"); return; }
            if (Gate.Last!=null && !Gate.CheckClock(ms)) return;
            Gate.Receive(due,now);
        }

        // Separate evaluation schedule. This string is never read by the motion controller.
        string Cue(int ms) => Task == MotorTask.Fault ? "OPEN" :
            ms < 500 ? "REST" : ms < 1200 ? "OPEN" : ms < 6400 ? "CLOSE" : ms < 8200 ? "OPEN" : "REST";

        void Script(int ms)
        {
            Target = Cue(ms);
            // Revisiting a display step must not synthesize another packet.
            // Duplicate packets from an external source still fail the gate.
            if (Gate.Last?.tMs==ms || ms % 100 != 0 || Task == MotorTask.Fault && ms >= 3100) return;
            bool fault = Task == MotorTask.Fault;
            string command = fault ? (ms < 500 ? "REST" : ms < 1500 ? "CLOSE" :
                ms < 2100 ? "REJECT" : "OPEN") :
                ms < 500 ? "REST" : ms < 1200 ? "OPEN" : ms == 1200 ? "CLOSE" :
                ms < 6400 ? "HOLD" : ms < 8200 ? "OPEN" : ms < Duration ? "REST" : "STOP";
            Gate.Receive(new MotorPacket { session=Id, origin="preset", model=fault?"fault":"script",
                tMs=ms, seq=ms/100, command=command, decision=command != Gate.Command && command != "HOLD",
                reason=command=="REJECT"?"injected_reject":null });
        }

        void History(int ms)
        {
            history.Pump(ms*.001);
            if (history.Termination != null) { Gate.Stop(history.Termination); return; }
            if (history.Sequence == Gate.Last?.seq) return;
            Gate.Receive(new MotorPacket { session=Id, origin="history", model=history.Profile=="PRED"?"tangent":"fixture",
                seq=history.Sequence, tMs=history.SampleMs, command=history.Command, hz=512, channels=61,
                decision=history.IsDecision, score=history.Score, prediction=history.Prediction,
                reason=history.Command=="REJECT"?"below_threshold":null });
        }

        public void Step(int ms)
        {
            Decision = false;
            var previous = Gate.Last;
            var previousMotion = Gate.MotionSince;
            // The simulation clock may move backwards even when the new
            // value still exceeds Last.tMs. Reject before reading the queue.
            if (Live && !Gate.Stopped && ms<LastStepMs)
            {
                RejectedStepMs=ms;
                Gate.Stop("session_clock_reversed");
            }
            if (!Gate.Stopped)
            {
                LastStepMs=ms;
                if (Live) Poll(ms);
                else if (history != null) History(ms);
                else if (rows == null) Script(ms);
                else
                {
                    batchStart=next;
                    while (next < rows.Count && rows[next].tMs <= ms && !Gate.Stopped)
                        Gate.Receive(rows[next++]);
                }
                if (!Waiting) Gate.CheckClock(ms);
                if (ms >= Duration && !Gate.Stopped) Gate.Stop("duration");
            }
            if (Gate.Last != previous)
            {
                AppliedMs = ms;
                if (Gate.MotionSince!=previousMotion && !Gate.Stopped) motionAppliedMs=ms;
                Decision = Gate.Last.decision && !Gate.Stopped;
            }
            Fusion = Task == MotorTask.Gaze && Gaze.Update(ms, Looking,
                Decision && Gate.Command == "CLOSE", Gate.Stopped);
            if (Gate.Stopped) Dispose();
        }

        public void Dispose()
        {
            Gate.Stop("disposed");
            Decision=Fusion=Looking=false;
            receiver?.Close();
            receiver = null;
            history?.Dispose();
            pending.Clear();
        }
    }
}
