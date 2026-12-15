// Rehab glove module r1 acceptance: data contract, simulated source,
// the three P0 algorithms (filter, calibration, 20-channel mapping)
// and the runtime's disconnect handling. Pure EditMode — no scene.
// PRESET lane stays PRESET; measured input becomes ESTIMATED after
// smoothing; nothing here claims a real device.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGlovePipelineTests
    {
        static GloveFrame Frame(params float[] bend)
        {
            return new GloveFrame
            {
                Hand = SeatedHandSide.Right,
                TimeS = 1.0,
                Provenance = GloveProvenance.Preset,
                SourceId = "test",
                Bend = new[]
                {
                    bend[0], bend[1], bend[2], bend[3], bend[4],
                },
            };
        }

        [Test]
        public void SimulatedSource_Continuous_ProducesDistinctFingers()
        {
            var src = new SimulatedGloveSource(
                SimulatedGloveSource.Mode.Continuous);
            Assert.IsTrue(src.TryReadFrame(SeatedHandSide.Right, 0.0,
                out var f1));
            Assert.IsTrue(src.TryReadFrame(SeatedHandSide.Right, 0.5,
                out var f2));
            Assert.AreEqual(GloveProvenance.Preset, f2.Provenance,
                "simulated data is PRESET, never a device claim");
            Assert.AreEqual(5, f2.Bend.Length);
            // different rates/phases per finger -> not all equal
            Assert.AreNotEqual(f2.Bend[0], f2.Bend[1],
                "per-finger curves differ");
            // the read advanced the state: two timestamps disagree
            Assert.AreNotEqual(f1.Bend[0], f2.Bend[0]);
        }

        [Test]
        public void SimulatedSource_TriggerFist_AllFingersTogether()
        {
            var src = new SimulatedGloveSource(
                SimulatedGloveSource.Mode.TriggerFist);
            src.TryReadFrame(SeatedHandSide.Right, 0.0, out _);
            src.TryReadFrame(SeatedHandSide.Right, 1.0, out var f);
            var min = Mathf.Min(Mathf.Min(Mathf.Min(f.Bend[0], f.Bend[1]),
                    f.Bend[2]), Mathf.Min(f.Bend[3], f.Bend[4]));
            var max = Mathf.Max(Mathf.Max(Mathf.Max(f.Bend[0], f.Bend[1]),
                    f.Bend[2]), Mathf.Max(f.Bend[3], f.Bend[4]));
            Assert.AreEqual(min, max, 1e-4f,
                "trigger mode bends all five fingers together");
        }

        [Test]
        public void SimulatedSource_ForcedDisconnect_StopsFrames()
        {
            var src = new SimulatedGloveSource();
            Assert.IsTrue(src.IsConnected);
            src.ForceDisconnect(SeatedHandSide.Left, true);
            Assert.IsFalse(src.TryReadFrame(SeatedHandSide.Left, 1.0,
                out _), "a forced drop-out stops frames");
            Assert.IsFalse(src.IsConnected,
                "connection state reflects the drop-out");
            Assert.IsTrue(src.TryReadFrame(SeatedHandSide.Right, 1.0,
                out _), "the other hand is unaffected");
            src.Connect();
            Assert.IsTrue(src.TryReadFrame(SeatedHandSide.Left, 2.0,
                out _), "reconnect restores reads");
        }

        [Test]
        public void Smoother_ConvergesTowardInput_WithoutOvershoot()
        {
            var smoother = new GloveSmoother(0.35f);
            var raw = Frame(1f, 1f, 1f, 1f, 1f);
            var prev = 0f;
            for (var i = 0; i < 50; i++)
            {
                var s = smoother.Filter(raw);
                Assert.LessOrEqual(s.Bend[0], 1f + 1e-5f,
                    "no overshoot past the raw bend");
                Assert.GreaterOrEqual(s.Bend[0], prev - 1e-5f,
                    "monotone convergence on a constant input");
                prev = s.Bend[0];
            }
            Assert.AreEqual(1f, prev, 0.01f, "converged to the raw bend");
        }

        [Test]
        public void Smoother_MeasuredInput_BecomesEstimated()
        {
            var smoother = new GloveSmoother();
            var measured = Frame(0.5f, 0.5f, 0.5f, 0.5f, 0.5f);
            measured.Provenance = GloveProvenance.Measured;
            var outFrame = smoother.Filter(measured);
            Assert.AreEqual(GloveProvenance.Estimated, outFrame.Provenance,
                "a smoothed measurement is an estimate");
            var preset = Frame(0.5f, 0.5f, 0.5f, 0.5f, 0.5f);
            var outPreset = smoother.Filter(preset);
            Assert.AreEqual(GloveProvenance.Estimated, outPreset.Provenance,
                "smoothing an estimate lane keeps it an estimate");
        }

        [Test]
        public void Calibration_PersonalRange_RescalesToFullSpan()
        {
            var cal = new GloveCalibration();
            Assert.IsFalse(cal.IsCalibrated);
            // observe a personal range of 0.2..0.6 for the right index
            // (Frame's first slot is the thumb; the index finger is
            // the second slot)
            cal.Observe(Frame(0f, 0.2f, 0f, 0f, 0f));
            cal.Observe(Frame(0f, 0.6f, 0f, 0f, 0f));
            Assert.IsFalse(cal.IsCalibrated,
                "the left hand has not been observed yet");
            // both hands observed
            cal.Observe(new GloveFrame
            {
                Hand = SeatedHandSide.Left,
                Bend = new float[5],
            });
            cal.Observe(new GloveFrame
            {
                Hand = SeatedHandSide.Left,
                Bend = new float[5],
            });
            Assert.IsFalse(cal.IsCalibrated,"Single samples and flat fingers cannot validate both hands");
            // the personal 0.2..0.6 maps 0..1
            var low = cal.Normalize(SeatedHandSide.Right,
                GloveFingers.Index, 0.2f);
            var high = cal.Normalize(SeatedHandSide.Right,
                GloveFingers.Index, 0.6f);
            Assert.AreEqual(0f, low, 1e-4f, "personal min maps to 0");
            Assert.AreEqual(1f, high, 1e-4f, "personal max maps to 1");
            var mid = cal.Normalize(SeatedHandSide.Right,
                GloveFingers.Index, 0.4f);
            Assert.AreEqual(0.5f, mid, 1e-3f);
            foreach(var hand in new[]{SeatedHandSide.Left,SeatedHandSide.Right})
                for(int i=1;i<=44;i++)
                {
                    var sample=GloveFrame.Neutral(hand,i*.05,GloveProvenance.Preset,"cal");
                    if(i>21)System.Array.Fill(sample.Bend,.7f);
                    cal.Observe(sample);
                }
            Assert.IsTrue(cal.IsCalibrated);
        }

        [Test]
        public void ChannelMap_FrozenContract_TwentyChannels()
        {
            var mapped = GloveToChannels.Map(Frame(
                0f, 0.5f, 1f, 0f, 1f));
            Assert.AreEqual(20, mapped.Length);
            Assert.AreEqual(20, HandSynergyDecoder.ControlNames.Length,
                "the frozen contract is 20 channels");

            // thumb: bend 0 -> all four thumb channels 0
            Assert.AreEqual(0f, mapped[0], 1e-6f);
            Assert.AreEqual(0f, mapped[3], 1e-6f, "opposition included");
            // index bend 0.5: MCP 0.5, PIP 0.425, DIP 0.35, spread 0.5
            Assert.AreEqual(0.5f, mapped[4], 1e-6f);
            Assert.AreEqual(0.5f * 0.85f, mapped[5], 1e-6f);
            Assert.AreEqual(0.5f * 0.70f, mapped[6], 1e-6f);
            Assert.AreEqual(0.5f, mapped[7], 1e-6f, "spread opposes bend");
            // middle bend 1: MCP 1, spread 0
            Assert.AreEqual(1f, mapped[8], 1e-6f);
            Assert.AreEqual(0f, mapped[11], 1e-6f);
            // little bend 1
            Assert.AreEqual(1f, mapped[16], 1e-6f);
        }

        [Test]
        public void ChannelMap_AllValuesValid_ForDriverContract()
        {
            // HandRigDriver.SetControls rejects NaN/Infinity/out-of-range
            // frames; the map must never produce one from any bend input
            for (var v = 0f; v <= 1.01f; v += 0.1f)
            {
                var mapped = GloveToChannels.Map(Frame(
                    v, v, v, v, v));
                foreach (var c in mapped)
                {
                    Assert.IsTrue(float.IsFinite(c));
                    Assert.GreaterOrEqual(c, 0f);
                    Assert.LessOrEqual(c, 1f);
                }
            }
        }
    }
}
