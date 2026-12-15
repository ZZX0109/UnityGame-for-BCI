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
