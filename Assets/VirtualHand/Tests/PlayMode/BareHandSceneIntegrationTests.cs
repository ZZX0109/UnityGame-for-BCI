#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class BareHandSceneIntegrationTests
    {
        [UnityTest] public IEnumerator LiveHands() => Load("BareHandFreedomLab", false, false);
        [UnityTest] public IEnumerator FullArms() => Load("BareHandDualArmsLab", true, false);
        [UnityTest] public IEnumerator CupObserver() => Load("BareHandContactCheck", true, true);

        static IEnumerator Load(string name, bool arms, bool cup)
        {
            string path = $"Assets/VirtualHand/Experiments/BareHandFreedom/{name}.unity";
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(path,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var scene = SceneManager.GetActiveScene();
            Assert.AreEqual(path, scene.path);
            var scripts = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true)).ToArray();
            Assert.IsFalse(scripts.Any(s => !s), "Missing script in " + path);
            var lab = scripts.OfType<BareHandFreedomLab>().Single();
            Assert.IsTrue(lab.isActiveAndEnabled);
            Assert.AreSame(scripts.OfType<BareHandTrackingSource>().Single(), lab.source);
            Assert.IsTrue(lab.source.isActiveAndEnabled);
            Assert.IsTrue(Camera.main && Camera.main.isActiveAndEnabled);
            Assert.AreEqual(arms, lab.dualArms && lab.dualArms.isActiveAndEnabled);
            if (!arms)
            {
                Assert.IsTrue(lab.leftHandSkin && lab.rightHandSkin);
                Assert.AreNotSame(lab.leftHandSkin, lab.rightHandSkin);
            }

            var observer = scripts.OfType<BareHandContactCheck>().SingleOrDefault();
            Assert.AreEqual(cup, observer && observer.isActiveAndEnabled);
            if (!cup) yield break;
            Assert.AreSame(lab, observer.lab);
            Assert.IsTrue(observer.cup.IsChildOf(observer.space));
            Assert.IsNull(observer.cup.GetComponentInChildren<Rigidbody>());
            Assert.AreEqual(33, observer.cup.GetComponentsInChildren<Collider>().Length);
            observer.showSkeletons = true;
            yield return null;
        }
    }
}
#endif
