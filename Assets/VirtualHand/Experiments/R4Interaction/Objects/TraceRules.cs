using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Neuralife.R4Interaction
{
    public enum TrialStop
    {
        Manual, Restart, HostStop, Disabled, FocusLost, Paused, Timeout,
        ContactDisabled, TimestepChanged, TimeStopped, SetupFailed
    }

    // All keys are constants. Serialize in the same culture on desktop and in batch tests.
    public sealed class Trace
    {
        readonly string id=Guid.NewGuid().ToString("N"), clock;
        readonly double dt;
        readonly List<string> events=new List<string>(), feedback=new List<string>();
        int last, serial;
        readonly bool managed;
        public bool Finished { get; private set; }
        public string Id => id;
        public int Sequence => serial;
        public Trace(string build, int seed, string layout, string condition, double seconds, string timer="fixed",int? objectCount=null,int jawTool=0)
        {
            if (!(seconds>0 && seconds<1)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if(objectCount<1) throw new ArgumentOutOfRangeException(nameof(objectCount));
            dt=seconds; clock=timer;
            managed=objectCount.HasValue;
            Event(0,"O","reset",0,0,0,true,Fields("build",build,"seed",seed,"layout",layout,
                "condition",condition,"fixed_dt_s",dt,"input","simulated","reason","start","ownership_v",1,"feedback_v",1)+
                (jawTool>0?Fields("jaw_v",1,"jaw_tool",jawTool):"")+
                (managed?Fields("archive_v",1,"object_count",objectCount):""));
        }
        public static string Fields(params object[] args)
        {
            var text=new StringBuilder();
            for(int i=0;i<args.Length;i+=2)
            {
                text.Append(",\"").Append(args[i]).Append("\":");
                object value=args[i+1];
                if(value==null || value is float f && (float.IsInfinity(f)||float.IsNaN(f))) text.Append("null");
                else if(value is string s)
                {
                    text.Append('"');
                    foreach(char c in s)
                        if(c=='"' || c=='\\') text.Append('\\').Append(c);
                        else if(c<' ') text.Append("\\u").Append(((int)c).ToString("x4"));
                        else text.Append(c);
                    text.Append('"');
                }
                else if(value is double d) text.Append(d.ToString("R",CultureInfo.InvariantCulture));
                else if(value is bool b) text.Append(b?"true":"false");
                else text.Append(Convert.ToString(value,CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }
        public int Event(int step,string module,string kind,int side,int obj,int tool,bool valid,string extra="")
        {
            if(Finished) throw new InvalidOperationException("trial already ended");
            string row=Row(step,module,kind,side,obj,tool,valid,extra);
            last=step;
            if(module=="H") feedback.Add(row); else events.Add(row);
            return ++serial;
        }

        string Row(int step,string module,string kind,int side,int obj,int tool,bool valid,string extra)
        {
            if(step<last) throw new ArgumentException("step went backwards");
            return "{\"schema\":\"nl-lab/1\""+Fields("module",module,"trial_id",id,"seq",serial+1,
                "step",step,"t_us",(long)Math.Round(step*dt*1000000),"clock",clock,"side",
                side==1?"left":side==2?"right":"none","event",kind,"object_id",obj,"tool_id",tool,
                "source","synthetic","valid",valid,"assisted",false)+extra+"}";
        }
        // Called after Transfer.Step, in the order its transitions were emitted.
        public void ObjectEvent(int step,string kind,Transfer state,int contactSide,int obj,int tool,
            int errors,int extra,int switches)
        {
            bool leaving=kind=="release" || kind=="lost" || kind=="slip";
            int side=leaving ? state.PreviousSide :
                kind=="placed" || kind=="grab" || kind=="lift" ? state.LastSide : contactSide;
            int destination=kind=="release" && state.Owner!=0 ? state.LastSide : 0;
            string detail=Fields("owner",leaving?0:state.Owner,"handoff_to",destination,
                "peak_m",state.Peak,"penetration_steps",state.LongestPenetration,"wrong",errors,
                "extra",extra,"switches",switches,"drops",state.Drops,"transported",state.Carried);
            Event(step,"O",kind,side,obj,tool,kind!="lost",detail);
        }

        public void ToolEvent(int step,string kind,int side,int obj,int tool,bool valid,Pair pair,int clamped,string reason)
        {
            Event(step,"T",kind,side,obj,tool,valid,Fields("left_tip",pair.Left,"right_tip",pair.Right,
                "gap_mm",pair.Gap*1000,"handle_owner",pair.Grip.Side,"clamp_owner",clamped,"reason",reason,
                "slip_m",pair.Left>0 && pair.Left==pair.Right?(float?)pair.Slip:null));
        }

        public void ObjectSummary(int step,int obj,int tool,Transfer state)
        {
            Event(step,"O","reset",0,obj,tool,true,Fields("peak_m",state.Peak,
                "penetration_steps",state.LongestPenetration,"drops",state.Drops,"placed",state.Scored));
        }

        string Footer(string status,string reason) => Fields("reason","archive","status",status,
            "stop_reason",reason,"event_count",events.Count+1,"feedback_count",feedback.Count);

        public void Finish(int step,TrialStop reason)
        {
            if(!managed || Finished) throw new InvalidOperationException("inactive trial");
            bool interrupted=reason!=TrialStop.Manual && reason!=TrialStop.Restart;
            if(interrupted) Event(step,"O","lost",0,0,0,false,Fields("reason",reason.ToString()));
            Event(step,"O","reset",0,0,0,true,Footer(interrupted?"interrupted":"ended",reason.ToString()));
            Finished=true;
        }

        public string Snapshot(string root,int step)
        {
            if(!managed || Finished) throw new InvalidOperationException("inactive trial");
            // The footer belongs only to this copy. It consumes no live sequence number.
            string footer=Row(step,"O","reset",0,0,0,true,Footer("snapshot",null));
            return Publish(Path.Combine(root,"snapshots"),id+"-"+serial+"-"+Guid.NewGuid().ToString("N"),
                events.Append(footer));
        }

        public string Export(string root)
        {
            if(managed && !Finished) throw new InvalidOperationException("use Snapshot during a trial");
            return Publish(root,id,events);
        }

        string Publish(string root,string name,IEnumerable<string> rows)
        {
            string path=Path.Combine(root,name);
            if(Directory.Exists(path) || File.Exists(path)) throw new IOException("Existing trial: "+path);
            string staging=Path.Combine(root,".partial-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                File.WriteAllLines(Path.Combine(staging,"events.jsonl"),rows);
                File.WriteAllLines(Path.Combine(staging,"feedback.jsonl"),feedback);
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
        readonly List<Trace> pending=new List<Trace>();
        public int Count => pending.Count;

        public void Add(Trace trial)
        {
            if(!trial.Finished || pending.Contains(trial)) throw new InvalidOperationException("not a new final trial");
            pending.Add(trial);
        }

        public void Flush(string root,Action<string> onSaved)
        {
            Exception first=null;
            for(int i=pending.Count-1;i>=0;i--)
            {
                string path;
                try { path=pending[i].Export(root); }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
                {
                    if(first==null) first=ex;
                    continue;
                }
                pending.RemoveAt(i);
                onSaved?.Invoke(path);
            }
            if(first!=null) throw first;
        }
    }
}
