using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-102: independent PIP flexion drive for the four fingers on the
    /// frozen 20-control contract. Core invariant: PIP channels are
    /// independently writable and never perturb MCP/DIP/spread channels.
    /// </summary>
    public class GLMH02102Tests
    {
        GLMH02102Runtime _rt;

        [SetUp]
        public void SetUp()
        {
            _rt = new GLMH02102Runtime();
        }

        [Test]
        public void PipFlexion_SetAndRead()
        {
            _rt.SetPipFlexion(0, 0.8f);
            Assert.AreEqual(0.8f, _rt.GetPipFlexion(0), 1e-5f);
            _rt.SetPipFlexion(3, 0.4f);
            Assert.AreEqual(0.4f, _rt.GetPipFlexion(3), 1e-5f);
        }

        [Test]
        public void Fingers_AreIndependentOfEachOther()
        {
            _rt.SetPipFlexion(0, 1f);
            _rt.SetPipFlexion(1, 0f);
            _rt.SetPipFlexion(2, 0.5f);
            _rt.SetPipFlexion(3, 0.25f);

            Assert.AreEqual(1f, _rt.GetPipFlexion(0), 1e-5f);
            Assert.AreEqual(0f, _rt.GetPipFlexion(1), 1e-5f);
            Assert.AreEqual(0.5f, _rt.GetPipFlexion(2), 1e-5f);
            Assert.AreEqual(0.25f, _rt.GetPipFlexion(3), 1e-5f);
        }

        [Test]
        public void ChannelLayout_MatchesFrozen20ControlContract()
        {
            Assert.AreEqual(5, GLMH02102Runtime.PipFlexionChannel(0), "index PIP flexion = 5");
            Assert.AreEqual(9, GLMH02102Runtime.PipFlexionChannel(1), "middle PIP flexion = 9");
            Assert.AreEqual(13, GLMH02102Runtime.PipFlexionChannel(2), "ring PIP flexion = 13");
            Assert.AreEqual(17, GLMH02102Runtime.PipFlexionChannel(3), "little PIP flexion = 17");

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => GLMH02102Runtime.PipFlexionChannel(4), "the thumb is out of scope");
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => GLMH02102Runtime.PipFlexionChannel(-1));
        }

        [Test]
        public void Project_OverwritesPipChannels_PassesOthersVerbatim()
        {
            _rt.SetPipFlexion(1, 0.7f); // middle PIP flexion

            var frame = new float[20];
            for (int i = 0; i < 20; i++) frame[i] = 0.05f;

            var output = _rt.Project(frame);

            Assert.AreEqual(20, output.Length);
            Assert.AreEqual(0.7f, output[9], 1e-5f, "middle PIP flexion carries the adapter state");
            Assert.AreEqual(0.05f, output[0], 1e-5f, "thumb MCP passes through verbatim");
            Assert.AreEqual(0.05f, output[4], 1e-5f, "index MCP passes through verbatim");
            Assert.AreEqual(0.05f, output[7], 1e-5f, "index spread passes through verbatim");
            Assert.AreEqual(0.05f, output[10], 1e-5f, "middle DIP passes through verbatim");
            Assert.AreNotSame(frame, output, "the input frame is never mutated");
            Assert.AreEqual(0.05f, frame[9], 1e-5f, "the INPUT frame is untouched");
        }

        [Test]
        public void Snapshot_IsADefensiveCopy()
        {
            _rt.SetPipFlexion(0, 0.9f);
            var snap = _rt.Snapshot();
            snap[5] = 0.123f; // tamper
            Assert.AreEqual(0.9f, _rt.Snapshot()[5], 1e-5f,
                "tampering with a snapshot cannot rewrite the adapter state");
        }

        [Test]
        public void Clamping_NonFiniteToZero_OutOfRangeClamped()
        {
            _rt.SetPipFlexion(0, float.NaN);
            Assert.AreEqual(0f, _rt.GetPipFlexion(0), 1e-5f, "NaN clamps to 0");
            _rt.SetPipFlexion(0, 2f);
            Assert.AreEqual(1f, _rt.GetPipFlexion(0), 1e-5f, "values clamp to 0..1");
        }

        [Test]
        public void AtomicArray_ExactFourRequired()
        {
            _rt.SetAllPipFlexion(new float[] { 0.1f, 0.2f, 0.3f, 0.4f });
            Assert.AreEqual(0.1f, _rt.GetPipFlexion(0), 1e-5f);
            Assert.AreEqual(0.4f, _rt.GetPipFlexion(3), 1e-5f);

            Assert.Throws<System.ArgumentException>(() => _rt.SetAllPipFlexion(new float[] { 0.1f }));
            Assert.Throws<System.ArgumentException>(() => _rt.SetAllPipFlexion(null));
        }
    }
}
