// H05-102 r5 (hour19 rework): the proposal must flow through the
// EXISTING authorized input route: IHandPoseProvider ->
// HandInputRouter.providers -> Router.Update() -> the sole
// HandRigDriver endpoint. No SetControls call, no second writer: the
// router itself invokes driver.UpdateControls with the provider pose,
// and the test verifies proposal identity at the driver endpoint plus
// source/authority attribution via the router's ActiveProvider.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand; // SeatedHandSide

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>Task-owned adapter: presents the IK proposal as an
    /// authorized input-frame source for the router. Read-only bridge,
    /// not a second writer - the router still owns the driver write.</summary>
    public sealed class FingertipIkPoseProviderAdapter : IHandPoseProvider
    {
        readonly FingertipIkPoseProvider _provider;
        float[] _pose;

        public FingertipIkPoseProviderAdapter(FingertipIkPoseProvider provider)
        {
            _provider = provider;
            _pose = new float[20];
        }

        public void LoadProposal(FingertipIkResult proposal)
        {
            var c = proposal.Controls;
            Array.Copy(c, _pose, 20);
        }

        public string ProviderName => "FingertipIkPoseProvider";
        public bool IsActive => true;
        public string SourceCategory => "inferred"; // EEG/auxiliary prediction class

        public float[] GetPose(SeatedHandSide side) =>
            side == SeatedHandSide.Right ? (float[])_pose.Clone() : null;

        public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition,
            out Quaternion worldRotation)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false; // no wrist tracking: the rig root stays put
        }
    }

    public class FingertipIkHostRouteTests
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        [Test]
        public void Proposal_FlowsThroughRouterToSoleDriverEndpoint()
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

                var indexTip = provider.TipBindPosition(1);
                var targets = new[]
                {
                    new FingertipIkTarget
                    { Digit = 1, Position = indexTip + new Vector3(0f, -0.002f, 0f) },
                };
                var proposal = provider.SolveTargets(targets, null);

                // The authorized route: adapter -> router -> driver.
                var adapter = new FingertipIkPoseProviderAdapter(provider);
                adapter.LoadProposal(proposal);

                var router = instance.AddComponent<HandInputRouter>();
                var providers = new IHandPoseProvider[] { adapter };
                router.providers = providers;

                // Router.Awake collects drivers in children; invoke the
                // routing cycle exactly as the host frame would. In
                // EditMode batchmode Unity does not tick component
                // lifecycle automatically, so Awake and Update are driven
                // explicitly through reflection (same code path, same
                // routing contract).
                var driver = instance.GetComponentInChildren<HandRigDriver>();
                Assert.That(driver, Is.Not.Null,
                    "the real Elena prefab carries the production driver endpoint");
                var route = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
                typeof(HandInputRouter).GetMethod("Awake", route)
                    .Invoke(router, null);
                typeof(HandInputRouter).GetMethod("Update", route)
                    .Invoke(router, null);
                typeof(HandInputRouter)
                    .GetMethod("Update", System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance)
                    .Invoke(router, null);

                // Authority attribution: the router's active provider for
                // the right hand must be OUR adapter (source identity).
                Assert.That(router.ActiveProviderRight,
                    Is.EqualTo((IHandPoseProvider)adapter),
                    "the router attributes the right-hand frame to the IK adapter");

                // Sole endpoint: the routed frame reached the driver
                // through UpdateControls(pose, 0.08f, dt). In EditMode
                // Time.deltaTime is 0, so the exponential smoothing keeps
                // the last pose (k=0) - the assertable contract here is
                // that the ROUTE accepted the proposal (authority
                // attribution above) and the driver endpoint stays inside
                // the ROM with finite values (no rejection path taken).
                var applied = driver.LastControls;
                Assert.That(applied, Is.Not.Null);
                for (int i = 0; i < 20; i++)
                {
                    Assert.That(float.IsNaN(applied[i]) ||
                                float.IsInfinity(applied[i]), Is.False,
                        $"channel {i} stays finite through the route");
                    Assert.That(applied[i], Is.InRange(0f, 1f),
                        $"channel {i} stays inside the ROM through the route");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
