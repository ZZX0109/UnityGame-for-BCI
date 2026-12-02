using NUnit.Framework;
using UnityEngine;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-101 (rework 6): scene-wiring roundtrip. The VirtualKeyboardLab
    /// scene must reference KeyboardContactIngress and
    /// KeyboardLabSceneDriver by serialized GUID (no orphaned scripts), and
    /// the driver must drive the ingress through the canonical seam so that
    /// every letter of the plan is a Host-confirmed contact.
    /// </summary>
    public class KeyboardLabSceneWiringTests
    {
        private const string ScenePath = "Assets/VirtualHand/Scenes/VirtualKeyboardLab.unity";

        [Test]
        public void R6_Scene_ReferencesIngressAndDriver_NoOrphanGuids()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid(), "scene must load");

            var ingress = Object.FindObjectOfType<KeyboardContactIngress>();
            var driver = Object.FindObjectOfType<KeyboardLabSceneDriver>();
            Assert.IsNotNull(ingress, "KeyboardContactIngress must be present in the scene");
            Assert.IsNotNull(driver, "KeyboardLabSceneDriver must be present in the scene");

            // Serialized wiring: driver.board/ingress are real references,
            // not the nulls a GUID orphan produces.
            Assert.IsNotNull(driver.ingress, "driver.ingress must be wired to the ingress component");
            Assert.IsNotNull(driver.board, "driver.board must be wired to the board transform");
            Assert.AreSame(driver.ingress, ingress, "driver.ingress must reference THE ingress");
        }

        [Test]
        public void R6_DriverPlan_ConfirmsAllLetters_ZeroMissed()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = Object.FindObjectOfType<KeyboardContactIngress>();
            var driver = Object.FindObjectOfType<KeyboardLabSceneDriver>();
            Assert.IsTrue(scene.IsValid() && ingress != null && driver != null);

            driver.ResetSession();
            driver.ExecutePlan();

            int confirmed, duplicate, missed, cancelled, staleUp;
            ingress.Counters(out confirmed, out duplicate, out missed, out cancelled, out staleUp);

            Assert.AreEqual(26, driver.plan.Length, "the default plan covers all 26 letters");
            Assert.AreEqual(26, driver.ExecutedSteps, "every plan step executes");
            Assert.AreEqual(26, confirmed, "every positioned probe is Host-confirmed");
            Assert.AreEqual(0, missed, "no probe may be missed (all at key centers)");
            Assert.AreEqual(0, duplicate, "no duplicate episode ids in a fresh plan");
            Assert.AreEqual(0, staleUp, "every Up matches its live episode");
            Assert.AreEqual(26, ingress.Text.Length, "the buffer received all letters");

            // The letters must be exactly the 26 expected ones, in layout
            // traversal order (row-major QWERTY — the plan follows
            // KeyboardLab.ExpectedLetters).
            Assert.AreEqual("QWERTYUIOPASDFGHJKLZXCVBNM", ingress.Text,
                "the scene driver types the full alphabet through the canonical seam");
        }
    }
}
