// Rehab glove module r12 acceptance: the multimodal input seam.
// Pure EditMode — the simulated EMG source's contract, the assessment
// controller's aux-source priority, and the lane discipline of the
// samples that reach the participation co-statistics.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR12Tests
    {
        [Test]
        public void SimulatedEmg_ProducesPresetSamplesInUnitRange()
        {
            var source = new SimulatedEmgSource();
            Assert.AreEqual(GloveProvenance.Preset, source.Provenance,
                "the simulated device is PRESET, never a device claim");
            Assert.IsTrue(source.TryReadActivation(
                SeatedHandSide.Right, 0.0, out var first));
            Assert.AreEqual(SimulatedEmgSource.SourceName,
                first.SourceId);
            for (var i = 1; i <= 30; i++)
            {
                source.TryReadActivation(SeatedHandSide.Right,
                    i * 0.1, out var sample);
                Assert.GreaterOrEqual(sample.EmgActivation, 0f);
                Assert.LessOrEqual(sample.EmgActivation, 1f);
                Assert.AreEqual(GloveProvenance.Preset,
                    sample.Provenance);
            }
        }

        [Test]
        public void SimulatedEmg_DisconnectStopsReads()
        {
            var source = new SimulatedEmgSource();
            Assert.IsTrue(source.IsConnected);
            source.Disconnect();
            Assert.IsFalse(source.IsConnected);
            Assert.IsFalse(source.TryReadActivation(
                SeatedHandSide.Right, 1.0, out _),
                "a disconnected device yields no samples");
            source.Connect();
            Assert.IsTrue(source.TryReadActivation(
                SeatedHandSide.Right, 2.0, out _),
                "reconnect restores reads");
        }

        [Test]
        public void SimulatedEmg_HandsTrackIndependently()
        {
            var source = new SimulatedEmgSource();
            source.TryReadActivation(SeatedHandSide.Left, 0.0, out _);
            source.TryReadActivation(SeatedHandSide.Right, 0.0, out _);
            source.TryReadActivation(SeatedHandSide.Left, 1.0, out var l);
            source.TryReadActivation(SeatedHandSide.Right, 1.0, out var r);
            Assert.AreNotEqual(l.EmgActivation, r.EmgActivation,
                "per-hand phases differ — the waves are not identical");
            // a rewound timestamp yields no data, never a fake sample
            Assert.IsFalse(source.TryReadActivation(
                SeatedHandSide.Left, 0.5, out _));
        }

        [Test]
        public void Controller_AuxSourceOverridesManualField()
        {
            var go = new GameObject("assessment-mount");
            try
            {
                var runtime = go.AddComponent<GloveRehabRuntime>();
                var controller = go.AddComponent<GloveAssessmentController>();
                controller.runtime = runtime;
                controller.ResetSession(GloveProvenance.Estimated);
                controller.auxSource = new SimulatedEmgSource();
                controller.emgActivation = 0.9f; // must be ignored

                runtime.SetMode(SimulatedGloveSource.Mode.TriggerFist);
                runtime.Tick(0.0);
                controller.TickAssessment(0.01);
                for (var i = 1; i <= 5; i++)
                {
                    runtime.Tick(i * 0.1);
                    controller.TickAssessment(i * 0.1 + 0.01);
                }
                var participation = controller.BuildParticipation();
                Assert.AreEqual(6, participation.EmgSampleCount,
                    "the aux source fed every tick");
                Assert.AreNotEqual(0.9, participation.MeanEmgActivation,
                    "the manual field is overridden by the aux source");
                Assert.LessOrEqual(participation.MeanEmgActivation, 1.0);
                Assert.GreaterOrEqual(participation.MeanEmgActivation,
                    0.0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Controller_WithoutAuxSource_ManualFieldStillWorks()
        {
            var go = new GameObject("assessment-mount");
            try
            {
                var runtime = go.AddComponent<GloveRehabRuntime>();
                var controller = go.AddComponent<GloveAssessmentController>();
                controller.runtime = runtime;
                controller.ResetSession(GloveProvenance.Estimated);
                controller.emgActivation = 0.3f; // manual proxy

                runtime.Tick(0.0);
                controller.TickAssessment(0.01);
                runtime.Tick(0.5);
                controller.TickAssessment(0.51);
                var participation = controller.BuildParticipation();
                Assert.AreEqual(0.3, participation.MeanEmgActivation,
                    1e-6, "no aux source: the manual field flows through");
                Assert.AreEqual(2, participation.EmgSampleCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
