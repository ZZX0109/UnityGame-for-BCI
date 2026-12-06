#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class CODEXH12005ScenePlayModeTests
    {
        public const string ScenePath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity";

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator IntegratedSceneHasOneSharedHostChainAndSingleDrainPerFrame()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(router.host, Is.Not.Null);
            Assert.That(router.inputRouter, Is.Not.Null);
            Assert.That(router.keyboard, Is.Not.Null);
            Assert.That(router.piano, Is.Not.Null);
            Assert.That(Object.FindObjectsOfType<VirtualHandHost>(true).Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HandInputRouter>(true).Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HandRigDriver>(true).Length, Is.EqualTo(2));
            Assert.That(router.keyboardTargetDescriptors.Length, Is.EqualTo(30));
            Assert.That(router.piano.KeyMap.Count, Is.EqualTo(24));

            int before = router.DrainCalls;
            yield return null;
            Assert.That(router.DrainCalls - before, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HostContactBatchRouter>(true).Length, Is.EqualTo(1));
            Assert.That(router.ActiveObjectByActor.Count, Is.Zero);

            // The scene's software Replay pose source is deliberately not
            // promoted to contact authority while the admin boundary request
            // is open. Record the real scene limitation instead of treating
            // empty host batches as a successful typing/piano trial.
            Assert.That(router.MissingFrameCount, Is.GreaterThan(0));
            Assert.That(router.SubmitAttempts, Is.Zero);
            Assert.That(router.DrainedEventCount, Is.Zero);
            Assert.That(router.keyboard.Text, Is.Empty);
        }
    }
}
#endif
