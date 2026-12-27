using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using Neuralife.Sdk;

namespace Neuralife.G2
{
    // No annotation, joint trajectory, target or confirmation can enter the decoder command.
    [DataContract]
    public sealed class MotorPacket
    {
        public const string Version = "neuralife.motor/1";
        [DataMember(IsRequired=true)] public string v = Version;
        [DataMember(IsRequired=true)] public string session;
        [DataMember(IsRequired=true)] public string origin;
        [DataMember(IsRequired=true)] public string model;
        [DataMember(IsRequired=true)] public string side = "right";
        [DataMember(IsRequired=true)] public int seq;
        [DataMember(IsRequired=true)] public int tMs;
        [DataMember(IsRequired=true)] public string command;
        [DataMember(IsRequired=true)] public bool decision;
        [DataMember(IsRequired=true)] public string quality = "ok";
        [DataMember] public string prediction;
        [DataMember] public string reason;
        [DataMember] public double? score;
        [DataMember] public int? hz;
        [DataMember] public int? channels;
        [DataMember] public string unit;
        [DataMember] public long? sentMs;
        [DataMember] public double[] c3, c4, cz, power;
    }

    public sealed class MotorGate
    {
        public readonly string Session, Origin;
        public MotorPacket Last { get; private set; }
        MotorPacket estimate;
        public string Termination { get; private set; }
        public bool Stopped => Termination != null;
        public string Command => Stopped ? "STOP" : Last?.command ?? "REST";
        // The most recent packet may be a heartbeat. Keep the first accepted
        // source time of the motion even when a report callback is skipped.
        internal int? MotionSince { get; private set; }
        public int ClosingSince => Command is "CLOSE" or "HOLD" ? MotionSince ?? -1 : -1;
        public const int Timeout = 250;

        public MotorGate(string session, string origin)
        {
            if (string.IsNullOrWhiteSpace(session) || session.Length > 96 ||
                !(origin is "synthetic" or "recorded" or "external" or "live" or "preset" or "history"))
                throw new InvalidDataException("unknown_source");
            Session = session;
            Origin = origin;
        }

        public bool Stop(string reason)
        {
            Termination ??= string.IsNullOrEmpty(reason) ? "stop" : reason;
            MotionSince = null;
            return false;
        }

        static bool Valid(double[] data) => data != null && data.Length > 0 && data.Length <= 256 &&
            Array.TrueForAll(data, x => double.IsFinite(x) && Math.Abs(x) < 1e16);

        // Match the Python decoder clock including a short terminal block.
        // Invalid termination still latches STOP but cannot validate a file.
        bool ValidStop(MotorPacket p)
        {
            if (Origin is "preset" or "history") return true;
            if (Last == null || p.decision || p.prediction != null || p.score.HasValue ||
                p.c3 != null || p.c4 != null || p.cz != null || p.power != null) return false;
            // Legacy live adapters may issue an unannotated stop. It must
            // still be free of predictions and carry a valid stream clock.
            if (Origin=="live" && p.reason==null) return p.quality=="ok";
            if (Origin=="external")
                return p.quality=="ok" || p.quality=="lost" && !string.IsNullOrWhiteSpace(p.reason);
            int hz=p.hz.Value, block=hz==250?25:64, period=hz==250?100:125;
            // Round on the absolute decoder clock. A 62.5 ms half-block
            // rounds up after an odd number of 125 ms blocks and down otherwise.
            int elapsed=p.tMs-Last.tMs;
            int absolute=(int)Math.Round(p.tMs*hz/1000.0);
            int samples=absolute-Last.tMs*hz/1000;
            bool aligned=samples>=1 && samples<=block && Math.Round(absolute*1000.0/hz)==p.tMs;
            if (p.quality=="lost")
                return p.reason=="invalid_signal" && aligned ||
                       p.reason=="flat_channel" && aligned && p.tMs>=1000 && p.tMs<=600000;
            return p.quality=="ok" && (
                p.reason=="end" && (Last.tMs>0 && elapsed==1 || aligned && samples<block) ||
                p.reason=="duration" && elapsed==period && p.tMs==600000);
        }

