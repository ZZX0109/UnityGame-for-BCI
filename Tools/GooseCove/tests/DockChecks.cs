using System;
using GooseCove.Breakfast;

// Synthetic permit sequences only. No input from a vehicle or hand tracker.
public static class DockChecks
{
    static BreakfastDock Session(bool simulated = false)
        => new BreakfastDock("A-fixture-01", "sample-1", 1, simulated);

    // Match the C sample in A-events.jsonl, including the two different time units.
    static DockFrame Parked(long seq = 1, double at = .2) => new DockFrame {
        runId = "A-fixture-01", session = "sample-1", epoch = 1, seq = seq,
        sourceTime = at * 1000, sourceUnit = "ms", receivedTime = at, clock = "synthetic",
        source = "C", version = "1.0", kind = "dock", vehicleId = "E50", phase = "parked",
        docked = true, driveLocked = true, fresh = true
    };

    static bool Finish(BreakfastDock dock, double now, bool free = true, bool pending = false, bool abort = false)
        => dock.Finish(now, free, pending, "example", 1229, 1, 601, "hold-1",
            abort ? "dock_lost" : "placed", abort);

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("BreakfastDock: " + message);
    }

    public static void Run()
    {
        var dock = Session();
        Check(!dock.Simulate(true, .2) && !dock.Allowed(.2), "simulator may not grant external permission");
        Check(!Finish(dock, .2) && dock.Result == null, "no permit");
        var notParked = Parked();
        notParked.docked = false;
        Check(!dock.Receive(notParked, .2) && !dock.Allowed(.2), "not yet parked");
        Check(!dock.Receive(Parked(), .2) && !dock.Revoked, "same sequence cannot grant after refusal");
        Check(!dock.Receive(Parked(2), .21), "same source sample cannot grant after refusal");
        var valid = Parked(3, .22);
        valid.phase = "DOCKED";
        Check(dock.Receive(valid, .22) && dock.Allowed(.22), "permission after waiting");
        Check(!Finish(dock, .23, false) && !Finish(dock, .24, true, true) && dock.Result == null,
            "do not leave while holding or settling");
        Check(Finish(dock, .3) && !Finish(dock, .3) && !dock.Allowed(.3), "one normal exit");
        var r = dock.Result;
        Check(r.runId == valid.runId && r.session == valid.session && r.epoch == 1 && r.seq == 1 &&
            r.source == "D" && r.kind == "result" && r.version == "1.0" && r.sourceUnit == "s" &&
            r.sourceTime == .3 && r.receivedTime == .3 && r.clock == "monotonic" &&
            r.status == "ended" && r.reason == "placed" && r.handsFree && !r.pending &&
            !r.simulated && r.mode == "linked" && r.task == "cup" && r.layout == "example" &&
            r.objectId == 601 && r.seed == 1229 && r.attempt == 1 && r.holdId == "hold-1", "A result");

        foreach (var change in new Func<DockFrame, DockFrame>[] {
            f => { f.runId = "previous"; return f; }, f => { f.session = "previous"; return f; },
            f => { f.epoch = 0; return f; }, f => { f.kind = "grasp"; return f; },
            f => { f.source = "B"; return f; }, f => { f.seq = 0; return f; }
        })
        {
            dock = Session();
            Check(!dock.Receive(change(Parked()), .2) && !dock.Allowed(.2), "ignore unrelated permit");
            Check(dock.Receive(Parked(), .2), "current permit remains eligible");
        }

        foreach (var change in new Func<DockFrame, DockFrame>[] {
            f => { f.docked = false; return f; }, f => { f.driveLocked = false; return f; },
            f => { f.fresh = false; return f; }, f => { f.phase = "moving"; return f; },
            f => { f.vehicleId = "other"; return f; }, f => { f.version = "2.0"; return f; },
            f => { f.clock = "changed"; return f; }, f => { f.sourceTime = 200; return f; },
            f => { f.sourceUnit = "s"; return f; }, f => { f.receivedTime = .19; return f; },
            f => { f.receivedTime = .3; return f; }, f => { f.sourceTime = double.NaN; return f; },
            f => { f.epoch = 2; return f; },
            f => { f.receivedTime = double.PositiveInfinity; return f; }
        })
        {
            dock = Session();
            Check(dock.Receive(Parked(), .2), "initial permission");
            Check(!dock.Receive(change(Parked(2, .22)), .22) && dock.Revoked, "mid-order withdrawal");
            Check(!dock.Receive(Parked(3, .24), .24) && !Finish(dock, .24), "no automatic recovery");
            Check(Finish(dock, .24, false, true, true) && !Finish(dock, .25, abort: true),
                "single abort while holding");
            Check(dock.Result.status == "aborted" && !dock.Result.handsFree && dock.Result.pending,
                "report outstanding hand work accurately");
        }

        dock = Session();
        Check(dock.Receive(Parked(2), .2) && !dock.Receive(Parked(), .21), "late frame ignored");
        Check(!dock.Receive(Parked(2), .38) && dock.Allowed(.3999), "duplicate cannot renew");
        Check(!dock.Allowed(.4) && dock.Revoked, "exclusive 200 ms deadline");
        dock = Session();
        Check(!dock.Receive(Parked(), .4) && !dock.Allowed(.4), "already expired on arrival");
        dock = Session();
        Check(dock.Receive(Parked(), .2) && !dock.Receive(Parked(2, .41), .41) && dock.Revoked,
            "missing heartbeat followed by a new good sample");
        dock = Session();
        Check(dock.Receive(Parked(), .2) && dock.Receive(Parked(2, .36), .36) && dock.Allowed(.42),
            "continuous heartbeat");
        Check(!dock.Allowed(.41) && dock.Revoked, "non-monotonic receiver clock");
        dock = Session();
        Check(dock.Receive(Parked(), .2) && !dock.Receive(notParked, .2) && !Finish(dock, .2),
            "withdrawal beats positive sample in the same step");

        dock = Session(true);
        Check(!dock.Receive(Parked(), .2) && !dock.Simulate(false, .2) && !dock.Allowed(.2),
            "standalone requires explicit simulation");
        Check(dock.Simulate(true, .22) && !dock.Simulate(false, .23) && dock.Revoked &&
            !dock.Simulate(true, .24) && Finish(dock, .24, abort: true), "simulated permission lost");
        dock = Session(true);
        Check(dock.Simulate(true, .2) && Finish(dock, .22) && dock.Result.simulated &&
            dock.Result.mode == "standalone" && !dock.Simulate(true, .24), "simulated exit");
    }
}
