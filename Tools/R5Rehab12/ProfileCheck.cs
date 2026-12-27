using Neuralife.Rehab;
using System;
using System.Linq;
using System.Text.Json;

static partial class Check
{
    static void Profiles()
    {
        var data=JsonSerializer.Deserialize<double[][]>(Console.ReadLine());
        var result=new[]{new RigProfile("Elena",data[0],data[1]),new RigProfile("RH5",data[2],data[3])};
        if(data.Length==5)
            result=result.Append(new RigProfile("Elena",data[0],data[4])).ToArray();
        foreach(var p in result)
        {
            var hand=new TerminalHand{Model=p.Model=="Elena"?0:1,Width=0};
            foreach(var n in Enumerable.Range(0,101))
            {
                hand.Map(n/100.0);
                Console.WriteLine(JsonSerializer.Serialize(p.Evaluate(hand)));
            }
        }
    }
}
