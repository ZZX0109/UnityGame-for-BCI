using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Neuralife.G2.Play
{
    public class DexteritySceneTests
    {
        [UnityTest] public IEnumerator FixedWorldWristAndIndependentRigidObjects()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var lab=Object.FindObjectOfType<InspireLab>();
            lab.stand.SetPositionAndRotation(new Vector3(.073f,-.07f,.38f),Quaternion.Euler(-8,12,23));
            void Run(int n){for(int i=0;i<n;i++)lab.Step();}
            var hand=lab.stand.Find("Actual right_hand_base");
            var finger=lab.stand.Find("Actual right_index_force_sensor");
            foreach(var mode in new[]{Arena.Palm,Arena.PalmDrum,Arena.PalmBox})
            {
                lab.StartArena(mode);Run(36);yield return null;yield return null;
                var obj=lab.stand.Find("Rigid experiment/Primary");
                Assert.IsNotNull(obj);Assert.False(obj.IsChildOf(hand));
                var wrist=hand.position;var rotation=hand.rotation;
                var p=obj.position;var q=obj.rotation;var fingerPos=finger.position;
                lab.SetFingerGoal(5.3f,0);yield return null;yield return null;
                Assert.AreEqual(p,obj.position,"paused");
                Run(72);yield return null;yield return null;
                Assert.Greater(Vector3.Dot(obj.position-p,lab.stand.right),.0046f);
                Assert.Greater((finger.position-fingerPos).magnitude,.004f);
                Assert.Less(Quaternion.Angle(q,obj.rotation),2);
                Assert.AreEqual(7,lab.shown.solid.mask);
                lab.SetFingerGoal(-1.75f,-16);Run(89);yield return null;yield return null;
                Assert.Less(Vector3.Dot(obj.position-p,lab.stand.right),-.001f);
                Assert.Greater(Quaternion.Angle(q,obj.rotation),13);
                Assert.AreEqual(7,lab.shown.solid.mask);
                Assert.Less((hand.position-wrist).magnitude,1e-6f);
                Assert.Less(Quaternion.Angle(rotation,hand.rotation),.05f);
                Assert.Less((obj.localPosition-FK.World(lab.shown.solid.item.p)).magnitude,1e-6f);
                Assert.Less(Quaternion.Angle(obj.localRotation,FK.World(lab.shown.solid.item.q)),.06f);
                Assert.False(lab.shown.solid.ground);
            }
            lab.StartArena(Arena.Impact);Run(45);yield return null;yield return null;
            Assert.False(hand.gameObject.activeSelf);
            Assert.IsNotNull(lab.stand.Find("Rigid experiment/Secondary"));
            Assert.Greater(lab.shown.solid.other.p.y,.05f);
            lab.StartCarry();Run(4);yield return null;yield return null;
            Assert.True(hand.gameObject.activeSelf);
            Assert.False(lab.stand.Find("Rigid experiment").gameObject.activeSelf);
            Assert.AreEqual(3,lab.shown.version);
            lab.Switch(Feed.Points);Run(2);Assert.AreEqual(2,lab.shown.version);
        }
    }
}
