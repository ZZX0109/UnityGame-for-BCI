using Neuralife.VirtualHand.Diagnostics;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor.Tests
{
    public sealed class HandJointLabSceneBuilderTests
    {
        [Test]
        public void BuiltScene_WiresBothRealHandsCameraLightingAndDisplay()
        {
            HandJointLabSceneBuilder.BuildScene();
            var scene = EditorSceneManager.OpenScene(
                HandJointLabSceneBuilder.ScenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid());

            var lab = Object.FindObjectOfType<HandJointLab>();
            var display = Object.FindObjectOfType<HandJointLabDisplay>();
            var camera = Object.FindObjectOfType<Camera>();
            var orbit = Object.FindObjectOfType<HandJointLabOrbitCamera>();
            Assert.IsNotNull(lab);
            Assert.IsNotNull(lab.leftDriver);
            Assert.IsNotNull(lab.rightDriver);
            Assert.AreNotSame(lab.leftDriver, lab.rightDriver);
            Assert.AreEqual("ElenaHand_L", lab.leftDriver.transform.root.name);
            Assert.AreEqual("ElenaHand_R", lab.rightDriver.transform.root.name);
            Assert.IsNotNull(display);
            Assert.AreSame(lab, display.lab);
            Assert.IsNotNull(camera);
            Assert.IsNotNull(orbit);
            Assert.AreSame(orbit, display.orbitCamera);
            Assert.GreaterOrEqual(Object.FindObjectsOfType<Light>().Length, 2);
        }
    }
}
