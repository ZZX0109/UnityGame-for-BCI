using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;
using System.IO;
using System.Linq;

namespace Neuralife.G2.Play
{
    public class ArmSceneTests
    {
        InspireLab lab;
        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;lab=Object.FindObjectOfType<InspireLab>();
        }
        static readonly string D=Directory.CreateDirectory(Path.Combine(
            System.Environment.GetEnvironmentVariable("NL_ARM_EVIDENCE") ??
            Path.Combine(Path.GetTempPath(),"NeuralifeArm"),System.Guid.NewGuid().ToString("N"))).FullName+
            Path.DirectorySeparatorChar;
        [UnityTest] public IEnumerator Transfer()
        {
            yield return Load();
            for(int i=0;i<3;i++)
            {
                lab.StartAdaptive(0,.044f,0,false,true);lab.paused=true;
                var rows=new List<Row>();
                void Step(){lab.Advance();rows.Add(lab.shown);}
                for(int k=0;k<18;k++)Step();
                Assert.True(lab.AutoPick(),lab.shown.solid.arm.stop+" "+lab.notice);
                while(lab.AutoActive&&rows.Count<950)
                {
                    Step();if(rows.Count%125==0)yield return null;
                }
                var last=rows.Last();var f=last.solid;
                var file=D+"arm-success"+i;
                ArmRecord.Csv(file+".csv",rows.ToArray());
                File.WriteAllLines(file+".jsonl",rows.Select(x=>JsonUtility.ToJson(x)));
                TestContext.WriteLine($"{i} {rows.Count} {last.setup.request} {lab.notice} {f.arm.stop} {f.item.p:F6} {f.padMask} {f.arm.distance}");
                Assert.True(lab.CompletedTransfer,lab.notice+" "+last.setup.request);
                Assert.Greater(rows.Max(x=>x.solid.item.p.z),.1f);
                Assert.True(rows.Skip(rows.Count-20).All(x=>x.solid.ground&&x.solid.mask==0));
            }
        }
        [UnityTest] public IEnumerator Matched()=>Compare(false);
        [UnityTest] public IEnumerator SweepCandidate()=>Compare(true);
        [UnityTest] public IEnumerator AlternateFeed()=>Compare(true,true);
        IEnumerator Compare(bool candidate,bool alternate=false)
        {
            yield return Load();
            string prefix=alternate?"alternate":candidate?"sweep":"arm";
            var lines=new List<string>{"index,mode,size,angle,solved,completed,frames,five,peakPenMm,peakLiftMm,drop,errorMm,stage,stop"};
            for(int i=0;i<5;i++)foreach(bool arm in new[]{false,true})
            {
                float size=new[]{.034f,.048f,.039f,.042f,.049f}[i];
                float angle=new[]{-36f,61f,-57f,37f,71f}[i];
                if(alternate)angle=0; // An explicitly different initial feed, not a matched recovery.
                lab.StartAdaptive(i,size,angle,false,arm,candidate);lab.paused=true;
                var rows=new List<Row>();
                void Step(){lab.Advance();rows.Add(lab.shown);}
                for(int k=0;k<18;k++)Step();
                bool started=lab.AutoPick();
                while(lab.AutoActive&&rows.Count<950)
                {
                    Step();if(rows.Count%140==0)yield return null;
                }
                var f=rows.Last().solid;
                var reason=rows.FirstOrDefault(x=>!string.IsNullOrEmpty(x.solid.arm?.stop))?.solid.arm.stop;
                var p=rows[0].solid.item.p;var goal=p+new Vector3(.036f,.089f,0);
                var max=rows.Max(x=>x.solid.item.p.z-p.z);
                var landed=rows.Any(x=>x.solid.ground&&new[]{"carry","rotate","restore"}.Contains(x.setup.request));
                lines.Add(System.FormattableString.Invariant($"{i},{(arm?"arm":"free")},{size},{angle},{started&&reason==null},{lab.CompletedTransfer},{rows.Count},{rows.Count(x=>x.solid.padMask==31&&!x.solid.ground)},{rows.Max(x=>x.solid.pen)*1000},{max*1000},{landed},{Vector3.Distance(goal,f.item.p)*1000},{rows.Last().setup.request},{reason??lab.notice}"));
                if(arm)ArmRecord.Csv(D+prefix+"-pair"+i+".csv",rows.ToArray());
                if(arm)File.WriteAllLines(D+prefix+"-pair"+i+".jsonl",rows.Select(x=>JsonUtility.ToJson(x)));
                if(!alternate&&(!arm||i==0))Assert.True(lab.CompletedTransfer);
                if(arm&&!lab.CompletedTransfer)Assert.IsNotEmpty(reason??lab.notice);
            }
            File.WriteAllLines(D+prefix+"-matched.csv",lines);
        }
    }
}
