using NUnit.Framework;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand.Tests
{
    public class W02SphereGripTests
    {
        // Analytic sphere contact in a private test fixture. No XR loader or hardware input.
        [TestCase(0)]
        [TestCase(1)]
        public void OpposedExteriorEvidenceThenExplicitOpening(int hand)
        {
            var table = new GameObject("Fixture");
            var top = table.AddComponent<BoxCollider>();
            top.center = Vector3.down * .5f;
            Vector3 center = Vector3.up * .11f;
            const float radius = .025f;
            try
            {
                using var proxy = new W02SphereGrip(top);
                var input = new BareHandJointFrame();
                void Put(XRHandJointID joint, Vector3 offset)
                    => input.SetJoint(joint, new Pose(center + offset, Quaternion.identity));
                void Sample(double time, float gap)
                {
                    input.BeginFrame(time);
                    for (int i = 0; i < BareHandJointFrame.JointCount; i++)
                        Put(XRHandJointIDUtility.FromIndex(i), Vector3.forward * .12f);
                    Put(XRHandJointID.Palm, Vector3.forward * .05f);
                    for (int j = 0; j < 2; j++)
                    {
                        var joint = j == 0 ? XRHandJointID.ThumbTip : XRHandJointID.IndexTip;
                        Vector3 dir = j == 0 ? Vector3.right : Vector3.left;
                        float pad = TrackedTasks.SphereGeometry.PadRadius(j, .062f);
                        Put(joint, dir * (radius + gap + .15f * pad));
                        for (int i = 1; i <= 3; i++)
                            Put(XRHandJointIDUtility.FromIndex(joint.ToIndex() - i), dir * .08f);
                    }
                    Put(XRHandJointID.LittleProximal, new Vector3(-.08f, 0, .062f));
                    Assert.IsTrue(proxy.ReadFrame(input, table.transform, time));
                }
                Sample(.01, -.003f);
                Assert.IsTrue(float.IsInfinity(proxy.CandidateDistance(center, radius, true)));
                Sample(.02, .009f);
                Assert.IsFalse(float.IsInfinity(proxy.CandidateDistance(center, radius, true)));
                proxy.Select(3, hand, center, radius);
                proxy.Resolve();
                Assert.IsFalse(proxy.Supported);
                Sample(.03, -.001f);
                proxy.Resolve();
                Assert.IsFalse(proxy.Supported);
                Sample(.04, -.001f);
                proxy.Resolve();
                Assert.IsTrue(proxy.Supported);
                Assert.IsFalse(proxy.Opened);
                Sample(.05, .015f);
                proxy.Resolve();
                Assert.IsTrue(proxy.Opened);
                Assert.IsFalse(proxy.Supported);
                Assert.IsFalse(proxy.ReadFrame(input, table.transform, .11));
            }
            finally { Object.DestroyImmediate(table); }
        }
    }
}
