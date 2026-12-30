using System;
using System.Linq;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    // A decision after the source gate, never an EEG decoder or a raw packet receiver.
    public readonly struct Intent
    {
        public readonly string Session, Command, Prediction;
        public readonly int Seq, Ms;
        public readonly bool Decision;
        public Intent(string session,int seq,int ms,string command,bool decision=true,string prediction=null)
        {Session=session; Seq=seq; Ms=ms; Command=command; Decision=decision; Prediction=prediction??command;}
        public bool Accepted => Decision && (Command=="CLOSE" || Command=="OPEN");
    }

    public sealed class Imagery : Lab
    {
        public override string Id=>"M12";
        public override string Title=>"观察与运动想象";
        public override string Controls=>"observe=观察|imagine=想象|feedback=反馈|assist=辅助|rest=静息|close=闭合|open=张开|reject=拒判|beat=心跳|cancel=取消";
        public override string Demo=>"feedback assist rest rest rest close beat open rest rest rest rest rest";
        public override string Fault=>"feedback rest rest rest conflict";
        // Versioned logical schedule, independent of the rendering frame rate.
        public const int Version=1, Sample=100;
        public static readonly int[] Boundaries={100,300,500,800,1000};
        public static string[] Order(int seed)
        {
            var rnd=new Random(seed);
            return new[]{"observe","imagine","feedback"}.OrderBy(x=>rnd.Next()).ToArray();
        }
        public string Cue="CLOSE"; // evaluation only
        public readonly string Session;
        readonly int warmup;
        public int Actions, Rejects, Decisions, Last=-1, Sequence, RestMs, FalseStarts;
        public bool Holding, Placed;
        public double Offset=.014, Aperture=.095;
        public Imagery(string session="fixture",string source="synthetic")
        {
            Session=session; Source=source; warmup=source=="recorded"?2000:source=="synthetic.motor"?1000:0; Condition="feedback"; Assist=0;
            Target="cylinder"; Metrics["scheduleVersion"]=Version;
        }
        public override void Halt(string why) { Holding=false; base.Halt(why); }
        public void Tick(int appliedMs,params Intent[] packets)
        {
            if(Locked || Done) return;
            if(packets.Any(p=>p.Command=="STOP")) { Halt("STOP"); return; }
            if(packets.Length!=1) { Halt("ambiguous_tick");return; }
            var p=packets[0];
            if(p.Command is not ("REST" or "OPEN" or "CLOSE" or "REJECT" or "HOLD")) {Halt("unknown_command");return;}
            if(p.Session!=Session || p.Seq!=Sequence || (Last<0 && (p.Ms!=0 || p.Command!="REST"))
                || p.Ms<=Last || (Last>=0 && p.Ms-Last>250) || appliedMs<p.Ms || appliedMs-p.Ms>250)
            { Halt("identity_or_clock");return; }
            int previous=Last, actionsBefore=Actions;
            Last=p.Ms; Sequence++;
            var phase=p.Ms-warmup;
            State=phase<Boundaries[0]?"prepare":phase<Boundaries[1]?"cue":phase<Boundaries[2]?"imagery":
                phase<Boundaries[3]?"feedback":"rest";
            if(State=="cue" && !Metrics.ContainsKey("cueShownFrame")) Metrics["cueShownFrame"]=Frame;
            Metrics["decisionMs"]=p.Decision?p.Ms:(double?)null;
            Metrics["appliedMs"]=appliedMs;
            Prediction=p.Decision?p.Prediction:null;
            if(p.Decision) Decisions++;
            Metrics["adopted"]=0;
            Event="no_action";
            if(Condition=="observe")
            {
                Aperture=p.Ms>=300 && p.Ms<600?.04:.095;
                Event="observation";
            }
            else if(p.Command=="REJECT" && p.Decision) { Rejects++;if(Holding) {Halt("rejected_during_grip");return;}Reject("decoder"); }
            else if(Condition=="feedback" && (State=="imagery" || State=="feedback") && p.Accepted)
            {
                bool closing=p.Command=="CLOSE";
                if(closing!=(Aperture<.08))
                {
                    Metrics["adopted"]=1;Actions++; Event=closing?"close":"open";
                    Metrics["actionFrame"]=Frame; Metrics["logicalDelayMs"]=appliedMs-p.Ms;
                    Aperture=closing?.06:.095;
                    if(closing)
                    {
                        Placed=false; Holding=Math.Abs(Offset)*(1-Assist.Value)<=.01;
                        if(Holding) Event="cylinder_contact";else Reason="miss";
                    }
                    else if(Holding) { Holding=false; Placed=true; Event="placed"; }
                }
            }
            if(State=="rest")
            {
                RestMs+=Math.Max(0,p.Ms-Math.Max(previous,warmup+Boundaries[3]));
                if(Actions>actionsBefore && p.Command=="CLOSE") FalseStarts++;
            }
            Metrics["acceptedActions"]=Actions; Metrics["rejectRate"]=Ratio(Rejects,Decisions);
            Metrics["restStartsPerMin"]=Ratio(60000.0*FalseStarts,RestMs);
            Metrics["placed"]=Placed?1:0;
            if(phase>=Boundaries[4])
            {
                if(Condition!="feedback") Finish("condition_ended");
                else if(Placed && !Holding && Aperture>.08) Finish("placed");
                else Halt("no_placement");
            }
        }
        protected override bool InternalKey(string key)=>key=="conflict";
        protected override void Act(string key)
        {
            if(key=="cancel") { Halt("cancel");return; }
            if(key=="observe" || key=="imagine" || key=="feedback" || key=="assist")
            {
                if(Last>=0) {Reject("trial_started");return;}
                if(key=="assist") Assist=Assist==0?.5:0;else Condition=key;
                Event="configured";return;
            }
            int ms=Sequence*Sample;
            var p=new Intent(Session,Sequence,ms,key=="beat"?"HOLD":key=="conflict"?"CLOSE":key.ToUpperInvariant(),key!="beat");
            if(key=="conflict") Tick(ms,p,new Intent(Session,Sequence+1,ms,"STOP"));else Tick(ms,p);
        }
        public override void Draw(Canvas c)
        {
            c.Label(32,24,State+"    "+Last+" ms    "+Condition+"    "+(Assist>0?"辅助开":"辅助关"));
            double cx=400+Offset*1200*(1-Assist.Value);
            c.Box(360,175,80,100,Gold);
            if(c.HandModels && Condition!="imagine")
            {
                // Only the aperture already applied by Tick is displayed.
                // Do not synthesize finger motion from prompts or predictions.
                c.Hand(644,209,195,1,System.Numerics.Quaternion.Identity,1-Aperture/.095,White);
                c.Label(531,339,"右手示意 · 开度 "+Num(1000*Aperture)+" mm",Blue,16);
            }
            for(int i=-1;i<=1;i+=2)
            {
                double x=cx+i*Aperture*670;
                c.Line(x,160,x,295,Mint,18);
                if(!c.HandModels || Condition=="imagine") c.Line(x,295,cx,340,Mint,18);
            }
            c.Label(42,100,State=="cue"?"提示  "+Cue:"输入  "+(Prediction??"—"),Blue,24);
            c.Box(40,390,720,8);c.Box(40,390,720*Clamp(Last/1000.0),8,Mint);
        }
    }
}
