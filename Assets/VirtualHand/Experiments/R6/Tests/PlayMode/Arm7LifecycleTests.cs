using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class Arm7LifecycleTests
{
    [UnityTest] public IEnumerator TenReopensAndBarriers()
    {
        var go=new GameObject("B review test");
        var host=go.AddComponent<UnifiedDesk>();
        try{
            yield return null;
            int cameras=Object.FindObjectsOfType<Camera>().Length;
            for(int i=0;i<10;i++){
                host.OpenDual(1);
                var first=host.Panel;
                var s=first.State.session;
                var b=first.OpenArm7();
                b.Source(i%3);b.Seek(100);b.BuildPose();
                var before=JsonUtility.ToJson(b.Frame);
                b.inspect=true;b.BuildPose();b.groups=false;b.BuildPose();
                Assert.AreEqual(before,JsonUtility.ToJson(b.Frame));
                Assert.Throws<FileNotFoundException>(()=>b.Import(Path.Combine(Application.temporaryCachePath,"__missing_arm7__.json")));
                Assert.AreEqual(before,JsonUtility.ToJson(b.Frame));
                yield return null;
                host.OpenDual(1);
                Assert.AreNotEqual(s,host.Panel.State.session);
                yield return null;yield return null;
                Assert.IsFalse(b);
                host.OpenDual(2);var session=host.Panel.State.session;
                Assert.IsFalse(host.Panel.State.stopped);
                host.OpenDual(5);var study=host.Panel.OpenArm7();
                Assert.AreEqual(2,study.tab);study.policy=3;study.Seek(225);study.BuildPose();
                var original=study.trial.paths[2].Select(x=>x.complete).ToArray();
                study.BuildPose();CollectionAssert.AreEqual(original,study.trial.paths[2].Select(x=>x.complete).ToArray());
                yield return null;host.Panel.Stop();host.OpenDual(6);
                Assert.AreNotEqual(session,host.Panel.State.session);
                host.ReturnHome();yield return null;yield return null;
                Assert.IsFalse(study);Assert.IsNull(host.Panel);
                Assert.AreEqual(cameras,Object.FindObjectsOfType<Camera>().Length);
                Assert.AreEqual(0,Object.FindObjectsOfType<Arm7Desk>().Length);
            }
        }finally{Object.Destroy(go);}
        yield return null;
    }
}
