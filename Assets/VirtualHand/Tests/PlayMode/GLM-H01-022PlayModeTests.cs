using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Appearance;
using Neuralife.VirtualHand.Body;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H01-022 rework 2: real PlayMode lifecycle over the AUTHORED
    /// FirstPersonFullBody prefab through the existing mode entries
    /// (GameIntegrationAdapter.SetFirstPerson / SetSeated). Proves first
    /// person, third person, seated and standing switches, that a
    /// conflicting binding never re-shows the head, and that external
    /// disable/component-disable recovery works — all on actual
    /// renderer.enabled state with real Unity lifecycle callbacks.
    ///
    /// Honest asset note: the authored asset has Head (x4 SMR), Body (x1),
    /// Clothing (x2) and Shoes (x1) partitions but NO dedicated
    /// hand/wrist/sleeve partitions, so the seated/standing sleeve rule is
    /// exercised via the policy contract and the programmatic EditMode
    /// fixtures (GLM-H01-022Tests); here the Body partition carries the
    /// torso rule and the Head partitions carry the occlusion rule.
    /// </summary>
    public sealed class GLM_H01_022PlayModeTests
    {
        GameObject _prefabInstance;
        GameIntegrationAdapter _adapter;

        [UnitySetUp]
        public System.Collections.IEnumerator SetUp()
        {
            var prefab = Resources.Load<GameObject>("FirstPersonFullBody");
            if (prefab == null)
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab");
            Assert.IsTrue(prefab, "authored FirstPersonFullBody.prefab must exist");

            _prefabInstance = Object.Instantiate(prefab);
            _adapter = _prefabInstance.GetComponentInChildren<GameIntegrationAdapter>(true)
                ?? _prefabInstance.AddComponent<GameIntegrationAdapter>();
            _adapter.WireForTest();
            yield return null;
        }

        [UnityTearDown]
        public System.Collections.IEnumerator TearDown()
        {
            if (_prefabInstance != null)
                Object.Destroy(_prefabInstance);
            yield return null;
        }

        FirstPersonVisibility Visibility()
        {
            var visibility = _prefabInstance.GetComponentInChildren<FirstPersonVisibility>(true);
            Assert.IsTrue(visibility, "authored prefab carries FirstPersonVisibility");
            return visibility;
        }

        [UnityTest]
        public System.Collections.IEnumerator FirstPerson_SeatedAndStanding_ThroughAdapter_RealRendererState()
        {
            var visibility = Visibility();
            var head = FindPartitionRenderer(visibility, "HiddenRenderers", 0);
            var torso = FindPartitionRenderer(visibility, "TorsoRenderers", 0);
            Assert.IsTrue(head && torso, "authored bindings: at least one head and one torso renderer");

            // third person baseline: everything at its authored state
            _adapter.SetFirstPerson(false);
            yield return null;
            bool headAuthored = head.enabled;

            // first person + seated
            _adapter.SetSeated(true);
            _adapter.SetFirstPerson(true);
            yield return null;
            Assert.IsFalse(head.enabled, "first person through the adapter hides the real head renderer");
            Assert.IsTrue(torso.enabled, "the torso partition stays visible in first person");
            Assert.IsTrue(visibility.FirstPersonActive);

            // standing while first person: torso stays visible
            _adapter.SetSeated(false);
            yield return null;
            Assert.IsTrue(torso.enabled, "standing keeps the torso visible");
            Assert.IsFalse(head.enabled, "standing keeps the head occluded");

            // leaving first person restores the authored state exactly (A/B/A)
            _adapter.SetFirstPerson(false);
            yield return null;
            Assert.AreEqual(headAuthored, head.enabled, "head restored to the authored state");
            Assert.IsFalse(visibility.FirstPersonActive);
        }

        /// <summary>
        /// The authored prefab previously bound every Head SMR — the review
        /// conflict scenario (a head renderer also claimed as torso) is
        /// reproduced live by binding it at runtime: hidden must win and
        /// disabling the component must restore.
        /// </summary>
        [UnityTest]
        public System.Collections.IEnumerator ConflictingBinding_HeadNeverReshown_AndDisableRestores()
        {
            var visibility = Visibility();
            var head = FindPartitionRenderer(visibility, "HiddenRenderers", 0);
            bool headAuthored = head.enabled;

            // runtime re-binding: the same renderer now claimed by both rules
            visibility.TorsoRenderers = new Renderer[] { head };

            _adapter.SetFirstPerson(true);
            yield return null;
            Assert.IsFalse(head.enabled, "conflict resolved occlusion-wins: head stays hidden");

            // real lifecycle: disabling the component restores (no double
            // ledger). PlayMode runs the real OnDisable — no ShouldRunBehaviour
            // assertion log is emitted here (that is an EditMode-only guard).
            ((Behaviour)visibility).enabled = false;
            yield return null;
            Assert.AreEqual(headAuthored, head.enabled, "component disable restored the authored state");

            // re-enable: the component RESUMES the still-requested first
            // person (OnEnable contract: re-capture from the restored
            // authored states and re-apply the occlusion)
            ((Behaviour)visibility).enabled = true;
            yield return null;
            Assert.IsFalse(head.enabled, "re-enable resumes the still-requested first person occlusion");
        }

        static Renderer FindPartitionRenderer(FirstPersonVisibility visibility, string field, int index)
        {
            return field == "TorsoRenderers"
                ? VisibleAt(visibility.TorsoRenderers, index)
                : VisibleAt(visibility.HiddenRenderers, index);
        }

        static Renderer VisibleAt(Renderer[] list, int index)
        {
            return list != null && list.Length > index ? list[index] : null;
        }

        /// <summary>
        /// rework 3 (r13): the adapter-driven full edge — disable the
        /// visibility component, issue a first-person request AND pose
        /// switches while disabled (must record only, no renderer writes),
        /// re-enable (applies the pending request exactly once from a
        /// pristine capture), then leave first person: the ORIGINAL authored
        /// renderer states must come back exactly.
        /// </summary>
        [UnityTest]
        public System.Collections.IEnumerator DisabledDuringRequest_RecordsOnly_ThenAppliesOnce_OnEnable()
        {
            var visibility = Visibility();
            var head = FindPartitionRenderer(visibility, "HiddenRenderers", 0);
            var torso = FindPartitionRenderer(visibility, "TorsoRenderers", 0);
            Assert.IsTrue(head && torso);

            bool headAuthored = head.enabled;
            bool torsoAuthored = torso.enabled;

            // disable the component; the adapter entries still work but must
            // NOT write renderers while disabled
            ((Behaviour)visibility).enabled = false;
            yield return null;

            _adapter.SetFirstPerson(true);
            _adapter.SetSeated(true);
            yield return null;
            Assert.AreEqual(headAuthored, head.enabled,
                "disabled: a first-person request writes nothing (head untouched)");
            Assert.AreEqual(torsoAuthored, torso.enabled,
                "disabled: a pose switch writes nothing (torso untouched)");

            // re-enable: the pending request applies EXACTLY ONCE from a
            // pristine capture
            ((Behaviour)visibility).enabled = true;
            yield return null;
            Assert.IsFalse(head.enabled, "re-enable applies the pending first-person request (head hidden)");
            Assert.IsTrue(visibility.FirstPersonActive, "first person is active after resume");

            // leaving first person restores the ORIGINAL authored states —
            // proving OnEnable captured pristine states, not its own writes
            _adapter.SetSeated(false);
            _adapter.SetFirstPerson(false);
            yield return null;
            Assert.AreEqual(headAuthored, head.enabled, "head restored to the authored state");
            Assert.AreEqual(torsoAuthored, torso.enabled, "torso restored to the authored state");
            Assert.IsFalse(visibility.FirstPersonActive);
        }

    }
}
