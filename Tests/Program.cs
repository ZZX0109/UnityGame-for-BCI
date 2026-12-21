using System;
using System.IO;
using Neuralife.Sdk;
public static class Program
{
    public static int Main(string[] args)
    {
        var csv = File.ReadAllText("Examples/intent.csv");
        var log = SdkChecks.Run(csv);
        Directory.CreateDirectory("Evidence");
        File.WriteAllLines("Evidence/dotnet.txt", log);
        Console.WriteLine(string.Join("\n",log));
        var lab = new LocalLab(() => 0);
        if (lab.Start("trial-1") != "") throw new Exception("start");
        foreach (var name in new[] { "simulation", "glove" })
        {
            var frame = Wire.Decode<Frame>(File.ReadAllText("Examples/" + name + ".json"));
            string Apply() => name == "glove" ? lab.Observe(frame) : lab.Submit(frame);
            if (Apply() != "old_session") throw new Exception("Static example must not be accepted");
            // Synthetic fixtures only, with a deterministic zero clock.
            var state = lab.ReadState();
            frame.sessionId = state.sessionId;
            frame.clockId = state.clockId;
            var result = Apply();
            if (result != "" || Apply() != "bad_seq") throw new Exception(name + " " + result);
        }
        if (lab.ReadState().simulatedClosed != true || lab.Read("glove", "left", out _) != "")
            throw new Exception("examples did not populate both layers");
        lab.Stop();
        Console.WriteLine("PASS simulation_and_glove_json_examples");
        if (lab.Start("rh5-synthetic") != "") throw new Exception("start");
        var binding = new Neuralife.Integration.HostBindings(lab, "history", "bench", 10, 0);
        var angles = new double[] {90,100,130,-5,90,10,110,111,112,113,100,140,180};
        string Feed(string clock, bool rx) => binding.Feedback("rh5", "right", "fixture-1",
            "FIXTURE", "deg", clock, 10, 5, angles, rx, true);
        if (Feed("foreign", true) != "wrong_clock" || Feed("bench", false) != "invalid_sample"
            || Feed("bench", true) != "" || Feed("bench", true) != "bad_origin_order"
            || lab.Read("rh5","right", out var feedback) != "" || feedback.rawTime != 10
            || feedback.sampleTime != 0 || feedback.values.Length != 13
            || feedback.nature != "preset" || lab.ReadState().intent != null)
            throw new Exception("feedback fixture");
        lab.Disconnect();
        if (lab.Start("reconnect") != "" || Feed("bench", true) != "old_session"
            || lab.ReadState().observations.Length != 0) throw new Exception("expired host");
        lab.Stop();
        Console.WriteLine("PASS decoded_feedback_binding_and_reconnect");
        return Array.Exists(log, s => s.StartsWith("FAIL")) ? 1 : 0;
    }
}
