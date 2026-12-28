using System;
using System.Linq;
using System.IO;
using Neuralife.G2;

// Only used for compilation of SdkHistory.Read; no Unity JSON parsing is claimed.
namespace UnityEngine
{
    static class JsonUtility
    {
        public static T FromJson<T>(string s) => throw new NotSupportedException();
    }
}

class LogicTests
{
    static int checks;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        checks++;
    }
    static MotorPacket P(int seq, string cmd = "REST") => new MotorPacket
    {
        seq=seq, tMs=100*seq, decision=true, command=cmd, model="fixture",
        session="new", origin="external"
    };
    static void Bad(string test, Action<MotorPacket> mutate)
    {
        var gate = new MotorGate("new","external");
        gate.Receive(P(0));
        gate.Receive(P(1,"CLOSE"));
        var p = P(2,"HOLD");
        mutate(p);
        Check(!gate.Receive(p) && gate.Stopped && !gate.Receive(P(2,"CLOSE")) &&
              gate.ClosingSince == -1, test);
    }
    // The same two warmup heartbeats can arrive with the initial REST,
    // after REST, or in separate polls before either heartbeat is due.
    static void HeartbeatStops()
    {
        int trials=0, wrong=0, evidence=0, exceptions=0;
        foreach(string batch in new[]{"initial","together","split"})
        foreach(string prefix in new[]{"ok","drift","expired","loss","model"})
        foreach(string tail in new[]{"end","invalid_signal","wrong_side","future","duplicate",
                                       "gap","bad_end","utf8","json","empty","stale"})
        {
            using var live=new MotorSession(MotorTask.Gaze,false,"live");
            using var sender=new System.Net.Sockets.UdpClient();
            var report=new MotorReport(live);
            MotorPacket Beat(int n) => new MotorPacket {
                session=live.Id, origin="live", model="M1", unit="uV", channels=61, hz=512,
                seq=n, tMs=125*n, command="REST", reason="warmup",
                sentMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            void SendBytes(byte[] bytes) => sender.Send(bytes,bytes.Length,"127.0.0.1",17540);
            void Send(MotorPacket p) => SendBytes(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
            Send(Beat(0));
            if(batch!="initial") live.Step(0);
            var before=live.Gate.Last;
            var first=Beat(1);
            var second=Beat(2);
            var stop=Beat(3);
            stop.command="STOP"; stop.tMs=251; stop.reason="end";
            if(prefix=="drift") first.score=.8;
            if(prefix=="expired") first.sentMs-=1000;
            if(prefix=="loss") second.quality="lost";
            if(prefix=="model") second.model="tangent";
            Send(first);
            if(batch=="split") live.Step(0);
            Send(second);
            switch(tail)
            {
                case "invalid_signal": stop.tMs=252; stop.quality="lost"; stop.reason=tail; break;
                case "wrong_side": stop.side="left"; break;
                case "future": stop.tMs=276; break;
                case "duplicate": Send(Beat(2)); break;
                case "gap": var gap=Beat(4); gap.tMs=260; Send(gap); break;
                case "empty": SendBytes(Array.Empty<byte>()); break;
                case "bad_end": stop.decision=true; break;
                case "utf8": SendBytes(new byte[]{255}); break;
                case "json": SendBytes(new byte[]{123,125}); break;
                case "stale": stop.sentMs-=1000; break;
            }
            Send(stop);
            Send(Beat(1)); // stale trailing traffic cannot revive a stopped session
            string expected=prefix switch {
                "drift"=>"heartbeat_changed", "expired"=>"stale_live",
                "loss"=>"signal_lost", "model"=>"stream_changed", _=>tail switch {
                    "wrong_side" or "future"=>"session_or_clock",
                    "duplicate" or "gap"=>"live_sequence", "bad_end"=>"invalid_stop",
                    "utf8" or "json" or "empty"=>"invalid_live", "stale"=>"stale_live", _=>tail
                }
            };
            try { live.Step(25); }
            catch(Exception e) when(e is System.Text.DecoderFallbackException ||
                                    e is System.Runtime.Serialization.SerializationException)
            { exceptions++; trials++; continue; }
            var tick=new MotorTick{ms=25};
            report.Add(live,tick);
            if(live.Gate.Termination!=expected || tick.reason!=expected || report.Summary.termination!=expected)
                wrong++;
            bool terminal=expected=="end" || expected=="invalid_signal";
            if(tick.seq!=(terminal?3:before?.seq) || tick.sourceMs!=(terminal?stop.tMs:before?.tMs) ||
               tick.quality!=(terminal?stop.quality:"stopped") || terminal && live.DelayMs.HasValue) evidence++;
            live.Step(50);
            if(tick.command!="STOP" || tick.dispatchMs.HasValue || tick.prediction!=null || tick.score.HasValue ||
               live.Gate.Command!="STOP" || live.Fusion || live.Decision || live.Waiting ||
               live.Gate.ClosingSince!=-1 || report.Summary.decisions!=0 || live.Gate.Receive(first,first.sentMs.Value))
                throw new Exception("heartbeat batch escaped STOP");
            trials++;
        }
        Check(trials==165 && exceptions+wrong+evidence==0,
              $"multi-heartbeat stops={trials} wrong causes={wrong} wrong evidence={evidence} exceptions={exceptions}");
    }

    // All timestamps are explicit. No socket, sleep or model is involved.
    static void QueueBoundaries()
    {
        int cases=0, wrong=0, escaped=0, evidence=0, delays=0;
        foreach(bool split in new[]{false,true})
        foreach(int age in new[]{249,250,251})
        foreach(int elapsed in new[]{249,250,251})
        foreach(string tail in new[]{"single","pair","drift","lost"})
        foreach(string end in new[]{"none","end","bad"})
        {
            long now=7000;
            var packets=new System.Collections.Generic.Queue<byte[]>();
            using var live=new MotorSession(MotorTask.Gaze,false,"live",null,null,
                () => packets.Count==0?null:packets.Dequeue(),()=>now);
            var report=new MotorReport(live);
            MotorPacket Beat(int n) => new MotorPacket {
                session=live.Id,origin="live",model="M1",unit="uV",channels=61,hz=512,
                seq=n,tMs=n*125,command="REST",reason="warmup",sentMs=now
            };
            void Send(MotorPacket p) =>
                packets.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
            for(int n=0;n<=15;n++)
            {
                now=7000+n*125;
                Send(Beat(n));
                live.Step(n*125);
            }
            if(live.Gate.Last?.seq!=15 || live.Gate.Stopped) throw new Exception("queue warmup");
            if(live.DelayMs.HasValue) delays++;
            var close=Beat(16);
            close.sentMs=10000-age;
            close.command=close.prediction="CLOSE"; close.score=.8; close.reason=""; close.decision=true;
            Send(close);
            if(split) { now=9800; live.Step(1950); }
            now=10000;
            if(tail!="single")
            {
                var beat=Beat(17);
                beat.command=beat.prediction="CLOSE"; beat.reason=""; beat.score=tail=="drift"?.7:.8;
                if(tail=="lost") beat.quality="lost";
                Send(beat);
            }
            int seq=tail=="single"?17:18, source=(seq-1)*125+1;
            if(end!="none")
            {
                var stop=Beat(seq);
                stop.tMs=source; stop.command="STOP"; stop.reason="end"; stop.decision=end=="bad";
                Send(stop);
            }
            string expected=age>250?"stale_live":tail=="drift"?"heartbeat_changed":tail=="lost"?"signal_lost":
                end=="bad"?"invalid_stop":end=="end"?"end":tail=="pair" && elapsed>=250?"late_packet":
                elapsed>250?"signal_timeout":null;
            int ms=1875+elapsed;
            live.Step(ms);
            var tick=new MotorTick{ms=ms};
            report.Add(live,tick);
            bool applied=expected==null, terminal=expected=="end";
            if(live.Gate.Termination!=expected || report.Summary.termination!=expected ||
               !applied && tick.reason!=expected) wrong++;
            if(tick.seq!=(terminal?seq:applied?16:15) || tick.sourceMs!=(terminal?source:applied?2000:1875) ||
               tick.quality!=(terminal || applied?"ok":"stopped")) evidence++;
            if(tick.dispatchMs!=(applied?ms-2000:(int?)null) || live.DelayMs!=tick.dispatchMs) delays++;
            if(tick.command!=(applied?"CLOSE":"STOP") || tick.decision!=applied ||
               report.Summary.decisions!=(applied?1:0) || !applied && (live.Gate.ClosingSince!=-1 ||
               tick.prediction!=null || tick.score!=null || live.Fusion || live.Gate.Receive(close,now))) escaped++;
            cases++;
        }
        Check(cases==216 && wrong+escaped+evidence+delays==0,
              $"queue boundaries={cases} wrong causes={wrong} action errors={escaped} evidence errors={evidence} delay errors={delays}");
    }

    static void ReceiptClock()
    {
        // Delivery and dispatch have separate UTC readings. Advance time
        // either between polls or as the last datagram finishes decoding.
        foreach(bool split in new[]{false,true})
        foreach(int sent in new[]{9001,9000,8999,9101,9251})
        {
            long now=8750;
            int reads=0;
            var bytes=new System.Collections.Generic.Queue<byte[]>();
            byte[] Read()
            {
                if(bytes.Count>0) { reads++; return bytes.Dequeue(); }
                if(!split && reads==2) now=9250;
                return null;
            }
            using var live=new MotorSession(MotorTask.Sync,false,"live",null,null,Read,()=>now);
            void Send(int seq,int stamp)
            {
                var packet=new MotorPacket { session=live.Id, origin="live", model="M1", unit="uV",
                    hz=512,channels=61,seq=seq,tMs=seq*125,command="REST",reason="warmup",sentMs=stamp };
                bytes.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(packet)));
            }
            Send(0,8750);
            live.Step(0);
            now=9100;
            Send(1,sent);
            if(split)
            {
                live.Step(25);
                if(live.Gate.Stopped!=(sent>now) || live.Gate.Last?.seq!=0)
                    throw new Exception("early heartbeat acceptance");
                now=9250;
            }
            live.Step(125);
            bool ok=sent==9000 || sent==9001;
            Check(live.Gate.Last?.seq==(ok?1:0) && live.Gate.Termination==(ok?null:"stale_live") &&
                  !live.Decision && !live.DelayMs.HasValue && reads==2,
                  $"receipt/dispatch UTC split={split} sent={sent}");
        }
    }

    // Simulate clock changes without changing the system clock. Each
    // scenario starts after a previously accepted CLOSE + gaze confirmation.
    static void StopOrdering(string root)
    {
        int cases=0, causes=0, active=0, source=0, oldFields=0, repeats=0, backwards=0;
        foreach(string model in new[]{"M1","tangent"})
        foreach(string manual in new[]{"manual_stop","manual_takeover"})
        foreach(bool manualFirst in new[]{true,false})
        foreach(bool populated in new[]{true,false})
        foreach(string fault in new[]{"host","receipt","dispatch","sender","valid","lost"})
        {
            long now=8000;
            bool reverseOnDrain=false;
            int reads=0;
            var packets=new System.Collections.Generic.Queue<byte[]>();
            byte[] Read()
            {
                reads++;
                if(packets.Count>0) return packets.Dequeue();
                if(reverseOnDrain) { now-=25; reverseOnDrain=false; }
                return null;
            }
            using var live=new MotorSession(MotorTask.Gaze,false,"live",null,null,Read,()=>now);
            var report=new MotorReport(live);
            void Send(int n)
            {
                bool close=n==16 || n==17;
                var p=new MotorPacket {
                    session=live.Id,origin="live",model=model,unit="uV",channels=61,hz=512,
                    seq=n,tMs=n*125,command=close?"CLOSE":"REST",reason=close?"":"warmup",
                    prediction=close?"CLOSE":null,score=close?.85:null,decision=n==16,
                    sentMs=n==17 && fault=="sender"?9999:8000+Math.Min(n,16)*125
                };
                if(n==18)
                {
                    p.command="STOP";
                    p.tMs=fault=="lost"?2127:2126;
                    p.reason=fault=="lost"?"invalid_signal":"end";
                    p.quality=fault=="lost"?"lost":"ok";
                }
                packets.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
            }
            live.Looking=true;
            for(int n=0;n<=16;n++) { now=8000+125*n; Send(n); live.Step(n*125); }
            var confirmed=new MotorTick{ms=2000};
            report.Add(live,confirmed);
            if(!live.Fusion || !confirmed.decision || confirmed.score!=.85 || confirmed.gazeConfirmed!=true)
                throw new Exception("invalid gaze prefix");
            void Manual() { live.Gate.Stop(manual); live.Dispose(); }
            int lastRead=reads;
            int stamp=manualFirst?2025:fault=="host"?2050:2075;
            if(manualFirst)
            {
                Send(17); Send(18);
                Manual();
                if(live.Decision || live.Fusion || live.Looking) active++;
                now-=25;
                live.Step(1975);
                if(reads!=lastRead) throw new Exception("manual stop consumed trailing traffic");
            }
            else
            {
                now=10050; Send(17);
                int first=fault=="host"?2075:2050;
                live.Step(first);
                if(!live.Gate.Stopped) report.Add(live,new MotorTick{ms=first});
                if(fault=="receipt") now-=25;
                if(fault=="dispatch") reverseOnDrain=true;
                else Send(18);
                live.Step(stamp);
                Manual();
            }
            string expected=manualFirst?manual:fault switch {
                "host"=>"session_clock_reversed","receipt" or "dispatch"=>"live_clock_reversed",
                "sender"=>"stale_live","lost"=>"invalid_signal",_=>"end"
            };
            bool accepted=expected=="end" || expected=="invalid_signal";
            var stop=new MotorTick{ms=stamp};
            if(populated)
            {
                stop.score=.85; stop.prediction="CLOSE"; stop.gazeConfirmed=true; stop.dispatchMs=0;
                stop.wristRequestMm=80; stop.deviation=.2;
                stop.lanes=Enumerable.Range(0,3).Select(_=>new MotorLane{state="stale"}).ToArray();
            }
            report.Add(live,stop);
            if(live.Gate.Termination!=expected || stop.reason!=expected || report.Summary.termination!=expected)
                causes++;
            if(stop.command!="STOP" || stop.seq!=(accepted?18:16) ||
               stop.sourceMs!=(accepted?(fault=="lost"?2127:2126):2000) ||
               stop.quality!=(accepted?(fault=="lost"?"lost":"ok"):"stopped")) source++;
            if(stop.decision || stop.score!=null || stop.prediction!=null || stop.gazeConfirmed!=null ||
               stop.dispatchMs!=null || stop.wristRequestMm!=null || stop.deviation!=null) oldFields++;
            if(stop.ms<report.Ticks[report.Ticks.Count-2].ms) backwards++;
            int size=report.Ticks.Count;
            live.Step(0);
            report.Add(live,new MotorTick{ms=0});
            if(report.Ticks.Count!=size || report.Summary.decisions!=1 ||
               report.Events.Count(t=>t.command=="STOP")!=1) repeats++;
            int? rejected=expected=="session_clock_reversed"?2050:null;
            if(live.ActiveEstimate!=null || live.Gate.Last==null || live.Gate.ClosingSince!=-1 ||
               live.DelayMs!=null || stop.rejectedMs!=rejected || report.ElapsedMs!=stop.ms ||
               confirmed.prediction!="CLOSE" || confirmed.score!=.85 || confirmed.gazeConfirmed!=true)
                throw new Exception("stale estimate or lost audit prefix");
            string path=report.Export(root);
            using var exported=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(path,"results.json")));
            var frames=exported.RootElement.GetProperty("frames");
            var last=frames[frames.GetArrayLength()-1];
            var missing=System.Text.Json.JsonValueKind.Null;
            if(frames.GetArrayLength()!=size || last.GetProperty("reason").GetString()!=expected ||
               last.GetProperty("ms").GetInt32()!=stop.ms || last.GetProperty("seq").GetInt32()!=stop.seq ||
               last.GetProperty("sourceMs").GetInt32()!=stop.sourceMs ||
               (rejected.HasValue?last.GetProperty("rejectedMs").GetInt32()!=rejected:
                                  last.GetProperty("rejectedMs").ValueKind!=missing) ||
               new[]{"score","prediction","dispatchMs","gazeConfirmed","lanes","deviation","wristRequestMm"}
                   .Any(k=>last.GetProperty(k).ValueKind!=missing))
                throw new Exception("inconsistent terminal JSON "+expected);
            // This fixture contains only scalar values without quoted commas.
            var csv=File.ReadAllLines(Path.Combine(path,"frames.csv"));
            var columns=csv[0].Split(',');
            if(csv.Length!=1+3*size) throw new Exception("terminal CSV row count");
            foreach(string line in csv.Skip(csv.Length-3))
            {
                var values=line.Split(',');
                string Get(string name) => values[Array.IndexOf(columns,name)].Trim('"');
                if(values.Length!=columns.Length || Get("command")!="STOP" || Get("reason")!=expected ||
                   Get("ms")!=stop.ms.ToString() || Get("rejectedMs")!=rejected.ToString() ||
                   Get("sourceMs")!=stop.sourceMs.ToString() || Get("quality")!=stop.quality ||
                   new[]{"prediction","score","dispatchMs","gazeConfirmed","actual","state"}.Any(k=>Get(k)!=""))
                    throw new Exception("inconsistent terminal CSV "+expected);
            }
            string html=File.ReadAllText(Path.Combine(path,"report.html"));
            if(!html.Contains(expected) || html.Contains("拒绝回退至 2050")!=rejected.HasValue)
                throw new Exception("inconsistent terminal HTML "+expected);
            cases++;
        }
        Check(cases==96 && causes+active+source+oldFields+repeats+backwards==0,
              $"stop ordering={cases} causes={causes} active={active} source={source} fields={oldFields} repeated={repeats} backwards={backwards}");
    }

    // A render loop can poll more than once at the same simulation time.
    // Neither an empty read nor a delayed callback is a new decision.
    static void IdlePolls()
    {
        int cases=0, causes=0, evidence=0, staleReports=0, replays=0;
        foreach(string model in new[]{"M1","tangent"})
        foreach(int last in new[]{0,16})
        foreach(int advance in new[]{0,25})
        foreach(int delta in new[]{-1,0,1})
        foreach(string tail in new[]{"empty","beat","end","invalid_signal","drift","old_beat","old_stop","null"})
        {
            long now=8000;
            var packets=new System.Collections.Generic.Queue<byte[]>();
            byte[] Read() => packets.Count==0?null:packets.Dequeue();
            using var old=new MotorSession(MotorTask.Gaze,false,"live",null,null,Read,()=>now);
            using var live=new MotorSession(MotorTask.Gaze,false,"live",null,null,Read,()=>now);
            MotorPacket Beat(int seq) => new MotorPacket {
                session=live.Id,origin="live",model=model,unit="uV",channels=61,hz=512,
                seq=seq,tMs=seq*125,command=seq>=16?"CLOSE":"REST",decision=seq==16,
                reason=seq>=16?"":"warmup",prediction=seq>=16?"CLOSE":null,
                score=seq>=16?.85:null,sentMs=now
            };
            void Send(MotorPacket p) =>
                packets.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
            var oldStart=Beat(0); oldStart.session=old.Id;
            Send(oldStart); old.Step(0); old.Gate.Stop("manual_stop"); old.Dispose();
            // The new session has an independent UTC history.
            now=5000;
            live.Step(0);
            if(!live.Waiting) throw new Exception("prior clock leaked into waiting session");
            var report=new MotorReport(live);
            live.Looking=true;
            for(int n=0;n<=last;n++)
            {
                now=5000+125*n;
                Send(Beat(n)); live.Step(n*125);
            }
            int ms=125*last+advance;
            report.Add(live,new MotorTick{ms=last*125});
            int decisions=last==16?1:0;
            if(report.Summary.decisions!=decisions || live.Fusion!=(last==16))
                throw new Exception("bad idle prefix");
            var lateReport=new MotorReport(live);
            lateReport.Add(old,new MotorTick{ms=5000});
            lateReport.Add(live,new MotorTick{ms=last*125});
            if(lateReport.Ticks.Count!=1 || lateReport.Ticks[0].seq!=last ||
               lateReport.Summary.termination!=null || lateReport.Summary.decisions!=decisions) staleReports++;

            now+=40;
            live.Step(ms); // no packet, no pending dispatch
            if(live.Fusion || live.Decision || live.DelayMs.HasValue || live.Gate.Stopped)
                throw new Exception("decision replay on empty poll");
            now+=delta;
            var beat=Beat(last+1);
            if(tail=="old_beat") beat.session=old.Id;
            if(tail=="drift") beat.score=.7;
            if(tail!="empty") Send(beat);
            if(tail=="null") packets.Enqueue(System.Text.Encoding.UTF8.GetBytes("null"));
            if(tail is "end" or "invalid_signal" or "drift" or "old_stop" or "old_beat")
            {
                bool loss=tail=="invalid_signal";
                var stop=Beat(last+2);
                stop.tMs=beat.tMs+(loss?2:1); stop.reason=loss?"invalid_signal":"end";
                stop.command="STOP"; stop.prediction=null; stop.score=null; stop.decision=false;
                stop.quality=loss?"lost":"ok";
                if(tail=="old_stop") stop.session=old.Id;
                Send(stop);
            }
            string expected=delta<0?"live_clock_reversed":tail switch {
                "empty" or "beat"=>null, "drift"=>"heartbeat_changed",
                "old_stop" or "old_beat"=>"session_or_clock", "null"=>"invalid_live", _=>tail
            };
            live.Step(ms);
            var tick=new MotorTick{ms=ms};
            report.Add(live,tick);
            if(live.Gate.Termination!=expected || report.Summary.termination!=expected) causes++;
            bool terminal=expected is "end" or "invalid_signal";
            if(tick.seq!=(terminal?last+2:last) || tick.sourceMs!=(terminal?
               beat.tMs+(expected=="end"?1:2):last*125) || tick.command!=(expected==null?
               last==16?"CLOSE":"REST":"STOP") || tick.dispatchMs.HasValue ||
               expected!=null && (tick.prediction!=null || tick.score!=null || tick.gazeConfirmed!=null)) evidence++;
            if(expected!=null)
            {
                Send(Beat(last+1));
                int pending=packets.Count;
                live.Step(ms);
                if(packets.Count!=pending || !live.Gate.Stopped) replays++;
            }
            else if(tail=="beat")
            {
                now+=85; live.Step(beat.tMs);
                if(live.Gate.Last?.seq!=last+1 || live.Gate.Stopped) replays++;
            }
            if(live.Decision || live.Fusion || tick.decision || report.Summary.decisions!=decisions) replays++;
            cases++;
        }
        Check(cases==192 && causes+evidence+staleReports+replays==0,
              $"idle polls={cases} causes={causes} evidence={evidence} stale reports={staleReports} replay checks={replays}");
    }

    static void ReplayIsolation(string path)
    {
        using var first=new MotorSession(MotorTask.Sync,false,"synthetic",path);
        using var again=new MotorSession(MotorTask.Sync,false,"synthetic",path);
        if(first.Id==again.Id || first.Gate.Session!=again.Gate.Session)
            throw new Exception("replay fixture requires one stream and two runs");
        var current=new MotorReport(again);
        var previous=new MotorReport(first);
        var schedule=path+".targets.csv";
        File.WriteAllLines(schedule,new[]{"0,REST","1000,OPEN"});
        current.ReadTargets(schedule);
        for(int ms=0;ms<=1000;ms+=25) first.Step(ms);
        var delayed=new MotorTick{ms=1000};
        current.Add(first,delayed);
        previous.Add(first,delayed);
        first.Dispose();
        again.Step(0);
        current.Add(again,new MotorTick{ms=0});
        current.Add(first,new MotorTick{ms=1025});
        again.Step(25);
        current.Add(again,new MotorTick{ms=25});
        Check(previous.Summary.decisions==1 && current.Summary.decisions==0 &&
              current.Ticks.Count==2 && current.Summary.termination==null &&
              current.Ticks.All(t=>t.target=="REST" && t.command=="REST" && t.seq==0) &&
              current.ElapsedMs==25 && current.Events.Count==1 && !again.Gate.Stopped,
              "same-file replay isolates delayed decisions, stops and evaluation cues");
    }

    static void IdleWatchdog()
    {
        long now=9000;
        var packets=new System.Collections.Generic.Queue<byte[]>();
        using var live=new MotorSession(MotorTask.Sync,false,"live",null,null,
            () => packets.Count==0?null:packets.Dequeue(),()=>now);
        var p=new MotorPacket {session=live.Id,origin="live",model="M1",unit="uV",channels=61,hz=512,
                                seq=0,tMs=0,command="REST",reason="warmup",sentMs=now};
        packets.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
        live.Step(0);
        for(int i=0;i<10;i++) { now+=25; live.Step(250); }
        Check(!live.Gate.Stopped && live.Gate.Last?.seq==0 && !live.Decision,
              "empty polls preserve inclusive source timeout");
        now++;
        live.Step(251);
        Check(live.Gate.Termination=="signal_timeout" && live.Gate.Last?.seq==0 && live.ActiveEstimate==null,
              "empty polls never refresh the source watchdog");
    }

    // Drive the real SDK replay clock. Only the lane observations are fixtures.
    static void GraspRounds(string file)
    {
        MotorReport Run(bool assist, int mask, string fault="", int omit=-1)
        {
            string csv="R2_INTENT,0,SIM\n0,0,REST\n";
            int seq=1;
            for(int round=0;round<2;round++)
            foreach(string command in new[]{"CLOSE","HOLD",(mask&(1<<round))==0?"HOLD":"CLOSE",
                                             "HOLD","OPEN","REST"})
            {
                csv+=$"{seq},{100*seq},{command}\n";
                seq++;
            }
            csv+=$"{seq},{100*seq},STOP\n";
            using var m=new MotorSession(MotorTask.Assistance,assist,"history",sdk:new SdkHistory(csv,"rounds",true));
            var log=new MotorReport(m);
            for(int t=0;t<=m.Duration;t+=25)
            {
                m.Step(t);
                if(t==omit) continue;
                int u=t%600;
                if(t<m.Duration && u>=100 && u<500 && m.Gate.ClosingSince!=t-u+100) throw new Exception($"changed close clock at {t} {m.Gate.Command} {m.Gate.ClosingSince} {m.Gate.Termination}");
                var lanes=Enumerable.Range(0,3).Select(i=>{
                    bool dropOnly=i==2 && fault=="drop_only" && t==225;
                    bool hole=dropOnly || i==2 && (fault=="missing" && t==225 || fault=="late" && t==100 || fault=="blind");
                    bool noDrop=(hole && !dropOnly) || i==2 && (fault=="no_drop_channel" || fault=="drop_gap" && t==250);
                    bool dropped=dropOnly || i==0 && fault=="drop" && t>=225 && t<=250 ||
                                 i==2 && fault=="drop_gap" && (t==225 || t==275);
                    return new MotorLane{
                        closure=u<150 || u>=525 ? 0 : u<200 ? .25 : 1,
                        grip=hole?null:u>=325 && u<500, geometry=hole?null:!(i==1 && fault=="geometry" && t==225),
                        dropped=noDrop?null:dropped,
                        released=hole?null:u==500
                    };
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
            }
            if(log.Summary.termination!="file_stop" || log.Ticks.Count!=(omit<0?53:52))
                throw new Exception("incomplete replay fixture");
            return log;
        }

        int cases=0, counts=0, times=0, pairs=0, source=0;
        foreach(int mask in Enumerable.Range(0,4))
        foreach(string fault in new[]{"","drop","geometry","missing","late","blind"})
        foreach(bool assist in new[]{false,true})
        {
            var a=Run(assist,mask,fault);
            var b=Run(!assist,mask);
            var s=a.Summary;
            var rates=new double?[]{fault=="drop"?.5:1,fault=="geometry"?.5:1,
                                     fault=="blind"?null:(fault=="missing" || fault=="late")?.5:1};
            if(!s.graspRate.SequenceEqual(rates) || s.attempts[0]!=2 || s.attempts[1]!=2 ||
               s.attempts[2]!=(fault=="blind"?0:2) || s.drops[0]!=(fault=="drop"?1:0) ||
               fault=="blind" && s.drops[2]!=null) counts++;
            if(a.Ticks.Where(t=>t.command=="CLOSE" || t.command=="HOLD").Any(t=>
                t.lanes.Where((l,i)=>l.responseMs!=(t.ms%600==150?50:(int?)null) ||
                    l.completeMs!=(t.ms%600==325 && !(fault=="blind" && i==2)?225:(int?)null)).Any())) times++;
            if(!b.PairWith(a) || b.Summary.pairedSession!=s.session ||
               !b.Summary.pairedGraspRate.SequenceEqual(rates) || !b.Summary.pairedDrops.SequenceEqual(s.drops)) pairs++;
            if(s.decisions!=6+(mask&1)+(mask>>1) || a.Events.Count(t=>t.decision)!=s.decisions) source++;
            cases++;
        }
        int dropErrors=0;
        foreach(int mask in Enumerable.Range(0,4))
        foreach(string fault in new[]{"no_drop_channel","drop_only","drop_gap"})
        foreach(bool assist in new[]{false,true})
        {
            var a=Run(assist,mask,fault);
            var b=Run(!assist,mask);
            int? expected=fault=="no_drop_channel"?null:1;
            if(a.Summary.drops[2]!=expected || a.Summary.successes[2]!=(expected.HasValue?1:0) ||
               !b.PairWith(a) || b.Summary.pairedDrops[2]!=expected) dropErrors++;
        }
        Check(dropErrors==0,$"independent drop evidence across 24 paired rounds, errors={dropErrors}");
        var on=Run(true,3);
        var off=Run(false,3,"drop");
        bool matched=on.PairWith(off);
        bool mismatch=on.PairWith(Run(false,1));
        var folder=on.Export(Path.GetDirectoryName(file));
        bool stale=on.Summary.pairedSession!=null || on.Summary.pairedGraspRate!=null || on.Summary.pairedDrops!=null ||
            File.ReadAllText(Path.Combine(folder,"results.json")).Contains(off.Summary.session) ||
            File.ReadAllText(Path.Combine(folder,"report.html")).Contains(off.Summary.session);
        int gaps=new[]{0,175,225,300,500,700,1225}.Count(t=>Run(true,3,omit:t).PairWith(Run(false,3,omit:t)));
        Console.WriteLine($"grasp rounds {cases} counts={counts} timing={times} pairs={pairs} source={source} stale={stale} gaps={gaps}");
        Check(counts==0 && source==0,"two grasp rounds preserve decisions, evidence and one request per closure");
        Check(times==0,"HOLD to CLOSE preserves first response and completion time");
        Check(pairs==0 && matched && !mismatch && !stale && on.PairWith(off),"assistance pairs replace old comparison and clear rejected exports");
        Check(gaps==0,"identically incomplete replays cannot form an assistance pair");
    }

    static void RecloseAndStop(string root)
    {
        // Synthetic protocol input. Each lane independently supplies a retained
        // grip, a partial opening, or a complete opening before the next CLOSE.
        MotorReport Run(bool assisted,string interrupt,int again,int end,string stop=null,int at=0)
        {
            string path=root+".reclose";
            int open=again+300;
            var packets=new System.Collections.Generic.List<MotorPacket>();
            for(int t=0;t<=open+100;t+=100)
            {
                string cmd=t==0?"REST":t==100 || t==again?"CLOSE":t>=open?"OPEN":
                           t>=300 && t<again?interrupt:"HOLD";
                var p=P(packets.Count,cmd);
                p.decision=cmd!="HOLD" && (t==0 || cmd!=packets.Last().command);
                if(cmd=="REJECT") p.reason="low_score";
                packets.Add(p);
            }
            var terminal=P(packets.Count,"STOP");
            terminal.tMs=end; terminal.decision=false; terminal.reason="end";
            packets.Add(terminal);
            File.WriteAllLines(path,packets.Select(p=>Neuralife.Sdk.Wire.Encode(p)));
            using var m=new MotorSession(MotorTask.Assistance,assisted,"external",path);
            var log=new MotorReport(m);
            for(int t=0;t<=end+25;t+=25)
            {
                if(stop!=null && t==at && at>open+100) m.Gate.Stop(stop);
                m.Step(t);
                var lanes=Enumerable.Range(0,3).Select(i=>{
                    bool old=i==0 && t<open+50;
                    bool held=t>=175 && (t<350 || old || t>=again+75 && t<open+50);
                    double closure=t<125 || t>=open+75 ? 0 : t>=325 && t<again+25 ?
                        (i==2 && t>=375?0:.6) : 1;
                    return new MotorLane{closure=closure,grip=held,geometry=true,dropped=false,
                        released=i!=0 && t==350 || t==open+50};
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
                if(stop!=null && t==at && at<=open+100)
                {
                    m.Gate.Stop(stop);
                    log.Add(m,new MotorTick{ms=t});
                }
                if(m.Gate.Stopped) break;
            }
            return log;
        }
        int cases=0, reused=0, wrong=0, timed=0, paired=0, truncated=0;
        foreach(string cmd in new[]{"OPEN","REST","REJECT"})
        foreach(int again in new[]{400,500})
        foreach(int offset in new[]{1,24,25,26})
        {
            int end=again+400+offset;
            var off=Run(false,cmd,again,end);
            var on=Run(true,cmd,again,end);
            foreach(var log in new[]{off,on})
            {
                cases++;
                var s=log.Summary;
                if(s.successes[0]!=0) reused++;
                if(!s.attempts.SequenceEqual(new[]{2,2,2}) || s.successes[1]!=1 ||
                   s.successes[2]!=(cmd=="REJECT"?1:2) || s.rejects!=(cmd=="REJECT"?1:0)) wrong++;
                var second=log.Ticks.Where(t=>t.ms>=again && t.ms<again+300).ToArray();
                if(second.Any(t=>t.lanes[0].completeMs.HasValue) ||
                   second.Any(t=>t.lanes.Skip(1).Any(l=>l.completeMs!=(t.ms==again+75?75:(int?)null)))) timed++;
            }
            if(!on.PairWith(off) || on.ElapsedMs!=(end+24)/25*25) paired++;
        }
        // A local cancellation cannot certify file completion even if its
        // reason and clock on both sides happen to match a normal STOP.
        foreach(string reason in new[]{"manual_stop","manual_takeover","stop","file_stop","end"})
        foreach(int at in new[]{325,400,800,825})
        {
            var on=Run(true,"REJECT",400,825,reason,at);
            var off=Run(false,"REJECT",400,825,reason,at);
            if(on.PairWith(off) || on.Summary.pairedSession!=null) truncated++;
            if(on.Ticks.Count(t=>t.command=="STOP")!=1 || on.ElapsedMs!=at ||
               on.Ticks.Last().lanes!=null) throw new Exception("invalid terminal fixture");
        }
        Console.WriteLine($"reclose {cases} retained={reused} timing={timed} recovery={wrong} pairs={paired} localStops={truncated}");
        Check(reused==0 && timed==0,"a continuously held object cannot certify another grasp");
        Check(wrong==0,"fresh regrip after partial opening, rest and rejection");
        Check(paired==0 && truncated==0,"only source-complete trials pair at the terminal clock boundary");
    }

    static void HistoryBoundary(string file)
    {
        MotorReport Run(bool assist,int end,bool extra=false,int missing=-1,int when=-1,bool retained=false)
        {
            string csv="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,REJECT\n"+
                "4,400,CLOSE\n5,500,HOLD\n6,600,OPEN\n7,700,REST\n"+
                (extra?"8,701,REST\n9,":"8,")+end+",STOP\n";
            using var m=new MotorSession(MotorTask.Assistance,assist,"history",sdk:new SdkHistory(csv,"bounds",true));
            var log=new MotorReport(m);
            for(int t=0;t<=end+25;t+=25)
            {
                m.Step(t);
                var lanes=Enumerable.Range(0,3).Select(i=>i==missing && t==when?null:new MotorLane{
                    state="synthetic",geometry=true,dropped=false,
                    closure=t<125 || t>=675?0:t>=325 && t<425?.4:1,
                    grip=t>=175 && t<650 && (retained || t<350 || t>=475),
                    released=t==650
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
                if(!m.Gate.Stopped) continue;
                log.Add(m,new MotorTick{ms=t+25,lanes=lanes});
                break;
            }
            if(log.Summary.termination!="file_stop" || log.Ticks.Count(t=>t.command=="STOP")!=1)
                throw new Exception("missing or duplicate history stop");
            return log;
        }

        int timestamps=0, aliases=0, matches=0, collisions=0;
        for(int t=701;t<=725;t++)
        {
            var on=Run(true,t);
            var off=Run(false,t);
            var stop=on.Ticks.Last();
            if(stop.seq!=8 || stop.sourceMs!=t || stop.ms!=725 || stop.decision ||
               stop.score!=null || stop.prediction!=null || stop.lanes!=null) timestamps++;
            if(!on.PairWith(off)) matches++;
            if(on.PairWith(Run(false,t+1)) || on.Summary.pairedSession!=null) aliases++;
            if(t>701 && on.PairWith(Run(false,t,true))) collisions++;
        }

        int errors=0, files=0;
        foreach(int i in Enumerable.Range(0,3))
        foreach(int t in new[]{325,350,375,400,425,475})
        foreach(bool retained in new[]{true,false})
        {
            var log=Run(false,724,missing:i,when:t,retained:retained);
            var row=log.Ticks.Single(r=>r.ms==t);
            if(row.deviation!=null || row.lanes[i]!=null ||
                !Run(true,724).PairWith(log) || log.Summary.rejects!=1 ||
                Enumerable.Range(0,3).Any(j=>log.Summary.attempts[j]!=2 ||
                    log.Summary.successes[j]!=(retained || i==j && t>=400?0:1)))
                errors++;
            if(t!=400) continue;
            var folder=log.Export(Path.GetDirectoryName(file));
            using var parsed=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"results.json")));
            var frames=parsed.RootElement.GetProperty("frames");
            var terminal=frames[frames.GetArrayLength()-1];
            var lines=File.ReadAllLines(Path.Combine(folder,"frames.csv"));
            var absent=lines[1+3*(t/25)+i].Split(',');
            if(frames[t/25].GetProperty("lanes")[i].ValueKind!=System.Text.Json.JsonValueKind.Null ||
               terminal.GetProperty("sourceMs").GetInt32()!=724 || terminal.GetProperty("seq").GetInt32()!=8 ||
               absent[23]!="" || absent[33]!="" || !lines.Last().Contains("\"725\",\"8\",\"724\"") ||
               !File.ReadAllText(Path.Combine(folder,"report.html")).Contains("事件与响应")) errors++;
            files++;
        }
        Console.WriteLine($"history stops timestamps={timestamps} 1ms={aliases} sequence={collisions} controls={matches} errors={errors} exports={files}");
        Check(timestamps==0 && matches==0,"SDK STOP retains its own source clock and sequence across duplicate callbacks");
        Check(aliases==0 && collisions==0,"different terminal milliseconds or packet counts cannot pair");
        Check(errors==0 && files==6,"36 missing-lane reclose cases preserve unaffected lanes and null exports");
    }

    static void MaskedStop(string root)
    {
        // Vary one packet that arrives after the last active step. Keep STOP,
        // the preceding visible stream and (for SDK bursts) the last packet fixed.
        MotorReport Run(bool assisted, string source, int at, string cmd="CLOSE",
                        double? score=.7, string prediction="CLOSE", string reason=null, bool decision=true)
        {
            string path=root+".masked";
            var packets=new[]{"REST","CLOSE","HOLD","REJECT","CLOSE","HOLD","OPEN","REST"}
                .Select((c,i)=>P(i,c)).ToList();
            var last=P(8,cmd);
            last.tMs=at;
            last.decision=decision;
            last.score=score;
            last.prediction=prediction;
            last.reason=reason;
            packets.Add(last);
            if(source=="burst") packets.Add(new MotorPacket{seq=9,tMs=724,command="REST"});
            var stop=P(packets.Count,"STOP");
            stop.decision=false;
            stop.tMs=725;
            stop.reason="end";
            packets.Add(stop);
            SdkHistory sdk=null;
            if(source=="external") File.WriteAllLines(path,packets.Select(p=>Neuralife.Sdk.Wire.Encode(p)));
            else sdk=new SdkHistory("R2_INTENT,0,SIM\n"+string.Concat(
                packets.Select(p=>$"{p.seq},{p.tMs},{p.command}\n")),"masked",true);
            using var m=new MotorSession(MotorTask.Assistance,assisted,sdk==null?"external":"history",path,sdk);
            var log=new MotorReport(m);
            for(int t=0;t<=700;t+=25){m.Step(t);log.Add(m,new MotorTick{ms=t});}
            int before=log.Summary.decisions;
            m.Step(725);
            log.Add(m,new MotorTick{ms=725});
            log.Add(m,new MotorTick{ms=750});
            var row=log.Ticks.Last();
            if(log.Ticks.Count!=30 || row.ms!=725 || row.command!="STOP" || row.seq!=stop.seq ||
                row.sourceMs!=725 || row.lanes!=null || row.score!=null || row.prediction!=null ||
                row.dispatchMs!=null || row.decision || log.Summary.decisions!=before || log.Summary.rejects!=1)
                throw new Exception("preempted input escaped the stop gate");
            return log;
        }

        int controls=0, commands=0, clocks=0, metadata=0;
        foreach(string source in new[]{"external","history","burst"})
        foreach(int t in Enumerable.Range(701,23))
        {
            var on=Run(true,source,t);
            bool Alias(MotorReport other) => on.PairWith(other) || on.Summary.pairedSession!=null ||
                on.Summary.pairedDrops!=null || on.Summary.pairedGraspRate!=null;
            if(!on.PairWith(Run(false,source,t))) controls++;
            if(Alias(Run(false,source,t,"REJECT"))) commands++;
            if(Alias(Run(false,source,t==723?722:t+1))) clocks++;
        }
        var reference=Run(true,"external",701);
        if(reference.PairWith(Run(false,"external",701,score:.71))) metadata++;
        if(reference.PairWith(Run(false,"external",701,prediction:"OPEN"))) metadata++;
        if(reference.PairWith(Run(false,"external",701,reason:"changed"))) metadata++;
        if(Run(true,"external",701,"REST",null,null).PairWith(Run(false,"external",701,"REST",null,null,decision:false))) metadata++;
        Console.WriteLine($"masked stop controls={controls} commands={commands} clocks={clocks} metadata={metadata}");
        Check(controls==0,"same-step STOP supersedes masked inputs and identical trials still pair");
        Check(commands==0 && clocks==0 && metadata==0,"compare every masked input before pairing");
    }

    static void CoverageRounds(string file)
    {
        const string csv="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,CLOSE\n"+
            "4,400,HOLD\n5,500,OPEN\n6,600,REST\n7,700,CLOSE\n8,800,HOLD\n9,900,CLOSE\n"+
            "10,1000,HOLD\n11,1100,OPEN\n12,1200,REST\n13,1300,STOP\n";
        string root=Path.GetDirectoryName(file);
        MotorReport Run(bool assisted,int model,bool firstPartial,int end)
        {
            using var m=new MotorSession(MotorTask.Assistance,assisted,"history",
                sdk:new SdkHistory(csv,"coverage",true));
            var log=new MotorReport(m);
            for(int t=0;t<=end;t+=25)
            {
                m.Step(t);
                int u=t%600;
                var lanes=Enumerable.Range(0,3).Select(i=>{
                    bool gap=i==model && u>=225 && u<=(t<600?250:275);
                    if(gap && firstPartial!=(t<600)) return null;
                    return new MotorLane{state="synthetic",closure=u>=150 && u<525?1:0,
                        grip=gap?null:u>=200 && u<500,geometry=true,released=u==500,
                        dropped=gap,penetrationMm=gap?(t<600?1.5:2.5):.125};
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
            }
            if(!m.Gate.Stopped) m.Gate.Stop("manual_stop");
            log.Add(m,new MotorTick{ms=end});
            return log;
        }

        int cases=0, peaks=0, missing=0, pairs=0, writes=0;
        foreach(bool assist in new[]{false,true})
        foreach(bool firstPartial in new[]{false,true})
        foreach(int i in Enumerable.Range(0,3))
        foreach(int end in new[]{850,1100,1300})
        {
            cases++;
            var report=Run(assist,i,firstPartial,end);
            var other=Run(!assist,i,!firstPartial,1300);
            var s=report.Summary;
            int second=end==850?2:3, full=firstPartial?second:2, partial=firstPartial?2:second;
            double peak=firstPartial?1.5:2.5;
            if(s.peakPenetrationMm[i]!=peak) peaks++;
            if(s.missingFrames[i]!=full || s.longestMissingRun[i]!=full || s.drops[i]!=1 ||
               s.attempts[i]!=2 || s.successes[i]!=0 || report.Ticks.Count(t=>t.command=="STOP")!=1 ||
               report.Ticks.Count(t=>t.lanes?[i]?.penetrationMm==peak)!=partial ||
               Enumerable.Range(0,3).Any(j=>i!=j && (s.peakPenetrationMm[j]!=.125 ||
                  s.successes[j]!=(end==1300?2:1)))) throw new Exception("changed independent coverage fixture");
            if(report.PairWith(other)!=(end==1300)) pairs++;
            string a=report.Export(root), b=report.Export(root);
            if(new[]{"frames.csv","results.json","report.html"}.Any(name=>
                !File.ReadAllBytes(Path.Combine(a,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(b,name))))) writes++;
            using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(a,"results.json")));
            var summary=doc.RootElement.GetProperty("summary");
            var html=File.ReadAllText(Path.Combine(a,"report.html"));
            if(!summary.TryGetProperty("missingGripFrames",out var count) || count[i].GetInt32()!=partial ||
               !html.Contains("抓持缺测") || summary.GetProperty("peakPenetrationMm")[i].GetDouble()!=peak) missing++;
            var lines=File.ReadAllLines(Path.Combine(a,"frames.csv"));
            var gripGap=lines[1+3*((firstPartial?225:825)/25)+i].Split(',');
            var laneGap=lines[1+3*((firstPartial?825:225)/25)+i].Split(',');
            if(gripGap[26]!="" || gripGap[30]!="\""+peak.ToString(System.Globalization.CultureInfo.InvariantCulture)+"\"" ||
               laneGap[23]!="" || laneGap[30]!="" || !html.Contains(peak.ToString("F3"))) writes++;
            if(end!=1300) continue;
            if(!summary.TryGetProperty("pairedMissingFrames",out var absent) || absent[i].GetInt32()!=partial ||
               !summary.TryGetProperty("pairedMissingGripFrames",out var grip) || grip[i].GetInt32()!=full ||
               !html.Contains("上次缺测")) pairs++;
            if(report.PairWith(Run(!assist,i,!firstPartial,850))) pairs++;
            using var replaced=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(report.Export(root),"results.json")));
            if(replaced.RootElement.GetProperty("summary").EnumerateObject().Any(p=>
                p.Name.StartsWith("paired") && p.Value.ValueKind!=System.Text.Json.JsonValueKind.Null)) pairs++;
        }
        using(var control=new MotorSession(MotorTask.Sync,false,"preset"))
        {
            var report=new MotorReport(control);
            control.Step(0);
            report.Add(control,new MotorTick{ms=0,lanes=new[]{new MotorLane(),null,null}});
            if(report.Summary.missingGripFrames.Any(x=>x.HasValue))
                throw new Exception("gesture-only task counted missing grip");
        }
        Console.WriteLine($"coverage rounds={cases} peaks={peaks} exports={missing} pairs={pairs} writes={writes}");
        Check(peaks==0 && missing==0,"grip gaps preserve independent depth and model coverage");
        Check(pairs==0 && writes==0,"opposite assistance coverage and repeat exports survive interrupted rounds");
    }

    static void GapResponse(string file)
    {
        int cases=0, stale=0, timing=0, controls=0, terminal=0, exports=0;
        foreach(string cmd in new[]{"CLOSE","OPEN","REST"})
        foreach(string gap in new[]{"before","through","skipped","settled","grip","edge","clean"})
        foreach(bool assist in new[]{false,true})
        foreach(int model in Enumerable.Range(0,3))
        foreach(int end in new[]{300,350,425,500})
        {
            cases++;
            bool close=cmd=="CLOSE";
            string csv="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,"+(close?"REJECT":"HOLD")+
                "\n3,300,"+cmd+"\n4,400,"+(close?"HOLD":cmd)+"\n5,500,STOP\n";
            using var m=new MotorSession(MotorTask.Assistance,assist,"history",sdk:new SdkHistory(csv,"gap",true));
            var log=new MotorReport(m);
            for(int t=0;t<=end;t+=25)
            {
                m.Step(t);
                bool before=t==250 || t==275;
                if(before && gap=="skipped") continue;
                var lanes=Enumerable.Range(0,3).Select(i=>{
                    bool hole=i==model && (before && (gap=="before" || gap=="through" || gap=="settled") ||
                                           t==300 && (gap=="through" || gap=="edge"));
                    if(hole) return null;
                    // The movement across the blind interval is not attributable
                    // to the new command. Only later movement can establish a response.
                    double progress=t<300?0:t>=425 || gap=="settled" && i==model?1:
                                    t>=375?.6:t>=350?.51:.5;
                    return new MotorLane{state="synthetic",closure=close?progress:1-progress,
                        grip=before && i==model && gap=="grip"?null:close?progress==1:progress==0,
                        dropped=false,geometry=true,released=!close && progress==1};
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
                log.Add(m,new MotorTick{ms=t}); // duplicate missing callback
            }
            if(!m.Gate.Stopped) m.Gate.Stop("manual_stop");
            log.Add(m,new MotorTick{ms=end});
            var active=log.Ticks.Where(r=>r.ms>=300 && r.command!="STOP").ToArray();
            if(active.Length!=(Math.Min(end,475)-300)/25+1 || active[0].command!=cmd ||
               active[0].sourceMs!=300 || active.Any(r=>r.lanes?.Length!=3))
                throw new Exception("missing action or lane at gap boundary");
            for(int i=0;i<3;i++)
            {
                bool blind=gap=="skipped" || i==model && (gap=="before" || gap=="through" || gap=="settled");
                bool flat=i==model && gap=="settled";
                int response=blind?75:i==model && gap=="edge"?25:0;
                foreach(var row in active)
                {
                    var lane=row.lanes[i];
                    if((lane==null)!=(i==model && row.ms==300 && (gap=="edge" || gap=="through")))
                        throw new Exception("gap moved to another lane or step");
                    if(lane==null) continue;
                    if(blind && row.ms<375 && lane.responseMs.HasValue) stale++;
                    if(lane.responseMs!=(!flat && row.ms==300+response?response:(int?)null) ||
                       lane.completeMs!=(!flat && row.ms==425?125:(int?)null))
                    {
                        if(blind) timing++;
                        else controls++;
                    }
                }
            }
            string first=log.Export(Path.GetDirectoryName(file));
            // Check blank versus measured zero at the action boundary, including
            // when STOP follows at the same simulation time.
            int index=log.Ticks.IndexOf(active[0]);
            var cells=File.ReadLines(Path.Combine(first,"frames.csv")).ElementAt(1+3*index+model).Split(',');
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(first,"results.json")));
            var sample=json.RootElement.GetProperty("frames")[index].GetProperty("lanes")[model];
            bool absent=gap=="edge" || gap=="through";
            bool zero=gap=="clean" || gap=="grip";
            if(cells[24]!=(zero?"\"0\"":"") || (sample.ValueKind==System.Text.Json.JsonValueKind.Null)!=absent ||
               !absent && sample.GetProperty("responseMs").GetRawText()!=(zero?"0":"null")) exports++;
            m.Step(end+25);
            log.Add(m,new MotorTick{ms=end+25});
            string repeat=log.Export(Path.GetDirectoryName(file));
            if(log.Ticks.Count(r=>r.command=="STOP")!=1 || log.ElapsedMs!=end ||
               log.Ticks.Last().lanes!=null || log.Summary.termination!=(end==500?"file_stop":"manual_stop")) terminal++;
            if(first==repeat || new[]{"results.json","frames.csv","report.html"}.Any(name=>
                !File.ReadAllBytes(Path.Combine(first,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(repeat,name)))))
                exports++;
        }
        Console.WriteLine($"gap response={cases} stale={stale} timing={timing} controls={controls} terminal={terminal} exports={exports}");
        Check(stale==0 && timing==0,"new command cannot inherit a pre-gap closure measurement");
        Check(controls==0 && terminal==0 && exports==0,"preserve observed baselines, terminal frame and repeated exports");
    }

    // A source action can start between simulation steps. Its first report
    // can be missing even though the gate consumed it and the next heartbeat.
    static void OffGridResponse(string file)
    {
        int cases=0, timing=0, scores=0, evidence=0, exports=0;
        foreach(bool history in new[]{false,true})
        foreach(int offset in Enumerable.Range(1,24))
        foreach(string command in new[]{"CLOSE","OPEN","REST"})
        foreach(string gap in new[]{"none","lanes","callbacks","middle","before"})
        foreach(int end in new[]{375,550})
        {
            cases++;
            bool close=command=="CLOSE";
            int start=300+offset;
            string beat=close?"HOLD":command;
            string[] commands={"REST","CLOSE","HOLD",close?"REJECT":"HOLD",command,beat,"OPEN","STOP"};
            int[] times={0,100,200,276,start,351,451,550};
            string path=file+".offset";
            SdkHistory sdk=null;
            if(history) sdk=new SdkHistory("R2_INTENT,0,SIM\n"+string.Concat(commands.Select(
                (c,i)=>$"{i},{times[i]},{c}\n")),"offset",true);
            else File.WriteAllLines(path,commands.Select((c,i)=>{
                var p=P(i,c);
                p.tMs=times[i];
                p.decision=i!=2 && i!=5 && c!="STOP";
                return Neuralife.Sdk.Wire.Encode(p);
            }));
            using var m=new MotorSession(MotorTask.Assistance,false,history?"history":"external",path,sdk);
            var log=new MotorReport(m);
            for(int t=0;t<=end;t+=25)
            {
                m.Step(t);
                bool blind=t>=300 && t<=350;
                if(blind && gap=="callbacks" || t==350 && gap=="middle" ||
                   gap=="before" && (t==275 || t==300)) continue;
                double movement=t<325?0:t<375?.25:t<400?.5:t<425?.8:1;
                double closure=close?(t>=475?0:movement):1-movement;
                var lanes=Enumerable.Range(0,3).Select(i=>new MotorLane{
                    state="synthetic",closure=closure,geometry=true,dropped=false,
                    grip=close?t>=425 && t<475:t>=150 && t<425,released=t==(close?475:425)
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=blind && gap=="lanes"?null:lanes});
                log.Add(m,new MotorTick{ms=t});
            }
            if(!m.Gate.Stopped) m.Gate.Stop("manual_stop");
            log.Add(m,new MotorTick{ms=end});
            var active=log.Ticks.Where(r=>r.ms>=325 && r.ms<475 && r.command!="STOP").ToList();
            var resumed=active.Single(r=>r.ms==375);
            bool missing=gap=="callbacks" || gap=="lanes";
            if(resumed.sourceMs!=351 || resumed.command!=beat || resumed.dispatchMs!=null ||
               resumed.decision || log.ElapsedMs!=end || log.Ticks.Count(r=>r.command=="STOP")!=1 ||
               log.Summary.termination!=(end==550?"file_stop":"manual_stop") ||
               log.Summary.missingFrames.Any(n=>n!=(gap=="lanes"?3:0))) evidence++;
            int response=missing?400:gap=="before"?375:325;
            if(active.Any(r=>r.lanes?.Any(l=>l.responseMs!=(r.ms==response?response-start:(int?)null) ||
                l.completeMs!=(r.ms==425?425-start:(int?)null))==true)) timing++;
            bool complete=end==550 && (gap=="none" || close && gap=="before");
            if(log.Summary.attempts.Any(n=>n!=(close?2:1)) ||
               log.Summary.successes.Any(n=>n!=(complete?1:0))) scores++;
            string first=log.Export(Path.GetDirectoryName(file));
            // Read the first response back, including an early stop before
            // any response. A heartbeat's source time must remain unchanged.
            int index=log.Ticks.FindIndex(r=>r.ms==Math.Min(response,end) && r.command!="STOP");
            string expected=response<=end?(response-start).ToString():null;
            var cells=File.ReadLines(Path.Combine(first,"frames.csv")).ElementAt(1+3*index).Split(',');
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(first,"results.json")));
            var frame=json.RootElement.GetProperty("frames")[index];
            if(cells[24].Trim('"')!=(expected??"") ||
               frame.GetProperty("sourceMs").GetInt32()!=(response==325?start:351) ||
               frame.GetProperty("lanes")[0].GetProperty("responseMs").GetRawText()!=(expected??"null"))
                throw new Exception("off-grid timing was lost in a report");
            m.Step(end+25);
            log.Add(m,new MotorTick{ms=end+25});
            string repeat=log.Export(Path.GetDirectoryName(file));
            if(first==repeat || new[]{"results.json","frames.csv","report.html"}.Any(name=>
                !File.ReadAllBytes(Path.Combine(first,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(repeat,name)))))
                exports++;
        }
        Console.WriteLine($"off-grid response={cases} timing={timing} scores={scores} evidence={evidence} exports={exports}");
        Check(timing==0 && evidence==0,"off-grid action timing survives skipped callbacks and heartbeat updates");
        Check(scores==0 && exports==0,"incomplete grasp evidence cannot certify a success on re-export");
    }

    // Inject synthetic packets and clocks in memory. A missed callback just
    // before actual dispatch is different from missing the first grasp frame.
    static void DispatchGaps(string file)
    {
        int cases=0, lost=0, inflated=0, clocks=0, exports=0;
        foreach(string model in new[]{"M1","tangent"})
        foreach(int delay in new[]{0,25,50,75,100,125})
        foreach(string gap in new[]{"none","before","cross","start","during","missingBefore","missingStart"})
        foreach(bool early in new[]{false,true})
        {
            cases++;
            long now=0;
            var input=new System.Collections.Generic.Queue<byte[]>();
            using var m=new MotorSession(MotorTask.Assistance,false,"live",null,null,
                ()=>input.Count==0?null:input.Dequeue(),()=>now);
            var log=new MotorReport(m);
            int dispatch=2000+delay, end=dispatch+(early?125:400);
            for(int t=0;t<=end;t+=25)
            {
                int u=t-dispatch;
                now=10000+t;
                if(t<2000 && t%125==0 || u>=0 && u%125==0 || u==400)
                {
                    int n=t<2000?t/125:16+u/125;
                    bool stop=u==400;
                    string prediction=n<16 || stop?null:n<18?"CLOSE":"OPEN";
                    int source=stop?2376:125*n;
                    var p=new MotorPacket{session=m.Id,origin="live",model=model,unit="uV",hz=512,
                        channels=61,seq=stop?20:n,tMs=source,sentMs=10000+source,
                        command=stop?"STOP":prediction??"REST",decision=n==16 || n==18,
                        prediction=prediction,score=prediction==null?null:.85,reason=stop?"end":n<16?"warmup":""};
                    input.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
                }
                m.Step(t);
                bool before=u==-50 || u==-25, start=u>=0 && u<125;
                if(gap=="before" && before || gap=="cross" && (before || start) ||
                   gap=="start" && start || gap=="during" && (u==50 || u==75)) continue;
                bool absent=gap=="missingBefore" && before || gap=="missingStart" && start;
                var lanes=absent?null:Enumerable.Range(0,3).Select(i=>new MotorLane{
                    state="synthetic",geometry=true,dropped=false,grip=u>=150 && u<250,released=u==250,
                    closure=u<25 || u>=250?0:u<150?.5:1
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
                log.Add(m,new MotorTick{ms=t});
            }
            if(early) m.Gate.Stop("manual_stop");
            log.Add(m,new MotorTick{ms=end});
            bool incomplete=gap is "start" or "cross" or "missingStart";
            bool success=!early && !incomplete && gap!="during";
            var s=log.Summary;
            if(s.termination!=(early?"manual_stop":"end") || log.Ticks.Count(t=>t.command=="STOP")!=1 ||
               s.attempts.Any(n=>n!=1) || s.missingFrames.Any(n=>n!=(gap=="missingBefore"?2:gap=="missingStart"?5:0)))
                throw new Exception("unexpected delayed trial boundary");
            if(success && s.successes.Any(n=>n!=1)) lost++;
            if(!success && s.successes.Any(n=>n!=0)) inflated++;
            var heartbeat=log.Ticks.Single(r=>r.ms==dispatch+125 && r.command=="CLOSE");
            var active=log.Ticks.Where(r=>r.command=="CLOSE").ToList();
            // Explicit absent lanes preserve the previous frame as the
            // reference. With no callback the recovery frame is the reference.
            int response=gap=="missingStart"?125:incomplete?150:25;
            if(heartbeat.dispatchMs!=null || heartbeat.sourceMs!=2125 || heartbeat.decision ||
               active.Any(r=>r.dispatchMs!=(r.ms==dispatch?delay:(int?)null) ||
                 r.lanes?.Any(l=>l.responseMs!=(r.ms==dispatch+response?delay+response:(int?)null) ||
                                 l.completeMs!=(r.ms==dispatch+150?delay+150:(int?)null))==true)) clocks++;
            string first=log.Export(Path.GetDirectoryName(file));
            m.Step(end+25);
            log.Add(m,new MotorTick{ms=end+25});
            string repeat=log.Export(Path.GetDirectoryName(file));
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repeat,"results.json")));
            if(json.RootElement.GetProperty("summary").GetProperty("successes")[0].GetInt32()!=s.successes[0] ||
               first==repeat || new[]{"results.json","frames.csv","report.html"}.Any(name=>
                 !File.ReadAllBytes(Path.Combine(first,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(repeat,name)))))
                exports++;
        }
        Console.WriteLine($"dispatch gaps={cases} lost={lost} inflated={inflated} clocks={clocks} exports={exports}");
        Check(lost==0 && inflated==0,"only gaps during an applied grasp invalidate its evidence");
        Check(clocks==0 && exports==0,"delayed dispatch preserves source time, heartbeat and repeated exports");
    }

    // Two delayed openings. A momentary separation can be followed by fresh
    // support before the fingers reach the open threshold. Only the most
    // recent separation can confirm release of that support.
    static void ReleaseOverlap(string file)
    {
        int cases=0, stale=0, controls=0, terminals=0, exports=0;
        foreach(int delay in new[]{0,50,100,125})
        foreach(bool partial in new[]{false,true})
        foreach(bool missing in new[]{false,true})
        foreach(bool unknown in new[]{false,true})
        foreach(string mode in new[]{"before","after","opening","end"})
        {
            cases++;
            long now=0;
            var input=new System.Collections.Generic.Queue<byte[]>();
            using var m=new MotorSession(MotorTask.Assistance,false,"live",null,null,
                ()=>input.Count==0?null:input.Dequeue(),()=>now);
            var log=new MotorReport(m);
            int end=mode=="end"?3025:mode=="opening"?2800+delay:2525;
            int next=0;
            for(int t=0;t<=end;t+=25)
            {
                now=10000+t;
                bool stop=next==24;
                bool open=next is 18 or 19 or 22 or 23;
                int source=stop?2876:next*125;
                int due=stop?3025:source+(open?delay:next==20?25:0);
                if(t==due)
                {
                    string pred=next<16 || stop?null:open?"OPEN":"CLOSE";
                    var p=new MotorPacket{session=m.Id,origin="live",model="M1",unit="uV",hz=512,
                        channels=61,seq=next,tMs=source,sentMs=10000+source,
                        command=stop?"STOP":pred??"REST",decision=!stop && next>=16 && next%2==0,
                        prediction=pred,score=pred==null?null:.85,reason=stop?"end":next<16?"warmup":""};
                    input.Enqueue(System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p)));
                    next++;
                }
                m.Step(t);
                if(m.Gate.Stopped!=(mode=="end" && t==end))
                    throw new Exception("unexpected release overlap stop "+m.Gate.Termination);
                if(t==end && mode=="before") m.Gate.Stop("manual_takeover");
                bool second=t>=2525;
                int u=t-(second?2750:2250)-delay, close=t-(second?2525:2000);
                var lanes=Enumerable.Range(0,3).Select(i=>{
                    if(second && missing && (close==25 || close==50)) return null;
                    bool regained=i!=0 && u==50;
                    bool? release=u==75 && i==1 && unknown?null:u==25 || u==75 && i==2;
                    double closure=u<0?(close>=25?1:0):u<100?.6:!second && partial?.25:0;
                    return new MotorLane{state="synthetic",geometry=true,dropped=false,closure=closure,
                        grip=close>=75 && u<25 || regained,released=release};
                }).ToArray();
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
                if(t==end && (mode=="after" || mode=="opening")) m.Gate.Stop("manual_stop");
                log.Add(m,new MotorTick{ms=t,lanes=lanes});
            }
            var s=log.Summary;
            int valid=(partial?0:1)+(mode=="end" && !missing?1:0);
            if(s.successes[1]!=0) stale++;
            if(s.successes[0]!=valid || s.successes[2]!=valid ||
               s.attempts.Any(n=>n!=(mode=="before"?1:2)) ||
               s.missingFrames.Any(n=>n!=(missing && end>2525?2:0))) controls++;
            var last=log.Ticks.Last();
            if(s.termination!=(mode=="before"?"manual_takeover":mode=="end"?"end":"manual_stop") ||
               last.ms!=end || last.command!="STOP" || last.lanes!=null || last.dispatchMs!=null ||
               last.prediction!=null || last.score!=null || last.decision || log.Ticks.Count(r=>r.command=="STOP")!=1 ||
               log.Ticks.Count(r=>r.ms==end)!=(mode=="after" || mode=="opening"?2:1) ||
               log.Ticks.Any(r=>r.command=="OPEN" && r.decision && r.dispatchMs!=delay)) terminals++;
            string first=log.Export(Path.GetDirectoryName(file));
            m.Step(end+25);
            log.Add(m,new MotorTick{ms=end-25,lanes=new[]{new MotorLane{grip=true}}});
            log.Add(m,new MotorTick{ms=end+25});
            string repeat=log.Export(Path.GetDirectoryName(file));
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repeat,"results.json")));
            var summary=json.RootElement.GetProperty("summary");
            if(summary.GetProperty("successes")[1].GetInt32()!=0 ||
               summary.GetProperty("graspRate")[1].GetDouble()!=0 ||
               first==repeat || new[]{"results.json","frames.csv","report.html"}.Any(name=>
                !File.ReadAllBytes(Path.Combine(first,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(repeat,name)))))
                exports++;
        }
        Console.WriteLine($"release overlap={cases} stale={stale} controls={controls} terminals={terminals} exports={exports}");
        Check(stale==0 && controls==0,"renewed grip revokes a prior release until fresh confirmation");
        Check(terminals==0 && exports==0,"reclose before or after takeover keeps one stable stopped report");
    }

    static void RegripEvidence(string file)
    {
        string root=Path.GetDirectoryName(file);
        int cases=0, timing=0, scores=0, pairs=0, exports=0;
        foreach(string interrupt in new[]{"OPEN","REJECT"})
        foreach(int affected in Enumerable.Range(0,3))
        foreach(string fault in new[]{"clean","invalid","drop","both","unknown_geometry","unknown_drop"})
        {
            string csv="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,"+interrupt+
                       "\n4,400,CLOSE\n5,500,HOLD\n6,600,OPEN\n7,700,STOP\n";
            MotorReport Run(bool assist,int end)
            {
                using var m=new MotorSession(MotorTask.Assistance,assist,"history",sdk:new SdkHistory(csv,"regrip",true));
                var log=new MotorReport(m);
                for(int t=0;t<=end;t+=25)
                {
                    m.Step(t);
                    var lanes=Enumerable.Range(0,3).Select(i=>{
                        if(i==affected && end==525 && t>=500) return null;
                        string issue=i==affected && t==450?fault:"clean";
                        return new MotorLane{state="synthetic",
                            closure=t<125 || t>=675?0:t>=325 && t<425?.5:1,
                            grip=t>=175 && t<350 || t>=450 && t<650,released=t==350 || t==650,
                            geometry=issue=="unknown_geometry"?null:issue!="invalid" && issue!="both",
                            dropped=issue=="unknown_drop"?null:issue=="drop" || issue=="both"};
                    }).ToArray();
                    log.Add(m,new MotorTick{ms=t,lanes=lanes});
                    if(t==end && end<700) m.Gate.Stop("manual_stop");
                    log.Add(m,new MotorTick{ms=t});
                }
                return log;
            }
            var full=Run(true,700);
            var off=Run(false,700);
            foreach(int end in new[]{450,525,700})
            {
                cases++;
                var log=end==700?full:Run(false,end);
                var s=log.Summary;
                for(int i=0;i<3;i++)
                {
                    bool bad=i==affected && fault!="clean";
                    int? expected=bad?(end==450?null:75):50;
                    var times=log.Ticks.Where(t=>t.ms>=400 && t.ms<600 && t.lanes?[i]?.completeMs!=null)
                        .Select(t=>t.lanes[i].completeMs).ToArray();
                    if(log.Ticks[425/25].lanes[i].responseMs!=25 ||
                       times.Length!=(expected.HasValue?1:0) || times.FirstOrDefault()!=expected) timing++;
                    if(s.attempts[i]!=2 || s.successes[i]!=(end==700 && !bad?1:0) ||
                       s.drops[i]!=(bad && (fault=="drop" || fault=="both")?1:0) ||
                       s.longestMissingRun[i]!=(end==525 && i==affected?2:0)) scores++;
                }
                if(end==700) continue;
                // Replace a valid comparison with an interrupted partner, including
                // a stop at the same instant as the tentative second grip.
                if(!full.PairWith(off) || full.PairWith(log) || log.PairWith(full) ||
                   full.Summary.pairedSession!=null || full.Summary.pairedDrops!=null ||
                   full.Summary.pairedGraspRate!=null || full.Summary.pairedMissingFrames!=null ||
                   full.Summary.pairedMissingGripFrames!=null) pairs++;
                string clean=full.Export(root);
                if(File.ReadAllText(Path.Combine(clean,"report.html")).Contains("配对试次") ||
                   File.ReadAllText(Path.Combine(clean,"results.json")).Contains(off.Summary.session)) pairs++;
                string first=log.Export(root), repeat=log.Export(root);
                if(first==repeat || new[]{"results.json","frames.csv","report.html"}.Any(name=>
                    !File.ReadAllBytes(Path.Combine(first,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(repeat,name)))))
                    exports++;
                var lines=File.ReadAllLines(Path.Combine(repeat,"frames.csv"));
                using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repeat,"results.json")));
                var frames=doc.RootElement.GetProperty("frames");
                foreach(int t in new[]{450,475}.Where(t=>t<=end))
                {
                    var value=frames[t/25].GetProperty("lanes")[affected].GetProperty("completeMs");
                    string cell=lines[1+3*(t/25)+affected].Split(',')[25].Trim('"');
                    string expected=t==(fault=="clean"?450:475)?(t-400).ToString():"";
                    if(value.ToString()!=expected || cell!=expected) exports++;
                }
            }
        }
        Console.WriteLine($"regrip evidence={cases} timing={timing} scores={scores} pairs={pairs} exports={exports}");
        Check(timing==0 && scores==0,"only intact support completes regrip, separately from round success");
        Check(pairs==0 && exports==0,"early stop clears paired evidence and preserves repeated regrip exports");
    }

    static void InterruptedExports(string file)
    {
        const string csv="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,REJECT\n"+
                         "4,400,CLOSE\n5,500,OPEN\n6,600,STOP\n";
        string root=Path.GetDirectoryName(file);
        int cases=0, failed=0, changed=0, coverage=0, terminal=0;
        foreach(string reason in new[]{"manual_stop","manual_takeover","timeout"})
        foreach(int end in new[]{150,175,200,275})
        foreach(string shape in new[]{"left","middle","right","none","zero","one","two"})
        {
            bool Missing(int i) => shape switch {
                "left"=>i==0, "middle"=>i==1, "right"=>i==2, "one"=>i>=1, "two"=>i==2, _=>true };
            using var m=new MotorSession(MotorTask.Assistance,true,"history",sdk:new SdkHistory(csv,"interrupted",true));
            var log=new MotorReport(m);
            cases++;
            try
            {
                for(int t=0;t<=end;t+=25)
                {
                    m.Step(t);
                    bool gap=t>=125 && t<=175 || t>=250;
                    var lanes=Enumerable.Range(0,3).Select(i=>gap && Missing(i)?null:new MotorLane{
                        state="virtual",geometry=true,closure=t>=125?1:0,grip=t>=125,dropped=false
                    }).ToArray();
                    if(gap) lanes=shape switch { "none"=>null, "zero"=>Array.Empty<MotorLane>(),
                        "one"=>lanes.Take(1).ToArray(), "two"=>lanes.Take(2).ToArray(), _=>lanes };
                    log.Add(m,new MotorTick{ms=t,lanes=lanes});
                    log.Add(m,new MotorTick{ms=t,lanes=null});
                }
            }
            catch(Exception e) when(e is IndexOutOfRangeException || e is InvalidOperationException){failed++;continue;}
            string active=log.Export(root);
            m.Gate.Stop(reason);
            log.Add(m,new MotorTick{ms=end,lanes=Array.Empty<MotorLane>(),wristRequestMm=7});
            string stopped=log.Export(root);
            m.Step(end+25);
            log.Add(m,new MotorTick{ms=end+25});
            if(log.PairWith(null)) throw new Exception("paired incomplete trial");
            string repeated=log.Export(root);
            if(new[]{active,stopped,repeated}.Distinct().Count()!=3 ||
               new[]{"results.json","frames.csv","report.html"}.Any(name=>
                   !File.ReadAllBytes(Path.Combine(stopped,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(repeated,name)))))
                changed++;
            using var before=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(active,"results.json")));
            using var after=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repeated,"results.json")));
            var frames=after.RootElement.GetProperty("frames");
            var summary=after.RootElement.GetProperty("summary");
            var stop=frames[frames.GetArrayLength()-1];
            var lines=File.ReadAllLines(Path.Combine(repeated,"frames.csv"));
            var html=File.ReadAllText(Path.Combine(repeated,"report.html"));
            if(before.RootElement.GetProperty("frames").GetArrayLength()!=end/25+1 ||
               frames.GetArrayLength()!=end/25+2 || lines.Length!=1+3*frames.GetArrayLength() ||
               log.Events.Count(t=>t.command=="STOP")!=1 || stop.GetProperty("ms").GetInt32()!=end ||
               stop.GetProperty("reason").GetString()!=reason || !html.Contains(reason) ||
               stop.GetProperty("lanes").ValueKind!=System.Text.Json.JsonValueKind.Null ||
               log.Summary.decisions!=1 || log.Summary.attempts.Any(n=>n!=1) ||
               log.Summary.successes.Any(n=>n!=0)) terminal++;
            int total=end==150?2:end==275?5:3, longest=Math.Min(3,total);
            if(!summary.TryGetProperty("missingFrames",out var count) ||
               !summary.TryGetProperty("longestMissingRun",out var run) || !html.Contains("连续缺测") ||
               Enumerable.Range(0,3).Any(i=>count[i].GetInt32()!=(Missing(i)?total:0) ||
                                            run[i].GetInt32()!=(Missing(i)?longest:0))) coverage++;
            for(int t=125;t<=Math.Min(end,175);t+=25)
            {
                var tick=frames[t/25];
                var lanes=tick.GetProperty("lanes");
                if(tick.GetProperty("deviation").ValueKind!=System.Text.Json.JsonValueKind.Null)
                    throw new Exception("gap has a deviation");
                for(int i=0;i<3;i++)
                {
                    var cells=lines[1+3*(t/25)+i].Split(',');
                    bool absent=lanes.ValueKind==System.Text.Json.JsonValueKind.Null ||
                        lanes[i].ValueKind==System.Text.Json.JsonValueKind.Null;
                    if(absent!=Missing(i) || (cells[23]=="")!=absent || cells[33]!="")
                        throw new Exception("shifted model or invented closure");
                }
            }
        }
        using(var m=new MotorSession(MotorTask.Assistance,true,"history",sdk:new SdkHistory(csv,"shape",true)))
        {
            var log=new MotorReport(m);
            m.Step(0);
            bool rejected=false;
            try { log.Add(m,new MotorTick{ms=0,lanes=new MotorLane[4]}); }
            catch(ArgumentException ex) when(ex.Message.Contains("extra_model_lane")) { rejected=true; }
            if(!rejected || log.Ticks.Count!=0 || log.Summary.missingFrames.Any(n=>n.HasValue))
                throw new Exception("invalid model count advanced the report");
            log.Add(m,new MotorTick{ms=0});
            m.Step(50);
            log.Add(m,new MotorTick{ms=50});
            if(log.Summary.missingFrames.Any(n=>n!=2) || log.Summary.longestMissingRun.Any(n=>n!=1))
                throw new Exception("missing run bridged a skipped simulation step");
            var empty=new MotorReport(m);
            m.Gate.Stop("manual_stop");
            empty.Add(m,new MotorTick{ms=50});
            if(empty.Summary.missingFrames.Any(n=>n.HasValue) || empty.Summary.longestMissingRun.Any(n=>n.HasValue))
                throw new Exception("STOP alone invented coverage");
        }
        Console.WriteLine($"interrupt exports={cases} exceptions={failed} changes={changed} terminal={terminal} gaps={coverage}");
        Check(failed==0 && changed==0 && terminal==0,"partial feedback survives early STOP and repeat export");
        Check(coverage==0,"measure missing model runs once per active frame, excluding STOP");
    }

    static void ReportWrites(string file)
    {
        int cases=0, counts=0, frames=0, events=0, terminal=0, samples=0, files=0;
        string Encode<T>(T value) where T:class => Neuralife.Sdk.Wire.Encode(value);
        foreach(string source in new[]{"live","history","synthetic","fault","assistance"})
        foreach(string mode in new[]{"repeat","conflict","early","late","reuse","stop"})
        {
            long now=5000;
            var packets=new System.Collections.Generic.Queue<byte[]>();
            using var m=source switch {
                "live"=>new MotorSession(MotorTask.Gaze,false,"live",null,null,
                    ()=>packets.Count==0?null:packets.Dequeue(),()=>now),
                "history"=>new MotorSession(MotorTask.Sync,false,"history",sdk:new SdkHistory(
                    "R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,STOP\n","test",true)),
                "synthetic"=>new MotorSession(MotorTask.Sync,false,"synthetic",file),
                _=>new MotorSession(source=="fault"?MotorTask.Fault:MotorTask.Assistance,true,"preset")
            };
            var clean=new MotorReport(m);
            var report=new MotorReport(m);
            MotorTick NewTick() => new MotorTick {lanes=Enumerable.Range(0,3).Select(i=>
                new MotorLane{state="synthetic",geometry=true,actual=new float[1],requested=new float[1]}).ToArray()};
            void Fill(MotorTick tick,int t,bool wrong=false)
            {
                tick.ms=t;
                for(int i=0;i<3;i++)
                {
                    var lane=tick.lanes[i];
                    lane.closure=wrong?1:t>=1300 && t<6800?.95:0;
                    lane.grip=t>=1400 && t<6450;
                    lane.released=t==6450;
                    lane.dropped=wrong || i==1 && t>=5000;
                    lane.penetrationMm=wrong?99:.01;
                    lane.requested[0]=t+i;
                    lane.actual[0]=t-i;
                }
            }
            string schedule=file+".write-targets.csv";
            File.WriteAllLines(schedule,new[]{"0,REST","500,OPEN","1250,CLOSE","2100,REST"});
            clean.ReadTargets(schedule);
            report.ReadTargets(schedule);
            var buffer=NewTick();
            m.Looking=true;
            int end=source=="live"?2075:source=="history"?300:source=="synthetic"?2500:m.Duration;
            for(int t=0;t<=end;t+=25)
            {
                now=5000+t;
                if(source=="live")
                {
                    void Send(int n)
                    {
                        bool close=n==16 || n==17, stop=n==18;
                        var p=new MotorPacket{session=m.Id,origin="live",model="M1",unit="uV",hz=512,
                            channels=61,seq=n,tMs=stop?2126:125*n,sentMs=now,decision=n==16,
                            command=stop?"STOP":close?"CLOSE":"REST",prediction=close?"CLOSE":null,
                            reason=stop?"end":close?"":"warmup",score=close?.85:null};
                        packets.Enqueue(System.Text.Encoding.UTF8.GetBytes(Encode(p)));
                    }
                    if(t%125==0) Send(t/125);
                    if(t==end) { Send(17); Send(18); }
                }
                m.Step(t);
                var expected=NewTick();
                Fill(expected,t);
                clean.Add(m,expected);
                if(!m.Gate.Stopped && (mode=="late" && t>0 || mode=="early"))
                {
                    var old=NewTick();
                    Fill(old,t+(mode=="late"?-25:25),true);
                    report.Add(m,old);
                }
                var tick=mode=="reuse"?buffer:NewTick();
                Fill(tick,t);
                report.Add(m,tick);
                if(!m.Gate.Stopped && mode=="repeat")
                {
                    report.Add(m,tick);
                    if(tick.decision || tick.dispatchMs.HasValue || tick.gazeConfirmed.HasValue)
                        throw new Exception("duplicate write reissued decision");
                }
                if(!m.Gate.Stopped && mode=="conflict")
                {
                    var conflict=NewTick();
                    Fill(conflict,t,true);
                    report.Add(m,conflict);
                }
                if(mode=="stop" && t==end-25 || t==end && !m.Gate.Stopped)
                {
                    m.Gate.Stop("manual_stop");
                    clean.Add(m,new MotorTick{ms=t});
                    report.Add(m,tick);
                }
                if(m.Gate.Stopped)
                {
                    report.Add(m,new MotorTick{ms=t+25});
                    break;
                }
            }
            if(Encode(report.Summary)!=Encode(clean.Summary)) counts++;
            if(!report.Ticks.Select(t=>Encode(t)).SequenceEqual(clean.Ticks.Select(t=>Encode(t)))) frames++;
            if(!report.Events.Select(t=>Encode(t)).SequenceEqual(clean.Events.Select(t=>Encode(t)))) events++;
            if(report.Ticks.Count(t=>t.command=="STOP")!=1 || report.ElapsedMs!=clean.ElapsedMs) terminal++;
            var reference=clean.Export(Path.GetDirectoryName(file));
            var actual=report.Export(Path.GetDirectoryName(file));
            foreach(string name in new[]{"frames.csv","results.json","report.html"})
            {
                if(!File.ReadAllBytes(Path.Combine(reference,name)).SequenceEqual(
                    File.ReadAllBytes(Path.Combine(actual,name))))
                    throw new Exception($"export differed for {source} {mode} {name}");
                files++;
            }
            samples+=clean.Ticks.Count;
            cases++;
        }
        Check(cases==30 && files==90 && counts+frames+events+terminal==0,
              $"report writes={cases} reference frames={samples} exports={files} summary={counts} frames={frames} events={events} terminal={terminal}");
    }

    static void RepeatedPresetSteps()
    {
        int errors=0;
        foreach(var task in new[]{MotorTask.Fault,MotorTask.Assistance})
        {
            using var m=new MotorSession(task,false,"preset");
            for(int ms=0;ms<=m.Duration && !m.Gate.Stopped;ms+=25)
            {
                m.Step(ms);
                if(m.Gate.Stopped) break;
                var packet=m.Gate.Last;
                m.Step(ms);
                if(m.Gate.Stopped || m.Decision || m.Gate.Last!=packet) errors++;
            }
            if(m.Gate.Termination!=(task==MotorTask.Fault?"signal_timeout":"file_stop")) errors++;
        }
        Check(errors==0,$"repeated preset steps errors={errors}");
    }

    static void LiveBurst()
    {
        MotorPacket Row(int seq, long sent) => new MotorPacket {
            session="burst", origin="live", model="M1", unit="uV", hz=512, channels=61,
            seq=seq, tMs=seq*125, sentMs=sent, decision=seq==16, command=seq<16?"REST":"CLOSE",
            prediction=seq<16?null:"CLOSE", score=seq<16?null:.8, reason=seq<16?"warmup":""
        };
        MotorGate Begin()
        {
            var gate=new MotorGate("burst","live");
            for(int i=0;i<=16;i++)
                if(!gate.Receive(Row(i,1000+125*i),1000+125*i)) throw new Exception("burst prefix");
            return gate;
        }
        var current=Begin();
        Check(current.Receive(Row(17,3000),3250) && current.CheckClock(2375) &&
              current.Command=="CLOSE", "same-millisecond heartbeat inclusive at 250 ms");
        Check(!current.CheckClock(2376) && !current.Receive(Row(18,3376),3376) &&
              current.Command=="STOP" && current.Termination=="signal_timeout",
              "timeout remains terminal after a queued estimate");
        var stale=Begin();
        Check(!stale.Receive(Row(17,3000),3251) && stale.Termination=="stale_live",
              "same-burst heartbeat expires independently");
        var reversed=Begin();
        Check(!reversed.Receive(Row(17,2999),3001) && reversed.Termination=="stale_live",
              "heartbeat cannot predate its decision");
        foreach(string fault in new[]{"ok","drift","stale","late_stop","wrong_clock"})
        {
            var gate=Begin();
            var beat=Row(17,3000);
            var terminal=Row(18,3000);
            terminal.command="STOP"; terminal.tMs=2126;
            terminal.prediction=null; terminal.score=null; terminal.reason="end";
            int now=3250, ms=2100;
            string expected="end";
            MotorPacket[] pending={beat};
            if(fault=="drift") { beat.score=.7; expected="heartbeat_changed"; }
            if(fault=="stale") { now++; expected="stale_live"; }
            if(fault=="wrong_clock") { terminal.tMs=2250; expected="invalid_stop"; }
            if(fault=="late_stop")
            {
                gate.Receive(beat,now);
                pending=Array.Empty<MotorPacket>();
                ms=2377; expected="late_packet";
            }
            var before=gate.Last;
            gate.PreemptLiveStop(pending,terminal,ms,now);
            Check(gate.Termination==expected && gate.Command=="STOP" && gate.ClosingSince==-1 &&
                  gate.Last==(fault=="ok"?terminal:before) && !gate.Receive(Row(18,now),now),
                  "queued heartbeat before terminal marker "+fault);
        }
    }

    // Exercise Poll with locally generated packets only. A queued CLOSE must
    // never be applied, even while validating the terminal sample clock.
    static void QueuedStops()
    {
        int trials=0, wrongCause=0, wrongEvidence=0;
        foreach(bool split in new[]{false,true})
        foreach(string fault in new[]{"end","loss","stale_close","stale_stop","expired_both",
            "bad_score","wrong_model","extra_estimate","bad_quality","bad_time","missing","decision","late"})
        {
            using var live=new MotorSession(MotorTask.Sync,false,"live");
            using var sender=new System.Net.Sockets.UdpClient();
            var report=new MotorReport(live);
            MotorPacket Packet(int seq) => new MotorPacket {
                session=live.Id, origin="live", model="M1", unit="uV", channels=61, hz=512,
                seq=seq, tMs=seq*125, command="REST", reason="warmup",
                sentMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            void Send(MotorPacket p)
            {
                byte[] bytes=System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(p));
                sender.Send(bytes,bytes.Length,"127.0.0.1",17540);
            }
            for(int i=0;i<16;i++)
            {
                Send(Packet(i));
                live.Step(i*125);
                if(live.Gate.Last?.seq!=i || live.Gate.Stopped) throw new Exception("invalid live prefix");
            }
            var close=Packet(16);
            close.decision=true;
            close.command=close.prediction="CLOSE";
            close.reason="";
            close.score=.95;
            var stop=Packet(17);
            stop.command="STOP";
            stop.tMs=2001;
            stop.reason="end";
            string expected="end";
            switch(fault)
            {
                case "loss": stop.reason=expected="invalid_signal"; stop.quality="lost"; stop.tMs=2125; break;
                case "stale_close": close.sentMs-=251; expected="stale_live"; break;
                case "stale_stop": stop.sentMs-=251; expected="stale_live"; break;
                case "expired_both": close.sentMs-=251; stop.score=.5; expected="stale_live"; break;
                case "bad_score": close.score=1.1; expected="score"; break;
                case "wrong_model": stop.model="tangent"; expected="stream_changed"; break;
                case "extra_estimate": stop.prediction="CLOSE"; expected="invalid_stop"; break;
                case "bad_quality": stop.quality="lost"; expected="invalid_stop"; break;
                case "bad_time": stop.tMs=2125; expected="invalid_stop"; break;
                case "missing": stop.seq++; expected="sequence_or_clock"; break;
                case "decision": stop.decision=true; expected="invalid_stop"; break;
                case "late": expected="late_packet"; break;
            }
            Send(close);
            if(split) live.Step(1900);
            Send(stop);
            int ms=fault=="late"?2275:1925;
            live.Step(ms);
            var tick=new MotorTick{ms=ms};
            report.Add(live,tick);
            if(live.Gate.Termination!=expected || tick.reason!=expected) wrongCause++;
            bool clean=fault=="end" || fault=="loss";
            if(tick.seq!=(clean?17:15) || tick.sourceMs!=(clean?stop.tMs:1875) ||
               tick.quality!=(clean?stop.quality:"stopped") || clean && live.DelayMs.HasValue) wrongEvidence++;
            if(live.Gate.Command!="STOP" || live.Gate.ClosingSince!=-1 || live.Decision || live.Fusion ||
               tick.prediction!=null || tick.score!=null || tick.dispatchMs!=null ||
               report.Summary.decisions!=0 || live.Gate.Receive(close,close.sentMs.Value))
                throw new Exception("queued action escaped stop "+fault);
            trials++;
        }
        Check(wrongCause==0 && wrongEvidence==0,
              $"queued stops={trials}, incorrect causes={wrongCause}, incorrect evidence={wrongEvidence}");
    }

    static void Integrity(System.Collections.Generic.List<MotorPacket> rows)
    {
        void Reject(int index,Action<MotorPacket> mutate,string cause)
        {
            var gate=new MotorGate(rows[0].session,"synthetic");
            for(int i=0;i<index;i++)
                if(!gate.Receive(rows[i])) throw new Exception("invalid prefix "+gate.Termination);
            var p=Neuralife.Sdk.Wire.Decode<MotorPacket>(Neuralife.Sdk.Wire.Encode(rows[index]));
            mutate(p);
            Check(!gate.Receive(p) && gate.Termination==cause && gate.Command=="STOP" &&
                  !gate.Receive(rows[index]) && gate.ClosingSince==-1,cause+" at "+index);
        }
        Reject(1,p=>p.score=.9,"heartbeat_changed");
        Reject(1,p=>{p.command="STOP"; p.tMs=1; p.reason="end"; p.c3=p.cz=p.c4=p.power=null;},"invalid_stop");
        Reject(11,p=>p.cz=null,"invalid_scope");
        Reject(11,p=>p.power[0]=-1,"invalid_scope");
        Reject(10,p=>p.reason="invented","decoder_contract");
        Reject(11,p=>p.score=.1234567,"heartbeat_changed");
        Reject(11,p=>p.prediction=null,"heartbeat_changed");
        Reject(11,p=>p.reason="warmup","heartbeat_changed");
        Reject(rows.Count-1,p=>p.prediction="CLOSE","invalid_stop");
        Reject(rows.Count-1,p=>p.quality="lost","invalid_stop");
        Reject(rows.Count-1,p=>p.reason="duration","invalid_stop");
        Reject(rows.Count-1,p=>p.decision=true,"invalid_stop");
        var fault=new MotorGate(rows[0].session,"synthetic");
        foreach(var row in rows.Take(12)) fault.Receive(row);
        var end=Neuralife.Sdk.Wire.Decode<MotorPacket>(Neuralife.Sdk.Wire.Encode(rows.Last()));
        end.tMs=1112; end.seq=12; end.reason="invalid_signal"; end.quality="lost";
        Check(!fault.Receive(end) && fault.Last==end && fault.Termination=="invalid_signal" &&
              !fault.Receive(rows[12]),"sample clock dropout latches");
        var external=new MotorGate("new","external");
        var close=P(1,"CLOSE"); close.score=.78; close.prediction="CLOSE";
        var compact=P(2,"CLOSE"); compact.decision=false;
        var repeat=P(3,"CLOSE"); repeat.decision=false; repeat.score=.78; repeat.prediction="CLOSE";
        Check(external.Receive(P(0)) && external.Receive(close) && external.Receive(compact) &&
              external.Receive(repeat),"optional external fields may be absent");
        var changed=P(4,"CLOSE"); changed.decision=false; changed.score=.8;
        Check(!external.Receive(changed) && external.Termination=="heartbeat_changed","external score drift");
    }

    static void RecordedClocks(string folder)
    {
        int valid=0, invalid=0;
        foreach(string reason in new[]{"end","invalid_signal"})
        for(int n=1;n<=192;n++)
        {
            var path=Path.Combine(folder,$"{reason}-{n}.jsonl");
            var rows=MotorGate.Read(path,"recorded");
            var stop=rows.Last();
            if(stop.reason!=reason || stop.command!="STOP" || rows.Any(p=>p.decision))
                throw new Exception("wrong terminal packet "+path);
            valid++;
            if(n%64!=32) continue;
            var gate=new MotorGate(rows[0].session,"recorded");
            foreach(var row in rows.Take(rows.Count-1))
                if(!gate.Receive(row)) throw new Exception("invalid warmup "+path);
            // Only the opposite rounding of this half-ms tie is impossible.
            stop.tMs=n/64*125+(n/64%2==1?62:63);
            if(gate.Receive(stop) || gate.Termination!="invalid_stop" || gate.Receive(rows[0]))
                throw new Exception("rounded clock accepted or unlocked "+path);
            invalid++;
        }
        Check(valid==384 && invalid==6,"384 recorded-format stops and 6 off-clock mutations");
    }

    static void FragmentedTail(string folder,int hz)
    {
        string origin=hz==250?"synthetic":"recorded";
        foreach(string mode in new[]{"flat","invalid","short","nan","range","power","masked"})
        {
            string reason=mode=="flat"?"flat_channel":mode=="short"?"end":"invalid_signal";
            bool mid=mode=="nan" || mode=="range" || mode=="masked";
            int stopMs=hz==250?(mid?1128:1148):(mid?2158:2188);
            using var session=new MotorSession(MotorTask.Gaze,false,origin,
                Path.Combine(folder,$"tail-{hz}-{mode}.jsonl"));
            var report=new MotorReport(session);
            for(int t=0;t<=stopMs+24;t+=25)
            {
                session.Step(t);
                report.Add(session,new MotorTick{ms=t});
            }
            var last=report.Ticks.Last();
            Check(last.command=="STOP" && last.sourceMs==stopMs && last.ms==(stopMs+24)/25*25 &&
                  last.quality==(mode=="short"?"ok":"lost") && last.reason==reason &&
                  report.Summary.decisions==1 && last.score==null && last.prediction==null &&
                  !last.decision && !session.Fusion && !session.Gate.Receive(session.Gate.Last),
                  $"{hz} Hz fragmented tail {mode} -> {reason} at {stopMs}");
        }
    }

    static void Deadline(string folder,int hz)
    {
        string path=Path.Combine(folder,$"deadline-{hz}.jsonl");
        string origin=hz==250?"synthetic":"recorded";
        using var session=new MotorSession(MotorTask.Gaze,false,origin,path);
        var report=new MotorReport(session);
        for(int t=0;t<=600000;t+=25)
        {
            session.Step(t);
            report.Add(session,new MotorTick{ms=t});
        }
        var last=report.Ticks.Last();
        session.Step(600025);
        Check(session.Gate.Termination=="flat_channel" && report.Summary.termination=="flat_channel" &&
              last.command=="STOP" && last.quality=="lost" && last.sourceMs==600000 &&
              last.score==null && last.prediction==null && !last.decision && !session.Fusion &&
              !session.Gate.Receive(session.Gate.Last),hz+" Hz final flat window beats deadline");

        var rows=MotorGate.Read(path,origin);
        void Terminal(int time,string reason,string quality,string expected)
        {
            var gate=new MotorGate(rows[0].session,origin);
            foreach(var row in rows.Take(rows.Count-1))
                if(!gate.Receive(row)) throw new Exception("bad deadline prefix");
            var packet=Neuralife.Sdk.Wire.Decode<MotorPacket>(Neuralife.Sdk.Wire.Encode(rows.Last()));
            packet.tMs=time; packet.reason=reason; packet.quality=quality;
            Check(!gate.Receive(packet) && gate.Termination==expected && gate.Command=="STOP" &&
                  (gate.Last==packet)==(expected!="invalid_stop") && !gate.Receive(rows[0]),
                  $"{hz} Hz {reason}/{quality} at {time} -> {expected}");
        }
        Terminal(600000,"invalid_signal","lost","invalid_signal");
        Terminal(600000,"duration","ok","duration");
        Terminal(600000,"flat_channel","ok","invalid_stop");
        Terminal(600000,"duration","lost","invalid_stop");
        Terminal(600000,"end","ok","invalid_stop");
        Terminal(599999,"flat_channel","lost","invalid_stop");
        Terminal(hz==250?599996:599998,"invalid_signal","lost","invalid_signal");
        Terminal(hz==250?599996:599998,"end","ok","end");
    }

    public static void Main(string[] args)
    {
        Bad("loss", p=>p.seq=3);
        Bad("duplicate", p=>p.seq=1);
        Bad("reorder", p=>p.seq=0);
        Bad("clock reversal", p=>p.tMs=10);
        Bad("wrong side", p=>p.side="left");
        Bad("session replay", p=>p.session="old");
        Bad("disconnect", p=>p.quality="lost");
        Bad("bad score", p=>p.score=double.NaN);
        Bad("model changed", p=>p.model="other");
        Bad("unknown movement", p=>p.command="PINCH");
        Bad("simultaneous decision and STOP", p=>p.command="STOP");
        var g = new MotorGate("new","external");
        Check(g.Receive(P(0)) && !g.Receive(P(1,"HOLD")), "orphan HOLD");
        var h = new MotorGate("new","external");
        h.Receive(P(0));
        Check(h.CheckClock(250) && !h.CheckClock(251), "watchdog");
        var r = new MotorGate("new","recorded");
        var p = P(0);
        p.origin="recorded"; p.model="M1"; p.channels=32; p.hz=250; p.unit="uV";
        Check(!r.Receive(p) && r.Termination=="montage", "no channel padding");
        p.origin="live"; p.sentMs=1000; p.channels=61; p.hz=512; p.decision=false;
        Check(!new MotorGate("new","live").Receive(p,1251), "old live packet");
        LiveBurst();
        QueuedStops();
        HeartbeatStops();
        QueueBoundaries();
        ReceiptClock();
        StopOrdering(Path.GetDirectoryName(args[0]));
        IdlePolls();
        IdleWatchdog();
        ReplayIsolation(args[0]);
        GraspRounds(args[0]);
        RecloseAndStop(args[0]);
        HistoryBoundary(args[0]);
        MaskedStop(args[0]);
        InterruptedExports(args[0]);
        CoverageRounds(args[0]);
        GapResponse(args[0]);
        OffGridResponse(args[0]);
        DispatchGaps(args[0]);
        ReleaseOverlap(args[0]);
        RegripEvidence(args[0]);
        ReportWrites(args[0]);
        RepeatedPresetSteps();
        var takeover = new MotorGate("new","external");
        takeover.Receive(P(0)); takeover.Stop("manual");
        Check(!takeover.Receive(P(1,"CLOSE")) && takeover.Command=="STOP", "manual takeover");
        var gaze = new GazePreview();
        for(int t=0;t<800;t+=25)gaze.Update(t,true,false,false);
        Check(gaze.Update(800,true,true,false) && !gaze.Update(825,true,true,true), "dwell and STOP precedence");
        var rows=MotorGate.Read(args[0],"synthetic");
        RecordedClocks(Path.Combine(Path.GetDirectoryName(args[0]),"clocks"));
        foreach(int hz in new[]{250,512})
        {
            string folder=Path.Combine(Path.GetDirectoryName(args[0]),"clocks");
            FragmentedTail(folder,hz);
            Deadline(folder,hz);
        }
        Integrity(rows);
        Check(rows.Any(x=>x.command=="CLOSE") && rows.Any(x=>x.command=="REJECT") &&
              rows.Any(x=>x.power?.Length==40), "Python to SDK Wire");
        string bad=args[0]+".truncated";
        File.WriteAllLines(bad,File.ReadLines(args[0]).Take(3));
        try{MotorGate.Read(bad,"synthetic"); throw new Exception("truncation");}
        catch(InvalidDataException){Check(true,"truncated file");}
        var lines=File.ReadAllLines(args[0]);
        File.WriteAllLines(bad,lines.Take(lines.Length-1).Append(lines.Last().Replace("\"end\"","\"invalid_signal\"")));
        try{MotorGate.Read(bad,"synthetic"); throw new Exception("invalid terminal record");}
        catch(InvalidDataException e){Check(e.Message=="invalid_stop","invalid STOP fails whole-file preflight");}
        File.WriteAllLines(bad,lines.Select((line,i)=>i==11?"{\"command\":\"CLOSE\","+line.Substring(1):line));
        bool duplicateRejected=false;
        try{MotorGate.Read(bad,"synthetic");}
        catch(Exception e) when (e is System.Runtime.Serialization.SerializationException ||
                                 e is InvalidDataException || e is ArgumentException || e is FormatException)
        { duplicateRejected=true; }
        Check(duplicateRejected,"ambiguous command rejected by SDK reader");
        using var sim=new MotorSession(MotorTask.Sync,false,"synthetic",args[0]);
        for(int ms=0;ms<=sim.Duration+25;ms+=25)sim.Step(ms);
        Check(sim.Gate.Termination=="end", "full synthetic playback");
        using var fault=new MotorSession(MotorTask.Fault,false,"preset");
        fault.Step(0);
        for(int t=25;t<=500;t+=25)fault.Step(t);
        Check(fault.Target=="OPEN" && fault.Gate.Command=="CLOSE", "wrong prediction remains visible");
        for(int t=525;t<=3300;t+=25)fault.Step(t);
        Check(fault.Gate.Termination=="signal_timeout","fault injection");
        var sdk = new SdkHistory("R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,STOP\n","test",true);
        using var history = new MotorSession(MotorTask.Cylinder,true,"history",sdk:sdk);
        for(int t=0;t<=200;t+=25)history.Step(t);
        Check(history.Gate.Command=="HOLD" && history.Gate.ClosingSince==100, "SDK handoff");
        history.Step(300);
        Check(history.Gate.Stopped && history.Gate.ClosingSince<0, "SDK stop");
        using var scripted = new MotorSession(MotorTask.Cylinder,true,"preset");
        var report = new MotorReport(scripted);
        for(int t=0;t<=9000;t+=25)
        {
            scripted.Step(t);
            var tick = new MotorTick{ms=t};
            if(!scripted.Gate.Stopped)
                tick.lanes=Enumerable.Range(0,3).Select(i=>new MotorLane{
                    closure=t>=1300 && t<6800 ? 1 : 0,
                    state="test", geometry=true, grip=t>=1400 && t<6450,
                    dropped=i==1 && t>=5000, released=t==6450, penetrationMm=.01
                }).ToArray();
            report.Add(scripted,tick);
        }
        Check(report.Summary.graspRate.SequenceEqual(new double?[]{1,0,1}) &&
              report.Summary.drops[1]==1 && report.Summary.falseTriggers==0, "independent grip and drop accounting");
        Check(report.Ticks[52].lanes[0].responseMs==100 &&
              report.Ticks[56].lanes[0].completeMs==200, "response versus completion");
        var dir=report.Export(Path.GetDirectoryName(args[0]));
        using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir,"results.json")));
        Check(json.RootElement.GetProperty("summary").GetProperty("hardwareFeedback").ValueKind==
            System.Text.Json.JsonValueKind.Null && json.RootElement.GetProperty("frames").GetArrayLength()==361,
            "null hardware and JSON readback");
        Check(File.ReadLines(Path.Combine(dir,"frames.csv")).Count()==1084 &&
              File.ReadAllText(Path.Combine(dir,"report.html")).Contains("RH5DG2"), "CSV and standalone HTML");
        using(var live = new MotorSession(MotorTask.Sync,false,"live"))
        using(var sender = new System.Net.Sockets.UdpClient())
        {
            void Send(int seq, string command)
            {
                var packet = new MotorPacket {session=live.Id, origin="live", model="M1", unit="uV",
                    hz=512, channels=61, seq=seq, tMs=seq*125, command=command,
                    sentMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()};
                var data=System.Text.Encoding.UTF8.GetBytes(Neuralife.Sdk.Wire.Encode(packet));
                sender.Send(data,data.Length,"127.0.0.1",17540);
            }
            Send(0,"REST");live.Step(0);
            Check(!live.Waiting && !live.Gate.Stopped, "loopback session");
            Send(1,"REST"); Send(2,"STOP"); live.Step(25);
            Check(live.Gate.Termination=="live_stop", "STOP preempts queued future sample");
        }
        using var evaluation = new MotorSession(MotorTask.Sync,false,"synthetic",args[0]);
        var blind = new MotorReport(evaluation);
        evaluation.Step(0);
        blind.Add(evaluation,new MotorTick{ms=0});
        Check(blind.Summary.falseTriggers==null && blind.Summary.graspRate[1]==null, "unobserved is not zero");
        using var injected = new MotorSession(MotorTask.Fault,false,"preset");
        var negative = new MotorReport(injected);
        for(int t=0;t<=3275;t+=25){injected.Step(t);negative.Add(injected,new MotorTick{ms=t});}
        Check(negative.Summary.falseTriggers==1 && negative.Summary.rejects==1, "one error and one rejection, no heartbeat inflation");
        MotorReport Pair(bool assist)
        {
            using var m=new MotorSession(MotorTask.Assistance,assist,"preset");
            var log=new MotorReport(m);
            for(int t=0;t<=9000;t+=25){m.Step(t);log.Add(m,new MotorTick{ms=t});}
            return log;
        }
        var off=Pair(false);
        var on=Pair(true);
        Check(on.PairWith(off) && on.Summary.pairedSession==off.Summary.session, "matched wrist assistance pair");
        var interruptedOff=Pair(false);
        var interruptedOn=Pair(true);
        interruptedOff.Ticks.Last().quality=interruptedOn.Ticks.Last().quality="lost";
        Check(!interruptedOn.PairWith(interruptedOff),"loss cannot masquerade as a completed pair");
        off.Ticks[50].command="REST";
        Check(!Pair(true).PairWith(off), "unmatched input cannot form a pair");
        Console.WriteLine(checks+" checks passed");
    }
}
