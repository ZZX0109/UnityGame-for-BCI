using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Feedback;

namespace Neuralife.R4Interaction
{
    public enum FeedbackMode { Off, Visual, Fake, Unsupported, Controller }
    public enum FeedbackStop { TrialEnd, TrackingLeft, TrackingRight, TrackingBoth, StaleFrame, User, Disconnected }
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
        // The ownership edge is newer than the departing patch's load sample.
        // Contact distance can still be valid as the old hand moves away.
        internal void ResolveDrop()
        {
            if(!Dropped) return;
            Held=false;
            Slip=null;
        }
        public bool Valid => Gap.HasValue && !float.IsNaN(Gap.Value) && !float.IsInfinity(Gap.Value);
        public float? Proxy => !Valid || Gap<-.002f?null:(float?)Math.Max(0,Math.Min(1,
            (.002f-Gap.Value)/.004f+(Held && !Dropped ? .18f : 0)));
    }

    // Display priority only. The observer still evaluates every object independently.
    public enum PatchStatus
    {
        NoData, Separated, Pending, Touch, Released, Held, Stable, Sliding, Drop, Penetrating
    }

    public struct PatchDisplay
    {
        PatchSample best;
        public PatchStatus Status { get; private set; }
        public bool Multiple { get; private set; }
        public PatchSample Sample => Multiple?default:best;
        public void Include(PatchSample sample,PatchStatus status)
        {
            if(status==PatchStatus.NoData || status<Status) return;
            if(status==Status)
            {
                if(sample.Gap==best.Gap || !sample.Valid && !best.Valid)
                {
                    if(sample.Id!=best.Id) Multiple=true;
                    return;
                }
                if(!sample.Valid || best.Valid && sample.Gap>best.Gap) return;
            }
            sample.ResolveDrop();
            best=sample;
            Status=status;
            Multiple=false;
        }
    }

    // Collision samples describe the last completed batch. A different hand or
    // physical joint cannot claim those contacts, even on the same side.
    public struct JawFeedback
    {
        int lastStep, side;
        HandleGrip previous;

        public void Begin(int step,HandleGrip grip,bool fresh)
        {
            if(step<=lastStep) { side=0; previous=default; return; }
            side=fresh && grip.Valid && step==lastStep+1 && grip.Matches(previous) ? grip.Side : 0;
            previous=fresh?grip:default;
            lastStep=step;
        }

        public PatchSample Sample(int hand,int id,int tool,int zone,Transfer state,int tipId,float depth,float? slip)
        {
            var sample=new PatchSample{Side=hand,Id=id,Tool=tool,Zone=zone,Dropped=state.DroppedBy(hand,true)};
            if(side==hand && id==tipId && depth>=0 && depth<float.PositiveInfinity)
            {
                sample.Held=state.Owner==3 && state.LastSide==hand;
                sample.Gap=-depth;
                // Attachment freezes the reference position. Its incoming
                // displacement describes approach, not motion under load.
                sample.Slip=sample.Held && !state.ContinuedToolHold ? null : slip;
            }
            return sample;
        }
    }

    public sealed class HintObserver
    {
        [Flags]
        enum Activity { None=0, Touch=1, Stable=2, Slide=4, SlipMissing=8 }

        sealed class History
        {
            public bool Contact,Stable,Slip,SlipMissing,Penetrating,Held,Released;
            public int Count,StableCount,Last,Tool,PriorTool;
            public Activity Prior;
            public Activity Active => (Contact?Activity.Touch:0) |
                (Stable?Activity.Stable:0) | (Slip?Activity.Slide:0) |
                (SlipMissing?Activity.SlipMissing:0);
            public void ForgetContact()
            {
                Count=StableCount=0;
                Contact=Stable=Slip=SlipMissing=Held=Released=false;
            }
        }
        readonly Dictionary<(int,int,int),History> state=new Dictionary<(int,int,int),History>();
        readonly Dictionary<(int,int,string),int> recent=new Dictionary<(int,int,string),int>();
        readonly ManualHandClock clock=new ManualHandClock("fixed");
        // Full evidence lives in Trace. Keep just a recent diagnostic window here.
        public const int HistoryLimit=256;
        public int AcceptedCount { get; private set; }
        FeedbackDispatcher bus;
        int lastSource, batchSize, latestStep;
        readonly Trace trace;
        readonly IPulse pulse;
        readonly double dt;
        readonly FeedbackMode mode;
        public readonly RecordingFeedbackSink Recorder=new RecordingFeedbackSink();
        public readonly RecordingFeedbackSink Fake=new RecordingFeedbackSink(FeedbackModality.Haptic);
        bool stopped;
        readonly (int Step,int Id,int Rank)[] lastReceipt=new (int,int,int)[2];
        public readonly string[] LastHint={"—","—"};
        public readonly string[] Receipts={"silent","silent"};
        public HintObserver(Trace trace,FeedbackMode mode,double dt,IPulse pulse=null)
        {
            this.trace=trace; this.mode=mode; this.dt=dt; this.pulse=pulse;
            stopped=!trace.AttachFeedback(mode);
            if(!stopped) StartBatch();
        }
        void StartBatch()
        {
            batchSize=0;
            bus=new FeedbackDispatcher(clock);
            bus.RegisterSink(Recorder);
            if(mode==FeedbackMode.Fake) bus.RegisterSink(Fake);
            else bus.RegisterSink(new NullFeedbackSink());
        }
        bool Current(int step) => !trace.Finished && step>0 && step>=latestStep && step>=trace.LastStep;

        public bool BeginStep(int step,bool leftFresh,bool rightFresh)
        {
            if(stopped) return false;
            if(!Current(step)) { Stop(FeedbackStop.StaleFrame); return false; }
            latestStep=step;
            if(leftFresh && rightFresh) return true;
            // Check both streams before processing either hand. Never emit a
            // command in the last tick merely because its hand was read first.
            foreach(var entry in state)
            {
                var (side,id,zone)=entry.Key;
                if(!entry.Value.Contact || entry.Value.Released || (side==1?leftFresh:rightFresh)) continue;
                Emit(step,new PatchSample{Side=side,Id=id,Zone=zone,Tool=entry.Value.Tool},"invalid",false);
            }
            Stop(leftFresh?FeedbackStop.TrackingRight:rightFresh?FeedbackStop.TrackingLeft:FeedbackStop.TrackingBoth);
            return false;
        }

        public void Stop(FeedbackStop reason=FeedbackStop.TrialEnd)
        {
            if(stopped) return;
            stopped=true;
            state.Clear(); recent.Clear();
            bus=null;
            pulse?.Stop();
            trace.CloseFeedback(latestStep,reason);
        }

        public PatchStatus Observe(int step,PatchSample p)
        {
            if(stopped || mode==FeedbackMode.Off || p.Side<1 || p.Side>2 || p.Id<=0 || p.Zone<0 || p.Zone>7) return PatchStatus.NoData;
            if(!Current(step)) return PatchStatus.NoData;
            latestStep=step;
            var key=(p.Side,p.Id,p.Zone);
            if(!state.TryGetValue(key,out var h)) state[key]=h=new History();
            if(step<=h.Last) return PatchStatus.NoData;
            // A host-confirmed drop belongs to the previous holder. A gap
            // invalidates the contact, not that ownership transition.
            // Freeze the previous step before changing this region. Another
            // region of this object may be read before or after this one.
            // A rebind resets this region immediately, but another region
            // can still refer to its old tool and activity from step - 1.
            bool adjacent=step==h.Last+1;
            h.PriorTool=h.Tool;
            h.Prior=adjacent?h.Active:Activity.None;
            bool gap=!adjacent || h.Tool!=p.Tool;
            bool gapLoss=gap && h.Tool==p.Tool && h.Held && p.Dropped;
            if(gap) { h.ForgetContact(); h.Penetrating=false; }
            h.Last=step;
            h.Tool=p.Tool;
            if(gapLoss)
            {
                Emit(step,new PatchSample{Side=p.Side,Id=p.Id,Zone=p.Zone,Tool=p.Tool},"drop",false);
                return PatchStatus.Drop;
            }
            p.ResolveDrop();
            // Displacement is a magnitude. Invalid values are missing, never zero.
            if (!(p.Slip>=0 && p.Slip<float.PositiveInfinity)) p.Slip=null;
            bool dropped=p.Dropped && h.Held;
            if(!p.Valid || p.Gap<-.002f)
            {
                // A finite over-penetration is a new warning even after a missing sample.
                // Neither condition can supply a command intensity.
                bool deep=p.Valid;
                if(deep ? !h.Penetrating : h.Contact && !h.Released)
                    Emit(step,p,dropped?"drop":"invalid",false);
                h.Penetrating=deep;
                h.ForgetContact();
                return p.Valid?PatchStatus.Penetrating:dropped?PatchStatus.Drop:PatchStatus.NoData;
            }
            h.Penetrating=false;
            if(dropped) Emit(step,p,"drop",true);
            bool released=h.Held && !p.Held;
            bool near=p.Gap<=(h.Contact?.0025f:.001f);
            // A loss can occur after just one sample on the new hand. It
            // cannot complete or start the two-sample contact confirmation.
            // Keep established patches for their own drop and separation.
            h.Count=near && !p.Dropped ? h.Count+1 : 0;
            // Hand opening and later physical separation end the same episode.
            bool ended=!h.Released && (released || !near && h.Contact);
            if(ended)
            {
                if(!dropped) Emit(step,p,"release",true);
                h.Released=true;
            }
            if(!near) h.ForgetContact();
            if(!h.Contact && h.Count>=2) { h.Contact=true; Emit(step,p,"first",true); }
            h.Held=h.Contact && p.Held && !p.Dropped;
            if(h.Held) h.Released=false;
            h.StableCount=h.Held?h.StableCount+1:0;
            if(h.StableCount==0) h.Stable=false;
            if(h.StableCount>=3 && !h.Stable) { h.Stable=true; Emit(step,p,"stable",true); }
            // Keep hysteresis for one unknown displacement only while the
            // same contact stays held. Never display a slide from memory.
            bool sliding=h.Held && p.Slip>=(h.Slip?.0008f:.0018f);
            if(sliding && !h.Slip) Emit(step,p,"slip",true);
            h.SlipMissing=h.Held && h.Slip && !h.SlipMissing && !p.Slip.HasValue;
            h.Slip=sliding || h.SlipMissing;
            if(dropped) return PatchStatus.Drop;
            if(ended) return PatchStatus.Released;
            if(!near) return PatchStatus.Separated;
            if(sliding) return PatchStatus.Sliding;
            if(h.SlipMissing) return PatchStatus.Held;
            if(h.Stable) return PatchStatus.Stable;
            if(h.Held) return PatchStatus.Held;
            return h.Contact?PatchStatus.Touch:PatchStatus.Pending;
        }
        bool Submit(int source,FeedbackCommand command)
        {
            // This private dispatcher only receives commands built from this trial's
            // strictly increasing observation sequence. Keep the watermark across
            // batches so an old ID can never be admitted after rotation.
            if(source<=lastSource) return false;
            lastSource=source;
            if(batchSize==HistoryLimit) StartBatch();
            batchSize++;
            if(!bus.Submit(command).Accepted) return false;
            AcceptedCount++;
            if(Recorder.Received.Count>HistoryLimit) Recorder.Received.RemoveAt(0);
            if(Fake.Received.Count>HistoryLimit) Fake.Received.RemoveAt(0);
            return true;
        }

        void ShowReceipt(int step,PatchSample p,string reason,string receipt)
        {
            // One readout per hand. Keep the actual outcome ahead of a
            // suppressed observation from another finger, jaw or object.
            // Order ties by event and object ID, never by traversal order.
            int hand=p.Side-1;
            var prior=lastReceipt[hand];
            int outcome=receipt switch { "continuing"=>-1, "no_data"=>0, "silent"=>1, "cooldown"=>2, _=>3 };
            int cue=reason switch { "drop"=>5, "slip"=>4, "invalid"=>3, "stable"=>2, "first"=>1, _=>0 };
            int rank=outcome*6+cue;
            if(prior.Step==step && (prior.Rank>rank || prior.Rank==rank && prior.Id<=p.Id)) return;
            lastReceipt[hand]=(step,p.Id,rank);
            LastHint[hand]=reason+"  #"+p.Id;
            Receipts[hand]=receipt;
        }

        bool InCooldown(int elapsedSteps)
        {
            if(elapsedSteps<=0) return true;
            // The host supplies a float step. At 50 Hz, 9 * .02f is a
            // few ns short of 180 ms. Recognize only the exact float
            // representation of the boundary, without a general epsilon.
            double boundary=.18/elapsedSteps;
            return dt<boundary && dt!=(float)boundary;
        }

        // A new region can confirm the same ongoing object-level cue
        // after its cooldown expires. Keep the observation, not a new pulse.
        int? ContinuingZone(int step,PatchSample p,string reason,out int observedMask,out int memoryMask)
        {
            observedMask=memoryMask=0;
            Activity cue=reason switch { "first"=>Activity.Touch, "stable"=>Activity.Stable,
                                         "slip"=>Activity.Slide, _=>Activity.None };
            if(cue==Activity.None) return null;
            for(int zone=0;zone<8;zone++)
            {
                if(zone==p.Zone || !state.TryGetValue((p.Side,p.Id,zone),out var other)) continue;
                bool updated=other.Last==step;
                if((updated?other.PriorTool:other.Tool)!=p.Tool) continue;
                var prior=updated?other.Prior:other.Last==step-1?other.Active:Activity.None;
                if((prior & cue)==0) continue;
                if(cue!=Activity.Slide) return zone;
                if((prior & Activity.SlipMissing)!=0) memoryMask|=1<<zone;
                else observedMask|=1<<zone;
            }
            // A one-step hold bridges a missing displacement only when
            // no region has a reading. Break ties by the lowest zone ID.
            int candidates=observedMask!=0?observedMask:memoryMask;
            for(int zone=0;zone<8;zone++)
                if((candidates & (1<<zone))!=0) return zone;
            return null;
        }

        void Emit(int step,PatchSample p,string reason,bool valid)
        {
            var key=(p.Side,p.Id,reason);
            int? continuing=null;
            int observedMask=0,memoryMask=0;
            string output=!valid?"no_data":reason=="release"?"silent":
                mode==FeedbackMode.Visual?"visual":
                recent.TryGetValue(key,out int then) && InCooldown(step-then)?"cooldown":"request";
            if(output=="request")
            {
                continuing=ContinuingZone(step,p,reason,out observedMask,out memoryMask);
                if(continuing.HasValue) output="continuing";
            }
            int source=trace.Event(step,"H","observation",p.Side,p.Id,p.Tool,valid,
                Trace.Fields("zone",p.Zone,"reason",reason,"output",output,"held",p.Held,
                    "gap_m",p.Gap,"slip_m",p.Slip,"continued_from",continuing,
                    "proxy",valid?p.Proxy:null,"x",p.X,"y",p.Y,"z",p.Z,"measurement",null,
                    "algorithm","gap-v1","latency_us",null,"latency_basis","no_sensor_clock")+
                ((observedMask|memoryMask)!=0?Trace.Fields("slip_observed_mask",observedMask,"slip_memory_mask",memoryMask):"")+
                (observedMask==0 && memoryMask!=0?Trace.Fields("prior_slip_missing",true):""));
            if(output!="request") { ShowReceipt(step,p,reason,output); return; }
            recent[key]=step;
            float amplitude=Math.Min(.45f,.08f+.37f*p.Proxy.Value);
            clock.Advance(step*dt);
            var cmd=new FeedbackCommand(trace.Id+"-"+source,FeedbackModality.Haptic,
                p.Side==1?"left-hand":"right-hand",amplitude,true,"fixed",clock.Now,.05,"NL-OTH/synthetic",null);
            string detail=Trace.Fields("source_seq",source,"zone",p.Zone,"reason",reason,
                "amplitude",amplitude,"measurement",null,"latency_us",null,"latency_basis","no_sensor_clock");
            trace.Event(step,"H","request",p.Side,p.Id,p.Tool,true,detail);
            string receipt=!Submit(source,cmd)?"refused":mode==FeedbackMode.Fake?"simulated":
                mode==FeedbackMode.Controller && pulse!=null?pulse.Send(p.Side,amplitude):"unsupported";
            ShowReceipt(step,p,reason,receipt);
            trace.Event(step,"H",receipt,p.Side,p.Id,p.Tool,
                receipt=="simulated" || receipt=="driver_ack",detail);
        }
    }
}