        bool ValidHeartbeat(MotorPacket p,bool raw)
        {
            if (raw)
            {
                if (estimate==null)
                    return p.prediction==null && p.score==null &&
                           (p.reason=="warmup" || Origin=="live" && p.reason==null);
                return p.prediction==estimate.prediction && p.score==estimate.score && p.reason==estimate.reason;
            }
            if (Origin!="external") return true;
            if (Last==null) return p.prediction==null && p.score==null && (p.reason==null || p.reason=="warmup");
            // External input may omit unchanged estimates. Changing to REST or
            // HOLD without a decision cannot introduce a new estimate.
            var prior=p.command==Command ? estimate : null;
            return (p.prediction==null || p.prediction==prior?.prediction) &&
                   (p.score==null || p.score==prior?.score) && (p.reason==null || p.reason==prior?.reason);
        }

        public bool Receive(MotorPacket p, long nowUtcMs = 0)
        {
            if (Stopped) return false;
            if (p == null || p.v != MotorPacket.Version || p.session != Session || p.origin != Origin ||
                p.side != "right" || string.IsNullOrWhiteSpace(p.model) || p.model.Length > 80)
                return Stop("identity");
            if (p.seq != (Last?.seq ?? -1) + 1 || p.tMs < 0 || p.tMs > 600000 ||
                (Last == null ? p.tMs != 0 : p.tMs <= Last.tMs || p.tMs - Last.tMs > Timeout))
                return Stop("sequence_or_clock");
            if (Origin == "live" && (!p.sentMs.HasValue || p.sentMs > nowUtcMs ||
                p.sentMs < nowUtcMs - Timeout || (Last != null && p.sentMs < Last.sentMs)))
                return Stop("stale_live");
            if (Last != null && (p.model != Last.model || p.hz != Last.hz ||
                p.channels != Last.channels || p.unit != Last.unit))
                return Stop("stream_changed");
            if (p.command == "STOP")
            {
                if (!ValidStop(p)) return Stop("invalid_stop");
                Last = p;
                return Stop(p.reason ?? (Origin=="live"?"live_stop":"file_stop"));
            }
            if (p.quality != "ok") return Stop("signal_lost");
            bool raw = Origin is "synthetic" or "recorded" or "live";
            if (raw && (Origin == "synthetic"
                ? p.hz != 250 || p.channels != 32 || p.model != "sim32" || p.unit != "uV"
                : p.hz != 512 || p.channels != 61 || !(p.model is "tangent" or "M1") ||
                  !(p.unit == "uV" || Origin == "recorded" && (p.unit=="GDF:0" || p.unit=="GDF:512"))))
                return Stop("montage");
            if (p.c3 != null || p.cz != null || p.c4 != null || p.power != null)
            {
                if (!raw || !Valid(p.c3) || !Valid(p.c4) || !Valid(p.cz) ||
                    p.c3.Length != p.c4.Length || p.c3.Length != p.cz.Length ||
                    p.c3.Length != (p.hz == 250 ? 25 : 64) ||
                    p.power != null && (!Valid(p.power) || p.power.Length != 40 ||
                                       Array.Exists(p.power, x => x < 0)))
                    return Stop("invalid_scope");
            }
            if (p.score.HasValue && (!double.IsFinite(p.score.Value) || p.score < 0 || p.score > 1))
                return Stop("score");
            if (!(p.command is "OPEN" or "CLOSE" or "REST" or "HOLD" or "REJECT") ||
                Last == null && p.command != "REST" || p.command == "HOLD" && ClosingSince < 0)
                return Stop("invalid_command");
            if (raw && (p.tMs>=600000 || p.tMs != p.seq*(Origin=="synthetic"?100:125)
                || p.decision != (p.seq%2==0 && p.tMs >= (Origin=="synthetic"?1000:2000))
                || !p.decision && p.command!=Command))
                return Stop("sample_clock");
            if (raw && p.decision && (!p.score.HasValue || !(p.prediction is "OPEN" or "CLOSE" or "REST")
                || p.command != (p.score < .6 ? "REJECT" : p.prediction)
                || p.reason != (p.score < .6 ? "low_score" : "")))
                return Stop("decoder_contract");
            if (!p.decision && p.command != Command && p.command != "REST" && p.command != "HOLD")
                return Stop("unmarked_decision");
            if (!p.decision && !ValidHeartbeat(p,raw)) return Stop("heartbeat_changed");
            if (p.decision || Origin=="external" && (Last==null || p.command!=Command)) estimate=p;
            bool sustained=ClosingSince>=0 && (p.command is "CLOSE" or "HOLD");
            if (Last==null || p.command!=Command && !sustained) MotionSince=p.tMs;
            Last = p;
            return true;
        }

