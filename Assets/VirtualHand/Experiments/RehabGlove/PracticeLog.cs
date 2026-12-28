using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [Serializable]
    public class Summary
    {
        public int count, interruptions, frames, samples, pairs, attempts, contactCount, flexCount;
        public double pairedSeconds, jointHold;
        public string exclusionPolicy, level;
        public string exclusion, independence;
        public double seconds;
        public string end, match;
        public float[] rawSpan;
    }

    // All streams use session-relative seconds, ten invariant finger values per lane.
    public sealed class PracticeLog : IDisposable
    {
        public const string Header = "seconds,reason,phase,reps,leftSource,leftReceived,leftSeq,leftMask,rightSource,rightReceived,rightSeq,rightMask,rawL,rawR,filteredL,filteredR,displayL,displayR,permit,ack,motion,displayTime,channelsL,channelsR,originL,originR,roleL,roleR,sourceIdL,sourceIdR,mirrorTarget";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        readonly StreamWriter frames, events, poses, contacts;
        public const string Extra=",epochL,epochR,sessionId,trial,qualityL,qualityR";
        public const string PoseHeader="time_s,sourceL,sourceR,smoothL,smoothR,normalizedL,normalizedR,displayL,displayR,channelsL,channelsR,estimated,wrist,map,submit_s";
        public const string ContactHeader="t,hand,digit,objectId,generation,seq,step,x,y,z,nx,ny,nz,gap_mm,valid,state,evidence,skin_min_mm,unconstrained_gap_mm,max_control_delta";
        public const string EventHeader="seconds,event,phase,completed,trial,permit,ack,motion,reason";
        public bool V2 => session.Info.version==SessionFiles.Schema;
        readonly string staging;
        public long MaxWriteTicks {get;private set;}
        bool disposed;
        readonly StringBuilder line = new StringBuilder(360);
        readonly ExerciseSession session;
        public readonly string Folder;
        public int Count { get; private set; }
        string last = "";
        readonly string revision;
        public PracticeLog(string root, ExerciseSession session,string revision=null)
        {
            this.revision=revision;
            this.session = session;
            Folder = Path.Combine(root, session.Info.id);
            staging=V2?Folder+".part":Folder;
            if(V2 && (Directory.Exists(staging)||Directory.Exists(Folder)))throw new IOException("Session exists");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging,V2?"config.json":"session.json"), JsonUtility.ToJson(session.Info, true));
            try
            {
                frames = new StreamWriter(Path.Combine(staging,V2?"samples.csv":"frames.csv"), false, new UTF8Encoding(false), 65536);
                events = new StreamWriter(Path.Combine(staging, "events.csv"));
                if(V2)
                {
                    poses=File.CreateText(Path.Combine(staging,"poses.csv"));poses.WriteLine(PoseHeader);
                    contacts=File.CreateText(Path.Combine(staging,"contacts.csv"));contacts.WriteLine(ContactHeader);
                }
                frames.WriteLine(V2?Header+Extra:Header);
                events.WriteLine(V2?EventHeader:"seconds,event,phase,completed");
                Note(0, "start");
            }
            catch { Dispose(); throw; }
        }
        public void Note(double t, string what)
        {
            events.WriteLine(EventLine(session,t,what,V2));
            events.Flush();
        }
        public static string EventLine(ExerciseSession s,double time,string what,bool v2)
            => FormattableString.Invariant($"{time:R},{what},{s.Stage},{s.Done}")+(v2?$",{s.Ledger.Number},0,,,no_device_evidence":"");
        public void Contact(string data)=>contacts?.WriteLine(data);
        void Vector(float[] f)
        {
            line.Append(',');
            if (f == null) return;
            for (int i = 0; i < f.Length; i++) { if (i != 0) line.Append('|'); line.Append(f[i].ToString("R", Inv)); }
        }
        public void Write(double t, string reason, GloveFrame[] raw, GloveFrame[] observed,
            float[] left, float[] right, bool permit = false, float[] channelsL = null, float[] channelsR = null,
            float[][] smooth=null,GloveFrame[] received=null,int epoch=1)
        {
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            line.Clear().Append(t.ToString("R", Inv)).Append(',').Append(reason).Append(',')
                .Append(session.Stage).Append(',').Append(session.Done);
            for (int i = 0; i < 2; i++)
            {
                var a = observed[i] == null ? null : raw[i];
                if (a == null) { line.Append(",,,,"); continue; }
                line.Append(',').Append(a.TimeS.ToString("R", Inv)).Append(',').Append(a.ReceivedS.ToString("R", Inv))
                    .Append(',').Append(a.Sequence).Append(',').Append(a.ValidMask);
            }
            for (int i = 0; i < 2; i++) Vector(observed[i] != null ? raw[i]?.Bend : null);
            Vector(observed[0]?.Bend); Vector(observed[1]?.Bend); Vector(left); Vector(right);
            line.Append(permit ? ",1" : ",0").Append(",unknown,unknown,").Append(Time.realtimeSinceStartupAsDouble.ToString("R", Inv));
            Vector(channelsL); Vector(channelsR);
            for (int i = 0; i < 2; i++) line.Append(',').Append(observed[i]?.Origin.ToString());
            for (int i = 0; i < 2; i++) line.Append(',').Append(observed[i] != null ? Uri.EscapeDataString(raw[i].Role ?? "") : "");
            for (int i = 0; i < 2; i++) line.Append(',').Append(observed[i] != null ? Uri.EscapeDataString(raw[i].SourceId ?? "") : "");
            line.Append(',').Append(session.Info.kind == InputKind.Mirror ? GloveMirror.Other(session.Info.hand).ToString() : "");
            if(V2)
            {
                string Quality(int i)
                {
                    var f=received?[i];
                    if(f==null||string.IsNullOrEmpty(f.Fault))return "";
                    return $"{f.Fault}|{f.Sequence}|{f.MissingFrom}|{f.MissingTo}";
                }
                line.Append(',').Append(received?[0]?.Epoch>0?received[0].Epoch:epoch).Append(',').Append(received?[1]?.Epoch>0?received[1].Epoch:epoch)
                    .Append(',').Append(session.Info.id).Append(',').Append(session.Ledger.Number).Append(',').Append(Quality(0)).Append(',').Append(Quality(1));
            }
            frames.WriteLine(line);
            if(V2)
            {
                line.Clear().Append(t.ToString("R",Inv)).Append(',').Append(observed[0]?.Sequence).Append(',').Append(observed[1]?.Sequence);
                for(int i=0;i<2;i++)Vector(observed[i]==null?null:smooth?[i]??observed[i].Bend);
                Vector(observed[0]?.Bend);Vector(observed[1]?.Bend);Vector(left);Vector(right);Vector(channelsL);Vector(channelsR);
                line.Append(",1,fixed,").Append(session.Info.mapping).Append(',').Append(Time.realtimeSinceStartupAsDouble.ToString("R",Inv));
                poses.WriteLine(line);
            }
            if (++Count % 120 == 0){frames.Flush();poses?.Flush();contacts?.Flush();}
            string state = reason + "." + session.Stage;
            if (last != state) { Note(t, string.IsNullOrEmpty(reason) ? "advance" : reason); last = state; }
            MaxWriteTicks=Math.Max(MaxWriteTicks,System.Diagnostics.Stopwatch.GetTimestamp()-start);
        }
        public void Finish(Summary result)
        {
            if(V2)
            {
                session.End(result.end);
                result.attempts=session.Ledger.Rows.Count;
                result.pairedSeconds=session.Ledger.Paired;result.jointHold=session.Ledger.JointHold;
                result.contactCount=session.Info.contact?session.Done:0;result.flexCount=session.Info.contact?0:session.Done;
                result.exclusionPolicy=BaselinePolicy.Reject(session.Info,result,true);
                result.level="recorded";
                using var rows=File.CreateText(Path.Combine(staging,"trials.csv"));
                rows.WriteLine(TrialLedger.Header);
                foreach(var trial in session.Ledger.Rows)rows.WriteLine(trial.Csv());
            }
            result.frames = Count;
            Note(result.seconds, result.end);
            Dispose();
            var path = Path.Combine(staging, "result.json");
            File.WriteAllText(path + ".part", JsonUtility.ToJson(result, true));
            File.Move(path + ".part", path);
            if(V2){SessionFiles.Seal(staging,session.Info,revision);SessionFiles.Publish(staging,Folder);}
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            try {frames?.Dispose();}finally{try{events?.Dispose();}finally{try{poses?.Dispose();}finally{contacts?.Dispose();}}}
        }
    }

    public sealed class Timeline : IDisposable
    {
        public readonly SessionInfo Info;
        public readonly Summary Result;
        public readonly ExerciseSession Session;
        readonly StreamReader reader;
        readonly ReplayAudit audit;
        public bool Verified { get;private set; }
        public bool GeometryVerified=>Verified&&Info.contact&&audit?.GeometryFrames>0&&audit.GeometryFrames==Result.samples;
        public string Grade=>GeometryVerified?"虚拟接触已复核":Verified?"原始重算一致":Ended?"已核对阶段":"仅回放";
        public double Next=>next;
        string[] row;
        double next;
        public bool Ended => row == null;
        public int Count { get; private set; }
        public float[] Left, Right, ChannelsL, ChannelsR, RawL, RawR;
        public readonly int[] DisplayValidity = new int[2];
        public string Reason { get; private set; } = "";
        public Timeline(string folder,PracticeStage stage=null)
        {
            bool modern=File.Exists(Path.Combine(folder,"config.json"));
            var manifest=modern?SessionFiles.Check(folder):null;
            Info = JsonUtility.FromJson<SessionInfo>(File.ReadAllText(Path.Combine(folder, modern?"config.json":"session.json")));
            Result = JsonUtility.FromJson<Summary>(File.ReadAllText(Path.Combine(folder, "result.json")));
            if (string.IsNullOrEmpty(Info.id) || !float.IsFinite(Info.hold) || !float.IsFinite(Info.maxAge) ||
                !(Info.skew >= 0 && Info.skew <= Info.maxAge) || !(Info.close > Info.release && Info.close <= 1 && Info.release >= 0) ||
                !float.IsFinite(Info.grace) || Info.grace < 0 || Result.seconds < 0 || Result.frames < 0 ||
                Info.version != (modern?SessionFiles.Schema:"G1") || Info.unit != "normalized" || Result.match != Info.Match || Info.goal != (Info.task == Exercise.Finger ? 5 : 3)
                || (Info.hand != SeatedHandSide.Left && Info.hand != SeatedHandSide.Right) || Info.hold <= 0 || Info.maxAge <= 0 || (uint)Info.task > 4 || (uint)Info.kind > 4 || !double.IsFinite(Result.seconds)) throw new InvalidDataException();
            // Unity may materialize omitted nested objects with empty arrays.
            if (Info.primaryFit != null && string.IsNullOrEmpty(Info.primaryFit.version)) Info.primaryFit = null;
            if (Info.secondaryFit != null && string.IsNullOrEmpty(Info.secondaryFit.version)) Info.secondaryFit = null;
            if (Info.primaryFit != null && !Info.primaryFit.Valid(Info.primaryFit.key) ||
                Info.secondaryFit != null && !Info.secondaryFit.Valid(Info.secondaryFit.key))
                throw new InvalidDataException("invalid calibration");
            Session = new ExerciseSession(Info,!modern);
            if(modern)
            {
                if(manifest.algorithm!="ema-fit-2" || manifest.capabilities!=(Info.kind==InputKind.Sensor?"normalized-5/read-only":"desktop/simulated") ||
                   manifest.sessionId!=Info.id||manifest.signature!=Info.Signature||manifest.subject!=Info.subject)
                    throw new InvalidDataException("config.json 条件签名不符");
                audit=new ReplayAudit(folder,Session,stage);
            }
            reader = new StreamReader(Path.Combine(folder,modern?"samples.csv":"frames.csv"));
            try
            {
                if (reader.ReadLine() != (modern?PracticeLog.Header+PracticeLog.Extra:PracticeLog.Header)) throw new InvalidDataException();
                Read();
            }
            catch { Dispose(); throw; }
        }
        static double Number(string field)
        {
            double v = double.Parse(field, CultureInfo.InvariantCulture);
            return double.IsFinite(v) ? v : throw new InvalidDataException();
        }
        void Read()
        {
            row = reader.ReadLine()?.Split(',');
            if (row == null)
            {
                if(audit!=null)audit.Complete(Result);
                if (Count != Result.frames || Session.Done != Result.count || Session.Interruptions != Result.interruptions)
                    throw new InvalidDataException("result mismatch");
                Verified=audit!=null;
                return;
            }
            if (row.Length != (audit==null?31:37) || Number(row[0]) < next || Number(row[0]) > Result.seconds + .001) throw new InvalidDataException();
            next = Number(row[0]);
        }
        float[] Values(int n, int length = 5)
        {
            if (row[n] == "") return null;
            var v = Array.ConvertAll(row[n].Split('|'), s => (float)Number(s));
            if (v.Length != length || Array.Exists(v, x => x < 0 || x > 1)) throw new InvalidDataException();
            return v;
        }
        GloveFrame Hand(int i)
        {
            var v = Values(14 + i);
            if (v == null) return null;
            if (row[24 + i] != (Info.kind == InputKind.Sensor ? "Measured" : "Preset") || row[12 + i] == "") throw new InvalidDataException();
            int j = 4 + 4 * i;
            return new GloveFrame
            {
                Bend = v,
                Hand = i == 0 ? SeatedHandSide.Left : SeatedHandSide.Right,
                TimeS = Number(row[j]),
                ReceivedS = Number(row[j + 1]),
                Sequence = long.Parse(row[j + 2]),
                ValidMask = int.Parse(row[j + 3]),
                Origin = Info.kind == InputKind.Sensor ? GloveProvenance.Measured : GloveProvenance.Preset
            };
        }
        public void Advance(double seconds)
        {
            while (row != null && next <= seconds)
            {
                Reason = row[1];
                for (int side=0; side<2; side++)
                    DisplayValidity[side] = row[14+side]!="" && int.TryParse(row[7+4*side],out int mask) ? mask : 0;
                Left = Values(16); Right = Values(17); RawL = Values(12); RawR = Values(13);
                ChannelsL = Values(22, 20); ChannelsR = Values(23, 20);
                if (Left == null || Right == null || (ChannelsL == null) != (ChannelsR == null)) throw new InvalidDataException();
                int i = Info.hand == SeatedHandSide.Left ? 0 : 1;
                if(audit!=null) audit.Apply(row,Count+2,next,RawL,RawR,Left,Right,ChannelsL,ChannelsR);
                else if (Reason == "" || Reason == "waiting")
                {
                    if (Session.Ingest(Hand(i), Hand(1 - i)) != Reason) throw new InvalidDataException("decision mismatch");
                }
                else if (Reason == "pause" || Reason == "disconnect" || Reason == "device_lost" || Reason == "invalid" || Reason == "stale")
                    Session.Break(Reason);
                else if (Session.Ingest(Hand(i), Hand(1 - i)) != Reason)
                    throw new InvalidDataException("rejection mismatch");
                if (row[2] != Session.Stage.ToString() || int.Parse(row[3]) != Session.Done)
                    throw new InvalidDataException($"samples.csv:{Count+2} phase expected {Session.Stage}/{Session.Done}");
                Count++;
                Read();
            }
        }
        public void Dispose() {reader?.Dispose();audit?.Dispose();}
    }
}
