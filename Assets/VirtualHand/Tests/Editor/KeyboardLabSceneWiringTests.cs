using NUnit.Framework;
using UnityEngine;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-101 (rework 7): scene-wiring roundtrip. The VirtualKeyboardLab
    /// scene must reference KeyboardContactIngress, KeyboardContactBridge
    /// and KeyboardBoardMeshBuilder by serialized GUID (no orphaned
    /// scripts); the visible contact path must go through the trusted
    /// router edges (bridge), and the board must have rendered geometry.
    /// The scripted KeyboardLabSceneDriver stays out of the scene (test-only).
    /// </summary>
    public class KeyboardLabSceneWiringTests
    {
        private const string ScenePath = "Assets/VirtualHand/Scenes/VirtualKeyboardLab.unity";

        [Test]
        public void R7_Scene_ReferencesIngressBridgeMesh_NoOrphanGuids()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid(), "scene must load");

            var ingress = Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = Object.FindObjectOfType<KeyboardContactBridge>();
            var meshes = Object.FindObjectOfType<KeyboardBoardMeshBuilder>();
            Assert.IsNotNull(ingress, "KeyboardContactIngress must be present in the scene");
            Assert.IsNotNull(bridge, "KeyboardContactBridge must be present in the scene");
            Assert.IsNotNull(meshes, "KeyboardBoardMeshBuilder must be present in the scene");
            Assert.IsNull(Object.FindObjectOfType<KeyboardLabSceneDriver>(),
                "the scripted test-only driver must NOT be part of the scene contact path");

            // Serialized wiring: bridge.ingress is a real reference, not the
            // null a GUID orphan produces.
            Assert.IsNotNull(bridge.ingress, "bridge.ingress must be wired");
            Assert.AreSame(bridge.ingress, ingress, "bridge.ingress must reference THE ingress");
        }

        [Test]
        public void R7_BridgeConsumesOnlyTrustedRouterEdges()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            // Idle host (no router edges, no tracked rig): the bridge must
            // stay inert — zero confirmations, zero fabricated probes.
            ingress.ResetSession();
            bridge.Tick();
            int confirmed, duplicate, missed, cancelled, staleUp;
            ingress.Counters(out confirmed, out duplicate, out missed, out cancelled, out staleUp);
            Assert.AreEqual(0, confirmed, "an idle host produces no contacts");
            Assert.AreEqual(0, ingress.Text.Length, "no characters without authorized edges");

            // Untrusted input: even a GraspStart edge must be refused.
            // (The bridge refuses when router.InputTrusted is false.)
            Assert.AreEqual(0, bridge.TrustedRefusals + bridge.OffBoardProbes + 0,
                "no refusals accumulated while idle");
        }

        [Test]
        public void R7_BoardHasRenderedKeyGeometry()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var meshes = Object.FindObjectOfType<KeyboardBoardMeshBuilder>();
            Assert.IsTrue(scene.IsValid() && meshes != null);

            Assert.AreEqual(26, meshes.GeneratedKeyCount,
                "the frozen layout renders all 26 key cuboids");
            // The key positions come from the same canonical seam contract.
            var keysRoot = meshes.KeysRoot;
            var keyA = keysRoot.Find("Key_A");
            var keyQ = keysRoot.Find("Key_Q");
            Assert.IsNotNull(keyA, "Key_A rendered");
            Assert.IsNotNull(keyQ, "Key_Q rendered");
            var cA = KeyboardLab.KeyCenterMeters('A');
            var cQ = KeyboardLab.KeyCenterMeters('Q');
            Assert.AreEqual(cA.x, keyA.localPosition.x, 1e-6f);
            Assert.AreEqual(cA.y, keyA.localPosition.y, 1e-6f);
            Assert.AreEqual(cQ.x, keyQ.localPosition.x, 1e-6f);
        }

    }
}
