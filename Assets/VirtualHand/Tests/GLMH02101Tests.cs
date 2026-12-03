using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-101: independent MCP flexion AND abduction/adduction drive for
    /// the four fingers on the frozen 20-control contract. Core invariant:
    /// MCP-flexion and spread channels are independently writable — writing
    /// one never perturbs the other.
    /// </summary>
    public class GLMH02101Tests
    {
        GLMH02101Runtime _rt;

        [SetUp]
        public void SetUp()
        {
            _rt = new GLMH02101Runtime();
        }

        [Test]
        public void McpFlexion_AndSpread_AreIndependent()
        {
            // set flexion first, then spread: flexion must survive
            _rt.SetMcpFlexion(0, 0.8f);           // index MCP flexion
            Assert.AreEqual(0.8f, _rt.GetMcpFlexion(0), 1e-5f);

            _rt.SetSpread(0, 0.2f);               // index spread
            Assert.AreEqual(0.2f, _rt.GetSpread(0), 1e-5f);
            Assert.AreEqual(0.8f, _rt.GetMcpFlexion(0), 1e-5f,
                "writing spread must NOT perturb MCP flexion");

            // and the reverse order: spread first, then flexion
            _rt.SetSpread(1, 0.3f);
            _rt.SetMcpFlexion(1, 0.6f);
            Assert.AreEqual(0.3f, _rt.GetSpread(1), 1e-5f,
                "writing MCP flexion must NOT perturb spread");
        }

        [Test]
        public void Fingers_AreIndependentOfEachOther()
        {
            _rt.SetMcpFlexion(0, 1f);
            _rt.SetMcpFlexion(1, 0f);
            _rt.SetMcpFlexion(2, 0.5f);
            _rt.SetMcpFlexion(3, 0.25f);

            Assert.AreEqual(1f, _rt.GetMcpFlexion(0), 1e-5f);
            Assert.AreEqual(0f, _rt.GetMcpFlexion(1), 1e-5f);
            Assert.AreEqual(0.5f, _rt.GetMcpFlexion(2), 1e-5f);
            Assert.AreEqual(0.25f, _rt.GetMcpFlexion(3), 1e-5f);

            _rt.SetSpread(2, 0.9f);
            Assert.AreEqual(0.9f, _rt.GetSpread(2), 1e-5f);
            Assert.AreEqual(0.5f, _rt.GetMcpFlexion(2), 1e-5f,
                "middle MCP flexion is untouched by a middle spread write");
        }

        [Test]
        public void ChannelLayout_MatchesFrozen20ControlContract()
        {
            Assert.AreEqual(4, GLMH02101Runtime.McpFlexionChannel(0), "index MCP flexion = 4");
            Assert.AreEqual(8, GLMH02101Runtime.McpFlexionChannel(1), "middle MCP flexion = 8");
            Assert.AreEqual(12, GLMH02101Runtime.McpFlexionChannel(2), "ring MCP flexion = 12");
            Assert.AreEqual(16, GLMH02101Runtime.McpFlexionChannel(3), "little MCP flexion = 16");

            Assert.AreEqual(7, GLMH02101Runtime.SpreadChannel(0), "index spread = 7");
            Assert.AreEqual(11, GLMH02101Runtime.SpreadChannel(1), "middle spread = 11");
            Assert.AreEqual(15, GLMH02101Runtime.SpreadChannel(2), "ring spread = 15");
            Assert.AreEqual(19, GLMH02101Runtime.SpreadChannel(3), "little spread = 19");

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => GLMH02101Runtime.McpFlexionChannel(4), "the thumb is out of scope");
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => GLMH02101Runtime.SpreadChannel(-1));
        }

        [Test]
        public void Clamping_NonFiniteToZero_OutOfRangeClamped()
        {
            _rt.SetMcpFlexion(0, float.NaN);
            Assert.AreEqual(0f, _rt.GetMcpFlexion(0), 1e-5f, "NaN clamps to 0");
            _rt.SetMcpFlexion(0, 2f);
            Assert.AreEqual(1f, _rt.GetMcpFlexion(0), 1e-5f, "values clamp to 0..1");
            _rt.SetSpread(0, -0.5f);
            Assert.AreEqual(0f, _rt.GetSpread(0), 1e-5f, "negative clamps to 0");
        }

        [Test]
        public void AtomicArrays_ExactFourRequired()
        {
            _rt.SetAllMcpFlexion(new float[] { 0.1f, 0.2f, 0.3f, 0.4f });
            _rt.SetAllSpread(new float[] { 0.5f, 0.6f, 0.7f, 0.8f });

            Assert.AreEqual(0.1f, _rt.GetMcpFlexion(0), 1e-5f);
            Assert.AreEqual(0.4f, _rt.GetMcpFlexion(3), 1e-5f);
            Assert.AreEqual(0.8f, _rt.GetSpread(3), 1e-5f);

            Assert.Throws<System.ArgumentException>(() => _rt.SetAllMcpFlexion(new float[] { 0.1f }));
            Assert.Throws<System.ArgumentException>(() => _rt.SetAllSpread(null));
        }

        [Test]
        public void Project_PassesNonScopeChannelsVerbatim_OverwritesScopeChannels()
        {
            _rt.SetMcpFlexion(1, 0.7f);  // middle MCP flexion
            _rt.SetSpread(2, 0.15f);     // ring spread

            var frame = new float[20];
            for (int i = 0; i < 20; i++) frame[i] = 0.05f;

            var output = _rt.Project(frame);

            Assert.AreEqual(20, output.Length);
            Assert.AreEqual(0.7f, output[8], 1e-5f, "middle MCP flexion carries the adapter state");
            Assert.AreEqual(0.15f, output[15], 1e-5f, "ring spread carries the adapter state");
            Assert.AreEqual(0.05f, output[0], 1e-5f, "thumb MCP passes through verbatim");
            Assert.AreEqual(0.05f, output[5], 1e-5f, "index PIP passes through verbatim");
            Assert.AreNotSame(frame, output, "the input frame is never mutated");
            Assert.AreEqual(0.05f, frame[8], 1e-5f, "the INPUT frame is untouched");
        }

        [Test]
        public void Snapshot_IsADefensiveCopy()
        {
            _rt.SetMcpFlexion(0, 0.9f);
            var snap = _rt.Snapshot();
            snap[4] = 0.123f; // tamper
            Assert.AreEqual(0.9f, _rt.Snapshot()[4], 1e-5f,
                "tampering with a snapshot cannot rewrite the adapter state");
        }
    }
}
