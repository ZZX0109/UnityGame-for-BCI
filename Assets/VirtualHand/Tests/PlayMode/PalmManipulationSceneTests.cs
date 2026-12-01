#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Manipulation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class PalmManipulationSceneTests
    {
        [UnityTest]
        public IEnumerator ActualElenaScenesReplayRestoreAndResume(
            [Values("PalmTranslationLab", "PalmRotationLab")] string sceneName)
        {
            string scenePath = "Assets/VirtualHand/Experiments/PalmManipulation/" + sceneName + ".unity";
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath,
                new LoadSceneParameters(LoadSceneMode.Additive));
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            var recorder = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PalmManipulationRecorder>())
                .Single();
            var target = recorder.objects.Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere);
            try
            {
                Assert.IsTrue(recorder.playOnStart);
                Assert.IsFalse(scene.GetRootGameObjects().Any(root =>
                    root.GetComponentInChildren<Joint>(true) != null));
                Assert.IsFalse(scene.GetRootGameObjects().Any(root =>
                    root.GetComponentInChildren<VirtualHandHost>(true) != null));
                Assert.AreEqual(2, recorder.handSamplers.Length);
                Assert.IsTrue(recorder.handSamplers.All(sampler =>
                    sampler.skinRenderer.enabled && sampler.skinRenderer.gameObject.activeInHierarchy));
                recorder.enabled = false;
                var baseline = new Pose(target.transform.position, target.transform.rotation);

                for (int cycle = 0; cycle < 2; cycle++)
                {
                    recorder.enabled = true;
                    float deadline = Time.realtimeSinceStartup + 5f;
                    while (PoseIsBaseline(target.transform, baseline) &&
                           Time.realtimeSinceStartup < deadline)
                        yield return null;
                    Assert.IsFalse(PoseIsBaseline(target.transform, baseline),
                        sceneName + " failed to advance in cycle " + cycle);
                    recorder.enabled = false;
                    Assert.IsTrue(PoseIsBaseline(target.transform, baseline),
                        sceneName + " failed to restore the object after stopping replay");
                }
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
        }

        static bool PoseIsBaseline(Transform value, Pose baseline) =>
            Vector3.Distance(value.position, baseline.position) < 1e-5f &&
            PalmRelativePoseSample.GeodesicAngleRad(value.rotation, baseline.rotation) < 1e-4f;
    }
}
#endif
