using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public sealed class EegDecision
    {
        public readonly int Seq, Line;
        public readonly string TrialId, Action;
        public readonly double Time, Duration, Score, End, Grip;
        // Thumb through little finger, only present for a five-value prediction.
        public readonly double[] Fingers;

        internal EegDecision(int seq, int line, string trialId, string action,
            decimal time, decimal duration, double score, double grip = -1, double[] fingers = null)
        {
            Seq = seq;
            Line = line;
            TrialId = trialId;
            Action = action;
            Time = (double)time;
            Duration = (double)duration;
            End = (double)(time + duration);
            Score = score;
            Grip = grip;
            Fingers = fingers;
            if (time < 0 || duration <= 0 || End <= Time)
                throw new FormatException("Time must be non-negative and duration positive.");
        }
    }

    public sealed class EegRecording
    {
        public readonly string Sha256, Dataset, Subject, Session, Run, Mode;
        public readonly IReadOnlyList<EegDecision> Decisions;
        public bool IsEcog => Dataset == "MillerECoG";
        public bool IsDigitCommand => Dataset == "LeeUHD";
        public int Count => Decisions.Count;
        public double Duration => Decisions[Count - 1].End;

        internal EegRecording(string hash, string dataset, string subject, string session,
            string run, string mode, List<EegDecision> decisions)
        {
            Sha256 = hash;
            Dataset = dataset;
            Subject = subject;
            Session = session;
            Run = run;
            Mode = mode;
            Decisions = decisions.AsReadOnly();
        }
    }

    public static class EegDecisionReader
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // Validate every line before publishing a run. Legacy files concatenate
        // runs on a common time axis, so filtering never rebases their timestamps.
        public static EegRecording Load(string path, string run = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new IOException("Empty EEG path.");
            int lineNumber = 0;
            try
            {
                // Hold the source open through the strict legacy read. The hash
                // includes the original BOM and line endings, if present.
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var sha = SHA256.Create();
                string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                file.Position = 0;
                using var reader = new StreamReader(file, new UTF8Encoding(false, true), false);
                var selected = new List<EegDecision>();
                var trialIds = new HashSet<string>(StringComparer.Ordinal);
                EegDecision previous = null;
                string dataset = null, subject = null, session = null, mode = null, firstRun = null;
                int rowCount = 0;

                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    lineNumber++;
                    if (lineNumber == 1 && raw.StartsWith("\uFEFF", StringComparison.Ordinal))
                        raw = raw.Substring(1);
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var fields = new Fields(raw);
                    fields.Expect("source", "prediction");
                    string rowSubject = fields.Text("subject");
                    string rowRun, rowDataset, rowSession, rowMode;
                    EegDecision entry;
                    rowCount++;
                    if (fields.Contains("version"))
                    {
                        fields.ExpectNumber("version", 1);
                        rowDataset = "PhysioNet";
                        rowSession = "MI";
                        rowMode = "legacy";
                        rowRun = fields.Text("run");
                        string intent = fields.Text("intent");
                        if (intent != "rest" && intent != "left" && intent != "right" && intent != "both")
                            throw new FormatException("Unknown legacy intent.");
                        entry = new EegDecision(rowCount, lineNumber, rowRun + "-" + rowCount.ToString("D3", Invariant),
                            intent, fields.Seconds("time"), fields.Seconds("duration"), fields.Score("confidence"));
                    }
                    else
                    {
                        fields.Expect("schema", "eeg-hand/1");
                        fields.Expect("side", "R");
                        rowDataset = fields.Text("dataset");
                        rowSession = fields.Text("session");
                        rowMode = fields.Text("mode");
                        rowRun = "R" + fields.PositiveInt("run").ToString("D2", Invariant);
                        string trial = fields.Text("trial_id");
                        int seq = fields.PositiveInt("seq");
                        decimal time = fields.Seconds("time_s");
                        decimal duration = fields.Seconds("duration_s");
                        if (rowDataset == "MillerECoG")
                        {
                            // The verified archive also contains left-hand and incomplete records.
                            bool right = rowSubject == "bp" || rowSubject == "ht" ||
                                         rowSubject == "wc" || rowSubject == "zt";
                            string expectedTrial = rowSubject + "-" + (121 + (rowCount - 1) / 16).ToString(Invariant);
                            if (!right || rowSession != "ME" || rowMode != "fingers" || rowRun != "R01" ||
                                duration != 0.125m || seq != rowCount || seq > 480 || trial != expectedTrial ||
                                (previous != null && trial == previous.TrialId && (double)time != previous.End))
                                throw new FormatException("Expected a right-hand MillerECoG ME trial at 125 ms.");
                        }
                        string action = null;
                        double score = -1, grip = -1;
                        double[] fingers = null;
                        switch (rowMode)
                        {
                            case "class":
                                action = fields.Text("action");
                                if (action != "OPEN" && action != "CLOSE" && action != "REST")
                                    throw new FormatException("Unknown class action.");
                                score = fields.Score("score");
                                if (!trialIds.Add(trial)) throw new FormatException("Duplicate trial_id.");
                                break;
                            case "grip":
                                // Multiple windows can share a trial. Each window
                                // is identified by its original time and sequence.
                                action = "GRIP";
                                grip = fields.Values(1)[0];
                                break;
                            case "fingers":
                                action = "FINGERS";
                                fingers = fields.Values(5);
                                break;
                            default: throw new FormatException("Unknown EEG mode.");
                        }
                        if (rowDataset == "LeeUHD")
                        {
                            // Three commands per decision. Never interpret them as glove observations.
                            int phase = (rowCount - 1) % 3;
                            string id = "S2-" + rowRun + "-" + ((rowCount - 1) / 3 + 1).ToString("D3", Invariant);
                            if (rowSubject != "S2" || rowSession != "ME" || rowMode != "fingers" ||
                                (rowRun != "R09" && rowRun != "R10" && rowRun != "R02" && rowRun != "R07") ||
                                seq != rowCount || rowCount > 75 || trial != id ||
                                duration != (phase == 1 ? 1m : 0.5m) ||
                                (phase != 0 && Math.Abs((double)time - previous.End) > 1e-7))
                                throw new FormatException("Invalid LeeUHD single-finger decision.");
                            int extensions = 0;
                            foreach (double value in fingers)
                            {
                                if (value == 0d) extensions++;
                                else if (value != 0.5d) throw new FormatException("Expected half-flexed neutral.");
                            }
                            if (extensions != (phase == 1 ? 1 : 0))
                                throw new FormatException("Expected neutral, single extension, neutral.");
                        }
                        entry = new EegDecision(seq, lineNumber, trial, action, time, duration, score, grip, fingers);
                    }

                    fields.RequireEmpty();
                    if (previous == null)
                    {
                        dataset = rowDataset;
                        subject = rowSubject;
                        session = rowSession;
                        mode = rowMode;
                        firstRun = rowRun;
                        if (string.IsNullOrWhiteSpace(run)) run = firstRun;
                    }
                    else
                    {
                        if (rowDataset != dataset || rowSubject != subject || rowSession != session ||
                            rowMode != mode || (mode != "legacy" && rowRun != firstRun))
                            throw new FormatException("Mixed dataset, subject, session, mode or run.");
                        if (entry.Seq <= previous.Seq || entry.Time <= previous.Time)
                            throw new FormatException("Duplicate or out-of-order seq/time.");
                        if (entry.Time < previous.End)
                            throw new FormatException("Overlapping decision intervals.");
                    }
                    previous = entry;
                    if (rowRun == run) selected.Add(entry);
                }
                if (rowCount == 0) throw new FormatException("No predictions.");
                if (dataset == "LeeUHD" && rowCount != 75)
                    throw new FormatException("Expected 25 complete LeeUHD decisions.");
                if (mode == "legacy")
                {
                    // ReplaySource sorts its result and fills optional defaults.
                    // Check the independent wire audit above as well as its counters.
                    ReplayData data = ReplaySource.LoadFile(path, ReplayParseMode.Strict);
                    if (!data.IsUsable || data.outOfOrderFrames != 0 || data.rejectedLines != 0 ||
                        data.frames.Count != rowCount)
                        throw new FormatException("Legacy replay failed strict input audit.");
                    foreach (EegDecision item in selected)
                    {
                        HandMotionFrame frame = data.frames[item.Seq - 1];
                        lineNumber = item.Line;
                        if (frame.source != "prediction" || frame.version != 1 || frame.intent != item.Action ||
                            frame.run != run || frame.subject != subject || frame.leftJoints != null ||
                            frame.rightJoints != null)
                            throw new FormatException("Legacy frame does not match its wire record.");
                    }
                }
                if (selected.Count == 0) throw new FormatException("No predictions for " + run + ".");
                return new EegRecording(hash, dataset, subject, session, run, mode, selected);
            }
            catch (Exception e) when (e is FormatException || e is OverflowException ||
                e is ArgumentException || e is UnauthorizedAccessException || e is IOException)
            {
                throw new IOException($"{path} line {lineNumber}: {e.Message}", e);
            }
        }

        // Flat JSONL subset for prediction files. Unity JsonUtility silently
        // ignores extra fields and fills missing numbers with zero. Scan tokens
        // instead so numeric strings, labels, joint arrays and duplicate keys fail.
        sealed class Fields
        {
            const string Number = @"-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?";
            const string Quoted = @"""(?:[^""\\\x00-\x1f]|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*""";
            static readonly Regex Pair = new Regex(
                @"\G[ \t]*(?<key>" + Quoted + @")[ \t]*:[ \t]*(?<value>" +
                Quoted + "|" + Number + @"|\[[^\]]*\])[ \t]*(?<end>[,}])",
                RegexOptions.CultureInvariant);
            static readonly Regex Numeric = new Regex(@"\A" + Number + @"\z", RegexOptions.CultureInvariant);
            readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

            public Fields(string raw)
            {
                raw = raw.Trim(' ', '\t');
                if (raw.Length < 2 || raw[0] != '{') throw new FormatException("Expected JSON object.");
                int index = 1;
                while (true)
                {
                    Match pair = Pair.Match(raw, index);
                    if (!pair.Success) throw new FormatException($"Invalid JSON near column {index + 1}.");
                    string key = Unquote(pair.Groups["key"].Value);
                    if (_values.ContainsKey(key)) throw new FormatException("Duplicate field " + key + ".");
                    _values.Add(key, pair.Groups["value"].Value);
                    index += pair.Length;
                    if (pair.Groups["end"].Value == "}") break;
                }
                if (index != raw.Length) throw new FormatException("Trailing JSON content.");
            }

            static string Unquote(string token) => Regex.Unescape(token.Substring(1, token.Length - 2));

            public bool Contains(string key) => _values.ContainsKey(key);

            string Take(string key)
            {
                if (!_values.TryGetValue(key, out string value)) throw new FormatException("Missing " + key + ".");
                _values.Remove(key);
                return value;
            }

            public string Text(string key)
            {
                string value = Take(key);
                if (value[0] != '"') throw new FormatException(key + " must be a string.");
                value = Unquote(value);
                if (string.IsNullOrWhiteSpace(value)) throw new FormatException("Empty " + key + ".");
                return value;
            }

            public void Expect(string key, string required)
            {
                if (Text(key) != required) throw new FormatException(key + " must be " + required + ".");
            }

            public int PositiveInt(string key)
            {
                if (!int.TryParse(Take(key), NumberStyles.None, Invariant, out int n) || n <= 0)
                    throw new FormatException(key + " must be a positive integer.");
                return n;
            }

            public void ExpectNumber(string key, int required)
            {
                if (PositiveInt(key) != required) throw new FormatException("Unsupported " + key + ".");
            }

            public decimal Seconds(string key)
            {
                if (!decimal.TryParse(Take(key), NumberStyles.Float, Invariant, out decimal t))
                    throw new FormatException("Invalid " + key + ".");
                return t;
            }

            public double Score(string key) => Normalized(Take(key), key);

            static double Normalized(string raw, string key)
            {
                if (!Numeric.IsMatch(raw) ||
                    !double.TryParse(raw, NumberStyles.Float, Invariant, out double x) || !(x >= 0 && x <= 1))
                    throw new FormatException(key + " must be a number in [0, 1].");
                return x;
            }

            public double[] Values(int count)
            {
                string raw = Take("values");
                if (raw[0] != '[') throw new FormatException("Expected values array.");
                string[] items = raw.Substring(1, raw.Length - 2).Split(',');
                if (items.Length != count) throw new FormatException($"Expected {count} values.");
                var values = new double[count];
                for (int i = 0; i < count; i++)
                    values[i] = Normalized(items[i].Trim(' ', '\t'), "values");
                return values;
            }

            public void RequireEmpty()
            {
                foreach (string key in _values.Keys)
                    throw new FormatException("Unexpected field " + key + ".");
            }
        }
    }
}
