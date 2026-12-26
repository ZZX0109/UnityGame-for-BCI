using System;
using System.Linq;
using Neuralife.G2;
using Neuralife.Rehab;

class Read
{
    // Preflight the complete original file, then fold each 25 ms tick before any action.
    static void Main(string[] args)
    {
        var rows=MotorGate.Read(args[1],args[0]);
        var lab=new Imagery(rows[0].session,args[0]=="synthetic"?"synthetic.motor":args[0]){Assist=.5,Playback=true};
        foreach(var tick in rows.GroupBy(p=>(p.tMs+24)/25))
        {
            lab.Frame=tick.Key; lab.Time=lab.Frame*25;
            lab.Tick(lab.Time,tick.Select(p=>new Intent(p.session,p.seq,p.tMs,p.command,p.decision,p.prediction)).ToArray());
            Console.WriteLine(lab.Json("offline",1));
            if(lab.Locked || lab.Done) break;
        }
    }
}
