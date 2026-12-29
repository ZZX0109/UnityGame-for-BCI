#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Cue=Neuralife.VirtualHand.Experiments.PhysicalGrasp.BilateralTaskMenu.SideCue;

namespace Neuralife.VirtualHand.PlayTests
{
    // Discrete operator pose references. Separate from unguided input and preset scoring.
    public sealed class TallVesselChecks
    {
        [UnityTest] public IEnumerator LeftCupSideCues()=>Trial(SeatedHandSide.Left);
        [UnityTest] public IEnumerator RightJugSideCues()=>Trial(SeatedHandSide.Right);
        [UnityTest] public IEnumerator CuesRequireFormalManualMode()
        {
            yield return Load();
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            var left=SeatedHandSide.Left;
            Assert.False(menu.TrySideCue(left,Cue.Wrap));
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk,true));
            yield return new WaitForSeconds(1.2f);
            Assert.True(menu.lab.ManualContactReady);
            Assert.False(menu.TrySideCue(left,Cue.Wrap));
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk,false,true));
            yield return new WaitForSeconds(1.2f);
            Assert.True(menu.lab.ManualContactReady);
            Assert.False(menu.TrySideCue(left,Cue.Wrap));
            Assert.True(menu.SelectSource(1));
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
            yield return new WaitForSeconds(1.2f);
            Assert.False(menu.TrySideCue(left,Cue.Wrap));
            Assert.False(menu.HasAnyBinding);
        }

        static IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
        }

        static IEnumerator Trial(SeatedHandSide side)
        {
            yield return Load();
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
            yield return new WaitForSeconds(1.2f);
            var d=menu.lab;
            int h=side==SeatedHandSide.Left?0:1, id=601+h;
            var hand=h==0?FingerContactHand.Left:FingerContactHand.Right;
            var prop=d.ManualTargets.Single(x=>x.objectId==id).GetComponent<Rigidbody>();
            float y=prop.position.y;
            Assert.AreEqual(.094f,y-menu.deskTable.bounds.max.y,.001f);
            Assert.True(prop.useGravity && !prop.isKinematic && prop.detectCollisions);
            var tick=new WaitForFixedUpdate();
            void Report(string stage)
            {
                d.contactDriver.TryGetManualGraspProximity(hand,id,out var c);
                var gaps=string.Join(" ",Enumerable.Range(0,5).Select(j=>(1000*c.DistanceM((FingerContactFinger)j)).ToString("F3")));
                Debug.Log($"[SideCue] {id} {stage} step={d.ManualStep} wrist={d.ManualWrist(side).position*1000:F3} rise={(prop.position.y-y)*1000:F3} gaps={gaps} mask={c.SupportMask} bindings={d.executor.ActiveBindingCount} {c.RejectionReason}");
            }
            Assert.False(menu.TrySideCue(SeatedHandSide.Unspecified,Cue.Wrap));
            Assert.False(menu.TrySideCue((SeatedHandSide)7,Cue.Wrap));
            Assert.False(menu.TrySideCue(side,(Cue)8));
            foreach(var cue in new[]{Cue.Upright,Cue.Outside,Cue.Approach,Cue.Wrap,Cue.Oppose})
            {
                Assert.True(menu.TrySideCue(side,cue),cue+" "+d.ManualArms.LastAdmissionError);
                for(int k=0;k<45;k++)
                {
                    yield return tick;
                    Assert.False(d.contactDriver.ManualIntent[h] || menu.HasAnyBinding);
                }
                Report(cue.ToString());
            }
            d.contactDriver.ManualIntent[h]=true;
            Assert.False(menu.TrySideCue(side,Cue.Upright));
            for(int k=0;k<18;k++)yield return tick;
            Report("request");
            Assert.True(d.executor.TryGetBinding(id,out var first) && first.Valid && first.OwnerHand==hand);
            for(int k=0;k<4;k++)
            {
                Assert.True(d.TryNudgeManualWrist(side,Vector3.up*.005f));
                for(int j=0;j<15;j++)
                {
                    yield return tick;
                    Assert.True(d.executor.TryGetBinding(id,out var b) && b.Valid &&
                        b.OwnerHand==hand && b.BindingGeneration==first.BindingGeneration);
                    Assert.AreEqual(1,d.executor.ActiveBindingCount);
                    if(j==0 || j==14)Report("nudge-"+k+"-"+j);
                }
            }
            Report("lift");
            Assert.True(d.TryGetManualGraspFeedback(id,out var f) && f.State==ManualGraspState.Lifted);
            Assert.True(d.TrySetManualGripPose(side,id,null));
            d.contactDriver.ManualIntent[h]=false;
            for(int k=0;k<50;k++)yield return tick;
            Report("open");
            Assert.False(menu.HasAnyBinding || menu.HasScored);
            Assert.AreEqual(y,prop.position.y,.001f,"Released vessel must return to desk height");
            Assert.True(prop.useGravity && !prop.isKinematic && prop.detectCollisions);
        }
    }
}
#endif
