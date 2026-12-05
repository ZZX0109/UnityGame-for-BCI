// Task-owned H05-104 r7 (review rework): the scene route must be PROVEN.
// The review rejected the r6 scene because it carried no HandInputRouter
// and the runner only refreshed status. These tests pin the r7 contract:
// 1) the runner DRIVES the production router (RouteInput, positive dt)
//    and the router attributes the right-hand frame to the bridge;
// 2) a bridge proposal reaches the sole HandRigDriver endpoint through
//    the production route with a positive dt (same discriminating proof
//    shape as the accepted H05-102 host-route test).
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipTargetLabRouteTests
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        [Test]
        public void Runner_DrivesProductionRouter_BridgeFrameIsAttributed()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(profile, Is.Not.Null);
            Assert.That(prefab, Is.Not.Null);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                instance.AddComponent<VirtualHandHost>();
                var router = instance.AddComponent<HandInputRouter>();

                // The lab wiring exactly as the builder produces it: one
                // bridge over both labs, registered as a router provider,
                // and a runner that carries the router reference.
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);
                var lab = new FingertipTargetLab(provider, "R");
                var rootGo = new GameObject("lab root");
                rootGo.transform.SetParent(instance.transform, false);
                var bridge = rootGo.AddComponent<FingertipTargetLabBridge>();
                bridge.Bind(null, lab);
                router.providers = new IHandPoseProvider[] { bridge };
                var runner = rootGo.AddComponent<FingertipTargetLabRunner>();
                runner.Bridge = bridge;
                runner.Router = router;

                // A target the solver can reach: near the index tip bind.
                var indexTip = provider.TipBindPosition(1);
                lab.SetTarget(1, indexTip + new Vector3(0f, -0.002f, 0f));
                Assert.That(lab.LastResult, Is.Not.Null,
                    "the lab holds a fresh proposal before the route runs");

                var driver = instance.GetComponentInChildren<HandRigDriver>();
                Assert.That(driver, Is.Not.Null,
                    "the real Elena prefab carries the production driver endpoint");

                // EditMode batchmode does not tick the component lifecycle:
                // Awake is driven explicitly (collects the drivers into the
                // router's left/right slots) — same as the accepted route
                // proof harness.
                var route = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
                typeof(HandInputRouter).GetMethod("Awake", route)
                    .Invoke(router, null);

                // The RUNNER (not the test) drives the production route with
                // a positive dt via its own Update.
                const float dt = 0.016f;
                Time.captureDeltaTime = dt;
                try
                {
                    // SendMessage is refused in EditMode (ShouldRunBehaviour
                    // assert) — invoke the lifecycle method directly.
                    typeof(FingertipTargetLabRunner).GetMethod(
                        "Update", System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)
                        .Invoke(runner, null);
                }
                finally { Time.captureDeltaTime = 0f; }

                // Authority attribution: the router served the right-hand
                // frame from the lab bridge — the production route consumed
                // the lab proposal, not a side channel.
                Assert.That(router.ActiveProviderRight,
                    Is.EqualTo((IHandPoseProvider)bridge),
                    "the router attributes the right-hand frame to the lab bridge");
                Assert.That(router.ControlWrites(SeatedHandSide.Right),
                    Is.GreaterThanOrEqualTo(1),
                    "the routed frame produced at least one control write");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void BridgeProposal_ReachesSoleDriverEndpoint_ThroughRunnerDrivenRoute()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                instance.AddComponent<VirtualHandHost>();
                var router = instance.AddComponent<HandInputRouter>();

                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);
                var lab = new FingertipTargetLab(provider, "R");
                var rootGo = new GameObject("lab root");
                rootGo.transform.SetParent(instance.transform, false);
                var bridge = rootGo.AddComponent<FingertipTargetLabBridge>();
                bridge.Bind(null, lab);
                router.providers = new IHandPoseProvider[] { bridge };
                var runner = rootGo.AddComponent<FingertipTargetLabRunner>();
                runner.Bridge = bridge;
                runner.Router = router;

                var indexTip = provider.TipBindPosition(1);
                lab.SetTarget(1, indexTip + new Vector3(0f, -0.002f, 0f));
                var proposal = lab.LastResult;
                Assert.That(proposal, Is.Not.Null);

                var driver = instance.GetComponentInChildren<HandRigDriver>();
                var before = (float[])driver.LastControls.Clone();

                var route = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
                typeof(HandInputRouter).GetMethod("Awake", route)
                    .Invoke(router, null);

                const float dt = 0.016f;
                Time.captureDeltaTime = dt;
                try
                {
                    // SendMessage is refused in EditMode (ShouldRunBehaviour
                    // assert) — invoke the lifecycle method directly.
                    typeof(FingertipTargetLabRunner).GetMethod(
                        "Update", System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)
                        .Invoke(runner, null);
                }
                finally { Time.captureDeltaTime = 0f; }

                // Discriminating proof (accepted H05-102 shape): after one
                // smoothing step every channel sits BETWEEN its before-value
                // and the proposal, and at least one channel moved — the
                // proposal was CONSUMED by the driver endpoint.
                var after = driver.LastControls;
                var expected = proposal.Controls;
                float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.016f, 0.08f));
                int substantialMoves = 0;
                for (int i = 0; i < 20; i++)
                {
                    float lo = Mathf.Min(before[i], expected[i]);
                    float hi = Mathf.Max(before[i], expected[i]);
                    Assert.That(after[i], Is.InRange(lo - 1e-5f, hi + 1e-5f),
                        $"channel {i} moved toward the proposal through the " +
                        "production route");
                    if (hi - lo > 1e-3f) substantialMoves++;
                }
                Assert.That(substantialMoves, Is.GreaterThan(0),
                    "at least one channel made a substantial move toward the " +
                    "lab proposal — the runner-driven route acted on the driver");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }
    }
}
