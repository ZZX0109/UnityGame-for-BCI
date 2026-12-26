using System;
using System.Linq;
using System.IO;
using Neuralife.G2;

// Only used for compilation of SdkHistory.Read; no Unity JSON parsing is claimed.
namespace UnityEngine
{
    static class JsonUtility
    {
        public static T FromJson<T>(string s) => throw new NotSupportedException();
    }
}

class LogicTests
{
    static int checks;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        checks++;
    }
    static MotorPacket P(int seq, string cmd = "REST") => new MotorPacket
    {
        seq=seq, tMs=100*seq, decision=true, command=cmd, model="fixture",
        session="new", origin="external"
    };
    static void Bad(string test, Action<MotorPacket> mutate)
    {
        var gate = new MotorGate("new","external");
        gate.Receive(P(0));
        gate.Receive(P(1,"CLOSE"));
        var p = P(2,"HOLD");
        mutate(p);
        Check(!gate.Receive(p) && gate.Stopped && !gate.Receive(P(2,"CLOSE")) &&
              gate.ClosingSince == -1, test);
    }
    public static void Main(string[] args)
    {
        Bad("loss", p=>p.seq=3);
        Bad("duplicate", p=>p.seq=1);
        Bad("reorder", p=>p.seq=0);
        Bad("clock reversal", p=>p.tMs=10);
        Bad("wrong side", p=>p.side="left");
        Bad("session replay", p=>p.session="old");
        Bad("disconnect", p=>p.quality="lost");
        Bad("bad score", p=>p.score=double.NaN);
        Bad("model changed", p=>p.model="other");
        Bad("unknown movement", p=>p.command="PINCH");
        Bad("simultaneous decision and STOP", p=>p.command="STOP");
        var g = new MotorGate("new","external");
        Check(g.Receive(P(0)) && !g.Receive(P(1,"HOLD")), "orphan HOLD");
        var h = new MotorGate("new","external");
        h.Receive(P(0));
        Check(h.CheckClock(250) && !h.CheckClock(251), "watchdog");
        var r = new MotorGate("new","recorded");
        var p = P(0);
        p.origin="recorded"; p.model="M1"; p.channels=32; p.hz=250; p.unit="uV";
        Check(!r.Receive(p) && r.Termination=="montage", "no channel padding");
        p.origin="live"; p.sentMs=1000; p.channels=61; p.hz=512; p.decision=false;
        Check(!new MotorGate("new","live").Receive(p,1251), "old live packet");
        var takeover = new MotorGate("new","external");
        takeover.Receive(P(0)); takeover.Stop("manual");
        Check(!takeover.Receive(P(1,"CLOSE")) && takeover.Command=="STOP", "manual takeover");
        var gaze = new GazePreview();
        for(int t=0;t<800;t+=25)gaze.Update(t,true,false,false);
        Check(gaze.Update(800,true,true,false) && !gaze.Update(825,true,true,true), "dwell and STOP precedence");
        var rows=MotorGate.Read(args[0],"synthetic");
        Check(rows.Any(x=>x.command=="CLOSE") && rows.Any(x=>x.command=="REJECT") &&
              rows.Any(x=>x.power?.Length==40), "Python to SDK Wire");
        string bad=args[0]+".truncated";
        File.WriteAllLines(bad,File.ReadLines(args[0]).Take(3));
        try{MotorGate.Read(bad,"synthetic"); throw new Exception("truncation");}
        catch(InvalidDataException){Check(true,"truncated file");}
        using var sim=new MotorSession(MotorTask.Sync,false,"synthetic",args[0]);
        for(int ms=0;ms<=sim.Duration+25;ms+=25)sim.Step(ms);
        Check(sim.Gate.Termination=="end", "full synthetic playback");
        using var fault=new MotorSession(MotorTask.Fault,false,"preset");
        fault.Step(0);
        for(int t=25;t<=500;t+=25)fault.Step(t);
        Check(fault.Target=="OPEN" && fault.Gate.Command=="CLOSE", "wrong prediction remains visible");
        for(int t=525;t<=3300;t+=25)fault.Step(t);
        Check(fault.Gate.Termination=="signal_timeout","fault injection");
        var sdk = new SdkHistory("R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,STOP\n","test",true);
        using var history = new MotorSession(MotorTask.Cylinder,true,"history",sdk:sdk);
        for(int t=0;t<=200;t+=25)history.Step(t);
        Check(history.Gate.Command=="HOLD" && history.Gate.ClosingSince==100, "SDK handoff");
        history.Step(300);
        Check(history.Gate.Stopped && history.Gate.ClosingSince<0, "SDK stop");
        Console.WriteLine(checks+" checks passed");
    }
}
