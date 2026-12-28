using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    public sealed class PrecisionTaskTests
    {
        static string Feed(PenCapTask.Insertion joint, float depth, float lateral = 0f,
            bool pinched = true, bool released = false, float angle = 0f)
        {
            return joint.Step(new Vector3(depth, lateral, 0), Quaternion.Euler(0, 0, angle) * Vector3.right,
                Vector3.zero, Vector3.right, pinched, released, .02f);
        }

        static PenCapTask.Insertion Seat()
        {
            var test = new PenCapTask.Insertion();
            foreach (float depth in new[] { -.002f, .005f, .013f, .021f }) Feed(test, depth);
            Assert.That(test.Latched);
            return test;
        }

        [Test]
        public void MarkerRequiresAControlledAlignedApproach()
        {
            var test = new PenCapTask.Insertion();
            Feed(test, .021f);
            Assert.IsFalse(test.Latched);
            foreach (float depth in new[] { -.002f, .005f, .013f, .021f }) Feed(test, depth, .006f);
            Assert.IsFalse(test.Latched);
            foreach (float depth in new[] { -.002f, .005f, .013f, .021f }) Feed(test, depth, angle: 180);
            Assert.IsFalse(test.Latched);
            Feed(test, -.002f);
            Feed(test, .009f, pinched: false);
            Feed(test, .021f);
            Assert.IsFalse(test.Latched);
            Feed(test, -.002f);
            Feed(test, .021f);
            Assert.IsFalse(test.Latched, "A single discontinuous step cannot substitute for insertion.");
            foreach (float depth in new[] { -.002f, .005f, .013f, .021f }) Feed(test, depth);
            Assert.IsTrue(test.Latched);
        }

        [Test]
        public void MarkerRetainsOnlyAfterDeliberateReleaseAndCanBePulledOff()
        {
            var test = Seat();
            for (int i = 0; i < 30; i++) Feed(test, .021f, pinched: false);
            Assert.IsFalse(test.Retained, "Lost tracking is not a release.");
            for (int i = 0; i < 19; i++) Feed(test, .021f, pinched: false, released: true);
            Assert.IsTrue(test.Retained);
            Feed(test, .021f);
            Feed(test, .014f);
            Assert.IsFalse(test.Latched);
            Assert.IsFalse(test.Extracted);
            Feed(test, .006f);
            Assert.That(Feed(test, -.005f), Is.EqualTo("extracted"));
        }

        static string Spin(BottleCapTask.ThreadState t, float angle, bool both = true, float? rise = null,
            float bottleTurn = 0, bool released = false, bool onTable = false)
        {
            var body = new Pose(Vector3.zero, Quaternion.Euler(0, bottleTurn, 0));
            var cap = new Pose(Vector3.up * (.111f + (rise ?? t.Travel)),
                body.rotation * Quaternion.Euler(0, -angle, 0));
            return t.Step(body, cap, both, both, released, onTable, .02f);
        }

        [Test]
        public void ThreadRejectsCommonMotionUnheldTwistsDiscontinuitiesAndBackdrives()
        {
            var t = new BottleCapTask.ThreadState();
            Spin(t, 0);
            Spin(t, 6, bottleTurn: 6);  // moving bottle, stationary lid
            Spin(t, 0, bottleTurn: 0);
            Spin(t, 0, bottleTurn: 12); // common rotation
            Spin(t, 30, bottleTurn: 25);
            Spin(t, 50, both: false);
            Spin(t, 70);
            Spin(t, 150);
            Assert.That(t.Turn, Is.EqualTo(0).Within(.001f));
            Spin(t, 150);
            Spin(t, 170);
            Assert.That(t.Turn, Is.EqualTo(20).Within(.01f));
            Spin(t, 160);
            Assert.That(t.Turn, Is.EqualTo(10).Within(.01f));
            Assert.IsFalse(t.Detached);
        }

        [Test]
        public void ThreadRequiresActualRiseThenLiftAndSettledPlacement()
        {
            var t = new BottleCapTask.ThreadState();
            for (int i = 0; i <= 9; i++) Spin(t, 30 * i);
            Assert.That(t.Turn, Is.EqualTo(270).Within(.01f));
            Assert.That(t.Travel, Is.EqualTo(.012f).Within(.00001f));
            Assert.IsFalse(t.Detached, "Angle alone cannot open the thread.");
            Spin(t, 271);
            Assert.IsTrue(t.Detached);
            Spin(t, 271, rise: .033f);
            Assert.IsTrue(t.Cleared);
            for (int i = 0; i < 25; i++) Spin(t, 0, false, onTable: true);
            Assert.IsFalse(t.Placed);
            for (int i = 0; i < 25; i++) Spin(t, 0, false, released: true);
            Assert.IsFalse(t.Placed);
            for (int i = 0; i < 20; i++) Spin(t, 0, false, released: true, onTable: true);
            Assert.IsTrue(t.Placed);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void MarkerSocketHasRealClearanceAndRejectsLateralPenetration(int variant)
        {
            var root = new GameObject("Test bench");
            try
            {
                var world = new DailyWorld(root.transform);
                new PenCapTask(variant).Build(world);
                Assert.IsTrue(world.Fine[2]);
                Assert.IsFalse(world.Fine[1]);
                var pen = root.transform.Find("Marker");
                var cap = root.transform.Find("Marker cap");
                Assert.AreEqual(0, pen.GetComponents<Joint>().Length);
                Assert.AreEqual(0, cap.GetComponents<Joint>().Length);
                Assert.IsFalse(cap.GetComponent<Rigidbody>().isKinematic);
                var insert = pen.Find("Insert").GetComponent<Collider>();
                var grip = cap.Find("Pinch here").GetComponent<Collider>();
                Assert.That(grip.attachedRigidbody, Is.SameAs(cap.GetComponent<Rigidbody>()));
                Vector3 mouth = cap.position + cap.right * PenCapTask.MouthX;
                var position = mouth + cap.right * (.021f + insert.transform.localPosition.x - PenCapTask.TipX);
                var rotation = cap.rotation * insert.transform.localRotation;
                UnityEngine.Physics.SyncTransforms();
                bool Hits(float offset)
                {
                    foreach (var c in cap.GetComponentsInChildren<Collider>())
                        if (c.enabled && !c.isTrigger && UnityEngine.Physics.ComputePenetration(insert,
                            position + cap.up * offset, rotation, c, c.transform.position, c.transform.rotation,
                            out _, out float depth))
                        {
                            TestContext.WriteLine($"{c.name} overlap {depth} at offset {offset}");
                            return true;
                        }
                    return false;
                }
                Assert.IsFalse(Hits(0));
                Assert.IsTrue(Hits(.006f));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void ThreadUsesIndependentLinkAndLeavesR19GraspablesJointFree()
        {
            var root = new GameObject("Test bench");
            try
            {
                new BottleCapTask().Build(new DailyWorld(root.transform));
                var bottle = root.transform.Find("Bottle").GetComponent<Rigidbody>();
                var cap = root.transform.Find("Screw cap").GetComponent<Rigidbody>();
                Assert.IsTrue(bottle.useGravity && cap.useGravity);
                Assert.IsNull(bottle.GetComponent<Joint>());
                Assert.IsNull(cap.GetComponent<Joint>());
                Assert.That(root.GetComponentInChildren<FixedJoint>().connectedBody, Is.SameAs(cap));
                var link = root.GetComponentInChildren<ConfigurableJoint>();
                Assert.That(link.connectedBody, Is.SameAs(bottle));
                Assert.That(link.angularXMotion, Is.EqualTo(ConfigurableJointMotion.Free));
                Assert.That(link.yMotion, Is.EqualTo(ConfigurableJointMotion.Locked));
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
