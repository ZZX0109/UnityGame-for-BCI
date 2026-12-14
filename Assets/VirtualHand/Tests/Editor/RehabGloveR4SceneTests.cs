// Rehab glove module r4 acceptance: the built NeuralifeGloveLab scene
// must wire the real Elena first-person hands to the glove runtime —
// two HandRigDriver instances (left/right), runtime drivers assigned,
// HUD wired, camera present. The scene file is committed; the test
// opens it read-only and closes it without saving. No play-mode, no
// device claim: the scene is a software simulation harness.
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.RehabGlove;
using Neuralife.VirtualHand.RehabGlove.Editor;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR4SceneTests
    {
        Scene _scene;
        bool _opened;

        [OneTimeSetUp]
        public void OpenScene()
        {
            if (System.IO.File.Exists(NeuralifeGloveLabBuilder.ScenePath))
            {
                _scene = EditorSceneManager.OpenScene(
                    NeuralifeGloveLabBuilder.ScenePath,
                    OpenSceneMode.Single);
                _opened = true;
            }
        }

        [OneTimeTearDown]
        public void CloseScene()
        {
            if (_opened && _scene.IsValid())
                EditorSceneManager.CloseScene(_scene, true);
        }

        [Test]
        public void Scene_Exists()
        {
            Assert.IsTrue(System.IO.File.Exists(
                NeuralifeGloveLabBuilder.ScenePath),
                "NeuralifeGloveLab.unity is committed; run the builder " +
                "menu item if it is missing");
        }

        [Test]
        public void Scene_WiresRuntimeToElenaDrivers()
        {
            if (!_opened) Assert.Ignore("scene not built yet");
            Assert.AreEqual("NeuralifeGloveLab", _scene.name);

            var runtime = NeuralifeGloveLabBuilder.FindRuntime(_scene);
            Assert.IsNotNull(runtime, "a GloveRehabRuntime drives the lab");
            Assert.IsNotNull(runtime.leftDriver,
                "the LEFT Elena driver is wired");
            Assert.IsNotNull(runtime.rightDriver,
                "the RIGHT Elena driver is wired");
            Assert.AreNotSame(runtime.leftDriver, runtime.rightDriver,
                "left and right are distinct Elena hands");
            Assert.IsTrue(runtime.leftDriver.IsMirrored,
                "the mirrored driver is the LEFT hand");
            Assert.IsFalse(runtime.rightDriver.IsMirrored);
        }

        [Test]
        public void Scene_HudWired_AndFirstPersonCameraPresent()
        {
            if (!_opened) Assert.Ignore("scene not built yet");
            foreach (var go in _scene.GetRootGameObjects())
            {
                var hud = go.GetComponentInChildren<GloveHud>(true);
                if (hud != null)
                {
                    Assert.IsNotNull(hud.runtime,
                        "the HUD monitors the runtime");
                    break;
                }
            }
            var lab = GameObject.Find("NeuralifeGloveLab");
            Assert.IsNotNull(lab, "the lab root exists");
            var camera = lab.GetComponentInChildren<Camera>(true);
            Assert.IsNotNull(camera, "a first-person camera is present");
            Assert.IsNotNull(GameObject.Find("FirstPersonAnchor"),
                "the first-person anchor is present");
        }
    }
}
