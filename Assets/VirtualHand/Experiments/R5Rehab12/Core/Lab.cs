using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Neuralife.Rehab
{
    // Logical time in ms. A new instance starts each trial, including after a loss.
    public abstract class Lab
    {
        public abstract string Id { get; }
        public abstract string Title { get; }
        public abstract string Controls { get; } // command=caption separated by |
        public abstract string Demo { get; }
        public virtual string Fault => Demo.Split(' ')[0] + " loss";
        public abstract void Draw(Canvas c);
        protected virtual bool InternalKey(string key) => false;
        protected abstract void Act(string key);
        public string State = "ready", Event = "ready", Reason, Target, Condition = "default";
        public string Source = "synthetic", Prediction;
        public double? Assist;
        public int Time, Frame;
        public int? ProcessMs;
        public bool Playback;
        public bool Locked, Done, Missing;
        public readonly Dictionary<string,double?> Metrics = new Dictionary<string,double?>();
        public void Step(string key, int ms)
        {
            if (Locked || Done) return;
            Event = "ignored"; Reason = null;
            if (key == "stop" || key == "loss" || key == "exit" || ms < Time)
            {
                Missing = key == "loss";
                Time = Math.Max(Time, ms);
                Halt(ms < Time ? "clock" : key);
                return;
            }
            Time = ms;
            if (string.IsNullOrEmpty(key) || !Controls.Split('|').Any(x=>x.StartsWith(key+"=",StringComparison.Ordinal))
                && !InternalKey(key)) { Reject("unknown_input"); return; }
            Act(key);
        }
        public virtual void Halt(string reason)
        {
            Locked = true; State = "stopped"; Event = "stop"; Reason = reason;
        }
        protected void Reject(string why) { Event = "rejected"; Reason = why; }
        protected void Finish(string what) { State = "complete"; Done = true; Event = what; }
        protected static double Clamp(double x, double a=0, double b=1) => Math.Max(a, Math.Min(x,b));
        protected static bool Finite(double x) => !double.IsInfinity(x) && !double.IsNaN(x);
        public static double? Ratio(double n,double d) => d > 0 ? n/d : (double?)null;
        public static string Num(double? v) => v.HasValue && Finite(v.Value)
            ? v.Value.ToString("0.######",CultureInfo.InvariantCulture) : "null";
        static string Q(string s) => s==null ? "null" : "\"" + s.Replace("\\","\\\\").Replace("\"","\\\"")
            .Replace("\n","\\n").Replace("\r","\\r").Replace("\t","\\t") + "\"";
        // Only controlled identifiers and numeric measurements enter the report.
        public string Json(string session, int trial)
        {
            var s = new StringBuilder("{\"schema\":\"rehab/1\"");
            void Field(string k,string v) => s.Append(',').Append(Q(k)).Append(':').Append(v);
            Field("session", Q(session)); Field("trial", Num(trial)); Field("module", Q(Id));
            Field("condition", Q(Condition)); Field("source", Q(Source)); Field("sampleMs", Num(Time));
            Field("frame", Num(Frame)); Field("processedMs",Num(ProcessMs)); Field("playback",Playback?"true":"false"); Field("valid", Missing ? "false":"true"); Field("target",Q(Target));
            Field("cue",Q(this is Imagery mi && mi.State=="cue"?mi.Cue:null)); Field("prediction",Q(Prediction)); Field("assist",Num(Assist)); Field("state",Q(State));
            Field("event",Q(Event)); Field("reason",Q(Reason)); Field("complete",Done?"true":"false");
            Field("outcome",Q(Missing?"missing":Locked?"stopped":Done?Playback?"demo_complete":"task_complete":null));
            Field("metrics", "{"+string.Join(",", Metrics.OrderBy(m=>m.Key,StringComparer.Ordinal)
                .Select(m=>Q(m.Key)+":"+Num(m.Value)))+"}");
            return s.Append('}').ToString();
        }
    }

    // A projection in an 800 x 440 logical viewport. The CLI and Unity draw the same geometry.
    public sealed class Canvas
    {
        public const string Mint="50E2BA", Gold="FFC272", Blue="82B9FF", Ink="182F42", White="F2F7FB", Red="FF8279";
        public struct Mark
        {
            public string Type, Tint, Text;
            public double X,Y,W,H,Size;
            internal System.Numerics.Quaternion Rotation;
            internal int Side;
        }
        // The headless renderer retains the existing geometric annotations.
        internal bool HandModels { get; set; }
        internal void Hand(double x,double y,double length,int side,System.Numerics.Quaternion rotation,double closure,string color)
            => Items.Add(new Mark { Type="hand",X=x,Y=y,W=length,H=closure,Side=side,Rotation=rotation,Tint=color });
        public readonly List<Mark> Items = new List<Mark>();
        public void Line(double x,double y,double x2,double y2,string color=Blue,double width=4)
            => Items.Add(new Mark{Type="line",X=x,Y=y,W=x2,H=y2,Tint=color,Size=width});
        public void Box(double x,double y,double w,double h,string color=Ink)
            => Items.Add(new Mark{Type="box",X=x,Y=y,W=w,H=h,Tint=color});
        public void Dot(double x,double y,double r,string color=Mint)
            => Items.Add(new Mark{Type="dot",X=x,Y=y,W=r,Tint=color});
        public void Label(double x,double y,string text,string color=White,double size=20)
            => Items.Add(new Mark{Type="text",X=x,Y=y,Text=text,Tint=color,Size=size});
    }
}
