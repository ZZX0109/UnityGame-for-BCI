using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Neuralife.Integration;
using NUnit.Framework;

// Produces immutable command bytes only. No policy is run while freezing.
public class Arm7Freeze
{
    [Test] public void FreezeCommandsBeforeTuning()
    {
        var root=Environment.GetEnvironmentVariable("B_WEAR_OUT");
        if(string.IsNullOrEmpty(root))root=Path.Combine(Application.temporaryCachePath,Guid.NewGuid().ToString());
        Directory.CreateDirectory(root);
        // Round one is public regression data after the eight reported failures.
        // The second bank is seeded and frozen before work on the revised policy.
        int firstSeed=Environment.GetEnvironmentVariable("ARM7_BANK")=="2"?12030719:301230;
        if(File.Exists(Path.Combine(root,"manifest.csv")))Assert.Fail("Refuse to overwrite frozen inputs");
        var csv=new StringBuilder("id,ms,strength,band,kind,seed,triggerMs,untilMs,sha256\n");
        int count=0;
        void Add(int dt,int band,string kind,int seed)
        {
            var rnd=new System.Random(seed);
            float Noise(float scale)=>(float)(rnd.NextDouble()*2-1)*scale;
            float strength=kind=="zero"?0:.22f+band*.172f+Noise(.043f);
            int start=kind=="pause"?rnd.Next(158,254)*10:2340;
            int end=start+rnd.Next(9,22)*10;
            var doc=JsonUtility.FromJson<DualPanel.Snapshot>(Encoding.UTF8.GetString(BWearSample.Capture(kind=="release",dt)));
            var rows=doc.recorded;
            int lag=Math.Max(1,rnd.Next(50,146)/dt),finger=rnd.Next(1,5)*4;
            for(int i=rows.Count-1;i>=1;i--)
            {
                var row=rows[i];
                if(kind=="lag")Array.Copy(rows[Math.Max(0,i-lag)].controls,finger,row.controls,finger,4);
                if(kind=="jitter"){
                    if(i!=rows.Count-1)row.ms+=rnd.Next(-dt/5,dt/5+1);
                    for(int j=0;j<3;j++)row.wrist[j]+=Noise(.00027f);
                    for(int j=0;j<20;j++)row.controls[j]=Mathf.Clamp01(row.controls[j]+Noise(.002f));
                }
                if(row.ms>=start){
                    if(kind=="side")row.side=1;
                    if(kind=="stop")row.command="STOP";
                    if(kind=="timeout")rows.RemoveAt(i);
                }
            }
            string id="input"+(count++).ToString("D3");
            var raw=Encoding.UTF8.GetBytes(JsonUtility.ToJson(doc));
            File.WriteAllBytes(Path.Combine(root,id+".json"),raw);
            csv.AppendLine(FormattableString.Invariant($"{id},{dt},{strength:R},{band},{kind},{seed},{start},{end},{BCup.Digest(raw)}"));
        }
        foreach(int dt in new[]{10,20,25,50})for(int b=0;b<5;b++)
            foreach(string k in new[]{"lag","pause","jitter"})for(int rep=0;rep<2;rep++)
                Add(dt,b,k,firstSeed+count*7919);
        foreach(string k in new[]{"release","timeout","tracking","side","stop","zero"})
            for(int b=0;b<5;b++)Add(25,b,k,firstSeed+count*7919);
        Assert.AreEqual(150,count);
        File.WriteAllText(Path.Combine(root,"manifest.csv"),csv.ToString());
    }
}
