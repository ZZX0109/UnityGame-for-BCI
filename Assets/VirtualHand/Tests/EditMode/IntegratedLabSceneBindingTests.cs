// GLM-H17-114 r2 (review): EditMode gate for the SAVED scene file —
// EditorSceneManager.OpenScene is legal here, and the serialized bindings
// (orchestrator fields, keyboard board, region markers) are asserted
// against the committed IntegratedHandCapabilityLab.unity.
using NUnit.Framework;
using UnityEngine;
using UnityEditor.SceneManagement;

using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    public class IntegratedLabSceneBindingTests
    {
        [Test]
        public void SavedScene_BindsOrchestratorKeyboardAndMarkers()
        {
            
            var scene = EditorSceneManager.OpenScene(
                "Assets/VirtualHand/Scenes/Diagnostics/IntegratedHandCapabilityLab.unity",
                OpenSceneMode.Single);
            Assert.That(scene.IsValid(), Is.True, "the saved scene opens");
            var lab = Object.FindObjectOfType<IntegratedHandCapabilityLab>();
            Assert.That(lab, Is.Not.Null,
                "the committed scene carries the orchestrator");
            Assert.That(lab.host, Is.Not.Null,
                "the orchestrator references the ONE host");
            Assert.That(lab.inputRouter, Is.Not.Null,
                "the orchestrator references the router backing that host");
            Assert.That(lab.keyboardIngress, Is.Not.Null,
                "the keyboard ingress is wired");
            Assert.That(lab.keyboardBoard, Is.Not.Null,
                "the canonical keyboard board is wired");
            Assert.That(lab.regionEventMarkers, Is.Not.Null);
            Assert.That(lab.regionEventMarkers.Length, Is.EqualTo(16),
                "2 hands x 8 region slots bound in the saved scene");
            foreach (var marker in lab.regionEventMarkers)
            {
                Assert.That(marker, Is.Not.Null);
                Assert.That(marker.gameObject.activeSelf, Is.False,
                    "markers start dark; only confirmed events light them");
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
        }
    }
}
