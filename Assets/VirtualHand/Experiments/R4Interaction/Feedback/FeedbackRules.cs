using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Feedback;

namespace Neuralife.R4Interaction
{
    public enum FeedbackMode { Off, Visual, Fake, Unsupported, Controller }
    public enum MeasureSource { Simulated, Instrument }
    public readonly struct Measurement
    {
        public readonly MeasureSource Source;
        public readonly string Sensor, Unit;
        public readonly bool Calibrated;
        public readonly double? Reading;
        public readonly long TimestampUs;
        public Measurement(MeasureSource source,string sensor,string unit,bool calibrated,double? value,long us)
        {
            Source=source; Sensor=sensor; Unit=unit; TimestampUs=us;
            Calibrated=source==MeasureSource.Instrument && calibrated;
            Reading=!value.HasValue || double.IsInfinity(value.Value) || double.IsNaN(value.Value) ? null:value;
        }
    }
    public interface IMeasurementReader { bool TryRead(out Measurement sample); }
    public interface IPulse
    {
        string Send(int side,float amplitude);
        void Stop();
    }

    public struct PatchSample
    {
        public int Side,Id,Zone,Tool;
        public float? Gap,Slip,X,Y,Z;
        public bool Held,Dropped;
        public bool Valid => Gap.HasValue && !float.IsNaN(Gap.Value) && !float.IsInfinity(Gap.Value);
        public float? Proxy => !Valid?null:(float?)Math.Max(0,Math.Min(1,
            (.002f-Gap.Value)/.004f+(Held?.18f:0)));
    }

    public sealed class HintObserver
    {
        sealed class History
        {
            public bool Contact,Stable,Slip,Missing,Drop;
            public int Count,StableCount,Last;
        }
        readonly Dictionary<(int,int,int),History> state=new Dictionary<(int,int,int),History>();
        readonly Dictionary<(int,int,string),int> recent=new Dictionary<(int,int,string),int>();
        readonly ManualHandClock clock=new ManualHandClock("fixed");
        readonly FeedbackDispatcher bus;
        readonly Trace trace;
        readonly IPulse pulse;
        readonly double dt;
        readonly FeedbackMode mode;
        public readonly RecordingFeedbackSink Recorder=new RecordingFeedbackSink();
        public readonly RecordingFeedbackSink Fake=new RecordingFeedbackSink(FeedbackModality.Haptic);
        bool stopped;
        public readonly string[] LastHint={"—","—"};
        public string Receipt { get; private set; }="silent";
        public HintObserver(Trace trace,FeedbackMode mode,double dt,IPulse pulse=null)
        {
            this.trace=trace; this.mode=mode; this.dt=dt; this.pulse=pulse;
            bus=new FeedbackDispatcher(clock);
            bus.RegisterSink(Recorder);
            if(mode==FeedbackMode.Fake) bus.RegisterSink(Fake);
            else bus.RegisterSink(new NullFeedbackSink());
        }
        public void Stop()
        {
            stopped=true;
            state.Clear(); recent.Clear();
            pulse?.Stop();
        }

        public void Observe(int step,PatchSample p)
        {
            if(stopped || mode==FeedbackMode.Off || p.Side<1 || p.Side>2 || p.Id<=0) return;
            var key=(p.Side,p.Id,p.Zone);
            if(!state.TryGetValue(key,out var h)) state[key]=h=new History();
            if(step<=h.Last) return;
            if(step!=h.Last+1) h.Count=h.StableCount=0;
            h.Last=step;
            if(!p.Valid || p.Gap<-.002f)
            {
                if(!h.Missing && (h.Contact || p.Gap<-.002f))
                    Emit(step,p,"invalid",false);
                h.Missing=true;
                h.Count=h.StableCount=0;
                h.Contact=h.Slip=h.Stable=false;
                return;
            }
            h.Missing=false;
            if(p.Dropped && !h.Drop) Emit(step,p,"drop",true);
            h.Drop=p.Dropped;
            bool near=p.Gap<=(h.Contact?.0025f:.001f);
            h.Count=near?h.Count+1:0;
            if(!near && h.Contact)
            {
                Emit(step,p,"release",true);
                h.Contact=h.Slip=h.Stable=false;
            }
            if(!h.Contact && h.Count>=2) { h.Contact=true; Emit(step,p,"first",true); }
            h.StableCount=h.Contact && p.Held?h.StableCount+1:0;
            if(h.StableCount==0) h.Stable=false;
            if(h.StableCount>=3 && !h.Stable) { h.Stable=true; Emit(step,p,"stable",true); }
            bool sliding=h.Contact && p.Held && p.Slip>=(h.Slip?.0008f:.0018f);
            if(sliding && !h.Slip) Emit(step,p,"slip",true);
            h.Slip=sliding;
        }
        void Emit(int step,PatchSample p,string reason,bool valid)
        {
            LastHint[p.Side-1]=reason+"  #"+p.Id;
            int source=trace.Event(step,"H","observation",p.Side,p.Id,p.Tool,valid,
                Trace.Fields("zone",p.Zone,"reason",reason,"gap_m",p.Gap,"slip_m",p.Slip,
                    "proxy",valid?p.Proxy:null,"x",p.X,"y",p.Y,"z",p.Z,"measurement",null,
                    "algorithm","gap-v1","latency_us",null,"latency_basis","no_sensor_clock"));
            if(!valid || reason=="release" || mode==FeedbackMode.Visual) return;
            var key=(p.Side,p.Id,reason);
            if(recent.TryGetValue(key,out int then) && (step-then)*dt<.18) return;
            recent[key]=step;
            float amplitude=Math.Min(.45f,.08f+.37f*p.Proxy.Value);
            clock.Advance(step*dt);
            var cmd=new FeedbackCommand(trace.Id+"-"+source,FeedbackModality.Haptic,
                p.Side==1?"left-hand":"right-hand",amplitude,true,"fixed",clock.Now,.05,"NL-OTH/synthetic",null);
            string detail=Trace.Fields("source_seq",source,"zone",p.Zone,"reason",reason,
                "amplitude",amplitude,"measurement",null,"latency_us",null,"latency_basis","no_sensor_clock");
            trace.Event(step,"H","request",p.Side,p.Id,p.Tool,true,detail);
            var result=bus.Submit(cmd);
            Receipt=!result.Accepted?"refused":mode==FeedbackMode.Fake?"simulated":
                mode==FeedbackMode.Controller && pulse!=null?pulse.Send(p.Side,amplitude):"unsupported";
            trace.Event(step,"H",Receipt,p.Side,p.Id,p.Tool,
                Receipt=="simulated" || Receipt=="driver_ack",detail);
        }
    }
}
