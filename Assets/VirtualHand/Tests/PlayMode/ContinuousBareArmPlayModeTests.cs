#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Reflection;
using System.Collections;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class ContinuousBareArmPlayModeTests
    {
        [UnityTest]
        public IEnumerator RealHandPrefabBareArmsUpdateSmoothlyAndHideWhenLost()
        {
            GameObject handPrefab = ContinuousBareArmStreetHostAssembler.FindActualHandPrefab();
            Assert.IsNotNull(handPrefab, "A prefab containing FirstPersonWrist is required.");
            Material skin = ContinuousBareArmStreetHostAssembler.FindSkinMaterial(handPrefab);
            Assert.IsNotNull(skin, "The Elena skin material is required.");

            ContinuousBareArmStreetHostAssembler.Host host =
                ContinuousBareArmStreetHostAssembler.CreateIsolatedStreetHost(handPrefab, skin);
            try
            {
                Vector3 leftHandPosition = host.leftHandVisual.transform.position;
                Vector3 rightHandPosition = host.rightHandVisual.transform.position;
                host.leftShoulder.position = new Vector3(-0.18f, 0.12f, 0f);
                host.leftElbow.position = new Vector3(-0.36f, -0.08f, 0.04f);
                host.leftWrist.position = new Vector3(-0.44f, -0.27f, 0.07f);
                host.rightShoulder.position = new Vector3(0.18f, 0.12f, 0f);
                host.rightElbow.position = new Vector3(0.36f, -0.08f, 0.04f);
                host.rightWrist.position = new Vector3(0.44f, -0.27f, 0.07f);

                SetArmState(host.preview, true, true);
                SetArmState(host.preview, false, true);
                host.arm.Refresh();
                yield return null;

                Assert.IsTrue(host.arm.LeftRenderer.enabled);
                Assert.IsTrue(host.arm.RightRenderer.enabled);
                Mesh originalLeftMesh = host.arm.LeftMesh;
                Assert.IsNotNull(originalLeftMesh);
                Vector3[] before = originalLeftMesh.vertices;
                int meshId = originalLeftMesh.GetInstanceID();

                host.leftElbow.position += new Vector3(-0.035f, 0.015f, 0.06f);
                host.arm.Refresh();
                yield return null;

                Assert.AreEqual(meshId, host.arm.LeftMesh.GetInstanceID(), "Refresh should reuse the generated mesh.");
                Vector3[] after = host.arm.LeftMesh.vertices;
                bool changed = false;
                for (int i = 0; i < before.Length; i++)
                {
                    if ((after[i] - before[i]).sqrMagnitude > 0.0000001f)
                    {
                        changed = true;
                        break;
                    }
                }
                Assert.IsTrue(changed, "Moving the elbow should deform the continuous bare-arm mesh.");
                Assert.AreEqual(leftHandPosition, host.leftHandVisual.transform.position,
                    "The bare-arm mesh must not move the left hand prefab.");
                Assert.AreEqual(rightHandPosition, host.rightHandVisual.transform.position,
                    "The bare-arm mesh must not move the right hand prefab.");

                SetArmState(host.preview, true, false);
                host.arm.Refresh();
                Assert.IsFalse(host.arm.LeftRenderer.enabled, "A lost arm should hide its bare-arm mesh.");
                Assert.IsTrue(host.arm.RightRenderer.enabled, "The other arm should remain visible.");
            }
            finally
            {
                if (host.root) Object.Destroy(host.root);
            }
            yield return null;
        }

        private static void SetArmState(SeatedArmPreview preview, bool left, bool visible)
        {
            string property = left ? "<LeftArm>k__BackingField" : "<RightArm>k__BackingField";
            FieldInfo backingField = typeof(SeatedArmPreview).GetField(property,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(backingField, "SeatedArmPreview arm-state backing field was not found.");
            ControllerHandPair.PoseSource source = visible
                ? ControllerHandPair.PoseSource.Controller
                : ControllerHandPair.PoseSource.Hidden;
            SeatedArmPreview.ArmState state = new SeatedArmPreview.ArmState
            {
                visible = visible,
                source = source,
                isMirrored = false,
                reachStatus = visible ? SeatedArmReachStatus.Reachable : SeatedArmReachStatus.InvalidMeasurements
            };
            backingField.SetValue(preview, state);
        }
    }
}
#endif
