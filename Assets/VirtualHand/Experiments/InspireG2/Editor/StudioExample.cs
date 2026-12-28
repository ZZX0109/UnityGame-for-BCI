using System;
using System.IO;
using UnityEngine;
using Neuralife.G2;
using Process=System.Diagnostics.Process;

// No scene, GUI, replay predictions or device. Run on the Unity main thread.
public static class StudioExample
{
    public static void Run()
    {
        string folder=Environment.GetEnvironmentVariable("STUDIO_EXAMPLE");
        var info=EEGStudio.Decoder();
        using var signal=Process.Start(info);
        using var sim=new StudioMotion(1,0,1,null,"example",1);
        using var output=File.CreateText(Path.Combine(folder,"model.ndjson"));
        signal.StandardInput.WriteLine("{\"example\":true}");
        SignalRow last=null;bool moved=false;bool reversed=false;
        foreach(var raw in File.ReadLines(Path.Combine(folder,"raw.ndjson")))
        {
            signal.StandardInput.WriteLine(raw);signal.StandardInput.Flush();
            last=JsonUtility.FromJson<SignalRow>(signal.StandardOutput.ReadLine());
            float before=sim.q[0];
            var ack=sim.Accept(last,StudioMotion.Now);
            if(ack.result!="Received")throw new Exception(ack.result);
            for(int i=0;i<4;i++)sim.Tick(.025f);
            if(last.command=="CLOSE"&&sim.q[0]>before)moved=true;
            if(moved&&last.command=="OPEN"&&sim.q[0]<before)reversed=true;
            output.WriteLine(JsonUtility.ToJson(sim.Read()));
        }
        signal.StandardInput.Close();if(!signal.WaitForExit(3000)||signal.ExitCode!=0||!reversed)throw new Exception("waveform test");
        last.command="CLOSE";last.seq++;sim.Accept(last,StudioMotion.Now);sim.Tick(.02f);
        foreach(string mode in new[]{"reject","mute","late","epoch"}){
            last.seq++;if(mode=="epoch")last.epoch++;
            var before=sim.q[0];var response=sim.Accept(last,StudioMotion.Now-(mode=="late"?.4:0),mode=="reject",mode=="mute");
            sim.Tick(.025f);if(sim.q[0]!=before||response.result=="Received")throw new Exception(mode);
            Debug.Log("[Studio] "+mode+" "+response.result+" held");
        }
        Debug.Log("[Studio] raw blocks to RH5 and reverse OK");
    }
}
