using System;
using System.Linq;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class BilateralReplayIntegrationTests
    {
        [Test]
        public void DistinctHandsUseTheSameTypedFilteredPath()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(index: 18), h.Pose(middle: 65), 1);
            Assert.That(h.Provider.SourceCategory, Is.EqualTo("replay"));
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Right), Is.EqualTo(1));
            Assert.That(h.Left.LastControls[4], Is.GreaterThan(0.1f));
            Assert.That(h.Right.LastControls[4], Is.EqualTo(0f).Within(1e-5));
            Assert.That(h.Right.LastControls[8], Is.GreaterThan(0.5f));
            Assert.That(h.Left.LastControls[8], Is.EqualTo(0f).Within(1e-5));

            h.Advance(0.01);
            var moved = h.Pose(index: 68);
            h.Feed(moved, h.Pose(middle: 65), 1.01);
            var slots = h.Provider.GetLegacySlots(SeatedHandSide.Left);
            Assert.That(slots[8].Provenance, Is.EqualTo("replay"));
            Assert.That(slots[8].Id, Is.EqualTo(TrackedJoint.IndexProximal));
            Assert.That(Quaternion.Angle(moved[7].Pose.rotation, slots[8].Value.rotation), Is.GreaterThan(5));
            var expected = new float[20];
            HandJointRetargeter.FillControls(expected,
                slots.Select(x => x == null ? default : x.Value).ToArray(),
                slots.Select(x => x != null && x.Valid).ToArray(), null);
            Assert.That(h.Left.LastControls[4], Is.EqualTo(expected[4]).Within(1e-6));
            Assert.That(h.Left.LastControls[4], Is.LessThan(0.6f),
                "A raw-pose bypass would apply the full 68 degree curl.");
        }

        [Test]
        public void WrongOrderedIdAndMissingValidityAreNotPromoted()
        {
            using var h = new R11ReplayFixture();
            h.Feed(h.Pose(index: 50), h.Pose(middle: 65), 1);
            var wrong = h.Pose(index: 10);
            (wrong[7], wrong[8]) = (wrong[8], wrong[7]);
            h.Feed(wrong, h.Pose(middle: 35), 2);
            Assert.That(h.Provider.GetPose(SeatedHandSide.Left), Is.Null);
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
            Assert.That(h.Provider.GetPose(SeatedHandSide.Right), Is.Not.Null);

            var unmeasured = h.Pose(index: 25);
            for (int i = 0; i < unmeasured.Length; i++)
                unmeasured[i].IsValid = false;
            h.Feed(unmeasured, h.Pose(middle: 23), 3);
            Assert.That(h.Provider.GetPose(SeatedHandSide.Left), Is.Null);
            Assert.That(h.Provider.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
        }

        [Test]
        public void OneMissingJointLeavesIndependentFingerUsable()
        {
            using var h = new R11ReplayFixture();
            var points = h.Pose(middle: 65);
            points[7].IsValid = false;
            h.Feed(points, h.Pose(), 1);
            Assert.That(h.Provider.GetLegacySlots(SeatedHandSide.Left)[8].Valid, Is.False);
            Assert.That(h.Left.LastControls[8], Is.GreaterThan(0.5f));
            Assert.That(h.Right.LastControls[8], Is.EqualTo(0f).Within(1e-5));
        }
    }

    sealed class R11ReplayFixture : IDisposable
    {
        internal const string PrefabFolder = "Assets/VirtualHand/Prefabs/ElenaFF/";
        internal readonly GameObject Root = new GameObject("R11 offline replay");
        internal readonly ManualHandStreamClock Clock = new ManualHandStreamClock();
        internal readonly ReplaySource Source = new ReplaySource();
        internal readonly XRHandsPoseProvider Provider;
        internal readonly HandInputRouter Router;
        internal readonly HandRigDriver Left, Right;

        internal R11ReplayFixture()
        {
            try
            {
                Left = Load("ElenaHand_L", true);
                Right = Load("ElenaHand_R", false);
                Left.transform.localPosition = Vector3.left * 0.2f;
                Right.transform.localPosition = Vector3.right * 0.2f;
                Provider = Root.AddComponent<XRHandsPoseProvider>();
                Provider.SetStreamClock(Clock);
                Provider.SetSource(Source);
                Router = Root.AddComponent<HandInputRouter>();
                Router.ConfigureTrackedReplay(Provider, Left, Right);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        HandRigDriver Load(string name, bool mirrored)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabFolder + name + ".prefab");
            Assert.That(asset, Is.Not.Null);
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(asset, Root.transform);
            var driver = rig.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.IsMirrored, Is.EqualTo(mirrored));
            Assert.That(driver.nativeProfile,
                Is.SameAs(Resources.Load<ElenaNativeRigProfile>("Rig/ElenaFF/ElenaNativeRig_R")));
            Assert.That(driver.CacheBones(), Is.True);
            Assert.That(driver.HasNativeProfileBindings, Is.True,
                "A legacy or reconstructed fallback cannot stand in for the imported Elena rig.");
            return driver;
        }

        internal TrackedJointSample[] Pose(float index = 0, float middle = 0, float other = 0)
        {
            var points = new TrackedJointSample[JointLayoutBridge.PublicCount];
            for (int i = 0; i < points.Length; i++)
            {
                int id = i + 1;
                float angle = id >= 8 && id <= 11 ? index : id >= 13 && id <= 16 ? middle : other;
                points[i] = new TrackedJointSample
                {
                    JointId = id,
                    Pose = new Pose(new Vector3(0.01f, id * 0.01f, 0.001f),
                                   Quaternion.Euler(angle, 0, 0)),
                    IsValid = true
                };
            }
            return points;
        }

        internal void Feed(TrackedJointSample[] left, TrackedJointSample[] right, double timestamp)
        {
            Source.Left = new ReplaySource.Packet(left, timestamp, Source.Left.Origin ?? "left-a");
            Source.Right = new ReplaySource.Packet(right, timestamp, Source.Right.Origin ?? "right-a");
            Tick();
        }

        internal void Tick()
        {
            Provider.PollFromSource();
            Router.RouteInput(1f / 60f);
        }

        internal void Advance(double delta) => Clock.AdvanceBy(delta);
        public void Dispose() => Object.DestroyImmediate(Root);

        internal sealed class ReplaySource : ITrackedJointSource
        {
            internal struct Packet
            {
                internal TrackedJointSample[] Points;
                internal double Time;
                internal string Origin;
                internal bool Fresh;

                internal Packet(TrackedJointSample[] points, double time, string origin)
                {
                    Points = points; Time = time; Origin = origin; Fresh = true;
                }
            }

            internal Packet Left, Right;
            internal int PollsLeft, PollsRight;
            internal bool Running = true;
            Packet _current;
            public double Timestamp => _current.Time;
            public bool IsRunning => Running;
            public string TrackingOriginId => _current.Origin;
            public string InputSource => "replay";

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] points)
            {
                if (side == SeatedHandSide.Left) { PollsLeft++; _current = Left; }
                else { PollsRight++; _current = Right; }
                points = _current.Points; // not authoritative when Fresh is false
                return _current.Fresh;
            }
        }
    }
}
