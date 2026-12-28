using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using UnityEngine.TestTools;
using System.Collections;

namespace Neuralife.G2.Play
{
    public sealed class HandlingSceneTests
    {
        [UnityTest] public IEnumerator GuideRegripsAtTheLandingAndRendersContactGeometry()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var lab=Object.FindObjectOfType<InspireLab>();
            foreach(var mode in new[]{Arena.Transfer,Arena.Spool,Arena.Bead})
            {
                bool spool=mode==Arena.Spool;
                var start=new Vector3(-.018f,.052f,0);
                lab.StartHandling(mode,start);lab.paused=true;
                for(int i=0;i<20;i++)lab.Advance();
                for(int repeat=0;repeat<(mode==Arena.Transfer?2:1);repeat++)
                {
                    var p=lab.shown.solid.item.p;
                    Assert.True(lab.Guide(),lab.notice);
                    int n=0;float lift=0;var before=lab.SignedRotation;int count=lab.Reloads;
                    while(lab.Guided&&n++<2100)
                    {
                        lab.Advance();
                        lift=Mathf.Max(lift,lab.shown.solid.item.p.z-p.z);
                        if(n%100==0)yield return null;
                    }
                    yield return null;
                    var f=lab.shown.solid;
                    Assert.False(lab.Guided);Assert.Greater(lift,.065f,lab.notice);
                    Assert.IsTrue(f.ground&&f.mask==0,lab.notice);
                    Assert.Greater(Mathf.Abs(f.item.p.y-p.y),.080f,lab.notice);
                    Assert.GreaterOrEqual(lab.Reloads-count,spool?4:24);
                    if(!spool)Assert.Greater(lab.SignedRotation-before,360);
                    var marker=lab.stand.Find("Rigid experiment/Primary");
                    Assert.NotNull(marker);
                    Assert.Less(Vector3.Distance(marker.localPosition,FK.World(f.item.p)),.00001f);
                    if(mode!=Arena.Transfer)Assert.AreEqual(5120*3,marker.GetComponent<MeshFilter>().sharedMesh.triangles.Length);
                }
            }
        }
    }
}
