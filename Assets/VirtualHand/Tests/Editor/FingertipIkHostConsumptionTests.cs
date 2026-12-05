// H05-102 r4 (hour19): the v3 spec requires the provider's proposal to be
// consumable through the EXISTING production path. This harness drives
// FingertipIkPoseProvider -> HandRigDriver.SetControls (the accepted
// writer entry) on the real Elena prefab and asserts the proposal is
// accepted verbatim (LastControls == proposal, no rejection, finite
// outputs). No second writer is introduced: SetControls is the only
// production entry exercised.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipIkHostConsumptionTests
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        [Test]
        public void ProviderProposal_IsConsumedByProductionSetControls()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(profile, Is.Not.Null);
            Assert.That(prefab, Is.Not.Null);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);
                var driver = instance.GetComponent<HandRigDriver>();
                Assert.That(driver, Is.Not.Null,
                    "the real Elena prefab carries the production HandRigDriver");
                driver.enabled = false; // harness drives the entry directly

                var indexTip = provider.TipBindPosition(1);
                var targets = new[]
                {
                    new FingertipIkTarget
                    { Digit = 1, Position = indexTip + new Vector3(0f, -0.002f, 0f) },
                };
                var proposal = provider.SolveTargets(targets, null);
                var controls = proposal.Controls;
                Assert.That(controls.Length, Is.EqualTo(20));

                // The authorized consumption path: SetControls either
                // accepts (LastControls == proposal) or rejects with a
                // warning and leaves LastControls untouched. A proposal
                // inside the ROM MUST be accepted.
                driver.SetControls(controls);
                var applied = driver.LastControls;
                Assert.That(applied, Is.Not.Null,
                    "the production driver accepted the proposal frame");
                for (int i = 0; i < 20; i++)
                    Assert.That(applied[i], Is.EqualTo(controls[i]).Within(1e-6f),
                        $"channel {i}: production LastControls == proposal " +
                        "(proposal consumed through the authorized path)");

                // Repeat through the smoothing entry to cover the other
                // public writer without introducing a second path.
                driver.UpdateControls(controls, 0.05f, 0.016f);
                var smoothed = driver.LastControls;
                for (int i = 0; i < 20; i++)
                    Assert.That(float.IsNaN(smoothed[i]) ||
                                float.IsInfinity(smoothed[i]), Is.False,
                        $"channel {i} stays finite after UpdateControls");
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
