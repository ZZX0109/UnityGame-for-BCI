using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class RehabGloveFirstPassTests
    {
        const string Evidence = "BuildOutput/G1Regression/";
        [OneTimeSetUp] public void Isolate(){Directory.CreateDirectory(Evidence);}
        const SeatedHandSide R = SeatedHandSide.Right, L = SeatedHandSide.Left;
        static GloveFrame Frame(double t, float x = 0, SeatedHandSide side = R)
        {
            var f = GloveFrame.Neutral(side, t, GloveProvenance.Preset, "synthetic");
            f.ReceivedS = t; f.Sequence = (long)(t * 1e6) + 1; f.Origin = f.Provenance;
            Array.Fill(f.Bend, x);
            return f;
        }
        static ExerciseSession Score(Exercise task = Exercise.Ball) => new ExerciseSession(
            new SessionInfo { task = task, hand = R, kind = InputKind.Manual, goal = task == Exercise.Finger ? 5 : 3 });

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(90)]
        public void StandardCycles(int hz)
        {
            var score = Score();
            var a = new SimulatedGloveSource(SimulatedGloveSource.Mode.TriggerFist);
            var b = new SimulatedGloveSource(SimulatedGloveSource.Mode.TriggerFist);
            var ema = new GloveSmoother();
            for (int i = 0; i < 12 * hz; i++)
            {
                double t = (double)i / hz;
                a.TryReadFrame(L, t, out _);
                a.TryReadFrame(R, t, out var f);
                b.TryReadFrame(R, t, out var g);
                Assert.AreEqual(g.Bend[0], f.Bend[0]);
                a.TryReadFrame(R, t, out var again);
                Assert.AreEqual(f.Bend[0], again.Bend[0]);
                score.Accept(ema.Filter(f));
            }
            Assert.AreEqual(3, score.Done);
            Assert.AreEqual(Phase.Complete, score.Stage);
        }
        [Test]
        public void RejectInvalidSequences()
        {
            foreach (var task in new[] { Exercise.Ball, Exercise.Finger, Exercise.Opposition, Exercise.Cup })
            {
                var score = Score(task);
                score.Accept(Frame(0));
                for (int i = 1; i <= 90; i++) score.Accept(Frame(i * .1, .5f));
                Assert.AreEqual(0, score.Done);
                for (int i = 91; i <= 140; i++) score.Accept(Frame(i * .1, 1));
                Assert.AreEqual(0, score.Done);
                if (task == Exercise.Opposition || task == Exercise.Finger) Assert.AreEqual(Phase.Approach, score.Stage);
            }
            var pair = Score(Exercise.Both);
            for (int i = 0; i < 100; i++) pair.Accept(Frame(i * .1, i == 0 ? 0 : 1), Frame(0, 1, L));
            Assert.AreEqual(Phase.Open, pair.Stage);
            pair.Accept(Frame(10), GloveMirror.Mirror(Frame(10), L));
            Assert.AreEqual(Phase.Open, pair.Stage);
            var g = Score(); g.Accept(Frame(0));
            for (int i = 1; i <= 5; i++) g.Accept(Frame(i * .1, 1));
            g.Accept(Frame(4.5, 1)); Assert.AreEqual(Phase.Open, g.Stage);
            for (int i = 46; i <= 70; i++) g.Accept(Frame(i * .1, 1));
            Assert.AreEqual(Phase.Open, g.Stage);
            for (int i = 71; i < 122; i++) g.Accept(Frame(i * .1, i % 2 == 0 ? .65f : .3f));
            Assert.AreEqual(0, g.Done);
        }
        [TestCase(.15f, false)]
        [TestCase(.35f, true)]
        public void CupGrace(float grace, bool success)
        {
            var score = Score(Exercise.Cup); score.Info.grace = grace;
            for (int i = 0; i <= 16; i++) score.Accept(Frame(i * .1, i == 0 ? 0 : i == 7 || i == 8 ? .9f : .66f));
            Assert.AreEqual(success, score.Stage == Phase.Release);
            for (int i = 17; i <= 100; i++) score.Accept(Frame(i * .1, .66f));
            Assert.AreEqual(0, score.Done);
        }
        [TestCase(30, 90)]
        [TestCase(90, 30)]
        public void EqualDisplacement(int a, int b)
        {
            var p = new GloveParticipationAnalyzer(R);
            for (int i = 0; i <= a; i++) p.Observe(Frame((double)i / a, (float)i / a), false);
            for (int i = 1; i <= b; i++) p.Observe(Frame(1 + (double)i / b, 1 - (float)i / b), true);
            Assert.AreEqual(.5, p.Build().ParticipationIndex, .01);
        }
        [Test]
        public void UnknownIsNotZero()
        {
            var p = new GloveParticipationAnalyzer(R);
            var a = new GlovePerformanceAnalyzer(R, GloveProvenance.Preset);
            for (int i = 0; i < 33; i++) { p.Observe(Frame(i), false); a.Observe(Frame(i)); }
            Assert.IsTrue(float.IsNaN(p.Build().ParticipationIndex));
            Assert.AreEqual(0, a.Build().ValidPairs);
            Assert.IsTrue(float.IsNaN(a.Build().Individuation));
        }
        [Test]
        public void ReadOnlySource()
        {
            var src = new ReadOnlyGlove("fixture"); src.Connect();
            var f = Frame(.1); f.Provenance = GloveProvenance.Measured;
            Assert.IsFalse(src.Submit(f)); f.SourceId = "fixture"; f.ValidMask = 30;
            Assert.IsFalse(src.Submit(f)); f.ValidMask = 31; f.Bend[3] = float.NaN;
            Assert.IsFalse(src.Submit(f)); f.Bend[3] = .2f;
            Assert.IsTrue(src.Submit(f)); Assert.IsFalse(src.Submit(f));
            Assert.IsTrue(src.TryReadFrame(R, .11, out var raw));
            Assert.AreEqual(SampleStatus.Fresh, SampleGate.Check(true, raw, null, R, .11, .3, true));
            Assert.AreEqual(SampleStatus.Stale, SampleGate.Check(true, raw, raw, R, .11, .3, true));
            Assert.AreEqual(SampleStatus.Missing, SampleGate.Check(false, null, raw, R, .12, .3, true));
            Assert.AreEqual(SampleStatus.Stale, SampleGate.Check(false, null, raw, R, 1, .3, true));
            src.Disconnect(); Assert.IsFalse(src.TryReadFrame(R, 1, out _));
        }
        [Test]
        public void CalibrationAndControlOrdering()
        {
            foreach (var hand in new[] { L, R })
            {
                var fit = new FitProfile { key = hand.ToString(), version = "fixture" };
                var c = new CalibrationWindow();
                Assert.IsFalse(c.Add(Frame(0, 0, hand), out _));
                for (int i = 1; i <= 20; i++) if (c.Add(Frame(i * .05, .1f, hand), out var v)) fit.open = v;
                Assert.IsFalse(fit.Valid(fit.key));
                for (int i = 21; i <= 40; i++) if (c.Add(Frame(i * .05, .9f, hand), out var v)) fit.closed = v;
                Assert.IsTrue(fit.Valid(fit.key));
                File.WriteAllText(Evidence + "fit-" + hand + ".json", JsonUtility.ToJson(fit));
                for (int i = 0; i < 5; i++)
                {
                    var input = new float[5]; input[i] = fit.Normalize(i, .9f); var controls = new float[20];
                    FitProfile.Map(input, controls, fit);
                    Assert.IsTrue(HandRigDriver.IsValidControlArray(controls));
                    for (int j = 0; j < 5; j++) Assert.AreEqual(i == j, controls[4 * j] > .5f);
                }
                fit.closed[0] = .11f; Assert.IsFalse(fit.Valid(fit.key));
            }
        }
        [Test]
        public void Multimodal()
        {
            using var w = File.CreateText(Evidence + "timeline.csv");
            var lane = new ObservationTimeline(w);
            bool Send(int id, SignalType kind, double t, double? delta = 0) => lane.Receive(id, kind, t, t, 1, GloveProvenance.Preset, delta);
            Send(0, SignalType.Intent, 0, null); Send(0, SignalType.Emg, .01, null);
            Assert.IsFalse(Send(0, SignalType.Movement, .02));
            Assert.IsFalse(Send(1, SignalType.Permission, .03, null));
            Assert.IsFalse(Send(1, SignalType.Permission, .04, -1));
            Assert.IsTrue(Send(1, SignalType.Permission, .05));
            Assert.IsFalse(Send(1, SignalType.Permission, .06));
            Assert.IsTrue(Send(1, SignalType.Cancel, .1));
            Assert.IsFalse(Send(1, SignalType.Acknowledgement, .2));
            Assert.IsTrue(Send(2, SignalType.Permission, .3));
            Assert.IsFalse(lane.Receive(2, SignalType.Acknowledgement, .1, .305, 1, GloveProvenance.Preset, 0));
            Assert.IsTrue(Send(2, SignalType.Acknowledgement, .31));
            Assert.AreEqual(RequestState.Acknowledged, lane.State);
            lane.Tick(1.5); Assert.AreEqual(RequestState.Expired, lane.State);
            Assert.IsFalse(Send(2, SignalType.Movement, 1.6));
            Send(2, SignalType.Display, 1.7);
        }
        [TestCase(Exercise.Ball, "success")]
        [TestCase(Exercise.Ball, "disconnect")]
        [TestCase(Exercise.Ball, "partial")]
        [TestCase(Exercise.Cup, "cup")]
        [TestCase(Exercise.Finger, "finger")]
        [TestCase(Exercise.Opposition, "coordination")]
        [TestCase(Exercise.Both, "pair")]
        public void RecordAndRecompute(Exercise task, string name)
        {
            var s = Score(task); var info = s.Info;
            info.kind = InputKind.Standard; info.id = name; info.source = "fixture";
            var src = new PracticeSource { info = info };
            string root = Evidence + "Samples";
            string path = Path.Combine(root, name);
            if (File.Exists(Path.Combine(path, "result.json"))) File.Delete(Path.Combine(path, "result.json"));
            using var log = new PracticeLog(root, s);
            var f = new GloveFrame[2];
            var display = new[] { new float[5], new float[5] };
            double t = 0;
            for (int i = 0; i < 30 * info.goal * 4; i++)
            {
                t = i / 30.0;
                src.TryReadFrame(L, t, out f[0]); src.TryReadFrame(R, t, out f[1]);
                foreach (var sample in f) sample.SourceId = info.source;
                if (name == "partial") Array.Fill(f[1].Bend, .42f);
                if (name == "disconnect" && t >= .9 && t < 4.9) { s.Break("disconnect"); f[0] = f[1] = null; }
                else s.Accept(f[1], f[0]);
                for (int side = 0; side < 2; side++) if (f[side] != null) display[side] = f[side].Bend;
                log.Write(t, s.Reason, f, f, display[0], display[1]);
            }
            log.Finish(new Summary { count = s.Done, interruptions = s.Interruptions, seconds = t, match = info.Match, end = "fixture" });
            Assert.AreEqual(name == "partial" ? 0 : name == "disconnect" ? 1 : info.goal, s.Done);
            for (int i = 0; i < 3; i++)
            {
                using var timeline = new Timeline(path); timeline.Advance(30);
                Assert.IsTrue(timeline.Ended); Assert.AreEqual(s.Done, timeline.Session.Done);
            }
        }
        [Test]
        public void IndependentClocksAndStaleHold()
        {
            var s = Score(Exercise.Both);
            for (int i = 0; i < 141; i++)
            {
                float x = i >= 5 && i <= 70 ? 1 : 0;
                double t = i / 60d;
                Assert.AreEqual("waiting", s.Ingest(Frame(t, x), null));
                Assert.AreEqual("", s.Ingest(null, Frame(t + .006, x, L)));
            }
            Assert.AreEqual(1, s.Done);
            for (int i = 141; i < 400; i++) Assert.AreEqual("waiting", s.Ingest(Frame(i / 60d, 1), null));
            Assert.AreEqual(1, s.Done);
            Assert.AreEqual("gap", s.Ingest(null, Frame(6.65, 1, L)));
            var filter = new GloveSmoother();
            var g = Score(); g.Accept(filter.Filter(Frame(0), true));
            for (int i = 1; i < 7; i++) g.Accept(filter.Filter(Frame(i * .1, 1), true));
            g.Break("disconnect"); filter.Clear(1);
            for (int i = 47; i < 98; i++) g.Accept(filter.Filter(Frame(i * .1, 1), true));
            Assert.AreEqual(Phase.Open, g.Stage, "a closed first frame cannot serve as rest");
        }
        [Test]
        public void LimiterResetsOnlyDisconnectedSide()
        {
            var rate = new GloveKinematicLimiter(1);
            rate.Apply(Frame(0, 0, R));
            rate.Apply(Frame(0, 0, L));
            rate.Reset(0);
            Assert.AreEqual(.1f, rate.Apply(Frame(.1, 1, R)).Bend[0], .0001f);
            Assert.AreEqual(1, rate.Apply(Frame(.1, 1, L)).Bend[0]);
        }
        [Test]
        public void MapNoiseAndStep()
        {
            var smooth = new GloveSmoother();
            float prevA = 0, prevB = 0;
            double totalA = 0, totalB = 0;
            int stepA = -1, stepB = -1, invalidA = 0, invalidB = 0;
            var controls = new float[20];
            using var file = File.CreateText(Evidence + "mapping.csv");
            file.WriteLine("frame,raw,old_index_pip,new_index_pip");
            for (int i = 0; i < 180; i++)
            {
                var f = Frame(i / 60d, (i < 90 ? .2f : .9f) + (i % 2 == 0 ? .03f : -.03f));
                var value = smooth.Filter(f, true);
                var legacy = GloveToChannels.Map(value);
                FitProfile.Map(value.Bend, controls, new FitProfile());
                if (!HandRigDriver.IsValidControlArray(legacy)) invalidA++;
                if (!HandRigDriver.IsValidControlArray(controls)) invalidB++;
                float a = legacy[5], b = controls[5];
                file.WriteLine(FormattableString.Invariant($"{i},{f.Bend[1]:R},{a:R},{b:R}"));
                if (i >= 30 && i < 90) { totalA += Math.Abs(a - prevA); totalB += Math.Abs(b - prevB); }
                if (a >= .5f && stepA < 0) stepA = i - 90;
                if (b >= .5f && stepB < 0) stepB = i - 90;
                prevA = a; prevB = b;
            }
            File.WriteAllText(Evidence + "mapping.txt", FormattableString.Invariant($"index PIP mean absolute delta (steady) old={totalA / 60:F6} new={totalB / 60:F6}; threshold .50 frames {stepA}/{stepB}; invalid {invalidA}/{invalidB}"));
            Assert.AreEqual(0, invalidA + invalidB);
            Assert.That(stepB, Is.InRange(0, 6));
        }
        [Test]
        public void LongRecording()
        {
            var s = Score(); s.Info.id = Guid.NewGuid().ToString("N");
            var f = new[] { Frame(0, 0, L), Frame(0) };
            var channels = new float[20]; FitProfile.Map(f[0].Bend, channels, null);
            long start = GC.GetTotalMemory(true), peak = start;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            using var log = new PracticeLog("BuildOutput/Stress", s);
            for (int i = 0; i < 108000; i++)
            {
                double t = i / 60.0;
                foreach (var a in f) { a.TimeS = a.ReceivedS = t; a.Sequence = i + 1; }
                s.Accept(f[1]); log.Write(t, "", f, f, f[0].Bend, f[1].Bend, false, channels, channels);
                if (i % 300 == 0) peak = Math.Max(peak, GC.GetTotalMemory(false));
            }
            log.Finish(new Summary { seconds = 1800, match = s.Info.Match, end = "stress" });
            timer.Stop();
            int rows = File.ReadLines(Path.Combine(log.Folder, "frames.csv")).Count() - 1;
            File.WriteAllText(Evidence + "stress.txt", $"60 Hz accelerated, writer + session, rows={rows}, wall_ms={timer.ElapsedMilliseconds}, managed_start={start}, sampled_peak={peak}, sample_every=300");
            Assert.AreEqual(108000, rows);
            File.AppendAllText(Path.Combine(log.Folder, "frames.csv"), "broken");
            using var tline = new Timeline(log.Folder);
            Assert.Throws<InvalidDataException>(() => tline.Advance(1801));
            Assert.Throws<IOException>(() => new PracticeLog(Path.Combine(log.Folder, "frames.csv"), s));
        }
    }
}
