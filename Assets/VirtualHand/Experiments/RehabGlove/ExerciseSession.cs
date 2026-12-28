using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum Exercise { Ball, Finger, Opposition, Cup, Both }
    public enum Phase { Open, Approach, Hold, Release, Confirm, Complete }
    public enum InputKind { Manual, Standard, Wave, Mirror, Sensor }

    [Serializable]
    public sealed class SessionInfo
    {
        public string id, source, calibration = "factory", assist = "unknown", unit = "normalized", version = "G1";
        public SeatedHandSide hand;
        public Exercise task;
        public InputKind kind;
        public float hold = 1, release = .35f, close = .60f, grace = .30f, maxAge = .3f, skew = .05f;
        public int goal = 3;
        public float smoothing, maxRate,mirrorGain=1;
        public FitProfile primaryFit, secondaryFit;
        public string wear = "default";
        public string subject="DEMO01",role="capture",policy="continuous-v2",mapping="Elena-2",clock="source-intersection-v2";
        public bool allowRecovery,contact;
        public string geometry="fixed-2";
        public const string GuardedSphere="vr-guard-2";
        public string Signature
        {
            get
            {
                var c=(SessionInfo)MemberwiseClone();c.id="";
                return SessionFiles.HashText(JsonUtility.ToJson(c));
            }
        }
        public string Match => wear + "_" + hand + "_" + task + "_" + kind + "_" + source + "_" + unit + "_" + calibration + "_" + assist;
    }

    public sealed class ExerciseSession
    {
        public readonly SessionInfo Info;
        public readonly TrialLedger Ledger=new();
        readonly BimanualClock pair=new();
        public string Feedback {get;private set;}="";
        public double LastOverlap {get;private set;}
        public void End(string reason)=>Ledger.End(reason);
        public readonly ContactSupport Support=new();
        public string ObjectId=>Info.task==Exercise.Opposition?"pinch32":"foam72";
        double evidenceTime=double.NaN;
        public void Sense(GloveFrame f,PadContact[] pads,float minimum)
        {
            evidenceTime=f.TimeS;
            if(minimum< -2 || pads==null||pads.Length<6)Support.Cancel("deep");
            else Support.Observe(f.TimeS,pads,ObjectId,pads[0].generation,Info.hand,Info.task==Exercise.Opposition);
        }
        public bool Legacy {get;}
        
        public int Done { get; private set; }
        public int Interruptions { get; private set; }
        public Phase Stage { get; private set; }
        public double Held { get; private set; }
        public bool HasPair => !double.IsNaN(other);
        public double Difference { get; private set; }
        public double Skew { get; private set; }
        public string Reason { get; private set; } = "";
        GloveFrame pendingPrimary, pendingOther;
        // Unpaired observations are still constraints on the next overlap. A brief
        // opening on the faster side must not disappear when its successor arrives.
        bool interruptedHold,interruptedOpen;
        void CheckIntermediate(GloveFrame f,GloveFrame peer)
        {
            if(f==null || Legacy)return;
            if(!f.Sane() || f.Mirror){interruptedHold=interruptedOpen=true;return;}
            float x=Mean(f.Bend);
            interruptedHold|=x<Info.close || (peer!=null && peer.Sane() && Math.Abs(x-Mean(peer.Bend))>.15f);
            interruptedOpen|=x>Info.release;
        }
        double previous = double.NaN, other = double.NaN, lapse;
        public ExerciseSession(SessionInfo info,bool legacy=false) { Info = info; Legacy=legacy; }
        public float Fraction => Mathf.Clamp01((float)Held / Info.hold);
        public void Break(string reason)
        {
            if (Stage == Phase.Complete) return;
            if (Reason.Length == 0 && reason != "pause") Interruptions++;
            Ledger.End(reason);pair.Reset();Support.Reset();evidenceTime=double.NaN;LastOverlap=0;
            pendingPrimary = pendingOther = null;
            interruptedHold=interruptedOpen=false;
            Reason = reason;
            previous = other = double.NaN;
            Held = lapse = 0; Stage = Phase.Open;
        }

        public static float Mean(float[] b) => (b[0] + b[1] + b[2] + b[3] + b[4]) * .2f;
        static bool Valid(GloveFrame f, SeatedHandSide side) => f != null && f.Hand == side &&
            f.Sane() && !f.Mirror && (f.Origin == GloveProvenance.Preset || f.Origin == GloveProvenance.Measured);

        // Pair independently arriving streams only once. Missing render ticks never earn time.
        public string Ingest(GloveFrame primary, GloveFrame secondary)
        {
            if (Stage == Phase.Complete) return "";
            if (Info.task != Exercise.Both)
            {
                if (primary == null) return "waiting";
                Accept(primary);
                return Reason;
            }
            if(primary!=null)CheckIntermediate(pendingPrimary,secondary??pendingOther);
            if(secondary!=null)CheckIntermediate(pendingOther,primary??pendingPrimary);
            if (primary != null) pendingPrimary = primary;
            if (secondary != null) pendingOther = secondary;
            if (pendingPrimary == null || pendingOther == null) return "waiting";
            var a = pendingPrimary;
            var b = pendingOther;
            pendingPrimary = pendingOther = null;
            Accept(a, b);
            return Reason;
        }

        public void Accept(GloveFrame a, GloveFrame b = null)
        {
            if (Stage == Phase.Complete) return;
            bool both = Info.task == Exercise.Both;
            if (!Valid(a, Info.hand) || both && (!Valid(b, GloveMirror.Other(Info.hand)) ||
                Info.kind == InputKind.Mirror || a.Origin != b.Origin))
            { Break("unobserved"); return; }
            if ((Info.kind == InputKind.Sensor) != (a.Origin == GloveProvenance.Measured))
            { Break("source"); return; }
            double dt = double.IsNaN(previous) ? 0 : a.TimeS - previous;
            if (!double.IsNaN(previous) && (dt <= 0 || dt > Info.maxAge)) { Break("gap"); return; }
            float mean = Mean(a.Bend);
            bool open = mean <= Info.release, good = mean >= Info.close;
            switch (Info.task)
            {
                case Exercise.Finger:
                    good = a.Bend[Done] >= .55f;
                    for (int f = 0; f < 5; f++) if (f != Done && a.Bend[f] > .2f) good = false;
                    open = Array.TrueForAll(a.Bend, v => v <= .25f);
                    break;
                case Exercise.Opposition:
                    good = a.Bend[0] >= .55f && a.Bend[1] >= .55f && Mathf.Max(a.Bend[2], Mathf.Max(a.Bend[3], a.Bend[4])) < .3f;
                    open = a.Bend[0] <= .25f && a.Bend[1] <= .25f;
                    break;
                case Exercise.Cup:
                    good = mean >= .45f && mean <= .85f;
                    break;
                case Exercise.Both:
                    Skew = Math.Abs(a.TimeS - b.TimeS);
                    if (Skew > Info.skew || !double.IsNaN(other) && (b.TimeS <= other || b.TimeS - other > Info.maxAge))
                    { Break("unpaired"); return; }
                    if (Legacy) { if(!double.IsNaN(other))dt=Math.Min(dt,b.TimeS-other); }
                    else dt=pair.Advance(a.TimeS,b.TimeS);
                    LastOverlap=dt; Ledger.Paired+=dt;
                    other = b.TimeS;
                    float opposite = Mean(b.Bend);
                    Difference = Math.Abs(mean - opposite);
                    good &= opposite >= Info.close && Difference <= .15 && !interruptedHold;
                    open &= opposite <= Info.release && !interruptedOpen;
                    interruptedHold=interruptedOpen=false;
                    break;
            }
            if(Info.contact)
            {
                // With a tracked wrist the user can overrun the physical surface. Drop all
                // credit immediately, but an already armed trial can adjust in place.
                // Only a real separation arms Open. A pause or lost input still disarms.
                if(Info.geometry==SessionInfo.GuardedSphere && a.TimeS==evidenceTime &&
                   Support.State==ContactSupport.Evidence.Cancelled && Support.Reason=="deep"){
                    Ledger.End("contact_depth");Held=lapse=0;previous=a.TimeS;
                    if(Stage!=Phase.Open)Stage=Phase.Approach;
                    Reason="contact_depth";Feedback="";return;
                }
                if(a.TimeS!=evidenceTime||Support.State==ContactSupport.Evidence.Cancelled)
                { Break("contact_lost");return; }
                open=Support.Clear; good=Support.Stable && (Info.task!=Exercise.Opposition || good);
            }
            previous = a.TimeS; Reason = "";
            Feedback=Info.task==Exercise.Cup?(mean>.85f?"握合过度":mean<.45f?"低于持杯范围":"保持区间"):
                Info.task==Exercise.Finger && !good && !open?"非目标指联动或弯曲不足":
                Info.task==Exercise.Opposition && !good && !open?"请只弯拇指和食指":"";
            Ledger.Observe(a,Stage,open,good,Info.task==Exercise.Finger?Done:-1,lapse==0?dt:0);
            var trial=Ledger.Current;
            switch (Stage)
            {
                case Phase.Open: if (open) Stage = Phase.Approach; break;
                case Phase.Approach:
                    if(good) {Stage=Phase.Hold;pair.Reset();if(both)pair.Advance(a.TimeS,b.TimeS);}
                    else if(open && trial!=null)Ledger.End("below_target");
                    break;
                case Phase.Hold:
                    if (!good)
                    {
                        Ledger.ResetSegment();lapse += dt;
                        if (Info.task != Exercise.Cup || lapse > Info.grace+1e-7)
                        { Held = lapse = 0; Stage = Phase.Approach;Ledger.End(Info.task==Exercise.Cup?"slip":"short_hold"); }
                    }
                    else
                    {
                        if(lapse>0 && lapse+dt>Info.grace+1e-7 && !Legacy)
                        {
                            Ledger.End("slip");Held=lapse=0;Stage=Phase.Approach;break;
                        }
                        if (lapse == 0) {Held += dt;if(both)Ledger.JointHold+=dt;}
                        lapse = 0;
                        if (Held + 1e-6 >= Info.hold) { Stage = Phase.Release; Held = 0; if(trial!=null)trial.qualified=a.TimeS; }
                    }
                    break;
                case Phase.Release:
                    if(both && good && trial!=null && trial.exit<0)Ledger.JointHold+=dt;
                    if(Info.contact && open)
                    {
                        if(trial!=null)trial.release=a.TimeS;
                        Ledger.End("complete");Held=0;Stage=++Done>=Info.goal?Phase.Complete:Phase.Approach;
                    }
                    else if(open){Stage=Phase.Confirm;if(trial!=null)trial.release=a.TimeS;pair.Reset();if(both)pair.Advance(a.TimeS,b.TimeS);}
                    break;
                case Phase.Confirm:
                    if (!open) { Held = 0; Stage = Phase.Release; }
                    else if ((Held += dt) + 1e-6 >= Info.hold)
                    { Ledger.End("complete"); Held = 0; Stage = ++Done >= Info.goal ? Phase.Complete : Phase.Approach; }
                    break;
            }
        }
    }

    public sealed class PracticeSource : IGloveDataSource
    {
        readonly SimulatedGloveSource wave = new SimulatedGloveSource();
        public readonly float[][] values = { new float[5], new float[5] };
        public SessionInfo info;
        public bool offline;
        public bool IntentMode => info!=null && info.kind==InputKind.Wave && wave.Replaying;
        public string Name => IntentMode ? "R2-"+wave.ReplaySource : "desktop";
        public string Command => wave.Command;
        public bool IsConnected => !offline;
        public GloveProvenance Provenance => GloveProvenance.Preset;
        public void Connect()
        {
            offline=false;
            if(info!=null && info.kind==InputKind.Wave) wave.Connect();
        }
        public void Disconnect() { offline=true; wave.CancelReplay(); }
        public bool TryReadFrame(SeatedHandSide side, double t, out GloveFrame frame)
        {
            frame = null;
            if (offline || info.kind == InputKind.Mirror && side != info.hand) return false;
            if (info.kind == InputKind.Wave)
            {
                if(!wave.TryReadFrame(side,t,out frame)) { offline=true; return false; }
                frame.SourceId=Name; frame.Role=info.kind.ToString();return true;
            }
            frame = GloveFrame.Neutral(side, t, Provenance, Name);
            frame.Sequence = (long)(t * 1000000) + 1;
            frame.Origin = Provenance;
            frame.ReceivedS = t;
            frame.Role = info.kind.ToString();
            var input = values[side == SeatedHandSide.Left ? 0 : 1];
            for (int i = 0; i < 5; i++)
            {
                bool selected = info.task != Exercise.Finger || i == (int)(t / 4) % 5;
                if (info.task == Exercise.Opposition) selected = i < 2;
                frame.Bend[i] = info.kind == InputKind.Standard ?
                    (selected ? SimulatedGloveSource.Standard(t) * (info.task == Exercise.Cup ? .66f : 1) : 0) : input[i];
            }
            return true;
        }
    }
}
