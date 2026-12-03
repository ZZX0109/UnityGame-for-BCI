// GLM-H02-105 targeted EditMode tests: the full-hand 26-dim driving
// channel and the declared 20D compat mapping. Deterministic, synthetic.
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH02105RuntimeTests
    {
        [Test]
        public void FullHandChannel_ServesAll26Dimensions()
        {
            var rt = new GLMH02105Runtime();
            var pose = new double[26];
            for (int i = 0; i < 26; i++) pose[i] = 0.01 * (i + 1);
            rt.SetFullHandPose(pose);
            Assert.AreEqual(26, rt.CurrentPose.Length);
            for (int id = 1; id <= 26; id++)
                Assert.AreEqual(0.01 * id, rt.JointFlexion(id), 1e-15,
                    $"joint {id} carries its own dimension");
            Assert.AreEqual(GLMH02105Runtime.ProvenanceFullHand, rt.Provenance);
        }

        [Test]
        public void FullHandChannel_RefusesWrongShapeAndBadAngles()
        {
            var rt = new GLMH02105Runtime();
            Assert.Throws<ArgumentNullException>(() => rt.SetFullHandPose(null));
            Assert.Throws<ArgumentException>(() => rt.SetFullHandPose(new double[20]),
                "the 20D array is NOT the primary channel");
            Assert.Throws<ArgumentException>(() => rt.SetFullHandPose(new double[27]));
            var bad = new double[26];
            bad[5] = -0.1;
            Assert.Throws<ArgumentException>(() => rt.SetFullHandPose(bad),
                "a negative flexion is refused");
            bad[5] = double.NaN;
            Assert.Throws<ArgumentException>(() => rt.SetFullHandPose(bad),
                "a NaN flexion is refused");
            // The pose is untouched by every refusal.
            Assert.AreEqual(0.0, rt.JointFlexion(6), 1e-15);
            Assert.AreEqual(GLMH02105Runtime.ProvenanceFullHand, rt.Provenance,
                "a fresh adapter starts on the fullhand provenance");
        }

        [Test]
        public void Compat20D_MapsThroughTheDeclaredTable()
        {
            var rt = new GLMH02105Runtime();
            // Set a distinctive full-hand pose first; the compat write must
            // overwrite exactly the finger dims it declares.
            var pose = new double[26];
            for (int i = 0; i < 26; i++) pose[i] = 0.5;
            rt.SetFullHandPose(pose);

            var controls = new double[20];
            for (int i = 0; i < 20; i++) controls[i] = 0.1 * (i + 1);
            rt.SetCompat20D(controls);

            Assert.AreEqual(GLMH02105Runtime.ProvenanceCompat20D, rt.Provenance,
                "the compat write is labelled compat-20d");

            // INDEX finger (controls 0..4 = 0.1..0.5): MCP 0.1 drives
            // Metacarpal(7)+Proximal(8); PIP 0.2 -> Intermediate(9);
            // DIP 0.3 -> Distal(10); Tip 0.4 -> Tip(11).
            Assert.AreEqual(0.1, rt.JointFlexion(7), 1e-15, "index Metacarpal from MCP control");
            Assert.AreEqual(0.1, rt.JointFlexion(8), 1e-15, "index Proximal from MCP control");
            Assert.AreEqual(0.2, rt.JointFlexion(9), 1e-15, "index Intermediate from PIP control");
            Assert.AreEqual(0.3, rt.JointFlexion(10), 1e-15, "index Distal from DIP control");
            Assert.AreEqual(0.4, rt.JointFlexion(11), 1e-15, "index Tip from Tip control");
            // LITTLE finger (controls 15..19 = 1.6..2.0) lands at ids 22..26.
            Assert.AreEqual(1.6, rt.JointFlexion(22), 1e-15);
            Assert.AreEqual(1.6, rt.JointFlexion(23), 1e-15);
            Assert.AreEqual(1.9, rt.JointFlexion(26), 1e-15);

            // Thumb/Wrist/Palm dims (1..6) keep the full-hand values.
            Assert.AreEqual(0.5, rt.JointFlexion(1), 1e-15,
                "the compat channel does not touch the wrist/palm/thumb dims");
            Assert.AreEqual(0.5, rt.JointFlexion(6), 1e-15,
                "the compat channel does not touch the thumb dims");

            // Spread controls (k=4) are dropped with declared absence.
            for (int f = 0; f < 4; f++)
                Assert.IsTrue(rt.CompatDroppedControls(f),
                    $"finger {f} spread control has no lateral dim: declared absence");
        }

        [Test]
        public void Compat20D_RefusesWrongShapeAndBadAngles()
        {
            var rt = new GLMH02105Runtime();
            Assert.Throws<ArgumentNullException>(() => rt.SetCompat20D(null));
            Assert.Throws<ArgumentException>(() => rt.SetCompat20D(new double[26]),
                "the 26-dim array is NOT the compat channel");
            var bad = new double[20];
            bad[3] = double.PositiveInfinity;
            Assert.Throws<ArgumentException>(() => rt.SetCompat20D(bad));
        }

        [Test]
        public void ProvenanceFlipsWithEachChannelWrite()
        {
            var rt = new GLMH02105Runtime();
            rt.SetFullHandPose(new double[26]);
            Assert.AreEqual(GLMH02105Runtime.ProvenanceFullHand, rt.Provenance);
            rt.SetCompat20D(new double[20]);
            Assert.AreEqual(GLMH02105Runtime.ProvenanceCompat20D, rt.Provenance);
            rt.SetFullHandPose(new double[26]);
            Assert.AreEqual(GLMH02105Runtime.ProvenanceFullHand, rt.Provenance);
        }
    }
}
