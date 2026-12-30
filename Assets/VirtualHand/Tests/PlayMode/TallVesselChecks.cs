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

        [UnityTest] public IEnumerator EditedThumbMustRecenterOnlyItsOwnHand()
        {
            yield return Load();
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
            yield return new WaitForSeconds(1.2f);
            var left=SeatedHandSide.Left;
            var right=SeatedHandSide.Right;
            var arms=menu.lab.ManualArms;
            var step=new WaitForFixedUpdate();
            Assert.True(menu.TrySideCue(left,Cue.Oppose));
            for(int k=0;k<45;k++)yield return step;
            float prior=arms.GetHandControlValue(left,3);
            Assert.False(menu.TrySideCue(left,Cue.Upright));
            Assert.AreEqual(prior,arms.GetHandControlValue(left,3));
            Assert.True(menu.TrySideCue(right,Cue.Upright));
            float peer=arms.GetHandControlValue(right,3);
            Assert.False(menu.TrySideCue(right,Cue.Recenter));
            Assert.True(menu.TrySideCue(left,Cue.Recenter));
            Assert.AreEqual(.5f,arms.GetHandControlValue(left,3));
            Assert.AreEqual(peer,arms.GetHandControlValue(right,3));
            Assert.False(menu.TrySideCue(left,Cue.Upright),"Target changed before the hand moved");
            for(int k=0;k<45;k++)yield return step;
            Assert.True(menu.TrySideCue(left,Cue.Upright));
            Assert.AreEqual(peer,arms.GetHandControlValue(right,3));
            Assert.False(menu.HasAnyBinding || menu.HasScored);
        }

        [UnityTest] public IEnumerator LeftCupFirst()=>Pair(0);
        [UnityTest] public IEnumerator RightJugFirst()=>Pair(1);

        static IEnumerator Pair(int first)
        {
            yield return Load();
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
            yield return new WaitForSeconds(1.2f);
            var d=menu.lab;
            var sides=new[]{SeatedHandSide.Left,SeatedHandSide.Right};
            var hands=new[]{FingerContactHand.Left,FingerContactHand.Right};
            var bodies=new[]{601,602}.Select(id=>d.ManualTargets.Single(t=>t.objectId==id).GetComponent<Rigidbody>()).ToArray();
            var start=bodies.Select(b=>b.position.y).ToArray();
            foreach(float y in start)Assert.AreEqual(.094f,y-menu.deskTable.bounds.max.y,.001f);
            var tick=new WaitForFixedUpdate();
            foreach(var cue in new[]{Cue.Upright,Cue.Outside,Cue.Approach,Cue.Wrap,Cue.Oppose})
            {
                foreach(var side in sides)Assert.True(menu.TrySideCue(side,cue),side+" "+cue);
                for(int k=0;k<45;k++)
                {
                    yield return tick;
                    Assert.False(menu.HasAnyBinding || d.contactDriver.ManualIntent[0] || d.contactDriver.ManualIntent[1]);
                }
            }
            var intent=d.contactDriver.ManualIntent;
            intent[first]=true;
            for(int k=0;k<6;k++)yield return tick;
            Assert.AreEqual(1,d.executor.ActiveBindingCount);
            Assert.True(d.executor.TryGetBinding(601+first,out var one) && one.Valid && one.OwnerHand==hands[first]);
            intent[1-first]=true;
            for(int k=0;k<18;k++)yield return tick;
            Assert.True(d.executor.TryGetBinding(602-first,out var two) && two.Valid && two.OwnerHand==hands[1-first]);
            void CheckPair()
            {
                Assert.AreEqual(2,d.executor.ActiveBindingCount);
                for(int h=0;h<2;h++)
                {
                    Assert.True(d.executor.TryGetBinding(601+h,out var b) && b.Valid && b.OwnerHand==hands[h] &&
                        b.BindingGeneration==(h==first?one:two).BindingGeneration);
                    Assert.True(bodies[h].useGravity && !bodies[h].isKinematic && bodies[h].detectCollisions);
                }
            }
            CheckPair();
            for(int k=0;k<4;k++)
            {
                foreach(var side in sides)Assert.True(d.TryNudgeManualWrist(side,Vector3.up*.005f));
                for(int j=0;j<15;j++){ yield return tick;CheckPair(); }
            }
            for(int h=0;h<2;h++)
            {
                Assert.True(d.TryGetManualGraspFeedback(601+h,out var f) && f.State==ManualGraspState.Lifted);
                Debug.Log($"[PairLift] first={601+first} object={601+h} step={d.ManualStep} riseMm={(bodies[h].position.y-start[h])*1000:F3}");
            }
            R19.PhysicalGraspLabScenePlayModeTests.CaptureScene(d.experimentCamera,
                System.Environment.GetEnvironmentVariable("NEURALIFE_FINE_PINCH_EVIDENCE_DIR"),$"pair-{601+first}.png");
            foreach(var side in new[]{first,1-first})
            {
                Assert.True(d.TrySetManualGripPose(sides[side],601+side,null));
                intent[side]=false;
                for(int k=0;k<50;k++)yield return tick;
                Assert.AreEqual(side==first?1:0,d.executor.ActiveBindingCount);
                if(side==first)Assert.True(d.executor.TryGetBinding(602-first,out var last) && last.Valid &&
                    last.OwnerHand==hands[1-first] && last.BindingGeneration==two.BindingGeneration);
                Assert.AreEqual(start[side],bodies[side].position.y,.001f,"Released vessel must return to desk height");
                Assert.True(bodies[side].useGravity && !bodies[side].isKinematic && bodies[side].detectCollisions);
            }
            Assert.False(menu.HasScored || menu.HasAnyBinding);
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
