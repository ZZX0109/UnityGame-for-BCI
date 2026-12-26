#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.G2.Play
{
    public class MotorLabPlay
    {
        const string Scene="Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity";
        HandSyncLab lab;

        [UnitySetUp] public IEnumerator Load()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                Scene,new LoadSceneParameters(LoadSceneMode.Single));
            lab=Object.FindObjectOfType<HandSyncLab>();
            lab.Playing=false;
        }

        static SdkHistory Fixture()
        {
            string csv="R2_INTENT,0,SIM\n0,0,REST\n1,100,CLOSE\n";
            for(int i=2;i<22;i++)csv+=$"{i},{100*i},HOLD\n";
            return new SdkHistory(csv+"22,2200,OPEN\n23,2300,STOP\n","fixture",true);
        }

        [UnityTest] public IEnumerator HistoryCanUseOneOrThreeLanes()
        {
            lab.Restart(SyncClip.Replay,sdk:Fixture());
            Assert.NotNull(lab.Row.elena);Assert.IsNull(lab.Row.glove);Assert.IsNull(lab.Row.rh5);
            lab.Restart(SyncClip.Motor,motor:new MotorSession(MotorTask.Sync,false,"history",sdk:Fixture()));
            for(int i=0;i<92;i++)
            {
                if(i>0)lab.Advance();
                Assert.AreEqual(25*i,lab.Row.t_ms);
                Assert.IsFalse(lab.Row.device_authorized);
                Assert.AreEqual(20,lab.Row.elena.Length);
                Assert.AreEqual(5,lab.Row.glove.Length);
                Assert.AreEqual(13,lab.Row.rh5.Length);
                Assert.True(lab.Trial.Model.Legal(lab.Row.rh5));
                Assert.IsTrue(lab.Row.glove.All(x=>x>=0 && x<=1));
                if(i==70)
                {
                    Assert.That(lab.Row.elena[4],Is.GreaterThan(.5f));
                    Assert.That(lab.Row.glove[1],Is.GreaterThan(.3f));
                    Assert.That(lab.Row.rh5[4],Is.GreaterThan(.5f));
                    lab.RenderViews();
                    for(int j=0;j<3;j++)Assert.NotNull(lab.View(j));
                    yield return null;
                }
            }
            lab.Advance();
            Assert.True(lab.Trial.Stopped);
            Assert.IsNull(lab.Row.elena);Assert.IsNull(lab.Row.glove);Assert.IsNull(lab.Row.rh5);
        }

        [UnityTest] public IEnumerator AssistanceDoesNotGrantGrip()
        {
            foreach(bool assisted in new[]{false,true})
            {
                lab.Restart(SyncClip.Motor,motor:new MotorSession(MotorTask.Assistance,assisted,"preset"));
                for(int i=1;i<360;i++)
                {
                    lab.Advance();
                    Assert.False(lab.Trial.Stopped);
                    Assert.NotNull(lab.Row.EL);Assert.NotNull(lab.Row.G);Assert.NotNull(lab.Row.RH);
                    Assert.AreNotSame(lab.Row.EL,lab.Row.G);
                    Assert.AreNotSame(lab.Row.G,lab.Row.RH);
                    if(i==128)Assert.AreEqual(assisted?.08f:0,lab.Trial.Config.handGoal.z,.0001);
                    if(i==256)Assert.AreEqual("Release",lab.Trial.Config.request);
                    if(i%80==0)yield return null;
                }
                lab.Advance();
                Assert.AreEqual(1,lab.Results.Summary.attempts[0]);
                Assert.IsNull(lab.Results.Summary.hardwareFeedback);
            }
        }

        [UnityTest] public IEnumerator FaultAndTakeoverClearCommands()
        {
            lab.Restart(SyncClip.Motor,motor:new MotorSession(MotorTask.Fault,false,"preset"));
            for(int i=0;i<140 && !lab.Trial.Stopped;i++)lab.Advance();
            Assert.AreEqual("signal_timeout",lab.Row.termination);
            Assert.AreEqual(1,lab.Results.Summary.falseTriggers);
            Assert.AreEqual(1,lab.Results.Summary.rejects);
            lab.Restart(SyncClip.Motor,motor:new MotorSession(MotorTask.Intent,false,"preset"));
            var prior=lab.Trial.Motor;
            lab.Restart(SyncClip.Free);
            Assert.True(prior.Gate.Stopped);
            Assert.AreEqual("POSE",lab.Row.intent);
            yield return null;
        }
    }
}
#endif
