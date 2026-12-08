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
                    typeof(FingertipTargetLabRunner).GetMethod("LateUpdate", InstanceMethod)
                        .Invoke(Runner, null);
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
            var idleLeftLab = new FingertipTargetLab(
                harness.Provider, "L", harness.Provider.SolverFrame);
            harness.Bridge = harness.Root.AddComponent<FingertipTargetLabBridge>();
            harness.Bridge.Bind(idleLeftLab, harness.Lab);
            harness.Bridge.RightHandRootName = harness.Root.name;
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

        static Transform FindSegment(Transform root, string segment)
        {
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(transforms[i].name, segment))
                    return transforms[i];
            return null;
        }

        [Test]
        public void NativeForwardKinematicsMatchesDriverForIndependentFingerControls()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(profile, Is.Not.Null);
            Assert.That(prefab, Is.Not.Null);

            GameObject root = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var driver = root.GetComponentInChildren<HandRigDriver>(true);
                Assert.That(driver, Is.Not.Null);
                Assert.That(driver.CacheBones(), Is.True,
                    "EditMode must explicitly bind the prefab rig because its Awake is not guaranteed");
                Assert.That(driver.HasNativeProfileBindings, Is.True,
                    "the endpoint readback must exercise the actual Elena native driver");
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, root.transform, "R", null,
                    maxSpreadDeg: Mathf.Abs(driver.maxSpreadDeg),
                    thumbOppositionStrength: driver.nativeOppositionStrength,
                    toleranceM: 1e-3f,
                    useLiveIndexEndpointReadback: true,
                    calibrateLiveFingertipEndpoints: true);

                float[] controls = profile.openControls != null &&
                    profile.openControls.Length == 20
                    ? (float[])profile.openControls.Clone()
                    : new float[20];
                controls[3] = 0.5f;
                for (int digit = 1; digit < 5; digit++)
                {
                    int block = digit * 4;
                    controls[block] = 0.18f + digit * 0.09f;
                    controls[block + 1] = 0.24f + digit * 0.07f;
                    controls[block + 2] = 0.12f + digit * 0.06f;
                    controls[block + 3] = 0.35f + digit * 0.1f;
                }
                driver.SetControls(controls);
                float[] appliedControls = (float[])driver.LastControls.Clone();
                for (int i = 0; i < controls.Length; i++)
                    Assert.That(appliedControls[i], Is.EqualTo(controls[i]).Within(1e-6f),
                        "the real Elena Driver must accept the independent control probe");

                var targets = new FingertipIkTarget[4];
                var actualTipsBeforeWorldM = new Vector3[4];
                string[] endpoints =
                    { "index_03.R_end", "middle_03.R_end", "ring_03.R_end", "pinky_03.R_end" };
                for (int i = 0; i < endpoints.Length; i++)
                {
                    Transform endpoint = FindSegment(root.transform, endpoints[i]);
                    Assert.That(endpoint, Is.Not.Null, endpoints[i] + " exists on Elena");
                    actualTipsBeforeWorldM[i] = endpoint.position;
                    targets[i] = new FingertipIkTarget
                    {
                        Digit = i + 1,
                        Position = provider.WorldToSolverFramePoint(endpoint.position),
                    };
                }

                var result = provider.SolveTargets(targets, appliedControls);
                Assert.That(result.AllReached, Is.True,
                    "the profile FK must start at the same four actual Elena endpoints");
                Assert.That(result.IterationsUsed, Is.Zero,
                    "an already achieved actual pose must not need IK correction");
                foreach (var tip in result.Tips)
                    Assert.That(tip.ResidualM, Is.LessThan(1e-3f),
                        "actual-driver endpoint prediction error is measured in metres");

                var goalControls = (float[])controls.Clone();
                for (int digit = 1; digit < 5; digit++)
                {
                    int block = digit * 4;
                    goalControls[block] = Mathf.Clamp01(goalControls[block] + 0.18f);
                    goalControls[block + 1] = Mathf.Clamp01(goalControls[block + 1] + 0.16f);
                    goalControls[block + 2] = Mathf.Clamp01(goalControls[block + 2] + 0.14f);
                    goalControls[block + 3] = Mathf.Clamp01(goalControls[block + 3] + 0.1f);
                }
                string[] indexBoneNames =
                    { "index_01.R_017", "index_02.R_018", "index_03.R_019" };
                var indexBones = new Transform[indexBoneNames.Length];
                var indexRotationsBefore = new Quaternion[indexBoneNames.Length];
                for (int i = 0; i < indexBoneNames.Length; i++)
                {
                    indexBones[i] = FindSegment(root.transform, indexBoneNames[i]);
                    Assert.That(indexBones[i], Is.Not.Null, indexBoneNames[i] + " exists on Elena");
                    indexRotationsBefore[i] = indexBones[i].localRotation;
                }
                driver.SetControls(goalControls);
                var goalTargets = new FingertipIkTarget[4];
                var actualGoalDeltasM = new float[4];
                for (int i = 0; i < endpoints.Length; i++)
                {
                    Transform endpoint = FindSegment(root.transform, endpoints[i]);
                    goalTargets[i] = new FingertipIkTarget
                    {
                        Digit = i + 1,
                        Position = provider.WorldToSolverFramePoint(endpoint.position),
                    };
                    actualGoalDeltasM[i] = Vector3.Distance(
                        actualTipsBeforeWorldM[i], endpoint.position);
                    TestContext.WriteLine(string.Format(
                        "H05 actual response digit={0} control={1:F3}->{2:F3} tipDeltaM={3:F6}",
                        i + 1,
                        appliedControls[(i + 1) * 4],
                        goalControls[(i + 1) * 4],
                        actualGoalDeltasM[i]));
                }
                TestContext.WriteLine(string.Format(
                    "H05 index-chain driver={0} active={1} rootScale={2} localRotationDeltaDeg={3:F4}/{4:F4}/{5:F4}",
                    driver.name,
                    driver.isActiveAndEnabled,
                    provider.SolverFrame.lossyScale,
                    Quaternion.Angle(indexRotationsBefore[0], indexBones[0].localRotation),
                    Quaternion.Angle(indexRotationsBefore[1], indexBones[1].localRotation),
                    Quaternion.Angle(indexRotationsBefore[2], indexBones[2].localRotation)));
                for (int i = 0; i < actualGoalDeltasM.Length; i++)
                {
                    Assert.That(actualGoalDeltasM[i],
                        Is.GreaterThan(1e-3f),
                        "the goal pose must differ from the current fingertips by more than tolerance");
                }

                driver.SetControls(controls);
                var moved = provider.SolveTargets(goalTargets, appliedControls);
                Assert.That(moved.AllReached, Is.True,
                    "native-model finite differences should solve a nearby real Elena pose");
                Assert.That(moved.IterationsUsed, Is.GreaterThan(0),
                    "the changed multi-finger targets require a DLS correction");
                driver.SetControls(moved.Controls);
                for (int i = 0; i < endpoints.Length; i++)
                {
                    Transform endpoint = FindSegment(root.transform, endpoints[i]);
                    Vector3 targetWorldM = provider.SolverFramePointToWorld(
                        goalTargets[i].Position);
                    Assert.That(Vector3.Distance(endpoint.position, targetWorldM),
                        Is.LessThan(1e-3f),
                        "the sole production Driver must reproduce the solved fingertip target within 1 mm in world metres");
                }
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Runner_SubmitsVersionedHostFrame_AndRouterAttributesAuthorizedSource()
        {
            var runnerOrder = (DefaultExecutionOrder)Attribute.GetCustomAttribute(
                typeof(FingertipTargetLabRunner), typeof(DefaultExecutionOrder));
            var routerOrder = (DefaultExecutionOrder)Attribute.GetCustomAttribute(
                typeof(HandInputRouter), typeof(DefaultExecutionOrder));
            Assert.That(runnerOrder, Is.Not.Null,
                "the IK proposal publisher declares its execution order");
            Assert.That(routerOrder, Is.Not.Null,
                "the production Router declares its execution order");
            Assert.That(runnerOrder.order, Is.LessThan(routerOrder.order),
                "the runner must publish each IK frame before the Router Update");

            using (var h = CreateHarness())
            {
                h.Lab.SetTarget(1, h.Lab.CurlPlaneTargetWorld(1, 0.002f));
                Transform actualTip = FindSegment(h.Root.transform, "index_03.R_end");
                Assert.That(actualTip, Is.Not.Null);
                float[] before = (float[])h.Driver.LastControls.Clone();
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

                FingertipTargetStatus actual = h.Lab.LastStatuses[0];
                Assert.That(actual.ActualAvailable, Is.True);
                Assert.That(actual.ActualPositionWorldM, Is.EqualTo(actualTip.position));
                Assert.That(actual.ActualResidualM, Is.EqualTo(Vector3.Distance(
                    actual.TargetPositionWorldM, actualTip.position)).Within(1e-6f));
                Assert.That(actual.ActualFrame, Is.EqualTo(Time.frameCount));
                Assert.That(actual.ActualTimestampS, Is.GreaterThanOrEqualTo(0d));
                Assert.That(actual.ActualSource, Is.EqualTo("ELENA_TRANSFORM_READBACK"));
                Assert.That(actual.InputRouted, Is.True,
                    "actual readback carries the consumed authorized route provenance");
                Assert.That(actual.InputSource, Is.EqualTo(AuthorizedHandInputSource.Manual));
                Assert.That(actual.InputSourceId, Is.EqualTo(SourceId));
                Assert.That(actual.InputEpoch, Is.EqualTo(snapshot.Epoch));
                Assert.That(actual.InputRevision, Is.EqualTo(snapshot.Revision));
                Assert.That(actual.RoutedEpoch, Is.EqualTo(snapshot.RoutedEpoch));
                Assert.That(actual.RoutedRevision, Is.EqualTo(snapshot.RoutedRevision));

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
                Assert.That(h.Runner.StatusText.text, Does.Contain("actualPosition_W(m)="));
                Assert.That(h.Runner.StatusText.text, Does.Contain("route=Manual/" + SourceId));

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
