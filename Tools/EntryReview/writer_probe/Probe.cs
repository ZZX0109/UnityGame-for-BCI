// Storage-only stand-ins. There is no Unity scene or sensor here.
using System;
using System.IO;
using System.Text.Json;
using StreetCrossing.Save;
using UnityEngine;

namespace UnityEngine
{
    public static class Application { public static string persistentDataPath => Directory.GetCurrentDirectory(); }
    public static class Debug { public static void LogWarning(string message) => throw new IOException(message); }
    public struct Vector3 { public float x, y, z; }
    public static class JsonUtility
    {
        public static string ToJson(object row) =>
            JsonSerializer.Serialize(row, new JsonSerializerOptions { IncludeFields = true });
    }
}

public static class Probe
{
    public static void Main()
    {
        using var events = new StreetEventLog("fixture");
        using var signals = new StreetResearchLog("fixture");
        events.Write("AttemptStarted", "mission=example;seed=42;prewarm=1", 0, 1, "", default);
        events.Write("NearMiss", "", 1, 1, "", default);
        events.Write("CrossingEnd", "", 2, 1, "", default);
        signals.RecordCameraOrientation(0, 20, 15);
        signals.RecordEyeGazeAvailability(0);
        signals.MarkBciUnavailable(0, "fixture");
        if (signals.RecordEyeGaze(0.1f, 5, 5)) throw new Exception("Unregistered sample accepted");
        if (signals.RecordBci(0.1f) != 0) throw new Exception("Unexpected BCI sample");
        using var simulated = new StreetResearchLog("tracker-fixture");
        simulated.RegisterEyeGazeSource("simulated-tracker");
        simulated.RecordEyeGazeAvailability(0);
        if (!simulated.RecordEyeGaze(0.5f, 5, -5)) throw new Exception("Missing fixture sample");
        simulated.RegisterBciMetric("synthetic", () => double.NaN, "1");
        if (simulated.RecordBci(1) != 0) throw new Exception("Dead stream counted");
    }
}
