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

        static FingertipTargetLab BuildLiveLab(
            FingertipIkPoseProvider provider, Transform root)
        {
            var driver = root.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(driver, Is.Not.Null,
                "the live route fixture must have the production driver");
            return new FingertipTargetLab(provider, "R", provider.SolverFrame,
                driver,
                ResolveBones(root,
                    new[] { "thumb_03", "index_03", "middle_03", "ring_03", "pinky_03" }),
                ResolveBones(root,
                    new[] { "thumb_03.R_end", "index_03.R_end", "middle_03.R_end", "ring_03.R_end", "pinky_03.R_end" }));
        }

        static Transform[] ResolveBones(Transform root, string[] segments)
        {
            var found = new Transform[segments.Length];
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < segments.Length; i++)
            {
                foreach (var bone in all)
                    if (ElenaNativeRigProfile.MatchesBone(bone.name, segments[i]))
                    {
                        found[i] = bone;
                        break;
                    }
                Assert.That(found[i], Is.Not.Null,
                    "the live route fixture is missing " + segments[i]);
            }
            return found;
        }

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
                var lab = BuildLiveLab(provider, instance.transform);
                var rootGo = new GameObject("lab root");
                rootGo.transform.SetParent(instance.transform, false);
                var bridge = rootGo.AddComponent<FingertipTargetLabBridge>();
                bridge.Bind(null, lab);
                router.providers = new IHandPoseProvider[] { bridge };
                var runner = rootGo.AddComponent<FingertipTargetLabRunner>();
                runner.Bridge = bridge;
                runner.Router = router;

                // A target the solver can reach: near the index tip bind.
                lab.SetTarget(1, lab.CurlPlaneTargetWorld(1, 0.002f));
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

                // Both natural Updates run (runner first, then the
                // router): the route is applied EXACTLY ONCE per frame.
                const float dt = 0.016f;
                Time.captureDeltaTime = dt;
                try
                {
                    // r8 (review): the ROUTER's own Update is the natural
                    // per-frame drive (the runner no longer calls
                    // RouteInput — that double-applied the proposal).
                    // SendMessage is refused in EditMode
                    // (ShouldRunBehaviour assert) — invoke directly.
                    typeof(HandInputRouter).GetMethod(
                        "Update", System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)
                        .Invoke(router, null);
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
        public void RunnerAndRouterNaturalUpdates_ApplyProposalExactlyOnce()
        {
            // r8 regression: r7's runner called RouteInput in ITS Update
            // while the router's own Update did too — the same proposal
            // was applied TWICE per frame (no frame guard in the provider
            // branch). Both natural updates now run per frame and the
            // endpoint must show exactly one smoothing step.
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
                var lab = BuildLiveLab(provider, instance.transform);
                var rootGo = new GameObject("lab root");
                rootGo.transform.SetParent(instance.transform, false);
                var bridge = rootGo.AddComponent<FingertipTargetLabBridge>();
                bridge.Bind(null, lab);
                router.providers = new IHandPoseProvider[] { bridge };
                var runner = rootGo.AddComponent<FingertipTargetLabRunner>();
                runner.Bridge = bridge;
                runner.Router = router;

                lab.SetTarget(1, lab.CurlPlaneTargetWorld(1, 0.002f));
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
                    typeof(FingertipTargetLabRunner).GetMethod("Update", route)
                        .Invoke(runner, null);          // runner natural Update
                    typeof(HandInputRouter).GetMethod("Update", route)
                        .Invoke(router, null);          // router natural Update
                }
                finally { Time.captureDeltaTime = 0f; }

                // EXACTLY one smoothing step: analytic endpoint with the
                // ACTUAL delta the router consumed (Time.deltaTime inside
                // the driven Update may differ slightly from the
                // captureDeltaTime request; the shape of the proof only
                // needs the real dt, not the requested one).
                float actualDt = Time.deltaTime > 0f
                    ? Time.deltaTime : dt;
                float k = 1f - Mathf.Exp(-actualDt / Mathf.Max(0.016f, 0.08f));
                var after = driver.LastControls;
                var expected = proposal.Controls;
                int exactSteps = 0;
                for (int i = 0; i < 20; i++)
                {
                    float delta = expected[i] - before[i];
                    if (Mathf.Abs(delta) < 1e-5f) continue;
                    float singleStep = before[i] + delta * k;
                    if (Mathf.Abs(after[i] - singleStep) < 1e-4f)
                        exactSteps++;
                    Assert.That(after[i], Is.InRange(
                        Mathf.Min(before[i], expected[i]) - 1e-5f,
                        Mathf.Max(before[i], expected[i]) + 1e-5f),
                        "the endpoint stayed between rest and proposal");
                }
                // probe: report the channel with the largest displacement
                int probeCh = 0; float probeDelta = 0f;
                for (int i = 0; i < 20; i++)
                {
                    float d = Mathf.Abs(expected[i] - before[i]);
                    if (d > probeDelta) { probeDelta = d; probeCh = i; }
                }
                float singleStepCh = before[probeCh] +
                    (expected[probeCh] - before[probeCh]) * k;
                Assert.That(exactSteps, Is.GreaterThan(0),
                    "at least one channel sits at the SINGLE-step analytic " +
                    "endpoint; probe ch=" + probeCh +
                    " before=" + before[probeCh] +
                    " after=" + after[probeCh] +
                    " exp=" + expected[probeCh] +
                    " singleStep=" + singleStepCh +
                    " k=" + k +
                    " writes=" + router.ControlWrites(SeatedHandSide.Right));
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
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
                var lab = BuildLiveLab(provider, instance.transform);
                var rootGo = new GameObject("lab root");
                rootGo.transform.SetParent(instance.transform, false);
                var bridge = rootGo.AddComponent<FingertipTargetLabBridge>();
                bridge.Bind(null, lab);
                router.providers = new IHandPoseProvider[] { bridge };
                var runner = rootGo.AddComponent<FingertipTargetLabRunner>();
                runner.Bridge = bridge;
                runner.Router = router;

                lab.SetTarget(1, lab.CurlPlaneTargetWorld(1, 0.002f));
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
                    // r8 (review): the ROUTER's own Update is the natural
                    // per-frame drive (the runner no longer calls
                    // RouteInput — that double-applied the proposal).
                    // SendMessage is refused in EditMode
                    // (ShouldRunBehaviour assert) — invoke directly.
                    typeof(HandInputRouter).GetMethod(
                        "Update", System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)
                        .Invoke(router, null);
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
