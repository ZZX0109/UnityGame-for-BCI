using System.Collections;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
public class DualDeskTests
{
    [UnityTest] public IEnumerator PagesReopenWithoutOwnership(){
        var go=new GameObject("DualTest");var desk=go.AddComponent<UnifiedDesk>();
        try{
            foreach(int page in new[]{0,1,2,3,5,6}){
                desk.OpenDual(page);var first=desk.Panel;
                yield return null;first.Stop();desk.OpenDual(page);
                Assert.AreNotEqual(first.State.session,desk.Panel.State.session);
                Assert.False(desk.Panel.State.stopped);
                Assert.AreEqual(0,desk.Panel.State.ms);
                desk.ReturnHome();Assert.IsNull(desk.Panel);
            }
        }finally{Object.Destroy(go);}
        yield return null;
    }
}
