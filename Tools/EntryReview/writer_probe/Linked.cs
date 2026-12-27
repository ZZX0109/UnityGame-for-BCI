// Compiled only against the optional patch in a disposable directory.
using System;
using StreetCrossing.Save;
using UnityEngine;

public static class Linked
{
    public static void Run()
    {
        string run = Guid.NewGuid().ToString("N");
        using var events = new StreetEventLog("linked", run);
        using var signals = new StreetResearchLog("linked", null, run);
        var p = new StreetStopProbe();
        float t = 0;
        p.Emit = (name, detail) => events.Write(name, detail, t, 2, "", default);
        events.Write("AttemptStarted", "seed=5", 0, 2, "", default);
        signals.SetAttempt(2);
        signals.RecordEyeGazeAvailability(0);
        signals.RecordCameraOrientation(.2f, 7, 3);
        var moved = new Vector3 { x = .01f };
        t = .1f; p.Observe(1, 1, default, moved);
        events.Write("NearMiss", "", .15f, 2, "", default);
        t = .3f; p.Observe(2, 0, default, moved);
        t = .4f; p.Observe(3, 0, moved, moved);
        t = .5f; p.Observe(4, 1, default, moved);
        t = .6f; p.Observe(5, 0, default, moved);
        t = .7f; p.Observe(7, 0, moved, moved); // gap cancels the pending stop
    }
}
