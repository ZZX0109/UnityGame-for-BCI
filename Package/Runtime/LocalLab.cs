using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Neuralife.Sdk
{
    /// Single-threaded owner. Dispatch synchronously on the host's update thread.
    public sealed class LocalLab : ILocalLab
    {
        public const double MaxAgeSeconds = 0.25;
        private readonly Func<double> clock;
        private readonly Dictionary<string, Frame> observations = new Dictionary<string, Frame>();
        private string sessionId, trialId, clockId, lastError = "";
        private double started, lastTime;
        private bool dispatching, closed;
        private Frame intent;
        private R2Timeline replay;
        public event Action<Frame> Received;
        public int SubscriberErrors { get; private set; }

        public LocalLab(Func<double> seconds = null)
        {
            var timer = Stopwatch.StartNew();
            clock = seconds ?? (() => timer.Elapsed.TotalSeconds);
        }

        public string Start(string trial)
        {
            if (dispatching) return "busy";
            if (sessionId != null) return "already_started";
            if (!Wire.Token(trial)) return "bad_trial";
            double t = clock();
            if (!Wire.Finite(t) || t < 0) return "bad_clock";
            sessionId = Guid.NewGuid().ToString("N");
            clockId = "monotonic-" + sessionId;
            trialId = trial;
            started = lastTime = t;
            lastError = "";
            SubscriberErrors = 0;
            return "";
        }

        public void Stop() => Clear("");
        public void Disconnect() => Clear("disconnected");

        private string Clear(string reason)
        {
            intent = null;
            observations.Clear();
            closed = false;
            replay = null;
            trialId = sessionId = clockId = null;
            lastError = reason;
            return reason;
        }

        private string Now(out double now)
        {
            now = 0;
            if (sessionId == null) return "stopped";
            double t = clock();
            if (!Wire.Finite(t) || t < lastTime) return Clear("bad_clock");
            now = t - started;
            lastTime = t;
            return "";
        }

        public Frame NewFrame(long seq, string hand)
        {
            string problem = Now(out double now);
            if (problem != "") throw new InvalidOperationException(problem);
            return new Frame {
                schemaVersion = Wire.Schema, sessionId = sessionId, trialId = trialId, clockId = clockId,
                seq = seq, sampleTime = now, hand = hand, validity = "valid", error = "",
                deviceVersion = Wire.Version, buildVersion = Wire.Build,
                source = "simulated", nature = "preset", mode = "readOnly"
            };
        }

        public Frame Simulation(long seq, string hand, string command)
        {
            var f = NewFrame(seq, hand);
            f.layer = "intent";
            f.mode = "simulation";
            f.device = "virtualHand";
            f.units = "command";
            f.command = command;
            f.assisted = false;
            return f;
        }

        public Capability[] Capabilities()
        {
            return new[] { "virtualHand", "gaze", "eeg", "glove", "rh5" }.Select(d => new Capability {
                device = d, hardwareWrite = false,
                observed = observations.Values.Any(f => f.device == d),
                operations = d == "virtualHand" ? new[] { "read", "subscribe", "simulate", "replay" }
                                                : new[] { "read", "subscribe" }
            }).ToArray();
        }

        public Snapshot ReadState() => new Snapshot {
            running = sessionId != null, sessionId = sessionId, trialId = trialId, clockId = clockId,
            phase = sessionId == null ? "stopped" : replay != null ? "replay" : intent != null ? "simulation" : "ready",
            observations = observations.Values.Select(f => f.Copy()).ToArray(), error = lastError,
            intent = intent?.Copy(), simulatedClosed = intent == null ? (bool?)null : closed
        };

        public string Read(string device, string hand, out Frame latest)
        {
            latest = null;
            if (sessionId == null) return "stopped";
            var value = observations.Values.Where(f => f.device == device && f.hand == hand)
                .OrderByDescending(f => f.receivedTime).FirstOrDefault();
            if (value == null) return "missing_device";
            latest = value.Copy();
            return "";
        }

        private string Validate(Frame f, double now, Frame previous)
        {
            if (f == null) return "bad_packet";
            if (f.schemaVersion != Wire.Schema) return "bad_version";
            if (f.sessionId != sessionId || f.trialId != trialId) return "old_session";
            if (f.clockId != clockId) return "wrong_clock";
            if (!Wire.Token(f.deviceVersion) || !Wire.Token(f.buildVersion)) return "missing_version";
            if (f.seq < 0 || (previous != null && f.seq <= previous.seq)) return "bad_seq";
            if (!Wire.Finite(f.sampleTime) || f.sampleTime < 0 || f.sampleTime > now ||
                (previous != null && f.sampleTime < previous.sampleTime)) return "bad_time";
            if (now - f.sampleTime > MaxAgeSeconds) return "expired";
            if (f.decisionTime is double decision && (!Wire.Finite(decision) || decision < f.sampleTime || decision > now))
                return "bad_decision";
            if (f.receivedTime.HasValue) return "reserved_time";
            if (f.validity != "valid" || f.error != "") return "invalid_sample";
            return "";
        }

        public string Observe(Frame input)
        {
            if (dispatching) return "busy";
            var error = Now(out double now);
            if (error != "") return error;
            if (input == null) return "bad_packet";
            var f = input.Copy();
            // A grasp transition is a single global coordinator stream, including release without owner.
            var key = f.device == "virtualHand" ? f.device : f.device + "/" + f.hand + "/" + f.layer;
            observations.TryGetValue(key, out Frame prior);
            error = Validate(f, now, prior);
            if (error != "") return error;
            error = Adapters.Check(f, prior);
            if (error != "") return error;
            f.receivedTime = now;
            observations[key] = f;
            Notify(f);
            return "";
        }

        public string Submit(Frame input)
        {
            if (dispatching) return "busy";
            var error = Now(out double now);
            if (error != "") return error;
            if (replay != null) return "replay_active";
            var f = input?.Copy();
            error = Validate(f, now, intent);
            if (error != "") return error;
            if (f.layer != "intent" || f.device != "virtualHand" || f.mode != "simulation" ||
                f.source != "simulated" || f.nature != "preset" || f.assisted != false ||
                f.channels != null || f.values != null || f.rawClock != null || f.rawTime != null ||
                f.rawSeq != null || f.rawUnit != null || f.profile != null || f.task.HasValue ||
                f.classId.HasValue || f.objectId.HasValue || f.hasOwner.HasValue || f.epoch.HasValue ||
                f.rawReceived.HasValue || f.mirrored.HasValue || f.headTracked.HasValue || f.space != null)
                return "simulation_only";
            if (!Adapters.IsHand(f.hand) || (intent != null && f.hand != intent.hand)) return "bad_hand";
            if (f.units != "command") return "wrong_units";
            if (!R2Timeline.Allowed(f.command, closed)) return "bad_command";
            Apply(f, now);
            return "";
        }

        public string LoadReplay(string csv, string hand)
        {
            if (dispatching) return "busy";
            string problem = Now(out double now);
            if (problem != "") return problem;
            if (intent != null || replay != null) return "busy";
            problem = R2Timeline.Parse(csv, hand, out var data);
            if (problem != "") return problem;
            data.StartTime = data.LastPump = now;
            replay = data;
            return "";
        }

        public string Advance()
        {
            if (dispatching) return "busy";
            var problem = Now(out double now);
            if (problem != "") return problem;
            var data = replay;
            if (data == null) return "";
            if (now - data.LastPump > MaxAgeSeconds) return Clear("replay_gap");
            data.LastPump = now;
            while (replay == data && data.Cursor < data.Commands.Count)
            {
                int i = data.Cursor;
                int ms = data.Milliseconds[i];
                double sample = data.StartTime + ms / 1000.0;
                if (now < sample) break;
                data.Cursor++;
                var f = new Frame {
                    schemaVersion = Wire.Schema, buildVersion = Wire.Build, deviceVersion = "R2_INTENT",
                    sessionId = sessionId, trialId = trialId, clockId = clockId, seq = i,
                    device = "virtualHand", layer = "intent", mode = "replay", source = "history",
                    hand = data.Hand, profile = data.Source, task = data.Task,
                    nature = data.Source == "PRED" ? "estimated" : "preset",
                    sampleTime = sample, rawClock = "r2-offset", rawUnit = "ms", rawTime = ms, rawSeq = i,
                    validity = "valid", units = "command", command = data.Commands[i], error = ""
                };
                Apply(f, now);
            }
            return "";
        }

        private void Apply(Frame f, double now)
        {
            f.receivedTime = now;
            if (f.command == "STOP") Stop();
            else
            {
                intent = f;
                closed = f.command == "CLOSE" || f.command == "HOLD";
            }
            Notify(f);
        }

        private void Notify(Frame f)
        {
            var handlers = Received;
            if (handlers == null) return;
            dispatching = true;
            try
            {
                foreach (Action<Frame> subscriber in handlers.GetInvocationList())
                {
                    try { subscriber(f.Copy()); }
                    catch (Exception) { SubscriberErrors++; }
                    if (sessionId == null && f.command != "STOP") break;
                }
            }
            finally { dispatching = false; }
        }
    }
}
