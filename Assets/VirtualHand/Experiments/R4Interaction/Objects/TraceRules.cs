using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Neuralife.R4Interaction
{
    // All keys are constants. Serialize in the same culture on desktop and in batch tests.
    public sealed class Trace
    {
        readonly string id=Guid.NewGuid().ToString("N"), clock;
        readonly double dt;
        readonly List<string> events=new List<string>(), feedback=new List<string>();
        int last, serial;
        public string Id => id;
        public int Sequence => serial;
        public Trace(string build, int seed, string layout, string condition, double seconds, string timer="fixed")
        {
            if (!(seconds>0 && seconds<1)) throw new ArgumentOutOfRangeException(nameof(seconds));
            dt=seconds; clock=timer;
            Event(0,"O","reset",0,0,0,true,Fields("build",build,"seed",seed,"layout",layout,
                "condition",condition,"fixed_dt_s",dt,"input","simulated","reason","start","ownership_v",1));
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
                else if(value is bool b) text.Append(b?"true":"false");
                else text.Append(Convert.ToString(value,CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }
        public int Event(int step,string module,string kind,int side,int obj,int tool,bool valid,string extra="")
        {
            if(step<last) throw new ArgumentException("step went backwards");
            last=step;
            string row="{\"schema\":\"nl-lab/1\""+Fields("module",module,"trial_id",id,"seq",++serial,
                "step",step,"t_us",(long)Math.Round(step*dt*1000000),"clock",clock,"side",
                side==1?"left":side==2?"right":"none","event",kind,"object_id",obj,"tool_id",tool,
                "source","synthetic","valid",valid,"assisted",false)+extra+"}";
            if(module=="H") feedback.Add(row); else events.Add(row);
            return serial;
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

        public string Export(string root)
        {
            string path=Path.Combine(root,id);
            Directory.CreateDirectory(path);
            File.WriteAllLines(Path.Combine(path,"events.jsonl"),events);
            File.WriteAllLines(Path.Combine(path,"feedback.jsonl"),feedback);
            return path;
        }
    }
}
