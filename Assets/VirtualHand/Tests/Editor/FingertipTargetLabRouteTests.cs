// Neuralife A4: the target lab must publish through the same Host-authorized
// software-frame seam as other manual/replay modes. The IK bridge is not a
// Router provider and never writes a rig transform.
using System;
using System.Reflection;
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
        const string SourceId = FingertipTargetLabRunner.AuthorizedSourceId;
        static readonly BindingFlags InstanceMethod =
            BindingFlags.NonPublic | BindingFlags.Instance;

        sealed class Harness : IDisposable
        {
            public GameObject Root;
            public HandInputRouter Router;
            public VirtualHandHost Host;
            public FingertipTargetLabBridge Bridge;
            public FingertipTargetLabRunner Runner;
            public FingertipTargetLab Lab;
            public FingertipIkPoseProvider Provider;
            public HandRigDriver Driver;

            public void Tick()
            {
                float oldCaptureDelta = Time.captureDeltaTime;
                Time.captureDeltaTime = 0.016f;
                try
                {
                    typeof(FingertipTargetLabRunner).GetMethod("Update", InstanceMethod)
                        .Invoke(Runner, null);
                    typeof(HandInputRouter).GetMethod("Update", InstanceMethod)
                        .Invoke(Router, null);
                }
                finally
                {
                    Time.captureDeltaTime = oldCaptureDelta;
                }
            }

            public void Dispose()
            {
                if (Root != null)
                    UnityEngine.Object.DestroyImmediate(Root);
            }
        }

        static Harness CreateHarness()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(profile, Is.Not.Null);
            Assert.That(prefab, Is.Not.Null);

            var harness = new Harness
            {
                Root = (GameObject)UnityEngine.Object.Instantiate(prefab),
            };
            harness.Root.name = "Authorized fingertip lab harness";
            harness.Router = harness.Root.AddComponent<HandInputRouter>();
            harness.Host = harness.Root.AddComponent<VirtualHandHost>();
            harness.Host.inputRouter = harness.Router;
            harness.Provider = FingertipIkPoseProvider.BuildFromProfile(
                profile, harness.Root.transform, "R", null);
            harness.Lab = new FingertipTargetLab(
                harness.Provider, "R", harness.Provider.SolverFrame);
            harness.Bridge = harness.Root.AddComponent<FingertipTargetLabBridge>();
            harness.Bridge.Bind(null, harness.Lab);
            harness.Runner = harness.Root.AddComponent<FingertipTargetLabRunner>();
            harness.Runner.Bridge = harness.Bridge;
            harness.Runner.Router = harness.Router;
            harness.Runner.Host = harness.Host;
            harness.Driver = harness.Root.GetComponentInChildren<HandRigDriver>();
            Assert.That(harness.Driver, Is.Not.Null,
                "the real Elena prefab supplies the single write endpoint");

            // EditMode does not tick component lifecycle consistently.
            harness.Host.inputRouter = harness.Router;
            typeof(HandInputRouter).GetMethod("Awake", InstanceMethod)
                .Invoke(harness.Router, null);
            typeof(VirtualHandHost).GetMethod("Awake", InstanceMethod)
                .Invoke(harness.Host, null);
            typeof(FingertipTargetLabRunner).GetMethod("Awake", InstanceMethod)
                .Invoke(harness.Runner, null);
            return harness;
        }

        static AuthorizedHandInputLaneSnapshot ManualLane(
            AuthorizedHandInputSnapshot snapshot)
        {
            foreach (var lane in snapshot.Lanes)
                if (lane.Source == AuthorizedHandInputSource.Manual &&
                    lane.SourceId == SourceId)
                    return lane;
            return default;
        }

        [Test]
        public void Runner_SubmitsVersionedHostFrame_AndRouterAttributesAuthorizedSource()
        {
            using (var h = CreateHarness())
            {
                h.Lab.SetTarget(1, h.Lab.CurlPlaneTargetWorld(1, 0.002f));
                float[] before = h.Driver.LastControls;
                h.Tick();

                Assert.That(h.Host.TryGetAuthorizedInputSnapshot(
                    SeatedHandSide.Right, out var snapshot), Is.True);
                Assert.That(snapshot.Active, Is.True,
                    "a target creates an active authorized hand lane");
                Assert.That(snapshot.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
                Assert.That(snapshot.SourceId, Is.EqualTo(SourceId));
                Assert.That(snapshot.Epoch, Is.GreaterThan(0));
                Assert.That(snapshot.Revision, Is.GreaterThan(0));
                Assert.That(snapshot.TimestampS, Is.GreaterThanOrEqualTo(0d));
                Assert.That(snapshot.RoutedEpoch, Is.EqualTo(snapshot.Epoch));
                Assert.That(snapshot.RoutedRevision, Is.EqualTo(snapshot.Revision));

                var lane = ManualLane(snapshot);
                Assert.That(lane.Active && lane.Routed, Is.True,
                    "the manual source lane was consumed by the Router");
                Assert.That(lane.Controls20, Has.Length.EqualTo(20));
                Assert.That(h.Router.ActiveProviderRight.ProviderName,
                    Is.EqualTo("authorized-manual"));
                Assert.That(h.Router.ControlWrites(SeatedHandSide.Right),
                    Is.GreaterThan(0));

                bool moved = false;
                float[] after = h.Driver.LastControls;
                for (int i = 0; i < after.Length; i++)
                    moved |= Mathf.Abs(after[i] - before[i]) > 1e-6f;
                Assert.That(moved, Is.True,
                    "the only production driver consumed the authorized IK proposal");

                Assert.That(h.Router.providers ?? Array.Empty<IHandPoseProvider>(),
                    Is.Empty,
                    "the IK bridge does not enter through direct provider polling");

                long previousRevision = snapshot.Revision;
                h.Lab.SetTarget(1, h.Lab.CurlPlaneTargetWorld(1, 0.006f));
                h.Tick();
                Assert.That(h.Host.TryGetAuthorizedInputSnapshot(
                    SeatedHandSide.Right, out var next), Is.True);
                Assert.That(next.Revision, Is.GreaterThan(previousRevision),
                    "successive target frames carry a strictly increasing sequence");
                Assert.That(next.Epoch, Is.EqualTo(snapshot.Epoch),
                    "an uninterrupted target stream remains in one epoch");
            }
        }

        [Test]
        public void Runner_NoTargetAndClear_DoNotLeaveAnAuthorizedFrameActive()
        {
            using (var h = CreateHarness())
            {
                h.Tick();
                Assert.That(h.Router.ControlWrites(SeatedHandSide.Right), Is.EqualTo(0),
                    "without a target, no frame reaches the driver");
                h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Right,
                    out var idleSnapshot);
                Assert.That(idleSnapshot.Active, Is.False);

                h.Lab.SetTarget(1, h.Lab.CurlPlaneTargetWorld(1, 0.002f));
                h.Tick();
                h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Right,
                    out var activeSnapshot);
                Assert.That(activeSnapshot.Active, Is.True);

                h.Lab.ClearAll();
                h.Tick();
                h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Right,
                    out var clearedSnapshot);
                Assert.That(clearedSnapshot.Active, Is.False,
                    "ClearAll ends the authorized side lane instead of preserving stale controls");
                Assert.That(h.Router.ActiveProviderRight, Is.Null);
            }
        }
    }
}
