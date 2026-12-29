using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Neuralife.G2.Play
{
    public class CarrySceneTests
    {
        [UnityTest] public IEnumerator FixedAndFreeWristSameLanding()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var lab=Object.FindObjectOfType<InspireLab>();
            void Steps(int n){for(int i=0;i<n;i++)lab.Step();}
            foreach(bool free in new[]{false,true,false})
            {
                lab.StartCarry(true,free);
                Steps(32);
                yield return null;
                var wrist=lab.stand.Find("Actual right_hand_base");
                var reference=wrist.localRotation;
                Assert.AreEqual(free,lab.shown.setup.freeReturn);
                Assert.AreEqual(0f,lab.shown.motion.pitchRad);
                lab.CloseLoad();
                Steps(75);
                var end=new Vector3(-.023f,.073f,0);
                lab.HandTarget(end+Vector3.forward*.059f);
                Steps(76);
                Assert.True(lab.shown.motion.grip&&!lab.shown.motion.supported);
                lab.HandTarget(end);
                Steps(64);
                lab.OpenLoad();
                Steps(46);
                var rest=lab.shown.motion.position;
                Assert.Less((rest-end).magnitude,.0002f);
                lab.HandTarget(Vector3.zero);
                Steps(70);
                yield return null;
                yield return null;
                var m=lab.shown.motion;
                Assert.True(m.supported&&!m.grip&&WrapReturnCheck.Measure(lab.shown).Blocked);
                Assert.Less((m.position-rest).magnitude,.0002f);
                Assert.That(Quaternion.Angle(reference,wrist.localRotation),
                    Is.EqualTo(Mathf.Abs(m.pitchRad)*Mathf.Rad2Deg).Within(.05f));
                if(free)Assert.Less(m.hand.magnitude,.00015f);
                else Assert.Greater(m.hand.magnitude,.01f);
                TestContext.WriteLine($"free={free} errorM={m.hand.magnitude:R} pitchRad={m.pitchRad:R}");
            }
        }

        [UnityTest] public IEnumerator WrapLandingMap(){
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var lab=Object.FindObjectOfType<InspireLab>();
            void Steps(int n){for(int i=0;i<n;i++)lab.Step();}
            foreach(float end in new[]{.073f,.09f,.1f,.12f,.15f}){
                lab.StartCarry(true);Steps(32);lab.CloseLoad();Steps(75);
                var p=new Vector3(-.023f,end,0);
                lab.HandTarget(p+Vector3.forward*.059f);Steps(106);
                bool lifted=lab.shown.motion.grip&&!lab.shown.motion.supported;
                lab.HandTarget(p);Steps(84);
                bool landed=lab.shown.motion.supported&&lab.shown.motion.grip;
                lab.OpenLoad();Steps(46);
                bool released=!lab.shown.motion.grip&&lab.shown.motion.supported;
                lab.HandTarget(Vector3.zero);Steps(116);
                var m=lab.shown.motion;
                bool ok=lifted&&landed&&released&&m.supported&&!m.grip&&m.hand.magnitude<.00015f&&(m.position-p).magnitude<.0002f;
                TestContext.WriteLine(System.FormattableString.Invariant($"wrap-map y={end} lift={lifted} land={landed} release={released} wrist={m.hand.magnitude} error={(m.position-p).magnitude} success={ok}"));
                Assert.IsTrue(Retarget.Finite(m.position));
                yield return null;
            }
        }

        [UnityTest]public IEnumerator IndependentLoadPosePauseLandingAndReturn()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var lab=Object.FindObjectOfType<InspireLab>();
            lab.stand.SetPositionAndRotation(new Vector3(.1f,-.12f,.66f),Quaternion.Euler(0,32,0));
            foreach(var scenario in new[]{"two","three","wrap"})
            {
                bool wrap=scenario=="wrap";
                lab.StartCarry(wrap);
                var obj=lab.stand.Find(wrap?"Cylinder":"Cube");
                var wrist=lab.stand.Find("Actual right_hand_base");
                var floor=lab.stand.Find("Landing surface");
                void Steps(int n){for(int i=0;i<n;i++)lab.Step();}
                Steps(32);yield return null;yield return null;
                Assert.True(floor.gameObject.activeSelf&&obj.gameObject.activeSelf);
                var start=obj.localPosition;var basePose=wrist.localPosition;
                var floorPose=floor.localPosition;
                lab.CloseLoad(scenario=="two");Steps(75);
                Assert.True(lab.shown.motion.grip,scenario);
                Assert.True(lab.shown.motion.supported);
                var goal=new Vector3(-.023f,.073f,.059f);
                lab.HandTarget(goal);
                yield return null;yield return null;
                Assert.AreEqual(start,obj.localPosition,"Pause did not isolate the pending command");
                Steps(76);yield return null;yield return null;
                Assert.True(lab.shown.motion.grip);
                Assert.False(lab.shown.motion.supported);
                Assert.Less((obj.localPosition-start-FK.World(goal)).magnitude,.00015f,scenario);
                Assert.Less((wrist.localPosition-basePose-FK.World(goal)).magnitude,.00015f);
                Assert.AreEqual(floorPose,floor.localPosition);
                Assert.AreSame(lab.stand,obj.parent);
                lab.HandTarget(new Vector3(goal.x,goal.y,0));
                Steps(64);yield return null;yield return null;
                Assert.True(lab.shown.motion.supported&&lab.shown.motion.grip);
                lab.OpenLoad();Steps(46);
                Assert.False(lab.shown.motion.grip);
                lab.HandTarget(Vector3.zero);Steps(70);yield return null;yield return null;
                Assert.Less((wrist.localPosition-basePose).magnitude,.00015f);
                Assert.Less((obj.localPosition-start-FK.World(new Vector3(goal.x,goal.y,0))).magnitude,.0002f,
                    "Released body followed the returning hand");
            }
            lab.Switch(Feed.Points);yield return null;yield return null;
            Assert.False(lab.stand.Find("Landing surface").gameObject.activeSelf);
            Assert.False(lab.shown.setup.movable);
        }
    }
}
