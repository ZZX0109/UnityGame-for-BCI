using System;
using System.IO;
using System.Linq;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEditor;

public class BWearBaselineTests
{
    static void Save(string file,string text)
    {
        var dir=Environment.GetEnvironmentVariable("B_WEAR_OUT");
        if(!string.IsNullOrEmpty(dir))File.WriteAllText(Path.Combine(dir,file),text);
    }
    [Test] public void FitAndFrozenInput()
    {
        var m=new BFit{subject="B.demo.M"};
        var rig=new BHandRig();
        var q=new float[20];
        string report="";
        foreach(var id in new[]{"right-M-link-open-+0-+0.00","right-L-link-open-+0--0.04"})
        {
            BPractice.Configuration(id,m,q);
            rig.Update(m,q,Vector3.zero,Quaternion.identity);
            report+=$"{id} {rig.pair} gapMm={rig.clearance*1000:F5} a={rig.closest.ToString("F6")} b={rig.other.ToString("F6")}\n";
        }
        Save("fit.txt",report);
        Assert.AreEqual(-4.81f,1000*rig.clearance,.05f);
        m=new BFit{subject="B.demo.M"};
        var raw=BWearSample.Capture();
        var pair=BCup.Compare(raw,m,.55f,"baseline");
        var replay=BCup.ReadVerified(pair,raw);
        Assert.AreEqual(JsonUtility.ToJson(pair),JsonUtility.ToJson(replay));
        int airborne=pair.none.FindIndex(t=>t.held&&!t.table&&t.item.y>.025f&&
            pair.need[t.ms/10].held&&!pair.need[t.ms/10].table);
        Assert.Greater(airborne,0);
        Assert.IsTrue(pair.none.Last().complete&&pair.need.Last().complete);
        Assert.Greater(pair.first,0);
        BCup.Interrupt(replay,airborne,0);
        Assert.AreEqual("timeout",replay.need.Last().fault);
        Assert.AreEqual("",pair.none[airborne].fault);
        Save("synthetic.capture.json",System.Text.Encoding.UTF8.GetString(raw));
        Save("original.pair.json",JsonUtility.ToJson(pair));
        Save("timeout.pair.json",JsonUtility.ToJson(replay));
        Save("control.txt",$"{pair.sha256} firstMs={pair.first} stopMs={replay.failure} phase={pair.none[airborne].phase} fault={replay.need.Last().fault}");
    }

    [Test] public void RightArmInventory()
    {
        var rig=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbBareArmLabRig.prefab");
        Assert.NotNull(rig);
        var bones=rig.GetComponentsInChildren<Transform>(true);
        Save("arm.txt",string.Join("\n",bones.Select(t=>$"{t.name} parent={t.parent?.name} {t.position.ToString("F5")} {t.lossyScale.ToString("F3")}"))+"\n"+
            string.Join("\n",rig.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(t=>$"skin {t.name} {t.rootBone?.name} {string.Join(",",t.bones.Take(7).Select(b=>b?.name))}")));
        Assert.IsTrue(bones.Any(t=>t.name=="ElenaHand_R"));
    }
}
