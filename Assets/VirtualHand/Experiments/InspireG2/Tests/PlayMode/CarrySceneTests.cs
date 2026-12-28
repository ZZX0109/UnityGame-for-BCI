using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Neuralife.G2.Play
{
    public class CarrySceneTests
    {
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
