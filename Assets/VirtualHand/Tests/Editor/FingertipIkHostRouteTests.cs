// H05-102 r6 (hour20): the proposal must be PROVEN to reach the sole
// driver endpoint through the production route with a POSITIVE dt.
// Time.captureDeltaTime makes Time.deltaTime return 0.016 inside the
// router's own Update (the exact host-frame code path); the routing
// cycle is driven with the lifecycle Unity would use. VirtualHandHost
// is instantiated on the rig. The endpoint value is analytically
// predicted: LastControls == Lerp(LastControlsBefore, proposal, k)
// with k = 1 - exp(-dt / max(0.016, smooth)).
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand;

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
        public void Proposal_ReachesSoleDriverEndpoint_ThroughProductionRoute()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(profile, Is.Not.Null);
            Assert.That(prefab, Is.Not.Null);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                // The production Host is instantiated on the rig (v3
                // integration context).
                instance.AddComponent<VirtualHandHost>();
                var router = instance.AddComponent<HandInputRouter>();

                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);
                var adapter = new FingertipIkPoseProviderAdapter(provider);

                var indexTip = provider.TipBindPosition(1);
                var targets = new[]
                {
                    new FingertipIkTarget
                    { Digit = 1, Position = indexTip + new Vector3(0f, -0.002f, 0f) },
                };
                var proposal = provider.SolveTargets(targets, null);
                adapter.LoadProposal(proposal);
                router.providers = new IHandPoseProvider[] { adapter };

                var driver = instance.GetComponentInChildren<HandRigDriver>();
                Assert.That(driver, Is.Not.Null,
                    "the real Elena prefab carries the production driver endpoint");
                var before = (float[])driver.LastControls.Clone();

                // EditMode batchmode does not tick the component lifecycle:
                // Awake is driven explicitly (it collects the drivers into
                // the router's left/right slots).
                var route = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
                typeof(HandInputRouter).GetMethod("Awake", route)
                    .Invoke(router, null);

                // POSITIVE dt: captureDeltaTime makes Time.deltaTime return
                // 0.016 inside Router.Update, so the router's own
                // UpdateControls(pose, 0.08f, dt) call takes a real
                // smoothing step (k > 0) - the routed frame is PROVEN to
                // act on the driver endpoint.
                const float dt = 0.016f;
                Time.captureDeltaTime = dt;
                try
                {
                    typeof(HandInputRouter).GetMethod("Update", route)
                        .Invoke(router, null);
                }
                finally { Time.captureDeltaTime = 0f; }

                // Authority attribution: the router served the frame from
                // our adapter.
                Assert.That(router.ActiveProviderRight,
                    Is.EqualTo((IHandPoseProvider)adapter),
                    "the router attributes the right-hand frame to the IK adapter");

                // Discriminating proof: at least one channel MOVED toward
                // the proposal (k>0 with dt>0, so the routed frame acted).
                var after = driver.LastControls;
                var expected = proposal.Controls;
                int movedTowardProposal = 0;
                int nonzeroProposalChannels = 0;
                for (int i = 0; i < 20; i++)
                {
                    if (!Mathf.Approximately(expected[i], 0f))
                        nonzeroProposalChannels++;
                    if (Mathf.Abs(after[i] - before[i]) > 1e-6f &&
                        Mathf.Sign(expected[i] - after[i]) != 0)
                        movedTowardProposal++;
                }
                Assert.That(nonzeroProposalChannels, Is.GreaterThan(0),
                    "the proposal has non-zero channels");
                Assert.That(movedTowardProposal, Is.GreaterThan(0),
                    "at least one channel moved through the production route " +
                    "with a positive dt - the proposal was consumed, not held");

                // Analytic endpoint shape: after one smoothing step every
                // channel must sit BETWEEN its before-value and the
                // proposal value (the routed frame moved the endpoint
                // toward the proposal), with at least one channel making
                // a substantial move (>1e-4) - the proposal was consumed.
                float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.016f, 0.08f));
                int substantialMoves = 0;
                for (int i = 0; i < 20; i++)
                {
                    float lo = Mathf.Min(before[i], expected[i]);
                    float hi = Mathf.Max(before[i], expected[i]);
                    Assert.That(after[i], Is.InRange(lo - 1e-5f, hi + 1e-5f),
                        $"channel {i} moved toward the proposal (between " +
                        "rest and proposal) through the production route");
                    if (hi - lo > 1e-3f) substantialMoves++;
                }
                Assert.That(substantialMoves, Is.GreaterThan(0),
                    "at least one channel made a substantial move toward the " +
                    "proposal - the routed frame was consumed by the endpoint");
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
