using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Neuralife.R4Interaction
{
    public enum TrialStop
    {
        Manual, Restart, HostStop, Disabled, FocusLost, Paused, Timeout,
        ContactDisabled, TimestepChanged, TimeStopped, SetupFailed
    }

    // Append complete UTF-8 lines without retaining a managed string per event.
    // A snapshot writes the same chunks and a private footer, leaving this buffer intact.
    sealed class TraceBuffer
    {
        sealed class Chunk
        {
            public readonly byte[] Data;
            public int Used;
            public readonly Chunk Previous;
            public Chunk(int size,Chunk previous)
            {
                Data=new byte[size];
                Previous=previous;
            }
        }

        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly byte[] Newline=Utf8.GetBytes(Environment.NewLine);
        Chunk current;
        public int Count { get; private set; }

        public void Add(char[] row,int length)
        {
            int bytes=checked(Utf8.GetByteCount(row,0,length)+Newline.Length);
            if(current==null || current.Data.Length-current.Used<bytes)
            {
                current=new Chunk(Math.Max(current==null?2048:16384,bytes),current);
            }
            current.Used+=Utf8.GetBytes(row,0,length,current.Data,current.Used);
            Newline.CopyTo(current.Data,current.Used);
            current.Used+=Newline.Length;
            Count++;
        }

        // Older chunks are sealed. A live trial can only append to the tail or
        // allocate another chunk. A saved boundary never retains later chunks.
        public readonly struct Prefix
        {
            readonly Chunk tail;
            readonly int used;
            public Prefix(TraceBuffer source)
            {
                tail=source.current;
                used=tail?.Used??0;
            }

            public void Write(string path,string footer=null)
            {
                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    var order=new Stack<Chunk>();
                    for(var part=tail;part!=null;part=part.Previous) order.Push(part);
                    foreach(var chunk in order) file.Write(chunk.Data,0,chunk==tail?used:chunk.Used);
                    if(footer==null) return;
                    var bytes=Utf8.GetBytes(footer);
                    file.Write(bytes,0,bytes.Length);
                    file.Write(Newline,0,Newline.Length);
                }
            }
        }
    }

    // All keys are constants. Serialize in the same culture on desktop and in batch tests.
    public sealed class Trace
    {
        readonly string id=Guid.NewGuid().ToString("N"), clockField;
        readonly double dt;
        readonly TraceBuffer events=new TraceBuffer(), feedback=new TraceBuffer();
        StringBuilder rowBuilder=new StringBuilder(512);
        readonly char[] encodingBuffer=new char[1024];
        int last, serial;
        readonly bool managed, plate, recordRest, recordFeedbackStop, motion;
        readonly string feedbackCondition;
        bool feedbackAttached, feedbackClosed;
        readonly (int id,Transfer state)[] observed;
        public bool Finished { get; private set; }
        public string Id => id;
        public int Sequence => serial;
        public int LastStep => last;
        public Trace(string build, int seed, string layout, string condition, double seconds, string timer="fixed",int? objectCount=null,int jawTool=0,
            IReadOnlyList<Item> items=null,IReadOnlyList<Transfer> states=null,bool motion=false)
        {
            if (!(seconds>0 && seconds<1)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if(objectCount<1) throw new ArgumentOutOfRangeException(nameof(objectCount));
            dt=seconds; clockField=Fields("clock",timer);
            managed=objectCount.HasValue;
            if(motion && items==null) throw new ArgumentException("motion requires object roster");
            this.motion=motion;
            plate=jawTool>0;
            feedbackCondition=condition;
            recordFeedbackStop=states!=null && condition!=FeedbackMode.Off.ToString();
            recordRest=items!=null;
            if(recordRest && (!managed || items.Count!=objectCount)) throw new ArgumentException("roster count");
            if(states!=null)
            {
                if(!recordRest || states.Count!=items.Count) throw new ArgumentException("state roster count");
                observed=new (int id,Transfer state)[states.Count];
                for(int i=0;i<states.Count;i++)
                    observed[i]=(items[i].Id,states[i]??throw new ArgumentException("missing state"));
            }
            Event(0,"O","reset",0,0,0,true,Fields("build",build,"seed",seed,"layout",layout,
                "condition",condition,"fixed_dt_s",dt,"input","simulated","reason","start","ownership_v",1,"feedback_v",4)+
                (plate?Fields("jaw_v",1,"jaw_tool",jawTool,"plate_v",1,"jaw_contact_v",1,"jaw_detach_v",1,"jaw_claim_v",1,"jaw_slip_v",2):"")+
                (managed?Fields("archive_v",1,"object_count",objectCount,"departure_v",1,"opening_v",1):"")+
                (motion || observed!=null?Fields("wait_v",1,"hold_gap_v",1,"departure_gap_v",1):"")+
                (motion?Fields("motion_v",1):"")+(recordRest?RestRules(items):"")+(observed!=null?Fields("frame_v",1):"")+
                (recordFeedbackStop?Fields("feedback_stop_v",1):""));
        }
        static string RestRules(IReadOnlyList<Item> items)
        {
            var data=new StringBuilder(Fields("settle_v",1)).Append(",\"settle_rules\":[");
            for(int i=0;i<items.Count;i++)
            {
                if(i!=0) data.Append(',');
                var item=items[i];
                data.Append("{\"id\":").Append(item.Id)
                    .Append(Fields("form",item.Shape.ToString(),"steps",item.SettleSteps)).Append('}');
            }
            return data.Append(']').ToString();
        }

        static void Quote(StringBuilder text,string s)
        {
            if(s==null) { text.Append("null"); return; }
            text.Append('"');
            foreach(char c in s)
                if(c=='"' || c=='\\') text.Append('\\').Append(c);
                else if(c<' ') text.Append("\\u").Append(((int)c).ToString("x4"));
                else text.Append(c);
            text.Append('"');
        }
        public static string Fields(params object[] args)
        {
            var text=new StringBuilder();
            for(int i=0;i<args.Length;i+=2)
            {
                text.Append(",\"").Append(args[i]).Append("\":");
                object value=args[i+1];
                if(value==null || value is float f && (float.IsInfinity(f)||float.IsNaN(f)) ||
                   value is double x && (double.IsInfinity(x)||double.IsNaN(x))) text.Append("null");
                else if(value is string s) Quote(text,s);
                else if(value is double d) text.Append(d.ToString("R",CultureInfo.InvariantCulture));
                else if(value is bool b) text.Append(b?"true":"false");
                else text.Append(Convert.ToString(value,CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }
        // A trial owns exactly one observer. Rebinding cannot reset its cooldown
        // or resume output after a stop. Other modules may continue recording.
        internal bool AttachFeedback(FeedbackMode mode)
        {
            if(Finished || feedbackClosed || feedbackAttached || mode.ToString()!=feedbackCondition) return false;
            feedbackAttached=true;
            return true;
        }

        internal void CloseFeedback(int step,FeedbackStop reason)
        {
            if(Finished || feedbackClosed) return;
            if(recordFeedbackStop)
                Event(Math.Max(last,step),"H","stop",0,0,0,true,Fields("reason",reason.ToString(),
                    "measurement",null,"latency_us",null));
            feedbackClosed=true;
        }

        public int Event(int step,string module,string kind,int side,int obj,int tool,bool valid,string extra="")
        {
            if(Finished) throw new InvalidOperationException("trial already ended");
            if(module=="H" && feedbackClosed) throw new InvalidOperationException("feedback already stopped");
            // Encode directly from reusable storage. Rare oversized metadata
            // rows use their own array without expanding the live trial's cache.
            var row=Row(step,module,kind,side,obj,tool,valid,extra);
            var buffer=row.Length<=encodingBuffer.Length?encodingBuffer:new char[row.Length];
            row.CopyTo(0,buffer,0,row.Length);
            (module=="H"?feedback:events).Add(buffer,row.Length);
            last=step;
            return ++serial;
        }

        StringBuilder Row(int step,string module,string kind,int side,int obj,int tool,bool valid,string extra)
        {
            if(step<last) throw new ArgumentException("step went backwards");
            // The fixed envelope is reused on the main thread. Keep the event order
            // and escaping identical to Fields, including externally supplied metadata.
            var text=rowBuilder.Clear();
            text.Append("{\"schema\":\"nl-lab/1\",\"module\":");
            Quote(text,module);
            text.Append(",\"trial_id\":\"").Append(id).Append("\",\"seq\":").Append(serial+1)
                .Append(",\"step\":").Append(step).Append(",\"t_us\":").Append((long)Math.Round(step*dt*1000000))
                .Append(clockField).Append(",\"side\":\"").Append(side==1?"left":side==2?"right":"none")
                .Append("\",\"event\":");
            Quote(text,kind);
            text.Append(",\"object_id\":").Append(obj.ToString(CultureInfo.InvariantCulture))
                .Append(",\"tool_id\":").Append(tool.ToString(CultureInfo.InvariantCulture))
                .Append(",\"source\":\"synthetic\",\"valid\":").Append(valid?"true":"false")
                .Append(",\"assisted\":false").Append(extra).Append('}');
            if(text.Capacity>8192) rowBuilder=new StringBuilder(512);
            return text;
        }
        // Called after Transfer.Step, in the order its transitions were emitted.
        public void ObjectEvent(int step,string kind,Transfer state,int contactSide,int obj,int tool,
            int errors,int extra,int switches,PlateRoute route=null,int? reference=null)
        {
            bool leaving=kind=="release" || kind=="lost" || kind=="slip";
            int side=leaving ? state.PreviousSide :
                kind=="placed" || kind=="grab" || kind=="lift" ? state.LastSide : contactSide;
            int destination=kind=="release" && state.Owner!=0 ? state.LastSide : 0;
            string detail=Fields("owner",leaving?0:state.Owner,"handoff_to",destination,
                "peak_m",state.Peak,"penetration_steps",state.MeasuredPenetrationSteps,"wrong",errors,
                "extra",extra,"switches",switches,"drops",state.Drops,"transported",state.Carried);
            if(kind=="grab" && reference.HasValue) detail+=Fields("reference_id",reference);
            if(kind=="lost" || kind=="slip") detail+=Fields("reason",state.LossReason);
            if(managed && leaving && state.Departure is Observation d)
                detail+=Fields("open_request_step",state.DepartureRequest,"release_signal",d.IntendedRelease,"bound_after",d.Bound,
                    "source_fresh",d.Fresh,"prior_invalid",d.PriorLost,"step_gap",state.DepartureGap,
                    "next_owner",state.Owner,"physical_drop",d.PhysicalDrop==HandDrop.None?null:d.PhysicalDrop.ToString());
            // The new hand can take the object on the very same step.
            // Preserve the outgoing owner's observation independently of motion.
            if(leaving && (motion || observed!=null))
                detail+=Fields("last_hold_step",state.LastHoldStep);
            if(plate && kind=="release" && route!=null)
                detail+=Fields("outside_step",route.CanSettle?route.OutsideStep:null,
                    "inside_step",route.CanSettle?route.InsideStep:null);
            if(kind=="placed")
            {
                if(recordRest || plate) detail+=Fields("stable_steps",state.Stable);
                if(recordRest) detail+=Fields("release_step",state.ReleaseStep,"stable_from_step",state.StableFrom);
            }
            Event(step,"O",kind,side,obj,tool,kind!="lost",detail);
        }

        // A wait is evidence of a retained constraint, not a position sample.
        // Record each observed wait step so gaps are not filled by inference.
        public void Motion(int step,Transfer state,int id,int tool,float x,float y,float z)
        {
            if(state.Owner==0 || !motion && observed==null) return;
            // End any pre-gap wait before recording a new request, even
            // when motion is disabled or the resumed position is unavailable.
            if(state.HoldGapAfter.HasValue)
                Event(step,"O","hold_gap",state.LastSide,id,tool,true,
                    Fields("owner",state.Owner,"previous_step",state.HoldGapAfter,"wait_since",state.InterruptedOpening));
            if(state.OpeningSince.HasValue || state.CancelledOpening.HasValue)
            {
                bool waiting=state.OpeningSince.HasValue;
                Event(step,"O",waiting?"opening_wait":"opening_cancelled",state.LastSide,id,tool,true,
                    Fields("owner",state.Owner,"wait_since",state.OpeningSince??state.CancelledOpening));
                if(waiting) return;
            }
            if(!motion ||
                !(Math.Abs(x)<float.PositiveInfinity && Math.Abs(y)<float.PositiveInfinity &&
                  Math.Abs(z)<float.PositiveInfinity)) return;
            Event(step,"O","motion",state.LastSide,id,tool,true,
                Fields("owner",state.Owner,"x_m",x,"y_m",y,"z_m",z));
        }

        public void ToolEvent(int step,string kind,int side,int obj,int tool,bool valid,Pair pair,int clamped,string reason)
        {
            float? slip=reason=="grip_changed" || side!=pair.Grip.Side ? null : pair.SlipFor(obj);
            string detail=Fields("tip_batch",pair.HasTipBatch,"left_tip",pair.Left,"right_tip",pair.Right,
                "gap_mm",pair.Gap*1000,"handle_owner",pair.Grip.Side,"handle_opening",pair.HandleOpening,"clamp_owner",clamped,"reason",reason,
                "slip_m",slip);
            bool departing=kind=="unclamp" || kind=="lost";
            if(plate && departing)
                detail+=Fields("slip_target",slip.HasValue?(int?)obj:null,"pinching",pair.Pinching,"joint_broken",pair.Broken,"reserved",pair.Reserved,
                    "left_reserved",pair.LeftReserved,"right_reserved",pair.RightReserved,"tether_reserved",pair.TetherReserved);
            if(plate && (kind=="clamp" || kind=="tool_lift" || kind=="slip_warning" || departing))
            {
                bool left=pair.HasTipBatch && pair.Left>0, right=pair.HasTipBatch && pair.Right>0;
                bool same=left && right && pair.Left==pair.Right;
                detail+=Fields("grip_fresh",pair.Fresh,
                    "left_dot",left?(float?)pair.LeftDot:null,"right_dot",right?(float?)pair.RightDot:null,
                    "contact_span_m",same?(float?)pair.Distance:null,"max_tip_depth_m",same?(float?)pair.Penetration:null);
            }
            Event(step,"T",kind,side,obj,tool,valid,detail);
        }

        public void ObjectSummary(int step,int obj,int tool,Transfer state)
        {
            Event(step,"O","reset",0,obj,tool,true,Fields("peak_m",state.Peak,
                "penetration_steps",state.MeasuredPenetrationSteps,"drops",state.Drops,"placed",state.Scored)+
                (recordRest?Fields("placement_current",state.Settled):""));
        }

        // Serialize only when exporting. The last solver observations survive
        // driver teardown and are independent of the forced T.reset event.
        string Frame(int step)
        {
            if(observed==null) return "";
            if(step==0) return Fields("last_frame",null);
            var data=new StringBuilder(",\"last_frame\":[");
            for(int i=0;i<observed.Length;i++)
            {
                if(i!=0) data.Append(',');
                var entry=observed[i];
                var state=entry.state;
                bool releasing=state.AwaitingRest || state.Settled;
                data.Append("{\"object_id\":").Append(entry.id)
                    .Append(Fields("step",state.LastObservedStep,"owner",state.Owner,"pending_open_step",state.OpeningSince,
                        "retained_missing_steps",state.RetainedMissingSteps,
                        "departure_missing_steps",state.DepartureMissingSteps,
                        "side",state.Owner==0?"none":state.LastSide==1?"left":state.LastSide==2?"right":"none",
                        "awaiting_rest",state.AwaitingRest,"stable_steps",state.Stable,
                        "release_step",releasing?state.ReleaseStep:null,"stable_from_step",state.StableFrom,
                        "placed",state.Scored,"placement_current",state.Settled,"drops",state.Drops,
                        "peak_m",state.Peak,"penetration_steps",state.MeasuredPenetrationSteps))
                    .Append('}');
            }
            return data.Append(']').ToString();
        }

        string Footer(int step,string status,string reason) => Fields("reason","archive","status",status,
            "stop_reason",reason,"event_count",events.Count+1,"feedback_count",feedback.Count)+Frame(step);

        public void Finish(int step,TrialStop reason)
        {
            if(!managed || Finished) throw new InvalidOperationException("inactive trial");
            bool interrupted=reason!=TrialStop.Manual && reason!=TrialStop.Restart;
            if(interrupted) Event(step,"O","lost",0,0,0,false,Fields("reason",reason.ToString()));
            Event(step,"O","reset",0,0,0,true,Footer(step,interrupted?"interrupted":"ended",reason.ToString()));
            Finished=true;
        }

        internal TraceExport CaptureSnapshot(int step)
        {
            if(!managed || Finished) throw new InvalidOperationException("inactive trial");
            // Freeze the last solver frame and both stream boundaries together.
            string footer=Row(step,"O","reset",0,0,0,true,Footer(step,"snapshot",null)).ToString();
            return new TraceExport(id+"-"+serial+"-"+Guid.NewGuid().ToString("N"),events,feedback,footer);
        }

        internal TraceExport CaptureFinal()
        {
            if(managed && !Finished) throw new InvalidOperationException("use Snapshot during a trial");
            return new TraceExport(id,events,feedback,null);
        }

        public string Snapshot(string root,int step) => CaptureSnapshot(step).Publish(root);
        public string Export(string root) => CaptureFinal().Publish(root);
    }

    // No references to the observer, live states, scene or trial. Retries use
    // the original name and bytes, even after the solver has started a new run.
    sealed class TraceExport
    {
        public readonly string Name;
        readonly TraceBuffer.Prefix events, feedback;
        readonly string footer;
        public bool IsSnapshot => footer!=null;

        public TraceExport(string name,TraceBuffer main,TraceBuffer hints,string end)
        {
            Name=name;
            events=new TraceBuffer.Prefix(main);
            feedback=new TraceBuffer.Prefix(hints);
            footer=end;
        }

        public string Publish(string root)
        {
            if(IsSnapshot) root=Path.Combine(root,"snapshots");
            string path=Path.Combine(root,Name);
            if(Directory.Exists(path) || File.Exists(path)) throw new IOException("Existing trial: "+path);
            string staging=Path.Combine(root,".partial-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                events.Write(Path.Combine(staging,"events.jsonl"),footer);
                feedback.Write(Path.Combine(staging,"feedback.jsonl"));
                Directory.Move(staging,path);
                return path;
            }
            catch
            {
                // Only remove the files owned by this attempt. Never touch the destination.
                try
                {
                    File.Delete(Path.Combine(staging,"events.jsonl"));
                    File.Delete(Path.Combine(staging,"feedback.jsonl"));
                    Directory.Delete(staging);
                }
                catch(IOException) { }
                catch(UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    // Main-thread only. A conflicting destination must not prevent later trials from saving.
    public sealed class ExportQueue
    {
        readonly List<TraceExport> pending=new List<TraceExport>();
        public int Count => pending.Count;
        public int SnapshotCount { get; private set; }
        public int TrialCount => Count-SnapshotCount;

        public void Add(Trace trial)
        {
            if(!trial.Finished || pending.Exists(item=>item.Name==trial.Id))
                throw new InvalidOperationException("not a new final trial");
            pending.Add(trial.CaptureFinal());
        }

        public string SaveSnapshot(Trace trial,int step,string root)
        {
            var copy=trial.CaptureSnapshot(step);
            try { return copy.Publish(root); }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
            {
                pending.Add(copy);
                SnapshotCount++;
                throw;
            }
        }

        public void Flush(string root,Action<string> onSaved)
        {
            Exception first=null;
            // A notification may request another flush. Finish updating the
            // queue before observers can retry or enqueue more captures.
            List<string> saved=null;
            for(int i=pending.Count-1;i>=0;i--)
            {
                string path;
                try { path=pending[i].Publish(root); }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
                {
                    if(first==null) first=ex;
                    continue;
                }
                if(pending[i].IsSnapshot) SnapshotCount--;
                pending.RemoveAt(i);
                if(onSaved!=null) (saved??=new List<string>()).Add(path);
            }
            if(saved!=null) foreach(string path in saved) onSaved(path);
            if(first!=null) throw first;
        }
    }
}
