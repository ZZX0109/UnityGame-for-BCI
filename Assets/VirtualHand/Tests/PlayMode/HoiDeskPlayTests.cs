#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;

namespace Neuralife.VirtualHand.PlayTests
{
    public class HoiDeskPlayTests
    {
        const string Scene="Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        PhysicalGraspLabDriver lab;
        BilateralTaskMenu menu;
        [UnitySetUp] public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            menu=UnityEngine.Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.That(menu && lab && menu.deskTable);
        }

        IEnumerator Ready()
        {
            for(int i=0;i<120 && !lab.ManualContactReady;i++) yield return new WaitForFixedUpdate();
            Assert.True(lab.ManualContactReady);
            yield return new WaitForSeconds(.24f);
        }

        [UnityTest] public IEnumerator CupInputOnlyFree() => CupInputOnly(true);
        [UnityTest] public IEnumerator CupInputOnlyAdl() => CupInputOnly(false);
        IEnumerator CupInputOnly(bool free)
        {
            Assert.True(menu.BeginTask(BilateralTaskId.PourMilk,free));
            yield return Ready();
            var rec=lab.GetComponent<HoiRecorder>();
            string path=System.IO.Path.GetFullPath("evidence/HOI/"+(menu.FreeCup?"free":"adl")+"-"+DateTime.UtcNow.ToString("HHmmss"));
            rec.Begin(path,"SyntheticDesktop");
            const SeatedHandSide side=SeatedHandSide.Left;
            var wrist=lab.ManualWrist(side);
            var prop=lab.ManualTargets[0];
            lab.contactDriver.ManualIntent[0]=true;
            bool first=false;
            void FirstTouch(PhysicalGraspLabDriver d)
            {
                if(!first && lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var o) &&
                    Enumerable.Range(0,5).Any(j=>o.DistanceM((FingerContactFinger)j)<=.001f && o.DistanceM((FingerContactFinger)j)>=-.002f))
                {
                    first=true;
                    rec.Capture("touch");
                }
            }
            lab.ManualStepCompleted+=FirstTouch;
            var controls=new float[20];
            for(int i=3;i<20;i+=4) controls[i]=.5f;
            lab.ManualArms.TrySetHandControls(side,controls);
            yield return new WaitForSeconds(.3f);
            rec.Capture("empty");
            var offset=new Vector3(-.076106f,.104639f,.093561f);
            foreach(var axis in new[]{Vector3.right,Vector3.up,Vector3.forward,Vector3.up})
                for(int i=0;i<17;i++)
                {
                    float d=Vector3.Dot(prop.transform.position-(wrist.position+wrist.rotation*offset),axis);
                    if(Mathf.Abs(d)<.00025f) break;
                    if(!lab.TryNudgeManualWrist(side,axis*Mathf.Clamp(d,-.02f,.02f))) break;
                    yield return new WaitForSeconds(.22f);
                }
            var goal=new float[]{.742f,.42f,.871f,.25f,.55f,.468f,.659f,0,.6888f,.4936f,.346f,.187f,.779f,.699f,.515f,0,0,0,0,.5f};
            for(int i=0;i<4;i++)
            {
                Array.Copy(goal,4*i,controls,4*i,4);
                lab.ManualArms.TrySetHandControls(side,controls);
                yield return new WaitForSeconds(.28f);
                Report();
            }
            void Report()
            {
                lab.contactDriver.TryGetManualGraspProximity(FingerContactHand.Left,601,out var contact);
                var gaps=string.Join(" ",Enumerable.Range(0,5).Select(d=>(contact.DistanceM((FingerContactFinger)d)*1000).ToString("F2")));
                Debug.Log($"HOI input err={((prop.transform.position-wrist.position-wrist.rotation*offset)*1000).ToString("F2")} gap={gaps} min={contact.MinimumSkinDistanceM*1000:F2} mask={contact.SupportMask} {contact.RejectionReason}");
            }
            yield return new WaitForSeconds(.35f);
            Report();
            for(int k=1;k<=9 && !lab.executor.TryGetBinding(601,out _);k++)
            {
                for(int i=0;i<16;i++) if(i%4!=3) controls[i]=goal[i]+.005f*k;
                lab.ManualArms.TrySetHandControls(side,controls);
                yield return new WaitForSeconds(.17f);
                Report();

            }
            Assert.True(lab.executor.TryGetBinding(601,out var grasp) && grasp.Valid);
            Debug.Log("HOI binding "+JsonUtility.ToJson(grasp));
            rec.Capture("bound");
            for(int i=0;i<4;i++)
            {
                Assert.True(lab.TryNudgeManualWrist(side,Vector3.up*.005f));
                yield return new WaitForSeconds(.3f);
            }
            Assert.True(lab.TryGetManualGraspFeedback(601,out var fb)&&fb.State==ManualGraspState.Lifted);
            rec.Capture("lifted");
            var joints=lab.ManualArms.leftTarget;
            Assert.True(lab.ManualArms.TrySetJointAngles(side,joints.With(4,joints.Get(4)-4),out _,out _));
            yield return new WaitForSeconds(.5f);
            rec.Capture("wrist");
            Assert.True(lab.executor.TryGetBinding(601,out var moved) && moved.Valid);
            Debug.Log("HOI rotated "+JsonUtility.ToJson(moved));
            Assert.Greater(Quaternion.Angle(grasp.ActualWorldRotationXyzw,moved.ActualWorldRotationXyzw),1f);
            lab.contactDriver.ManualIntent[0]=false;
            yield return new WaitForSeconds(.3f);
            rec.Capture("release");
            lab.ManualStepCompleted-=FirstTouch;
            rec.End();
            Assert.True(first);
            Assert.False(lab.executor.TryGetBinding(601,out _));
        }

        [UnityTest] public IEnumerator EmptyCloseSwitchResetAndOpen()
        {
            foreach(int k in new[]{-1,0,1,2,3,4,-1})
            {
                Assert.True(menu.BeginTask((BilateralTaskId)Math.Max(0,k),k<0));
                var targets=lab.ManualTargets;
                Assert.That(targets.Count,Is.EqualTo(k<0?1:k==1?3:2));
                Assert.False(lab.contactDriver.ManualIntent[0]||lab.contactDriver.ManualIntent[1]);
                if(k<=0)
                    Assert.That(targets[0].transform.position.y-.05f-menu.deskTable.bounds.max.y,Is.EqualTo(0).Within(.00001f));
                yield return Ready();
                Assert.False(UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>().Any(x=>x.objectId==406));
                if(k<=0)
                {
                    float gap=targets[0].transform.position.y-.05f-menu.deskTable.bounds.max.y;
                    Debug.Log($"HOI 601 settled gap={gap*1000:F3} mm step={lab.ManualStep}");
                    Assert.That(Mathf.Abs(gap),Is.LessThan(.002f));
                }
                lab.contactDriver.ManualIntent[0]=true;
                var controls=Enumerable.Repeat(.55f,20).ToArray();
                Assert.True(lab.ManualArms.TrySetHandControls(SeatedHandSide.Left,controls));
                yield return new WaitForSeconds(.22f);
                foreach(var item in targets)
                {
                    Assert.True(item.TryValidate(out string why),why);
                    Assert.False(lab.executor.TryGetBinding(item.objectId,out _));
                }
                menu.RestartTask();
                yield return Ready();
                Assert.False(lab.contactDriver.ManualIntent[0]);
            }
            lab.UsePresetMode();
            yield return null;
            Assert.False(lab.ManualMode);
        }
    }
}
#endif
