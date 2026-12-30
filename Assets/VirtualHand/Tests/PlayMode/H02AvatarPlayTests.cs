#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.LowerLimb.H02.Tests
{
    public sealed class H02AvatarPlayTests
    {
        [UnityTest]
        public IEnumerator StudioSwitchesAvatarsAndKeepsBothFeetTrackedAcrossMotions()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/LL01H02/H02Studio.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            var studio=Object.FindObjectOfType<H02Studio>();
            Assert.IsTrue(studio);
            for(int i=0;i<2;i++)
            {
                if(i!=0)studio.Select(i);
                yield return null;
                var rig=studio.Avatar;
                Assert.AreEqual(1,Object.FindObjectsOfType<AvatarRigAdapter>().Length);
                Assert.IsTrue(rig.Initialized);
                Assert.IsTrue(rig.name.Contains(i==0?"Female":"Male"));
                for(int level=0;level<3;level++)
                {
                    studio.Lighting(level);
                    rig.detail.ForceLOD(level);
                    yield return null;
                    Assert.IsTrue(rig.detail.enabled);
                }
                rig.detail.ForceLOD(-1);
                for(int motion=0;motion<H02Motion.Count;motion++)
                {
                    for(int frame=0;frame<=24;frame++)
                    {
                        float t=frame/24f;
                        var sample=H02Motion.Sample(motion,t);
                        studio.Show(motion,t);
                        for(int foot=0;foot<2;foot++)
                        {
                            float y=rig.ContactSensor.Measure(foot,out var p);
                            Assert.IsTrue(float.IsFinite(p.sqrMagnitude));
                            if(foot==0?sample.lockLeft:sample.lockRight)
                                Assert.GreaterOrEqual(y,-.002f,H02Motion.Name(motion));
                            Assert.Less(Vector3.Distance(rig.ExpectedAnkle(foot),rig.Leg(foot).ankle.position),
                                .001f,H02Motion.Name(motion));
                        }
                        if(frame%8==0)yield return null;
                    }
                }
            }
            studio.Show(0,0);
            yield return null;
        }
    }
}
#endif
