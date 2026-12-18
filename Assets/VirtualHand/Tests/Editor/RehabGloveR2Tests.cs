// Rehab glove module r2 acceptance: bilateral mirror, CSV experiment
// recording, the runtime read-out API and the per-hand simulated clock
// fix. Pure EditMode — no scene. Lane discipline is the point of
// several assertions: mirror output is ESTIMATED, raw simulated frames
// stay PRESET, nothing claims a real device.
using System;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR2Tests
    {
        [Test] public void IntentClipRetainsProvenanceAndStopsOnMissingData()
        {
            string old=Environment.GetEnvironmentVariable("NEURALIFE_R2_REPLAY");
            string path=Path.GetTempFileName();
            try
            {
                File.WriteAllText(path,"R2_INTENT,2,PRED\n0,0,REST\n1,100,CLOSE\n2,200,HOLD\n3,300,OPEN\n4,400,CLOSE\n5,500,HOLD\n6,600,HOLD\n7,700,STOP\n");
                Environment.SetEnvironmentVariable("NEURALIFE_R2_REPLAY",path);
                var input=new PracticeSource { info=new SessionInfo{kind=InputKind.Wave} };
                input.Connect();
                Assert.AreEqual("R2-PRED",input.Name);
                Assert.True(input.TryReadFrame(SeatedHandSide.Right,0,out var f));
                Assert.AreEqual(0,f.Bend[1]);
                Assert.True(input.TryReadFrame(SeatedHandSide.Right,.11,out f));
                Assert.AreEqual(GloveProvenance.Preset,f.Provenance);
                Assert.AreEqual(input.Name,f.SourceId);
                CollectionAssert.AreEqual(new[]{.72f,.72f,.72f,.72f,.72f},f.Bend);
                Assert.True(input.TryReadFrame(SeatedHandSide.Left,.11,out f));
                CollectionAssert.AreEqual(new float[5],f.Bend);
                Assert.True(input.TryReadFrame(SeatedHandSide.Right,.21,out f));
                Assert.AreEqual("HOLD",input.Command);
                Assert.True(input.TryReadFrame(SeatedHandSide.Right,.31,out f));
                CollectionAssert.AreEqual(new float[5],f.Bend);
                Assert.False(input.TryReadFrame(SeatedHandSide.Right,.61,out f));
                Assert.AreEqual("STOP",input.Command);
                Assert.False(input.IsConnected);
                input.Connect();
                Assert.True(input.TryReadFrame(SeatedHandSide.Right,1,out f));
                Assert.AreEqual("REST",input.Command);
                input.info.kind=InputKind.Manual;
                input.values[1][3]=.4f;
                Assert.True(input.TryReadFrame(SeatedHandSide.Right,1.1,out f));
                Assert.AreEqual("desktop",f.SourceId);
                Assert.AreEqual(.4f,f.Bend[3]);
            }
            finally
            {
                Environment.SetEnvironmentVariable("NEURALIFE_R2_REPLAY",old);
                File.Delete(path);
            }
        }

        static GloveFrame Frame(SeatedHandSide hand,
            params float[] bend)
        {
            return new GloveFrame
            {
                Hand = hand,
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
        public void Mirror_CopiesBend_RetargetsHand_LabelsEstimated()
        {
            var source = Frame(SeatedHandSide.Right,
                0.1f, 0.3f, 0.5f, 0.7f, 0.9f);
            var mirrored = GloveMirror.Mirror(source, SeatedHandSide.Left);
            Assert.AreEqual(SeatedHandSide.Left, mirrored.Hand,
                "the mirror targets the other hand");
            Assert.AreEqual(GloveProvenance.Estimated, mirrored.Provenance,
                "mirror output is an algorithm estimate by contract");
            Assert.IsTrue(mirrored.SourceId.Contains("mirror"));
            for (var f = 0; f < GloveFingers.Count; f++)
                Assert.AreEqual(source.Bend[f], mirrored.Bend[f], 1e-6f,
                    "bend copies through at gain 1");
        }

        [Test]
        public void Mirror_GainScalesAndClamps()
        {
            var source = Frame(SeatedHandSide.Right,
                0.8f, 0.5f, 0f, 1f, 0.5f);
            var mirrored = GloveMirror.Mirror(source, SeatedHandSide.Left,
                1.5f);
            Assert.AreEqual(1f, mirrored.Bend[0], 1e-6f,
                "0.8 * 1.5 clamps to the unit range");
            Assert.AreEqual(0.75f, mirrored.Bend[1], 1e-6f);
            Assert.AreEqual(0f, mirrored.Bend[2], 1e-6f);
            Assert.AreEqual(1f, mirrored.Bend[3], 1e-6f);
            Assert.AreEqual(0.75f, mirrored.Bend[4], 1e-6f);
        }

        [Test]
        public void Mirror_RejectsSameHandTarget()
        {
            var source = Frame(SeatedHandSide.Right,
                0f, 0f, 0f, 0f, 0f);
            Assert.Throws<ArgumentException>(() =>
                GloveMirror.Mirror(source, SeatedHandSide.Right));
            Assert.Throws<ArgumentNullException>(() =>
                GloveMirror.Mirror(null, SeatedHandSide.Left));
        }

        [Test]
        public void CsvRecorder_LongFormat_CarriesLaneAndTimestamp()
        {
            var rec = new GloveCsvRecorder();
            rec.Record(Frame(SeatedHandSide.Right,
                0.25f, 0f, 0f, 0f, 0f));
            var measured = Frame(SeatedHandSide.Left,
                0.5f, 0f, 0f, 0f, 0f);
            measured.Provenance = GloveProvenance.Measured;
            rec.Record(measured);
            Assert.AreEqual(10, rec.RecordCount,
                "five rows per recorded frame");
            var csv = rec.BuildCsv();
            var lines = csv.Split(new[] { '\r', '\n' },
                System.StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(11, lines.Length, "header + 10 rows");
            Assert.AreEqual(GloveCsvRecorder.Header, lines[0]);
            var row = lines[1].Split(',');
            Assert.AreEqual("1.000", row[0], "invariant timestamp");
            Assert.AreEqual("Right", row[1]);
            Assert.AreEqual("Thumb", row[3]);
            Assert.AreEqual("0.2500", row[4], "invariant decimal point");
            Assert.AreEqual("Preset", row[5], "source lane kept verbatim");
            var row10 = lines[10].Split(',');
            Assert.AreEqual("Measured", row10[5],
                "the second frame keeps its own lane");
        }

        [Test]
        public void CsvRecorder_WriteReadRoundTrip()
        {
            var rec = new GloveCsvRecorder();
            rec.Record(Frame(SeatedHandSide.Right, 0.5f, 0.5f, 0.5f,
                0.5f, 0.5f));
            var path = Path.Combine(Path.GetTempPath(),
                "glm-glove-r2-roundtrip.csv");
            try
            {
                rec.WriteCsv(path);
                var lines = File.ReadAllLines(path);
                Assert.AreEqual(6, lines.Length, "header + 5 finger rows");
                var row = lines[1].Split(',');
                var bend = float.Parse(row[4],
                    CultureInfo.InvariantCulture);
                Assert.AreEqual(0.5f, bend, 1e-4f,
                    "the bend survives the file round trip");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void SimulatedSource_BothHandsAdvanceIndependently()
        {
            var src = new SimulatedGloveSource(
                SimulatedGloveSource.Mode.Continuous);
            src.TryReadFrame(SeatedHandSide.Left, 0.0, out var l1);
            src.TryReadFrame(SeatedHandSide.Right, 0.0, out var r1);
            src.TryReadFrame(SeatedHandSide.Left, 0.5, out var l2);
            src.TryReadFrame(SeatedHandSide.Right, 0.5, out var r2);
            Assert.AreNotEqual(l1.Bend[0], l2.Bend[0]);
            Assert.AreNotEqual(r1.Bend[0], r2.Bend[0],
                "the second-polled hand has its own clock — " +
                "it must not freeze in continuous mode");
        }

        GameObject _runtimeGo;

        [TearDown]
        public void TearDown()
        {
            if (_runtimeGo != null)
                UnityEngine.Object.DestroyImmediate(_runtimeGo);
            _runtimeGo = null;
        }

        [Test]
        public void Runtime_MirrorDrivesDisconnectedHand_EstimatedLane()
        {
            _runtimeGo = new GameObject("glove-runtime");
            var rt = _runtimeGo.AddComponent<GloveRehabRuntime>();
            rt.mirrorEnabled = true;
            rt.mirrorHealthyHand = SeatedHandSide.Right;
            ((SimulatedGloveSource)rt.DataSource).ForceDisconnect(
                SeatedHandSide.Left, true);

            rt.Tick(1.0);
            Assert.IsTrue(rt.TryGetBends(SeatedHandSide.Right, out var h1),
                "the healthy side produces frames");
            Assert.IsTrue(rt.TryGetBends(SeatedHandSide.Left, out var a1),
                "the disconnected side is driven by the mirror");
            Assert.AreEqual(GloveProvenance.Estimated,
                rt.GetLastProvenance(SeatedHandSide.Left),
                "mirrored data is labelled ESTIMATED");
            Assert.IsFalse(rt.LeftConnected,
                "connection state stays honest while mirroring");
            for (var f = 0; f < GloveFingers.Count; f++)
                Assert.AreEqual(h1[f], a1[f], 1e-6f,
                    "affected bends follow the healthy bends");

            rt.Tick(2.0);
            rt.TryGetBends(SeatedHandSide.Left, out var a2);
            Assert.AreNotEqual(a1[0], a2[0],
                "the mirror tracks the healthy side live");
        }

        [Test]
        public void Runtime_Recording_CapturesRawAndPipelineLanes()
        {
            _runtimeGo = new GameObject("glove-runtime");
            var rt = _runtimeGo.AddComponent<GloveRehabRuntime>();
            rt.recordFrames = true;
            rt.Tick(1.0);
            Assert.AreEqual(20, rt.Recorder.RecordCount,
                "per connected hand: 5 raw (PRESET) + 5 pipeline " +
                "(ESTIMATED) rows");
            var csv = rt.Recorder.BuildCsv();
            Assert.IsTrue(csv.Contains(",Preset,"),
                "raw rows keep the source lane");
            Assert.IsTrue(csv.Contains(",Estimated,"),
                "pipeline rows are labelled ESTIMATED");
            rt.Recorder.Clear();
            Assert.AreEqual(0, rt.Recorder.RecordCount);
        }
    }
}
