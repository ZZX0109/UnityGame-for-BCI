using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using Neuralife.Rehab;

static partial class Check
{
    static int assertions;
    static void Is(bool ok,string label)
    {
        if (!ok) throw new Exception(label);
        assertions++;
    }
    static bool Near(double a,double b,double tolerance=.0001) => Math.Abs(a-b)<tolerance;
    static T Run<T>(T lab,string steps,int dt=100) where T:Lab
    {
        foreach (var key in Catalog.Keys(steps)) lab.Step(key,lab.Time+dt);
        return lab;
    }
    static string Replay(Lab lab,string script)
    {
        lab.Playback=true;
        var rows=new List<string>();
        foreach (var key in Catalog.Keys(script))
        {
            lab.Frame++;
            lab.Step(key,lab.Time+100);
            var c=new Canvas(); lab.Draw(c);
            Is(c.Items.Count>0 && c.Items.All(m=>double.IsFinite(m.X+m.Y+m.W+m.H)),lab.Id+" projection");
            var json=lab.Json("fixture",1);
            using var check=JsonDocument.Parse(json);
            rows.Add(json);
        }
        return string.Join("\n",rows)+"\n";
    }
    static void Test(string id,string output)
    {
        var make=Catalog.All[id]; var lab=make(); var before=assertions;
        var demo=Replay(lab,lab.Demo);
        Is(lab.Done && !lab.Locked,id+" demo "+lab.Json("fixture",1));
        var failure=make(); var fault=Replay(failure,lab.Fault);
        Is(!failure.Done && (failure.Locked || failure.Reason!=null),id+" counterexample");
        for(int i=0;i<2;i++)
        {
            Is(demo==Replay(make(),lab.Demo),id+" repeat");
            Is(fault==Replay(make(),lab.Fault),id+" fault repeat");
        }
        foreach(var stop in new[]{"stop","loss","exit"})
        {
            var copy=make();
            Run(copy,lab.Demo.Split(' ')[0]+" "+stop);
            string frozen=copy.Json("t",1);
            Run(copy,lab.Demo);
            Is(copy.Locked && !copy.Done && copy.Json("t",1)==frozen,id+" latch "+stop);
        }
        typeof(Check).GetMethod(id).Invoke(null,null);
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,id+".jsonl"),demo+fault.Replace("\"trial\":1,","\"trial\":2,"));
        }
        Console.WriteLine($"{id} PASS {assertions-before} assertions | demo+fault x3 | {lab.Event} / {failure.Reason}");
    }
    static void Main(string[] args)
    {
        if(args.Length==2 && args[0]=="research") {Research(args[1]);return;}
        if(args.Length>0 && args[0]=="read") {Environment.ExitCode=Import(args);return;}
        if(args.Length>0 && args[0]=="profiles") {Profiles();return;}
        if(args.Length>0 && args[0]=="scenarios") {Scenarios();return;}
        if(args.Length>0 && args[0]=="paths")
        {
            Console.WriteLine("trial,phase,tMs,x,y,grip");
            foreach(string pathId in new[]{"A","B","cancel"})
            foreach(var p in ArmTrack.Generate(pathId))
                Console.WriteLine($"{pathId},{p.Phase},{p.Ms},{Lab.Num(p.Tool.X)},{Lab.Num(p.Tool.Y)},{(p.Grip?1:0)}");
            return;
        }
        if(args.Length>0 && args[0]=="pairs") {Pairs();return;}
        if(args.Length>0 && args[0]=="test")
        {
            foreach(var id in Catalog.All.Keys.Where(x=>args.Length<2 || args[1]=="all" || x==args[1])) Test(id,args.ElementAtOrDefault(2));
            Is(assertions>0,"unknown module");return;
        }
        if(args.Length==0) {Console.WriteLine("test [all|Mxx] [output]  or  Mxx [demo|fault|commands...]");return;}
        var start=Catalog.All[args[0]]; var lab=start();
        if(args.Length>1)
        {
            Console.Write(Replay(lab,args[1]=="demo"?lab.Demo:args[1]=="fault"?lab.Fault:string.Join(" ",args.Skip(1))));return;
        }
        var session=Guid.NewGuid().ToString("N");int trial=1;
        while(true)
        {
            Console.WriteLine(lab.Title+"  "+lab.Controls+"|loss|stop|reset|exit");
            var key=Console.ReadLine(); if(key==null) return;
            if(key=="reset") {lab=start();trial++;continue;}
            lab.Step(key,lab.Time+100); lab.Frame++;
            Console.WriteLine(lab.Json(session,trial));if(key=="exit") return;
        }
    }
}
