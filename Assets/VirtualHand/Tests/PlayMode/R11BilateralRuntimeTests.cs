#if UNITY_EDITOR
using System.Collections;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class R11BilateralRuntimeTests
    {
        [UnityTest]
        public IEnumerator UnityUpdatesDriveBothAuthoredHandsWithoutManualPolling()
        {
            var root = new GameObject("R11 automatic replay");
            try
            {
                var left = Load("ElenaHand_L", root.transform);
                var right = Load("ElenaHand_R", root.transform);
                var replay = root.AddComponent<XRHandsPoseProvider>();
                var clock = new Neuralife.VirtualHand.StreamTime.ManualHandStreamClock();
                replay.SetStreamClock(clock);
                var source = new HeldReplaySource();
                replay.SetSource(source);
                var router = root.AddComponent<HandInputRouter>();
                router.ConfigureTrackedReplay(replay, left, right);
                yield return null;
                yield return null;
                Assert.That(replay.AcceptedSamples(SeatedHandSide.Left), Is.EqualTo(1));
                Assert.That(replay.AcceptedSamples(SeatedHandSide.Right), Is.EqualTo(1));
                Assert.That(left.LastControls[4], Is.GreaterThan(0.4f));
                Assert.That(right.LastControls[4], Is.LessThan(0.01f));
                Assert.That(right.LastControls[8], Is.GreaterThan(0.4f));
                var held = left.LastControls[4];
                clock.Advance(0.26);
                source.Running = false;
                yield return null;
                yield return null;
                Assert.That(router.ActiveProviderLeft, Is.Null);
                Assert.That(left.LastControls[4], Is.EqualTo(held));
                Assert.That(left.gameObject.activeInHierarchy, Is.True);
            }
            finally
            {
                Object.Destroy(root);
            }
        }

        static HandRigDriver Load(string name, Transform root)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/" + name + ".prefab");
            Assert.That(prefab, Is.Not.Null);
            var rig = Object.Instantiate(prefab, root).GetComponentInChildren<HandRigDriver>(true);
            Assert.That(rig.HasNativeProfileBindings, Is.True);
            return rig;
        }

        sealed class HeldReplaySource : ITrackedJointSource
        {
            readonly TrackedJointSample[] _left = Make(1);
            readonly TrackedJointSample[] _right = Make(2);
            internal bool Running = true;
            public bool IsRunning => Running;
            public double Timestamp => 1;
            public string TrackingOriginId => "playmode-fixture";
            public string InputSource => "replay";

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = side == SeatedHandSide.Left ? _left : _right;
                return Running;
            }

            static TrackedJointSample[] Make(int finger)
            {
                var result = new TrackedJointSample[JointLayoutBridge.PublicCount];
                for (int i = 0; i < result.Length; i++)
                {
                    int id = i + 1;
                    bool flexed = id >= 3 + finger * 5 && id <= 6 + finger * 5;
                    result[i] = new TrackedJointSample
                    {
                        JointId = id, IsValid = true,
                        Pose = new Pose(Vector3.up * (id * 0.01f),
                            flexed ? Quaternion.Euler(60, 0, 0) : Quaternion.identity)
                    };
                }
                return result;
            }
        }
    }
}
#endif
