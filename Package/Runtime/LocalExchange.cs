using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Neuralife.Sdk
{
    [DataContract]
    public sealed class Ticket
    {
        [DataMember] public Frame header;
        [DataMember] public Capability[] capabilities;
        [DataMember] public int timeoutSeconds;
    }

    [DataContract]
    public sealed class ReplayRequest
    {
        [DataMember(IsRequired=true)] public Frame header;
        [DataMember(IsRequired=true)] public string csv;
    }

    [DataContract]
    public sealed class ReplayResult
    {
        [DataMember] public string schemaVersion = Wire.Schema;
        [DataMember] public string error;
        [DataMember] public Frame[] events;
        [DataMember] public bool?[] simulatedClosed;
        [DataMember] public Snapshot state;
    }

    /// One fresh host-issued ticket and at most one replay per local directory.
    /// Poll on the session thread. Input contains text, never a path to another file.
    public sealed class LocalExchange : IDisposable
    {
        public const int TimeoutSeconds = 30;
        private readonly LocalLab lab = new LocalLab();
        private readonly List<Frame> events = new List<Frame>();
        private readonly List<bool?> states = new List<bool?>();
        private readonly Frame challenge;
        private readonly string request;
        public string DirectoryPath { get; }
        public ReplayResult Result { get; private set; }
        public Snapshot State => lab.ReadState();
        private bool loaded;

        public LocalExchange(string parent, string hand = "right")
        {
            if (!Adapters.IsHand(hand)) throw new ArgumentException("bad_hand");
            if (string.IsNullOrWhiteSpace(parent) || new Uri(Path.GetFullPath(parent)).IsUnc)
                throw new ArgumentException("local_directory_required");
            lab.Start("python-demo");
            challenge = lab.NewFrame(0, hand);
            challenge.layer = "intent";
            challenge.device = "virtualHand";
            challenge.units = "command";
            challenge.mode = "replay";
            challenge.source = "history";
            DirectoryPath = Path.Combine(Path.GetFullPath(parent), challenge.sessionId);
            Directory.CreateDirectory(DirectoryPath);
            request = Path.Combine(DirectoryPath, "request.json");
            lab.Received += OnEvent;
            Publish("ready", Wire.Encode(new Ticket { header = challenge, capabilities = lab.Capabilities(),
                timeoutSeconds = TimeoutSeconds }));
        }

        private void Publish(string name, string json)
        {
            var path = Path.Combine(DirectoryPath, name);
            File.WriteAllText(path + ".tmp", json, new UTF8Encoding(false));
            File.Move(path + ".tmp", path + ".json");
        }

        private void OnEvent(Frame f)
        {
            events.Add(f);
            states.Add(lab.ReadState().simulatedClosed);
        }

        private string Accept()
        {
            try
            {
                byte[] buffer;
                using (var stream = File.OpenRead(request))
                {
                    if (stream.Length > Wire.MaxBytes || stream.Length == 0) return "bad_size";
                    int size = (int)stream.Length;
                    using (var reader = new BinaryReader(stream))
                        buffer = reader.ReadBytes(size);
                    if (buffer.Length != size) return "bad_size";
                }
                var data = Wire.Decode<ReplayRequest>(new UTF8Encoding(false, true).GetString(buffer));
                if (data.header == null || data.header.schemaVersion != Wire.Schema) return "bad_version";
                if (Wire.Encode(data.header) != Wire.Encode(challenge)) return "wrong_ticket";
                return lab.LoadReplay(data.csv, challenge.hand);
            }
            catch (IOException) { return "file_unavailable"; }
            catch (UnauthorizedAccessException) { return "file_unavailable"; }
            catch (Exception e) when (e is SerializationException || e is ArgumentException ||
                e is FormatException || e is System.Xml.XmlException || e is OverflowException)
            { return "bad_json"; }
        }

        public bool Pump()
        {
            if (Result != null) return true;
            if (!loaded)
            {
                if (lab.NewFrame(0, challenge.hand).sampleTime - challenge.sampleTime > TimeoutSeconds)
                    return Finish("expired");
                if (!File.Exists(request)) return false;
                string error = Accept();
                if (error != "") return Finish(error);
                loaded = true;
            }
            string reason = lab.Advance();
            return !lab.ReadState().running && Finish(reason);
        }

        private bool Finish(string error)
        {
            lab.Received -= OnEvent;
            if (lab.ReadState().running) lab.Stop();
            Result = new ReplayResult { error = error, state = lab.ReadState(),
                events = events.ToArray(), simulatedClosed = states.ToArray() };
            Publish("response", Wire.Encode(Result));
            return true;
        }

        public void Dispose()
        {
            if (Result == null) Finish("cancelled");
        }
    }
}
