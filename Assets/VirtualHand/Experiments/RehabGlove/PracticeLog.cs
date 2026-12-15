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
        public int count, interruptions, frames, samples, pairs;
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
        readonly StreamWriter frames, events;
        readonly StringBuilder line = new StringBuilder(360);
        readonly ExerciseSession session;
        public readonly string Folder;
        public int Count { get; private set; }
        string last = "";
        public PracticeLog(string root, ExerciseSession session)
        {
            this.session = session;
            Folder = Path.Combine(root, session.Info.id);
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, "session.json"), JsonUtility.ToJson(session.Info, true));
            try
            {
                frames = new StreamWriter(Path.Combine(Folder, "frames.csv"), false, new UTF8Encoding(false), 65536);
                events = new StreamWriter(Path.Combine(Folder, "events.csv"));
                frames.WriteLine(Header);
                events.WriteLine("seconds,event,phase,completed");
                Note(0, "start");
            }
            catch { Dispose(); throw; }
        }
        public void Note(double t, string what)
        {
            events.WriteLine(FormattableString.Invariant($"{t:R},{what},{session.Stage},{session.Done}"));
            events.Flush();
        }
        void Vector(float[] f)
        {
            line.Append(',');
            if (f == null) return;
            for (int i = 0; i < f.Length; i++) { if (i != 0) line.Append('|'); line.Append(f[i].ToString("R", Inv)); }
        }
        public void Write(double t, string reason, GloveFrame[] raw, GloveFrame[] observed,
            float[] left, float[] right, bool permit = false, float[] channelsL = null, float[] channelsR = null)
        {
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
            frames.WriteLine(line);
            if (++Count % 120 == 0) frames.Flush();
            string state = reason + "." + session.Stage;
            if (last != state) { Note(t, string.IsNullOrEmpty(reason) ? "advance" : reason); last = state; }
        }
        public void Finish(Summary result)
        {
            result.frames = Count;
            Note(result.seconds, result.end);
            Dispose();
            var path = Path.Combine(Folder, "result.json");
            File.WriteAllText(path + ".part", JsonUtility.ToJson(result, true));
            File.Move(path + ".part", path);
        }
        public void Dispose() { try { frames?.Dispose(); } finally { events?.Dispose(); } }
    }

    public sealed class Timeline : IDisposable
    {
        public readonly SessionInfo Info;
        public readonly Summary Result;
        public readonly ExerciseSession Session;
        readonly StreamReader reader;
        string[] row;
        double next;
        public bool Ended => row == null;
        public int Count { get; private set; }
        public float[] Left, Right, ChannelsL, ChannelsR, RawL, RawR;
        public string Reason { get; private set; } = "";
        public Timeline(string folder)
        {
            Info = JsonUtility.FromJson<SessionInfo>(File.ReadAllText(Path.Combine(folder, "session.json")));
            Result = JsonUtility.FromJson<Summary>(File.ReadAllText(Path.Combine(folder, "result.json")));
            if (string.IsNullOrEmpty(Info.id) || !float.IsFinite(Info.hold) || !float.IsFinite(Info.maxAge) ||
                !(Info.skew >= 0 && Info.skew <= Info.maxAge) || !(Info.close > Info.release && Info.close <= 1 && Info.release >= 0) ||
                !float.IsFinite(Info.grace) || Info.grace < 0 || Result.seconds < 0 || Result.frames < 0 ||
                Info.version != "G1" || Info.unit != "normalized" || Result.match != Info.Match || Info.goal != (Info.task == Exercise.Finger ? 5 : 3)
                || (Info.hand != SeatedHandSide.Left && Info.hand != SeatedHandSide.Right) || Info.hold <= 0 || Info.maxAge <= 0 || (uint)Info.task > 4 || (uint)Info.kind > 4 || !double.IsFinite(Result.seconds)) throw new InvalidDataException();
            // Unity may materialize omitted nested objects with empty arrays.
            if (Info.primaryFit != null && string.IsNullOrEmpty(Info.primaryFit.version)) Info.primaryFit = null;
            if (Info.secondaryFit != null && string.IsNullOrEmpty(Info.secondaryFit.version)) Info.secondaryFit = null;
            if (Info.primaryFit != null && !Info.primaryFit.Valid(Info.primaryFit.key) ||
                Info.secondaryFit != null && !Info.secondaryFit.Valid(Info.secondaryFit.key))
                throw new InvalidDataException("invalid calibration");
            Session = new ExerciseSession(Info);
            reader = new StreamReader(Path.Combine(folder, "frames.csv"));
            try
            {
                if (reader.ReadLine() != PracticeLog.Header) throw new InvalidDataException();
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
                if (Count != Result.frames || Session.Done != Result.count || Session.Interruptions != Result.interruptions)
                    throw new InvalidDataException("result mismatch");
                return;
            }
            if (row.Length != 31 || Number(row[0]) < next || Number(row[0]) > Result.seconds + .001) throw new InvalidDataException();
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
                Left = Values(16); Right = Values(17); RawL = Values(12); RawR = Values(13);
                ChannelsL = Values(22, 20); ChannelsR = Values(23, 20);
                if (Left == null || Right == null || (ChannelsL == null) != (ChannelsR == null)) throw new InvalidDataException();
                int i = Info.hand == SeatedHandSide.Left ? 0 : 1;
                if (Reason == "" || Reason == "waiting")
                {
                    if (Session.Ingest(Hand(i), Hand(1 - i)) != Reason) throw new InvalidDataException("decision mismatch");
                }
                else if (Reason == "pause" || Reason == "disconnect" || Reason == "device_lost" || Reason == "invalid" || Reason == "stale")
                    Session.Break(Reason);
                else if (Session.Ingest(Hand(i), Hand(1 - i)) != Reason)
                    throw new InvalidDataException("rejection mismatch");
                if (row[2] != Session.Stage.ToString() || int.Parse(row[3]) != Session.Done)
                    throw new InvalidDataException("phase mismatch");
                Count++;
                Read();
            }
        }
        public void Dispose() => reader?.Dispose();
    }
}
