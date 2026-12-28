using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Unity Mono's Stopwatch can be process-relative. On Windows, Python's
    // perf_counter_ns() and QueryPerformanceCounter use the same system origin.
    public static class EegPredClock
    {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long value);
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long value);
        public const string Name = "QPC";
        public static readonly long Frequency = QueryPerformanceFrequency(out long hz) && hz > 0
            ? hz : throw new InvalidOperationException("QPC frequency unavailable.");
        public static long GetTimestamp() => QueryPerformanceCounter(out long value)
            ? value : throw new InvalidOperationException("QPC unavailable.");
#else
        public const string Name = "Stopwatch";
        public static readonly long Frequency = System.Diagnostics.Stopwatch.Frequency;
        public static long GetTimestamp() => System.Diagnostics.Stopwatch.GetTimestamp();
#endif
    }

    // Only an ACK of the prediction contract. 'accepted' also includes valid abstentions.
    [Serializable]
    public sealed class EegPredAck
    {
        public string session, trial, mode, command;
        public long sample, mono_ns, rx_ticks;
        public int seq;
        public double score;
        public bool accepted, shared_clock;
        public string reason;
        public long frequency = EegPredClock.Frequency;
        public string rx_clock = EegPredClock.Name, unity_build = Application.unityVersion;
        public int v = 1, hz = 512;
        public string device = "ofner-gdf", build = "b05-v1", side = "right", clock = "gdf_samples";
        public string unit = "score01", quality = "ok", origin = "historical", nature = "inferred";
        public string assist = "none", source = "PRED", display_assist = "expiry_2s";
    }

    public sealed class EegPredStream
    {
        // This wire format is deliberately narrower than JSON. Never ignore extra
        // data such as truth, signals, nested objects, duplicate keys or commands.
        static readonly Regex Pair = new Regex(
            @"\G[ \t]*""([a-z_]+)""[ \t]*:[ \t]*(""[A-Za-z0-9_.-]{1,100}""|(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)[ \t]*([,}])",
            RegexOptions.CultureInvariant);
        readonly HashSet<string> trials = new HashSet<string>();
        readonly bool sharedClock;
        string session, mode;
        long lastSample, lastSent, lastReceiveTick;
        int lastSeq;
        double expires;
        public string Current { get; private set; }
        public readonly EegPredGaze Gaze = new EegPredGaze();

        public EegPredStream(bool sharedClock = true) => this.sharedClock = sharedClock;

        static string Parse(string text, EegPredAck row)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 2048 || text[0] != '{') return "format";
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            int pos = 1;
            while (true)
            {
                var pair = Pair.Match(text, pos);
                if (!pair.Success || !fields.TryAdd(pair.Groups[1].Value, pair.Groups[2].Value))
                    return "format";
                pos += pair.Length;
                if (pair.Groups[3].Value == "}") break;
            }
            if (pos != text.Length || fields.Count != 20) return "fields";
            string Field(string key) => fields.TryGetValue(key, out var value) ? value : "";
            string Token(string key)
            {
                string s = Field(key);
                return s.StartsWith("\"", StringComparison.Ordinal) ? s.Substring(1, s.Length - 2) : "";
            }

            row.session = Token("session");
            row.trial = Token("trial");
            row.command = Token("command");
            row.mode = Token("mode");
            var ci = CultureInfo.InvariantCulture;
            if (!int.TryParse(Field("seq"), NumberStyles.None, ci, out row.seq) || row.seq < 1 ||
                !long.TryParse(Field("sample"), NumberStyles.None, ci, out row.sample) || row.sample < 1 ||
                !long.TryParse(Field("mono_ns"), NumberStyles.None, ci, out row.mono_ns) || row.mono_ns < 1 ||
                !double.TryParse(Field("score"), NumberStyles.Float, ci, out var score) || !(score >= 0 && score <= 1))
                return "number";
            row.score = score;
            if (Field("v") != "1" || Field("hz") != "512" || row.session.Length == 0 ||
                row.trial.Length == 0 || (row.mode != "cued" && row.mode != "async") ||
                Token("device") != row.device || Token("build") != row.build ||
                Token("side") != row.side || Token("clock") != row.clock || Token("unit") != row.unit ||
                Token("quality") != row.quality || Token("origin") != row.origin || Token("nature") != row.nature ||
                Token("assist") != row.assist || Token("source") != row.source)
                return "provenance";
            if (row.command != "OPEN" && row.command != "CLOSE" &&
                row.command != "REST" && row.command != "REJECT") return "command";
            if ((row.command == "REJECT") != (row.score < .60)) return "threshold";
            return null;
        }

        public void Clear()
        {
            Current = null;
            Gaze.Reset();
        }

        public void Tick(long ticks)
        {
            if (ticks < lastReceiveTick)
            {
                Clear();
                return;
            }
            lastReceiveTick = ticks;
            double now = ticks / (double)EegPredClock.Frequency;
            if (Current != null && now >= expires) Clear();
            Gaze.Expire(now);
        }

        public EegPredAck Receive(string text, long ticks)
        {
            Tick(ticks);
            var row = new EegPredAck { rx_ticks = ticks, shared_clock = sharedClock };
            double now = ticks / (double)EegPredClock.Frequency;
            row.reason = ticks < lastReceiveTick ? "clock_regression" : Parse(text, row);
            // Shared QPC epoch only on the Windows loopback test. Samples stay on the GDF clock.
            double age = sharedClock ? now - row.mono_ns / 1e9 : 0;
            if (row.reason == null)
            {
                if (age < 0 || age >= 2) row.reason = "stale_or_future";
                else if (session != null && (row.session != session || row.mode != mode)) row.reason = "session";
                else if (row.seq != lastSeq + 1 || row.sample <= lastSample || row.mono_ns <= lastSent)
                    row.reason = "sequence";
                else if (!trials.Add(row.trial)) row.reason = "duplicate_trial";
            }
            if (row.reason != null)
            {
                Clear();
                return row;
            }

            session = row.session;
            mode = row.mode;
            lastSeq = row.seq;
            lastSample = row.sample;
            lastSent = row.mono_ns;
            expires = now + 2 - age;
            Current = row.command == "REJECT" || row.command == "REST" ? null : row.command;
            // An uncalibrated peer can never confirm. No stale signal can migrate to a new fixation.
            Gaze.Bind(sharedClock && Current == "CLOSE", now - age, now);
            row.accepted = true;
            row.reason = "ok";
            return row;
        }
    }

    public sealed class EegPredReceiver : IDisposable
    {
        readonly UdpClient socket;
        readonly IPAddress peer;
        public EegPredStream Stream { get; }

        public EegPredReceiver(int port, IPAddress bind = null, IPAddress peer = null)
        {
            bind ??= IPAddress.Loopback;
            this.peer = peer ?? IPAddress.Loopback;
            if (port < 1 || port > 65535 || bind.AddressFamily != AddressFamily.InterNetwork ||
                this.peer.AddressFamily != AddressFamily.InterNetwork ||
                bind.Equals(IPAddress.Any) || this.peer.Equals(IPAddress.Any) ||
                IPAddress.IsLoopback(bind) != IPAddress.IsLoopback(this.peer))
                throw new ArgumentException("Specify local and peer IPv4 addresses together.");
            Stream = new EegPredStream(IPAddress.IsLoopback(bind) && EegPredClock.Name == "QPC");
            socket = new UdpClient(new IPEndPoint(bind, port));
        }

        // One datagram per call. A bounded caller loop keeps the Unity frame responsive.
        public bool Poll(out string json, out bool accepted)
        {
            json = null;
            accepted = false;
            Stream.Tick(EegPredClock.GetTimestamp());
            if (!socket.Client.Poll(0, SelectMode.SelectRead)) return false;
            IPEndPoint sender = null;
            byte[] data = socket.Receive(ref sender);
            long ticks = EegPredClock.GetTimestamp();
            if (!peer.Equals(sender.Address)) return false;
            // The strict tokenizer rejects all non-ASCII characters including replacement bytes.
            var ack = Stream.Receive(data.Length <= 2048 ? Encoding.UTF8.GetString(data) : null, ticks);
            accepted = ack.accepted;
            json = JsonUtility.ToJson(ack);
            byte[] reply = Encoding.UTF8.GetBytes(json);
            socket.Send(reply, reply.Length, sender);
            return true;
        }

        public void Dispose()
        {
            Stream.Clear();
            socket.Dispose();
        }
    }
}
