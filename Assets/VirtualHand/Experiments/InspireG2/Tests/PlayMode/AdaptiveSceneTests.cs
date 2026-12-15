using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Neuralife.G2.Play
{
    public class AdaptiveSceneTests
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
        [UnityTest] public IEnumerator IndependentWidthsAndHeadings()
        {
            yield return Load();
            int passes=0;
            for(int i=0;i<5;i++)
            {
                float size=new[]{.034f,.048f,.039f,.042f,.049f}[i];
                float angle=new[]{-36f,61f,-57f,37f,71f}[i];
                lab.StartAdaptive(i,size,angle,false);lab.paused=true;
                for(int k=0;k<18;k++)lab.Advance();
                Assert.True(lab.AutoPick(),lab.notice);
                int n=0,five=0;
                float peak=0;
                while(lab.AutoActive&&n++<950)
                {
                    lab.Advance();
                    if(lab.HasFive&&!lab.shown.solid.ground)five++;
                    peak=Mathf.Max(peak,lab.shown.solid.pen);
                    if(n%100==0)yield return null;
                }
                yield return null;
                var f=lab.shown.solid;
                var marker=lab.stand.Find("Rigid experiment/Primary");
                Assert.NotNull(marker);
                Assert.Less(Vector3.Distance(marker.localPosition,FK.World(f.item.p)),.00001f);
                Assert.Less(Quaternion.Angle(marker.localRotation,FK.World(f.item.q)),.1f);
                Assert.AreEqual(1440*3,marker.GetComponent<MeshFilter>().sharedMesh.triangles.Length);
                TestContext.WriteLine($"trial {i} size {size} angle {angle} frames {n} load {five} penetration {peak*1000} last {f.padMask} {lab.shown.setup.request} {lab.notice}");
                if(lab.CompletedTransfer&&five>230&&peak<.003f&&f.mask==0&&f.ground)passes++;
            }
            Assert.AreEqual(5,passes);
        }
        [UnityTest] public IEnumerator GraspedMeshActuallyMeetsRimAndWristCanRetreat()
        {
            yield return Load();
            lab.StartAdaptive(2,.041f,0,true);lab.paused=true;
            for(int i=0;i<15;i++)lab.Advance();
            Assert.True(lab.AutoPick());
            for(int i=0;i<225;i++)lab.Advance();
            Assert.True(lab.HasFive&&!lab.shown.solid.ground);
            lab.ManualGoal(new Vector3(.074f,-.042f,.10f),Vector3.zero,true);
            for(int i=0;i<64;i++)lab.Advance();
            Assert.True(lab.HasFive);
            lab.ManualGoal(new Vector3(.074f,.117f,.10f),Vector3.zero,true);
            var h=lab.shown.solid;
            for(int i=0;i<85&&!h.wall;i++)
            {
                lab.Advance();h=lab.shown.solid;
                Assert.Less(h.item.p.y,.092f);
            }
            TestContext.WriteLine($"first collision {h.wall} y {h.item.p.y} hit {h.meshImpacts} normal {h.firstNormal} mask {h.padMask} caps {h.conservativeStops}");
            Assert.True(h.wall&&h.meshPairs>0&&h.meshImpacts>0);
            Assert.Less(h.firstNormal.y,-.85f);
            lab.ManualGoal(new Vector3(.074f,0,.10f),Vector3.zero,true);
            for(int i=0;i<64;i++)lab.Advance();
            yield return null;
            var after=lab.shown.solid;
            Assert.Less((after.wrist+after.wristQ*AdaptiveGrip.Center(lab.setup)).y,.001f);
            Assert.Less(after.item.p.y,.09f);
            Assert.NotNull(lab.stand.Find("Rigid experiment/Mesh aperture"));
        }
        [UnityTest] public IEnumerator WristPivotRemainsStationaryThroughRotation()
        {
            yield return Load();
            lab.StartAdaptive(0,.044f,0,false);lab.paused=true;
            for(int i=0;i<20;i++)lab.Advance();
            var start=lab.shown.solid;var target=start.wrist+new Vector3(.008f,-.015f,.011f);
            lab.WristGoal(start.wrist,new Vector3(10,-9,12));
            for(int i=0;i<48;i++)
            {
                lab.Advance();
                Assert.Less((lab.shown.solid.wrist-start.wrist).magnitude,.00001f);
            }
            var q=lab.shown.solid.wristQ;
            Assert.Greater(Quaternion.Angle(q,start.wristQ),15);
            lab.WristGoal(target,new Vector3(10,-9,12));
            for(int i=0;i<48;i++)lab.Advance();
            Assert.Less((lab.shown.solid.wrist-target).magnitude,.00001f);
            Assert.Less(Quaternion.Angle(q,lab.shown.solid.wristQ),.06f);
            Assert.Zero(lab.shown.solid.mask);
        }

        [UnityTest] public IEnumerator NoFrictionDoesNotAttachAndDeliver()
        {
            yield return Load();
            lab.StartAdaptive(0,.044f,0,false);lab.paused=true;lab.setup.friction=0;
            for(int i=0;i<12;i++)lab.Advance();
            Assert.True(lab.AutoPick());
            int count=0;
            while(lab.AutoActive&&count++<800)lab.Advance();
            Assert.False(lab.CompletedTransfer);
            Assert.Less(lab.shown.solid.item.p.z,.03f);
        }
    }
}
