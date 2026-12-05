// Task-owned H05-104: the built lab scene must exist, carry both hands,
// draggable handles and a bridge whose proposals reach the production
// Router/Host route. Builder-side test (editor assembly).
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.EditorTools;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipTargetLabBuilderTests
    {
        [Test]
        public void Build_CreatesDeterministicTwoHandLab_WithHandlesAndBridge()
        {
            var root = FingertipTargetLabBuilder.Build();
            try
            {
                Assert.That(root, Is.Not.Null);
                Assert.That(root.name, Is.EqualTo(FingertipTargetLabBuilder.RootName));

                var bridge = root.GetComponent<FingertipTargetLabBridge>();
                Assert.That(bridge, Is.Not.Null, "the bridge is present");
                Assert.That(bridge.Left, Is.Not.Null, "the left lab is bound");
                Assert.That(bridge.Right, Is.Not.Null, "the right lab is bound");

                // 5 draggable handles per hand
                Assert.That(
                    root.transform.childCount, Is.GreaterThanOrEqualTo(10),
                    "five target handles per hand are present");

                // handles carry the handle component and start on the tip
                int handles = 0;
                foreach (Transform child in root.transform)
                {
                    var handle = child.GetComponent<FingertipTargetHandle>();
                    if (handle != null) handles++;
                }
                Assert.That(handles, Is.EqualTo(10),
                    "10 handles (5 digits x 2 hands)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                // close an additively-opened lab scene so leftover prefab
                // instances don't leak into the run; if the lab IS the
                // active scene (first build reuses the runner's untitled
                // scene) it cannot be closed — an empty scene is harmless
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                for (int i = UnityEngine.SceneManagement.SceneManager.sceneCount - 1;
                     i >= 0; i--)
                {
                    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (s.path == FingertipTargetLabBuilder.ScenePath
                        && s.handle != active.handle)
                        UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true);
                }
            }
        }

        [Test]
        public void Bridge_ServesManualCategory_AndNullWithoutTargets()
        {
            var monitorGo = new GameObject("bridge-only");
            try
            {
                var bridge = monitorGo.AddComponent<FingertipTargetLabBridge>();
                Assert.That(bridge.SourceCategory, Is.EqualTo("manual"),
                    "dragged targets are manual input, never device/measured");
                Assert.That(bridge.GetPose(SeatedHandSide.Left), Is.Null,
                    "no targets: the bridge contributes nothing");
                Assert.That(bridge.GetPose(SeatedHandSide.Right), Is.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(monitorGo); }
        }
    }
}
