using System.Collections;
using System.Reflection;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class BWearDeskTests
{
    [UnityTest] public IEnumerator SwitchingAndReopeningDoNotRetainPreview()
    {
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var go=new GameObject("B · 独立入口验证");
        var desk=go.AddComponent<UnifiedDesk>();
        try
        {
            foreach(int page in new[]{1,5,6,1,5,1,6,1,5,1})
            {
                desk.OpenDual(page);
                var practice=(BPractice)typeof(DualPanel).GetField("practice",flags).GetValue(desk.Panel);
                typeof(BPractice).GetProperty("Visible").SetValue(practice,true);
                if(page>=5)typeof(BPractice).GetMethod("Demo",flags).Invoke(practice,null);
                var ui=BWearPanel.Open(desk.Panel);
                typeof(BPractice).GetField("wearable",flags).SetValue(practice,ui);
                ui.SelectSide(true);ui.SelectSide(false);
                if(page==5)
                {
                    var study=BStudy.Example(1);
                    typeof(BPractice).GetField("study",flags).SetValue(practice,study);
                    typeof(BPractice).GetField("experiments",flags).SetValue(practice,true);
                    typeof(BPractice).GetField("pair",flags).SetValue(practice,study.View(2));
                }
                yield return null;yield return null;yield return null;
                Assert.True(ui,"preview prematurely closed on EX0"+(page+1));
                Assert.True(desk!=null&&desk.Panel!=null);
                Assert.AreEqual(0,ui.GetComponentsInChildren<Collider>(true).Length);
                if(page==6)desk.Panel.Stop();
                desk.ReturnHome();
                yield return null;yield return null;yield return null;
                Assert.False(ui);
            }
        }
        finally{Object.Destroy(go);}
    }
}
