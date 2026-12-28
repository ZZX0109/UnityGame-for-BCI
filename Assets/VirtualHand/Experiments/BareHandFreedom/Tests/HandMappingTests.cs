using NUnit.Framework;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class HandMappingTests
    {
        [Test]
        public void EverySdkIndexRoundTripsAndUsesDistinctNames()
        {
            var set = new System.Collections.Generic.HashSet<string>();
            Assert.That(BareHandJointFrame.JointCount, Is.EqualTo(26));
            for (int i = 0; i < 26; i++)
            {
                XRHandJointID id = XRHandJointIDUtility.FromIndex(i);
                Assert.That(id.ToIndex(), Is.EqualTo(i));
                Assert.That(HandJointRetargeter.TryFromOfficialXRJointId((int)id, out var joint), Is.True);
                if (i == 0) Assert.That(joint, Is.EqualTo(TrackedJoint.Wrist));
                else Assert.That(joint.ToString(), Is.EqualTo(id.ToString()));
                Assert.That(set.Add(HandJointRetargeter.ElenaBoneName(joint)), Is.True);
            }
        }

        [Test]
        public void ParallelAndCrossingCapsulesUseClosestPoints()
        {
            Vector3 a = Vector3.forward * .032f, b = Vector3.right * .019f;
            Assert.That(HandDisplayContacts.Gap(Vector3.zero, a, b, a+b).magnitude, Is.EqualTo(.019f).Within(.00001f));
            Assert.That(HandDisplayContacts.Gap(-a, a, -b, b).magnitude, Is.LessThan(.00001f));
            Assert.That(HandDisplayContacts.Gap(a, a, -b, b).magnitude, Is.EqualTo(.032f).Within(.00001f));
        }

        [Test]
        public void SpreadIsSignedAndParallelIsNeutral()
        {
            var frame = new BareHandJointFrame();
            frame.BeginFrame(1);
            frame.SetJoint(XRHandJointID.Wrist, Pose.identity);
            void Put(XRHandJointID id, float x, float z) =>
                frame.SetJoint(id, new Pose(new Vector3(x,0,z), Quaternion.identity));
            Put(XRHandJointID.MiddleProximal, 0,.08f);
            Put(XRHandJointID.LittleProximal, -.04f,.07f);
            Put(XRHandJointID.IndexProximal, .02f,.08f);
            Put(XRHandJointID.IndexMetacarpal, .02f,.02f);
            Put(XRHandJointID.IndexIntermediate,.02f,.12f);
            Assert.That(frame.GetFingerAngles(1).Spread, Is.EqualTo(0).Within(.01f));
            Put(XRHandJointID.IndexIntermediate,.035f,.12f);
            float angle = frame.GetFingerAngles(1).Spread;
            Assert.That(frame.GetFingerAngles(1).Base, Is.EqualTo(0).Within(.01f));
            Put(XRHandJointID.IndexIntermediate,.005f,.12f);
            Assert.That(angle, Is.GreaterThan(15));
            Assert.That(frame.GetFingerAngles(1).Spread, Is.EqualTo(-angle).Within(.01f));
        }

        [Test]
        public void DeepFingerOnPalmStaysOnEntrySideAndClearsOnWithdrawal()
        {
            var a=new HandDisplayContacts();
            var b=new HandDisplayContacts();
            var p=Hand(.12f);
            var q=Hand(0);
            q[0].position=Vector3.zero; q[12].position=Vector3.forward*.09f;
            for(int i=7;i<=10;i++)
                p[i].position=new Vector3(0,.009f-(i-7)*.004f,.04f+.01f*(i-7));
            a.Prepare(p,Vector3.down,.062f);
            b.Prepare(q,Vector3.up,.062f);
            HandDisplayContacts.ProtectPalms(a,b);
            var output=(Pose[])p.Clone();
            a.Apply(output);
            Assert.Greater(output[10].position.y+a.WristOffset.y-b.WristOffset.y,.014f);
            Assert.AreEqual(-.003f,p[10].position.y,.00001f);
            Assert.LessOrEqual((output[10].position-p[10].position).magnitude,.01201f);
            a.Prepare(Hand(.6f),Vector3.down,.062f);
            b.Prepare(q,Vector3.up,.062f);
            HandDisplayContacts.ProtectPalms(a,b);
            Assert.AreEqual(Vector3.zero,a.WristOffset);
        }

        static Pose[] Hand(float y)
        {
            var p = new Pose[26];
            for (int i = 0; i < 26; i++)
            {
                int f = (i+4)/5;
                p[i] = new Pose(new Vector3(f*.025f, y, .02f + .027f*((i+4)%5)), Quaternion.identity);
            }
            return p;
        }

        [Test]
        public void CrossingHandsHaveBoundedCorrectionsAndNoMemoryAfterSeparation()
        {
            var left = new HandDisplayContacts();
            var right = new HandDisplayContacts();
            var p = Hand(0);
            var q = Hand(.012f);
            left.Prepare(p, Vector3.up, .062f);
            right.Prepare(q, Vector3.down, .062f);
            HandDisplayContacts.Solve(left, right);
            Assert.That(left.Before, Is.GreaterThan(0));
            Assert.That(left.After, Is.LessThan(left.Before));
            Assert.That(left.WristOffset.magnitude, Is.LessThanOrEqualTo(.00451f));
            Assert.That(left.WristOffset + right.WristOffset, Is.EqualTo(Vector3.zero));
            var display = (Pose[])p.Clone();
            left.Apply(display);
            Assert.That(left.MaxCorrection, Is.LessThan(.008f));
            Assert.That(p[10].position.y, Is.Zero);
            right.Prepare(Hand(.50f), Vector3.down, .062f);
            left.Prepare(p, Vector3.up, .062f);
            HandDisplayContacts.Solve(left, right);
            left.Apply(p);
            Assert.That(left.MaxCorrection, Is.Zero);
            Assert.That(left.WristOffset, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void OppositeForearmDeflectsPalmWithoutChangingRawPoseOrLatching()
        {
            var p = Hand(.026f);
            var h = new HandDisplayContacts();
            h.Prepare(p,Vector3.up,.062f);
            Assert.True(h.ProtectForearm(new Vector3(-.05f,0,.043f),new Vector3(.20f,0,.043f)));
            Assert.Greater(h.WristOffset.y,.01f);
            Assert.LessOrEqual(h.WristOffset.magnitude,.03201f);
            Assert.Less(h.After,h.Before);
            Assert.AreEqual(.026f,p[10].position.y);
            h.Prepare(p,Vector3.up,.062f);
            Assert.False(h.ProtectForearm(Vector3.down,Vector3.down+Vector3.right*.24f));
            Assert.AreEqual(Vector3.zero,h.WristOffset);
        }

        [Test]
        public void SameHandContactPreservesDirectionsAndAllowsSliding()
        {
            var p = Hand(0);
            for (int i = 7; i <= 10; i++) p[i].position.x += .013f;
            var hand = new HandDisplayContacts();
            hand.Prepare(p, Vector3.up, .062f);
            HandDisplayContacts.Solve(hand, null);
            Assert.That(hand.Before, Is.GreaterThan(0));
            Assert.That(hand.After, Is.LessThan(.002f));
            var axis = p[10].position - p[9].position;
            float tangent = p[10].position.z;
            hand.Apply(p);
            Assert.That((p[10].position - p[9].position - axis).magnitude, Is.LessThan(.00001f));
            Assert.That(p[10].position.z, Is.EqualTo(tangent).Within(.00001f));
        }
    }
}