        // Check the prefix even when the next datagram cannot be decoded
        // or fails admission. A later error cannot erase an earlier fault.
        MotorGate ProbePending(IEnumerable<MotorPacket> pending,int ms,long nowUtcMs)
        {
            // Receive replaces references and never mutates packets. The
            // probe may validate a queued decision without applying it.
            var probe=(MotorGate)MemberwiseClone();
            foreach (var packet in pending)
            {
                if (!probe.Receive(packet,nowUtcMs)) break;
                if (packet.tMs<ms-Timeout) { probe.Stop("late_packet"); break; }
            }
            return probe;
        }

        // The head may be due while a later heartbeat is still ahead of
        // the host clock. Validate that heartbeat without applying either.
        internal bool CheckLiveBatch(IEnumerable<MotorPacket> pending,int ms,long nowUtcMs,string error=null)
        {
            if (Stopped) return false;
            string failure=ProbePending(pending,ms,nowUtcMs).Termination ?? error;
            return failure==null || Stop(failure);
        }

        internal void PreemptLiveStop(IEnumerable<MotorPacket> pending,MotorPacket stop,int ms,long nowUtcMs)
        {
            if (Stopped) return;
            var probe=ProbePending(pending,ms,nowUtcMs);
            if (probe.Stopped) { Stop(probe.Termination); return; }
            if (Origin!="live" || stop?.command!="STOP") { Stop("invalid_stop"); return; }
            probe.Receive(stop,nowUtcMs);
            if (probe.Last==stop)
            {
                if (stop.tMs<ms-Timeout) { Stop("late_packet"); return; }
                Last=stop;
            }
            Stop(probe.Termination);
        }

        public bool CheckClock(int ms)
        {
            if (Stopped) return false;
            return Last != null && ms >= Last.tMs && ms-Last.tMs <= Timeout || Stop("signal_timeout");
        }

        // Validate the entire recording before showing any motion. Only STOP may
        // share a 25 ms tick with an earlier decision, and supersedes it.
        public static List<MotorPacket> Read(string path, string origin)
        {
            if (!(origin is "external" or "synthetic" or "recorded"))
                throw new InvalidDataException("file_source");
            var rows = new List<MotorPacket>();
            MotorGate gate = null;
            using var stream = File.OpenRead(path);
            if (stream.Length > 32*1024*1024) throw new InvalidDataException("file_size");
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            while (reader.ReadLine() is string line)
            {
                var p = Wire.Decode<MotorPacket>(line);
                gate ??= new MotorGate(p.session, origin);
                if (rows.Count >= 24002 || gate.Stopped ||
                    gate.Last != null && p.command != "STOP" && (p.tMs+24)/25 == (gate.Last.tMs+24)/25)
                    throw new InvalidDataException("ambiguous_tick");
                if (!gate.Receive(p) && gate.Last != p)
                    throw new InvalidDataException(gate.Termination);
                rows.Add(p);
            }
            if (gate?.Last?.command != "STOP") throw new InvalidDataException("missing_stop");
            return rows;
        }
    }

    // Mouse dwell is an explicitly simulated gaze target. Preview only, no actuator output.
    public sealed class GazePreview
    {
        int start = -1, last = -1;
        public bool Update(int ms, bool onObject, bool confirmed, bool stopped)
        {
            if (stopped || !onObject || ms < last || ms-last > 150) start = -1;
            if (onObject && !stopped && start < 0) start = ms;
            last = ms;
            return start >= 0 && ms-start >= 800 && confirmed;
        }
    }
}
