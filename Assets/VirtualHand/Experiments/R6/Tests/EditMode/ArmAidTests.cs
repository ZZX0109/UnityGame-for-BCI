using System;
using System.IO;
using System.Linq;
using Neuralife.Integration;
using UnityEngine;
using NUnit.Framework;

public class ArmAidTests
{
    [Test] public void OutwardOnly()
    {
        var v=new Vector3(.015f,.002f,0);
        foreach(float slip in new[]{.0034999f,.0035f,.0035001f}){
            var n=Vector3.right*.007f;
            var clip=AdaptiveV2.Project(v,n,slip,false);
            Assert.AreEqual(slip>=.0035f,clip.x<v.x);
            Assert.AreEqual(v.y,clip.y);
            Assert.AreEqual(-v,AdaptiveV2.Project(-v,n,slip,false));
        }
    }
    [Test] public void PriorOnly()
    {
        var raw=BWearSample.Capture();var doc=JsonUtility.FromJson<DualPanel.Snapshot>(System.Text.Encoding.UTF8.GetString(raw));
        foreach(var row in doc.recorded)if(row.ms>2400)row.wrist[1]+=.004f;
        var a=ArmTrials.Run(raw,.34f,"pause",2170,2480);
        var b=ArmTrials.Run(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(doc)),.34f,"pause",2170,2480);
        for(int i=0;i<=240;i++)Assert.AreEqual(JsonUtility.ToJson(a.paths[3][i]),JsonUtility.ToJson(b.paths[3][i]));
        Assert.True(a.paths[3].All(t=>!t.open||t.aid.sqrMagnitude==0&&t.assist.All(v=>v==0)&&t.reason!="recovery_limit"));
        Assert.AreEqual(4,a.paths.Length);
    }
}
