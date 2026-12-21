using System;
using System.IO;
using System.Text;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Neuralife.Sdk
{
    public static class Wire
    {
        public const string Schema = "neuralife/1";
        public const string Version = "1.0.0";
        public const string Build = "sdk04-1.0.0";
        public const int MaxBytes = 262144;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static string Encode<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                return Utf8.GetString(stream.ToArray());
            }
        }

        public static T Decode<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json) || Utf8.GetByteCount(json) > MaxBytes)
                throw new SerializationException("invalid_size");
            using (var stream = new MemoryStream(Utf8.GetBytes(json)))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream)
                    ?? throw new SerializationException("null_packet");
        }

        internal static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        internal static bool Token(string s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 96 &&
            Array.TrueForAll(s.ToCharArray(), c => char.IsLetterOrDigit(c) || "._-:/+".IndexOf(c) >= 0);
    }

    [DataContract]
    public sealed class Frame
    {
        [DataMember(IsRequired=true)] public string schemaVersion;
        [DataMember(IsRequired=true)] public string sessionId;
        [DataMember(IsRequired=true)] public string trialId;
        [DataMember(IsRequired=true)] public long seq;
        [DataMember(IsRequired=true)] public string device;
        [DataMember(IsRequired=true)] public string deviceVersion;
        [DataMember(IsRequired=true)] public string buildVersion;
        [DataMember(IsRequired=true)] public string layer;
        [DataMember(IsRequired=true)] public string source;
        [DataMember(IsRequired=true)] public string mode;
        [DataMember(IsRequired=true)] public string hand;
        [DataMember(IsRequired=true)] public string clockId;
        [DataMember(IsRequired=true)] public double sampleTime;
        [DataMember(IsRequired=true)] public string validity;
        [DataMember(IsRequired=true)] public string units;
        [DataMember(IsRequired=true)] public string error;
        [DataMember(IsRequired=true)] public string nature;
        [DataMember(EmitDefaultValue=false)] public double? decisionTime;
        [DataMember(EmitDefaultValue=false)] public double? receivedTime;
        [DataMember(EmitDefaultValue=false)] public bool? assisted;
        [DataMember(EmitDefaultValue=false)] public string profile;
        [DataMember(EmitDefaultValue=false)] public string command;
        [DataMember(EmitDefaultValue=false)] public string space;
        [DataMember(EmitDefaultValue=false)] public string[] channels;
        [DataMember(EmitDefaultValue=false)] public double[] values;
        [DataMember(EmitDefaultValue=false)] public string rawClock;
        [DataMember(EmitDefaultValue=false)] public double? rawTime;
        [DataMember(EmitDefaultValue=false)] public string rawUnit;
        [DataMember(EmitDefaultValue=false)] public long? rawSeq;
        [DataMember(EmitDefaultValue=false)] public int? epoch;
        [DataMember(EmitDefaultValue=false)] public int? objectId;
        [DataMember(EmitDefaultValue=false)] public bool? hasOwner;
        [DataMember(EmitDefaultValue=false)] public int? classId;
        [DataMember(EmitDefaultValue=false)] public int? task;
        [DataMember(EmitDefaultValue=false)] public double? rawReceived;
        [DataMember(EmitDefaultValue=false)] public bool? mirrored;
        [DataMember(EmitDefaultValue=false)] public bool? headTracked;

        public Frame Copy()
        {
            var clone = (Frame)MemberwiseClone();
            clone.values = (double[])values?.Clone();
            clone.channels = (string[])channels?.Clone();
            return clone;
        }
    }

    [DataContract]
    public sealed class Capability
    {
        [DataMember(IsRequired=true)] public string device;
        [DataMember(IsRequired=true)] public string[] operations;
        [DataMember(IsRequired=true)] public bool hardwareWrite;
        [DataMember(IsRequired=true)] public bool observed;
    }

    [DataContract]
    public sealed class Snapshot
    {
        [DataMember] public string schemaVersion = Wire.Schema;
        [DataMember] public string buildVersion = Wire.Build;
        [DataMember(IsRequired=true)] public bool running;
        [DataMember(IsRequired=true)] public string phase;
        [DataMember(IsRequired=true)] public Frame[] observations;
        [DataMember(IsRequired=true)] public string error;
        [DataMember(EmitDefaultValue=false)] public string sessionId;
        [DataMember(EmitDefaultValue=false)] public string trialId;
        [DataMember(EmitDefaultValue=false)] public string clockId;
        [DataMember(EmitDefaultValue=false)] public Frame intent;
        [DataMember(EmitDefaultValue=false)] public bool? simulatedClosed;
    }

    public interface ILocalLab
    {
        Frame NewFrame(long seq, string hand);
        Frame Simulation(long seq, string hand, string command);
        Capability[] Capabilities();
        Snapshot ReadState();
        string Read(string device, string hand, out Frame latest);
        event Action<Frame> Received;
        string Start(string trialId);
        string Submit(Frame simulation);
        string Observe(Frame observation);
        string LoadReplay(string csv, string hand);
        string Advance();
        void Stop();
        void Disconnect();
    }
}
