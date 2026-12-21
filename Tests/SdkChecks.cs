using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Neuralife.Sdk;

// Same assertions run under .NET and the clean Unity host, without a test framework dependency.
public static class SdkChecks
{
    private static void Eq<T>(T expected, T actual)
    {
        if (!Equals(expected, actual)) throw new Exception("Expected " + expected + ", got " + actual);
    }

    public static string[] Run(string csv)
    {
        var results = new List<string>();
        double time = 0;
        LocalLab lab = null;
        List<Frame> events = null;
        void Check(string name, Action test)
        {
            try
            {
                time = 0;
                lab = new LocalLab(() => time);
                events = new List<Frame>();
                lab.Received += events.Add;
                Eq("", lab.Start("trial"));
                test();
                results.Add("PASS " + name);
            }
            catch (Exception e) { results.Add("FAIL " + name + " " + e.GetType().Name + " " + e.Message); }
        }

        Frame Header(int seq = 0, string hand = "right") =>
            Adapters.Original(lab.NewFrame(seq, hand), "history", "estimated", false, "adapter-1", "capture", 100+seq, "ms", seq);
        Frame Sim(long seq = 0, string cmd = "CLOSE") => lab.Simulation(seq,"right",cmd);
        double[] fingers = { 0, .1, .2, .3, 1 };
        double[] degrees = { 90,100,130,-5,90,10,110,111,112,113,100,140,180 };
        Check("capabilities_and_no_device", () => {
            Eq(5, lab.Capabilities().Length);
            Eq(false, lab.Capabilities().Any(c => c.hardwareWrite || c.observed));
            Eq("missing_device", lab.Read("glove","left",out var f));
            Eq(null,f);
            Eq(null,lab.ReadState().simulatedClosed);
        });
        Check("submit_read_event_and_unsubscribe", () => {
            var f=Sim();
            Eq("",lab.Submit(f));
            f.command="STOP";
            Eq(true,lab.ReadState().simulatedClosed);
            Eq("CLOSE",events.Single().command);
            lab.Received -= events.Add;
            Eq("",lab.Submit(Sim(1,"OPEN")));
            Eq(1,events.Count);
            Eq(false,lab.ReadState().simulatedClosed);
            Eq(0,lab.ReadState().observations.Length);
        });
        Check("invalid_hold_hand_and_units", () => {
            Eq("bad_command",lab.Submit(Sim(0,"HOLD")));
            Eq("bad_hand",lab.Submit(lab.Simulation(0,"both","OPEN")));
            var f=Sim(); f.units="deg";
            Eq("wrong_units",lab.Submit(f)); Eq(0,events.Count);
        });
        Check("duplicate_reverse_and_expired", () => {
            Eq("",lab.Submit(Sim(5)));
            Eq("bad_seq",lab.Submit(Sim(5)));
            Eq("bad_seq",lab.Submit(Sim(4)));
            var old=Sim(6);
            time=.251;
            Eq("expired",lab.Submit(old));
            Eq(1,events.Count);
        });
        Check("invalid_clock_and_decision", () => {
            var f=Sim(); f.clockId="foreign";
            Eq("wrong_clock",lab.Submit(f));
            f=Sim(); f.sampleTime=double.NaN;
            Eq("bad_time",lab.Submit(f));
            f=Sim(); f.decisionTime=double.PositiveInfinity;
            Eq("bad_decision",lab.Submit(f));
            f=Sim(); f.sampleTime=.01; Eq("bad_time",lab.Submit(f));
            Eq(0,events.Count);
            time=double.NaN; Eq("bad_clock",lab.Advance());
            Eq(false,lab.ReadState().running);
        });
        Check("clock_rewind_revokes", () => {
            time=.2; Eq("",lab.Submit(Sim())); time=.1; Eq("bad_clock",lab.Advance());
            Eq(null,lab.ReadState().intent);
        });
        Check("stop_twice_disconnect_reconnect", () => {
            var old=Sim(); Eq("",lab.Submit(old));
            lab.Disconnect(); Eq("disconnected",lab.ReadState().error);
            Eq("stopped",lab.Submit(old)); Eq("",lab.Start("trial"));
            Eq("old_session",lab.Submit(old)); Eq(null,lab.ReadState().intent);
            Eq("",lab.Submit(Sim(0,"OPEN")));
            lab.Stop();lab.Stop();
            Eq(false,lab.ReadState().running); Eq(null,lab.ReadState().simulatedClosed);
            Eq("",lab.Start("new")); Eq(2,events.Count);
        });
        Check("version_and_origin_boundary", () => {
            var f=Sim(); f.schemaVersion="neuralife/2";
            Eq("bad_version",lab.Submit(f));
            f=Sim(); f.source="history"; Eq("simulation_only",lab.Submit(f));
            f=Sim(); f.device="rh5"; Eq("simulation_only",lab.Submit(f));
            f=Sim(); f.layer="score"; Eq("simulation_only",lab.Submit(f)); Eq(0,events.Count);
        });
        Check("json_missing_is_not_zero", () => {
            var f=Sim();
            var json=Wire.Encode(f);
            Eq(false,json.Contains("decisionTime")); Eq(false,json.Contains("receivedTime"));
            Eq("",lab.Submit(Wire.Decode<Frame>(json)));
            Eq(true,events[0].receivedTime.HasValue);
            try { Wire.Decode<Frame>("{}"); throw new Exception("Missing fields accepted"); }
            catch (SerializationException) { }
        });
        Check("subscription_isolation", () => {
            lab.Received += f => { f.command="REJECT"; throw new Exception(); };
            string cmd=null, nested=null;
            lab.Received += f => {cmd=f.command; nested=lab.Submit(Sim(3));};
            Eq("",lab.Submit(Sim()));
            Eq("CLOSE",cmd); Eq("busy",nested); Eq(1,lab.SubscriberErrors);
            Eq("CLOSE",lab.ReadState().intent.command);
        });
        Check("glove_left_right_mask_and_clone", () => {
            var g=Adapters.Glove(Header(),fingers,"normalized",31,1,false,"");
            Eq("",lab.Observe(g));
            Eq("",lab.Observe(Adapters.Glove(Header(0,"left"),fingers,"normalized",31,1,false,"")));
            g.values[0]=1; events[0].values[0]=1;
            Eq("",lab.Read("glove","right",out var value));
            Eq(0d,value.values[0]);
            Eq("invalid_sample",lab.Observe(Adapters.Glove(Header(1),fingers,"normalized",15,1,false,"")));
            Eq("restart_required",lab.Observe(Adapters.Glove(Header(2),fingers,"normalized",31,2,false,"")));
            Eq("wrong_units",lab.Observe(Adapters.Glove(Header(3),fingers,"rad",31,1,false,"")));
            Eq(2,events.Count);
        });
        Check("rh5_readback_units_echo_and_ranges", () => {
            Frame Feedback(double[] v,string u="deg",bool rx=true,bool independent=true) =>
                Adapters.Feedback(Header(),"rh5",u,v,"CANDIDATE",rx,independent);
            Eq("wrong_units",lab.Observe(Feedback(degrees,"rad")));
            Eq("invalid_sample",lab.Observe(Feedback(degrees,"deg",false)));
            Eq("invalid_sample",lab.Observe(Feedback(degrees,"deg",true,false)));
            Eq("out_of_range",lab.Observe(Feedback(new double[13])));
            Eq("bad_vector",lab.Observe(Feedback(fingers)));
            var f=Feedback(degrees); f.values[3]=double.NaN; Eq("bad_vector",lab.Observe(f));
            Eq("",lab.Observe(Feedback(degrees)));
            Eq("execution",events.Single().layer); Eq(null,lab.ReadState().intent);
        });
        Check("glove_input_and_feedback_separate", () => {
            Eq("",lab.Observe(Adapters.Glove(Header(),fingers,"normalized",31,1,false,"")));
            Eq("",lab.Observe(Adapters.Feedback(Header(),"glove","bend01",fingers,"CANDIDATE",true,true)));
            Eq(2,lab.ReadState().observations.Length);
            lab.Stop();Eq(0,lab.ReadState().observations.Length);
        });
        Check("gaze_space_and_quality", () => {
            var ray = new double[]{1,2,3,0,0,1};
            Frame Gaze() => Adapters.Gaze(Header(0,"none"),"OpenXREye",ray,true,true);
            var f=Gaze();f.values[5]=0; Eq("bad_direction",lab.Observe(f));
            f=Gaze(); f.space="head"; Eq("bad_channels",lab.Observe(f));
            f=Gaze(); f.channels[0]="other"; Eq("bad_channels",lab.Observe(f));
            Eq("",lab.Observe(Gaze())); Eq("OpenXREye",events.Single().profile);
        });
        Check("eeg_is_only_observation", () => {
            Eq("out_of_range",lab.Observe(Adapters.Eeg(Header(),1,"MI",2,1.1,4)));
            Eq("invalid_sample",lab.Observe(Adapters.Eeg(Header(),2,"MI",2,.7,4)));
            Eq("",lab.Observe(Adapters.Eeg(Header(),1,"MI",2,.7,4)));
            Eq(null,lab.ReadState().intent); Eq("history",events.Single().source);
            Eq("simulation_only",lab.Submit(Adapters.Eeg(Header(),1,"MI",2,.7,4)));
        });
        Check("grasp_has_no_score_or_physical_output", () => {
            Eq("",lab.Observe(Adapters.Grasp(Header(), "GraspAcquired",601,true)));
            Eq("",lab.Observe(Adapters.Grasp(Header(1,"none"),"GraspReleased",601,false)));
            Eq("missing_device",lab.Read("virtualHand","right",out _));
            Eq(false,lab.ReadState().observations.Single().hasOwner);
            Eq(null,lab.ReadState().simulatedClosed);
        });
        Check("raw_clock_retention", () => {
            Eq(1.25,Adapters.ToSessionSeconds(1500,"ms",1250,1));
            var f=Adapters.Glove(Header(),fingers,"normalized",31,1,false,"");
            Eq("",lab.Observe(f));
            f.seq++; Eq("bad_origin_order",lab.Observe(f));
            f.rawClock="new"; Eq("restart_required",lab.Observe(f));
            Eq(100d,events[0].rawTime); Eq("ms",events[0].rawUnit);
        });
        Check("R2_normal_equivalence", () => {
            Eq("",lab.LoadReplay(csv,"right"));
            var states=new List<string>();
            foreach(double t in new double[]{0,.101,.201,.301,.401})
            {
                time=t; Eq("",lab.Advance());
                var f=events.Last();
                states.Add(f.profile+","+f.command+","+(lab.ReadState().simulatedClosed??false));
            }
            Eq("PRED,REST,False|PRED,CLOSE,True|PRED,HOLD,True|PRED,OPEN,False|PRED,STOP,False",string.Join("|",states));
            Eq(5,events.Count); Eq("stopped",lab.ReadState().phase);
            Eq(true,events.All(f=>f.source=="history" && f.nature=="estimated" && f.mode=="replay"));
            Eq(200d,events[2].rawTime);
        });
        Check("R2_atomic_rejection", () => {
            Eq("bad_seq",lab.LoadReplay(csv.Replace("2,200","1,200"),"right"));
            Eq("bad_time",lab.LoadReplay(csv.Replace("2,200","2,100"),"right"));
            Eq("bad_command",lab.LoadReplay(csv.Replace("CLOSE","OPEN"),"right"));
            Eq("bad_command",lab.LoadReplay(csv.Replace("STOP","OPEN"),"right"));
            Eq("bad_header",lab.LoadReplay(csv.Replace("PRED","LIVE"),"right"));
            Eq(0,events.Count); Eq("ready",lab.ReadState().phase);
        });
        Check("replay_dropout_reconnect", () => {
            Eq("",lab.LoadReplay(csv,"left"));
            Eq("",lab.Advance()); Eq("replay_active",lab.Submit(Sim()));
            time=.3; Eq("replay_gap",lab.Advance());
            Eq(null,lab.ReadState().intent); Eq("",lab.Start("trial"));
            time=.4; Eq("",lab.Advance()); Eq(1,events.Count);
        });
        Check("stop_in_callback_aborts_queue", () => {
            lab.Received += f => lab.Stop();
            Eq("",lab.LoadReplay(csv,"right")); time=.21; Eq("",lab.Advance());
            Eq(1,events.Count); Eq(false,lab.ReadState().running);
        });
        Check("file_bad_json_unknown_version_and_unused_ticket", () => {
            foreach (var reason in new[] {"bad_json","bad_version","wrong_ticket","bad_seq","bad_size"})
            {
                using (var inbox = new LocalExchange(Path.Combine(Path.GetTempPath(),"NeuralifeSdk04Tests")))
                {
                    string PathFor(string name) => Path.Combine(inbox.DirectoryPath, name + ".json");
                    var ticket = Wire.Decode<Ticket>(File.ReadAllText(PathFor("ready")));
                    var request = new ReplayRequest { header = ticket.header, csv = csv };
                    if (reason == "bad_version") request.header.schemaVersion = "neuralife/99";
                    if (reason == "wrong_ticket") request.header.sessionId = "retired";
                    if (reason == "bad_seq") request.csv = csv.Replace("2,200","1,200");
                    string json = reason == "bad_json" ? "{}" :
                        reason == "bad_size" ? new string('x', Wire.MaxBytes+1) : Wire.Encode(request);
                    File.WriteAllText(PathFor("request"), json);
                    Eq(true,inbox.Pump());
                    Eq(reason,inbox.Result.error);
                    Eq(false,inbox.Result.state.running);
                    Eq(0,inbox.Result.events.Length);
                    string response = File.ReadAllText(PathFor("response"));
                    Eq(true,inbox.Pump());
                    Eq(response,File.ReadAllText(PathFor("response")));
                }
            }
        });
        Check("observed_feedback_does_not_drive_intent", () => {
            var h=Header();
            h.source="live"; h.nature="measured";
            var sample=Adapters.Feedback(h,"rh5","deg",degrees,"MEASURED",true,true);
            Eq("",lab.Observe(sample)); Eq(null,lab.ReadState().simulatedClosed);
            Eq("simulation_only",lab.Submit(sample));
            Eq(false,lab.Capabilities().Any(d => d.hardwareWrite));
        });
        Check("session_restart_does_not_carry_action", () => {
            var old=Sim();
            Eq("",lab.Submit(old));
            lab.Stop();
            Eq("",lab.Start("trial"));
            Eq(null,lab.ReadState().intent);
            Eq("bad_command",lab.Submit(Sim(1,"HOLD")));
            Eq("old_session",lab.Submit(old));
            Eq(1,events.Count);
        });
        Check("history_and_preset_not_live_measurements", () => {
            var g=Adapters.Gaze(Header(0,"none"),"SimulatedMouse",new double[]{0,0,0,0,0,1},true,true);
            g.nature="measured"; Eq("bad_gaze",lab.Observe(g));
            var h=Header(); h.nature="measured"; h.source="simulated";
            Eq("bad_nature", lab.Observe(Adapters.Glove(h,fingers,"normalized",31,1,false,"")));
        });
        Check("trial_clock_roundtrip_and_raw_rejection", () => {
            var h = Header(); h.rawTime = double.NaN;
            Eq("bad_origin",lab.Observe(Adapters.Eeg(h,1,"MI",1,.6,2)));
            var f = Sim(); f.trialId = "retired";
            Eq("old_session",lab.Submit(f));
            f=Sim();f.decisionTime=0;Eq("",lab.Submit(f));
            var value=Wire.Decode<Frame>(Wire.Encode(events.Single()));
            Eq(0d,value.receivedTime);Eq(0d,value.decisionTime);
        });
        return results.ToArray();
    }
}
