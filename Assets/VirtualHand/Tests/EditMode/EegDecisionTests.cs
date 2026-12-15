using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class EegDecisionTests
    {
        const string Legacy = "{\"version\":1,\"time\":2.5,\"duration\":2.0,\"intent\":\"rest\"," +
            "\"confidence\":0.41,\"source\":\"prediction\",\"subject\":\"S002\",\"run\":\"R12\"}";
        const string Prefix = "{\"schema\":\"eeg-hand/1\",\"source\":\"prediction\"," +
            "\"dataset\":\"Ofner2017\",\"subject\":\"S02\",\"session\":\"ME\",\"run\":9," +
            "\"trial_id\":\"009-001\",\"seq\":1,\"time_s\":4.5,\"duration_s\":0.5,\"side\":\"R\",";
        const string Class = Prefix + "\"mode\":\"class\",\"action\":\"CLOSE\",\"score\":0.68}";
        static string Second => Class.Replace("009-001", "009-002").Replace("\"seq\":1", "\"seq\":2")
            .Replace("4.5", "5.0").Replace("CLOSE", "REST");

        string _scratch;
        string PathToFile => Path.Combine(_scratch, "eeg_S002_predictions.jsonl");
        static string Sample(string name) => Path.Combine(Application.streamingAssetsPath, "Replays", "eeg", name);

        [SetUp]
        public void SetUp()
        {
            _scratch = Directory.CreateDirectory(Path.Combine(Application.temporaryCachePath,
                "eeg-edit-" + Guid.NewGuid().ToString("N"))).FullName;
        }

        [TearDown]
        public void CleanUp()
        {
            File.Delete(PathToFile);
            File.Delete(Path.Combine(_scratch, "eeg_S002_truth.jsonl"));
            Directory.Delete(_scratch);
        }

        EegRecording Load(string text)
        {
            File.WriteAllText(PathToFile, text, new UTF8Encoding(true));
            return EegDecisionReader.Load(PathToFile);
        }

        void Refused(string text, int line = 1)
        {
            var error = Assert.Throws<IOException>(() => Load(text), text);
            StringAssert.Contains(PathToFile + " line " + line + ":", error.Message);
        }

        [TestCase("S001", 52)]
        [TestCase("S002", 53)]
        [TestCase("S003", 52)]
        public void AllLegacyRunsValidateWithoutRebasing(string subject, int count)
        {
            string path = Sample("eeg_" + subject + "_predictions.jsonl");
            var first = EegDecisionReader.Load(path);
            var last = EegDecisionReader.Load(path, "R14");
            Assert.That(first.Run, Is.EqualTo("R12"));
            Assert.That(first.Count, Is.EqualTo(30));
            Assert.That(first.Count + last.Count, Is.EqualTo(count));
            Assert.That(last.Decisions[0].Time, Is.GreaterThan(first.Duration));
            Assert.That(last.Sha256, Is.EqualTo(first.Sha256));
            Assert.Throws<IOException>(() => EegDecisionReader.Load(path, "R13"));
        }

        static float[] Requests(EegRecording recording)
        {
            var open = PoseLibrary.Rest();
            var fist = PoseLibrary.Fist();
            var baseline = PoseLibrary.Point();
            var target = new float[20];
            var requests = new List<float>();
            foreach (var d in recording.Decisions)
            {
                EegHandMapper.Map(d, open, fist, baseline, target);
                requests.AddRange(target);
            }
            return requests.ToArray();
        }

        [Test]
        public void S002RetainsWrongPredictionWithUnrelatedOrMissingLabels()
        {
            File.Copy(Sample("eeg_S002_predictions.jsonl"), PathToFile);
            string truth = Path.Combine(_scratch, "eeg_S002_truth.jsonl");
            var data = EegDecisionReader.Load(PathToFile);
            CollectionAssert.AreEqual(new[] { 2.5, 6.6, 10.7, 14.8, 18.9 },
                data.Decisions.Take(5).Select(d => d.Time));
            CollectionAssert.AreEqual(new[] { "rest", "right", "right", "right", "rest" },
                data.Decisions.Take(5).Select(d => d.Action));
            var withoutLabels = Requests(data);
            CollectionAssert.AreEqual(PoseLibrary.Fist(), withoutLabels.Skip(20).Take(20));
            CollectionAssert.AreEqual(PoseLibrary.Point(), withoutLabels.Take(20));
            var labels = File.ReadAllLines(Sample("eeg_S002_truth.jsonl"));
            File.WriteAllLines(truth, labels);
            CollectionAssert.AreEqual(withoutLabels, Requests(EegDecisionReader.Load(PathToFile)));
            Assert.Throws<IOException>(() => EegDecisionReader.Load(truth));
            File.WriteAllLines(truth, labels.Reverse());
            CollectionAssert.AreEqual(withoutLabels, Requests(EegDecisionReader.Load(PathToFile)));
        }

        [Test]
        public void LegacyDefaultsAndUnrequestedRunsCannotConcealInvalidInput()
        {
            Refused("");
            Refused(Legacy.Replace("\"version\":1,", ""));
            Refused(Legacy.Replace("\"version\":1", "\"version\":2"));
            Refused(Legacy.Replace("\"intent\":\"rest\",", ""));
            Refused(Legacy.Replace("\"time\":2.5,", ""));
            Refused(Legacy.Replace("2.5", "-1"));
            Refused(Legacy.Replace("2.5", "NaN"));
            Refused(Legacy.Replace("0.41", "\"0.41\""));
            Refused(Legacy.Replace("2.0", "0"));
            Refused(Legacy.Replace("0.41", "1.1"));
            Refused(Legacy.Replace("prediction", "glove"));
            Refused(Legacy.Replace("}", ",\"rightJoints\":[]}"));
            Refused(Legacy.Replace("}", ",\"source\":\"prediction\"}"));
            Refused(Legacy + "\n" + Legacy, 2);
            Refused(Legacy + "\n" + Legacy.Replace("2.5", "1.1"), 2);
            Refused(Legacy + "\n" + Legacy.Replace("R12", "R14").Replace("2.5", "7.5")
                .Replace("prediction", "labels"), 2);
        }

        [Test]
        public void ClassContractRejectsWrongSourcesAndAmbiguousTimes()
        {
            Refused(Class.Replace("prediction", "labels"));
            Refused(Class.Replace("eeg-hand/1", "eeg-hand/2"));
            Refused(Class.Replace("\"R\"", "\"L\""));
            Refused(Class.Replace("CLOSE", "right"));
            Refused(Class.Replace("0.68", "1e999"));
            Refused(Class.Replace("0.68", "1.01"));
            Refused(Class.Replace("0.68", "null"));
            Refused(Class.Replace("0.5", "0"));
            Refused(Class.Replace("4.5", "-0.1"));
            Refused(Class.Replace("\"seq\":1", "\"seq\":1.5"));
            Refused(Class.Replace("}", ",\"expected_action\":\"OPEN\"}"));
            Refused(Class + " trailing");
            Refused(Class + "\n" + Second.Replace("009-002", "009-001"), 2);
            Refused(Class + "\n" + Second.Replace("\"seq\":2", "\"seq\":1"), 2);
            Refused(Class + "\n" + Second.Replace("5.0", "4.6"), 2);
            Refused(Class + "\n" + Second.Replace("5.0", "4.5"), 2);
            Refused(Class + "\n" + Second.Replace("5.0", "3.5"), 2);
            Refused(Class + "\n" + Second.Replace("\"run\":9", "\"run\":10"), 2);
            Refused(Class + "\n" + Second.Replace("ME", "MI"), 2);
            Refused(Class + "\n" + Legacy.Replace("2.5", "8.5"), 2);
        }

        static string Grip => Prefix.Replace("\"duration_s\":0.5", "\"duration_s\":0.125") +
            "\"mode\":\"grip\",\"values\":[0.64]}";

        [Test]
        public void GripReusesTrialIdsAndMapsEachWindowDirectlyAt125Ms()
        {
            var first = Grip.Replace("0.64", "0");
            var middle = Grip.Replace("\"seq\":1", "\"seq\":2").Replace("4.5", "4.625");
            var last = Grip.Replace("\"seq\":1", "\"seq\":3").Replace("4.5", "4.75").Replace("0.64", "1");
            var data = Load(first + "\n" + middle + "\n" + last);
            Assert.That(data.Mode, Is.EqualTo("grip"));
            Assert.That(data.Count, Is.EqualTo(3));
            Assert.That(data.Decisions.All(d => d.TrialId == "009-001" && d.Action == "GRIP" &&
                d.Score == -1 && d.Duration == 0.125), Is.True);
            CollectionAssert.AreEqual(new[] { 0d, 0.64, 1d }, data.Decisions.Select(d => d.Grip));
            var open = PoseLibrary.Rest();
            var fist = PoseLibrary.Fist();
            var baseline = PoseLibrary.Point();
            var target = new float[20];
            var clock = new EegTimeline(data);
            clock.Advance(4.5);
            foreach (var expected in new[] { open, PoseLibrary.Lerp(open, fist, 0.64f), fist })
            {
                // Non-default class endpoints must have no effect on grip.
                EegHandMapper.Map(clock.Current, open, fist, baseline, target, 0.1f, 0.4f, 0.8f);
                CollectionAssert.AreEqual(expected, target);
                clock.Advance(0.125);
            }
            Assert.That(clock.Finished, Is.True);
            Assert.That(clock.Current, Is.Null);
            Assert.That(clock.SkippedCount, Is.Zero);
            Assert.That(Load(Class).Decisions[0].Grip, Is.EqualTo(-1));
            Assert.That(Load(Legacy).Decisions[0].Grip, Is.EqualTo(-1));
        }

        [Test]
        public void GripRejectsReferencesMalformedValuesMixedModesAndOverlaps()
        {
            foreach (string invalid in new[] { "[]", "0.7", "[0,1]", "[1.1]", "[-0.1]", "[NaN]",
                "[1e999]", "[null]", "[\"0.5\"]", "[0.6,]" })
                Refused(Grip.Replace("[0.64]", invalid));
            Refused(Grip.Replace("prediction", "glove"));
            Refused(Grip.Replace("prediction", "labels"));
            Refused(Grip.Replace("}", ",\"grip_ref\":0.5}"));
            Refused(Grip.Replace("}", ",\"score\":0.5}"));
            Refused(Grip.Replace("\"R\"", "\"L\""));
            Refused(Grip + "\n" + Second, 2);
            Refused(Grip + "\n" + Grip.Replace("4.5", "4.625"), 2);
            var next = Grip.Replace("\"seq\":1", "\"seq\":2");
            Refused(Grip + "\n" + next, 2);
            Refused(Grip + "\n" + next.Replace("4.5", "4.4"), 2);
            Refused(Grip + "\n" + next.Replace("4.5", "4.624"), 2);
        }

        const string FingerValues = "[0,0.5,0.62,0.68,1]";
        static string Fingers => Grip.Replace("\"grip\"", "\"fingers\"").Replace("[0.64]", FingerValues);

        [Test]
        public void ScalpDigitCommandsRequireAFullRunAndOneExtendedFinger()
        {
            var rows = new List<string>();
            for (int i = 0; i < 75; i++)
            {
                int phase = i % 3;
                var values = Enumerable.Repeat("0.5", 5).ToArray();
                if (phase == 1) values[i / 3 % 5] = "0";
                double time = 10 + 8 * (i / 3) + new[] { 0d, 0.5d, 1.5d }[phase];
                rows.Add(Fingers.Replace("Ofner2017", "LeeUHD").Replace("S02", "S2")
                    .Replace("009-001", "S2-R09-" + (i / 3 + 1).ToString("D3"))
                    .Replace("\"seq\":1", "\"seq\":" + (i + 1))
                    .Replace("4.5", time.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Replace("0.125", phase == 1 ? "1" : "0.5")
                    .Replace(FingerValues, "[" + string.Join(",", values) + "]"));
            }
            var data = Load(string.Join("\n", rows));
            Assert.That(data.IsDigitCommand, Is.True);
            Assert.That(data.IsEcog, Is.False);
            var development = string.Join("\n", rows).Replace("S2-R09", "S2-R07").Replace("\"run\":9", "\"run\":7");
            Assert.That(Load(development).IsDigitCommand, Is.True);
            Refused(development.Replace("S2-R07", "S2-R08").Replace("\"run\":7", "\"run\":8"));
            Assert.That(data.Decisions[13].Fingers[4], Is.EqualTo(0));
            Refused(rows[0]);
            Refused(rows[0].Replace("S2-R09", "S2-R10"));
            Refused(rows[0] + "\n" + rows[1].Replace("[0,0.5,", "[0,0,"), 2);
            Refused(rows[0] + "\n" + rows[1].Replace("10.5", "11.5"), 2);
        }

        [Test]
        public void IntracranialReplayIsSeparatedFromScalpPredictions()
        {
            var row = Fingers.Replace("Ofner2017", "MillerECoG").Replace("S02", "bp")
                .Replace("009-001", "bp-121").Replace("\"run\":9", "\"run\":1");
            Assert.That(Load(row).IsEcog, Is.True);
            Assert.That(Load(Fingers).IsEcog, Is.False);
            Refused(row.Replace("bp", "cc"));
            Refused(row.Replace("bp", "S02"));
            Refused(row.Replace("bp-121", "bp-120"));
            Refused(row.Replace("\"run\":1", "\"run\":9"));
            Refused(row + "\n" + row.Replace("\"seq\":1", "\"seq\":2").Replace("4.5", "5.0"), 2);
            Refused(row.Replace("\"ME\"", "\"MI\""));
            Refused(row.Replace("0.125", "0.25"));
            Refused(Grip.Replace("Ofner2017", "MillerECoG"));
            Refused(row + "\n" + Fingers.Replace("\"seq\":1", "\"seq\":2").Replace("4.5", "4.625"), 2);
        }

        [Test]
        public void FiveFingerWindowsKeepSeparateValuesAndShareOneTrial()
        {
            var next = Fingers.Replace("\"seq\":1", "\"seq\":2").Replace("4.5", "4.625")
                .Replace(FingerValues, "[1, 0.75, 0.5, 0.25, 0]");
            var data = Load(Fingers + "\n" + next);
            Assert.That(data.Mode, Is.EqualTo("fingers"));
            Assert.That(data.Decisions.All(d => d.TrialId == "009-001" && d.Action == "FINGERS" &&
                d.Score == -1 && d.Grip == -1 && d.Duration == .125), Is.True);
            var clock = new EegTimeline(data);
            clock.Advance(4.5);
            CollectionAssert.AreEqual(new[] { 0d, .5, .62, .68, 1d }, clock.Current.Fingers);
            clock.Advance(.125);
            CollectionAssert.AreEqual(new[] { 1d, .75, .5, .25, 0d }, clock.Current.Fingers);
            clock.Advance(.125);
            Assert.That(clock.Finished, Is.True);
            Assert.That(clock.SkippedCount, Is.Zero);
            foreach (string row in new[] { Legacy, Class, Grip })
                Assert.That(Load(row).Decisions[0].Fingers, Is.Null);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void OneFingerMovesOnlyItsOwnThreeFlexionControls(int digit)
        {
            var values = new[] { "0", "0", "0", "0", "0" };
            var open = PoseLibrary.Rest();
            var fist = PoseLibrary.Fist();
            var baseline = PoseLibrary.Point();
            var target = new float[20];
            foreach (string amount in new[] { "1", "0.25" })
            {
                values[digit] = amount;
                var command = Load(Fingers.Replace(FingerValues, "[" + string.Join(",", values) + "]"))
                    .Decisions[0];
                EegHandMapper.Map(command, open, fist, baseline, target, .2f, .3f, .7f);
                for (int channel = 0; channel < target.Length; channel++)
                {
                    float expected = open[channel];
                    if (channel / 4 == digit && channel % 4 < 3)
                        expected = amount == "1" ? fist[channel] : Mathf.Lerp(open[channel], fist[channel], .25f);
                    Assert.That(target[channel], Is.EqualTo(expected), "channel " + channel);
                }
            }
        }

        [Test]
        public void FiveFingerInputsRejectMalformedOrIncompleteFrames()
        {
            foreach (string invalid in new[] { "[]", "0.5", "[0,1,0,1]", "[0,1,0,1,0,1]",
                "[1.1,0,0,0,0]", "[1,0,1,0,-1]", "[0,NaN,0,1,0]", "[0,0,1e999,0,0]",
                "[0,null,0,1,0]", "[0,1,\"0.5\",0,1]", "[0,1,0,1,]", "[0,1,0,1,[1]]" })
                Refused(Fingers.Replace(FingerValues, invalid));
            Refused(Fingers.Replace("prediction", "glove"));
            Refused(Fingers.Replace("\"R\"", "\"L\""));
            Refused(Fingers.Replace("}", ",\"action\":\"FINGERS\"}"));
            Refused(Fingers.Replace("}", ",\"fingers\":" + FingerValues + "}"));
            Refused(Fingers.Replace("}", ",\"score\":0.9}"));
            var next = Fingers.Replace("\"seq\":1", "\"seq\":2").Replace("4.5", "4.625");
            Refused(Grip + "\n" + next, 2);
            Refused(Fingers + "\n" + next.Replace("4.625", "4.624"), 2);
            Refused(Fingers + "\n" + next.Replace("\"seq\":2", "\"seq\":1"), 2);
            Refused(Fingers + "\n" + next.Replace(FingerValues, "[0,1,0,1,null]"), 2);
        }

        [Test]
        public void InvalidatedFingerFrameCannotPartiallyOverwriteTheTarget()
        {
            var command = Load(Fingers).Decisions[0];
            command.Fingers[4] = double.NaN;
            var target = PoseLibrary.Point();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                EegHandMapper.Map(command, PoseLibrary.Rest(), PoseLibrary.Fist(), PoseLibrary.Point(), target));
            CollectionAssert.AreEqual(PoseLibrary.Point(), target);
        }

        [Test]
        public void ExactSourceHashAndDistinctOpenRestCloseEndpoints()
        {
            var data = Load(Class + "\r\n" + Second);
            using var sha = SHA256.Create();
            string hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(PathToFile)))
                .Replace("-", "").ToLowerInvariant();
            Assert.That(data.Sha256, Is.EqualTo(hash));
            Assert.That(data.Run, Is.EqualTo("R09"));
            Assert.That(data.Decisions[0].TrialId, Is.EqualTo("009-001"));
            Assert.That(data.Decisions[0].Line, Is.EqualTo(1));
            var open = PoseLibrary.Rest();
            var fist = PoseLibrary.Fist();
            var baseline = PoseLibrary.Point();
            var target = new float[20];
            EegHandMapper.Map(data.Decisions[0], open, fist, baseline, target);
            CollectionAssert.AreEqual(fist, target);
            EegHandMapper.Map(data.Decisions[1], open, fist, baseline, target);
            CollectionAssert.AreEqual(PoseLibrary.Lerp(open, fist, 0.5f), target);
            var zeroScore = Load(Class.Replace("CLOSE", "OPEN").Replace("0.68", "0"));
            EegHandMapper.Map(zeroScore.Decisions[0], open, fist, baseline, target);
            CollectionAssert.AreEqual(open, target);
            EegHandMapper.Map(null, open, fist, baseline, target);
            CollectionAssert.AreEqual(baseline, target);
        }

        [Test]
        public void ClockSkipsExpiredCommandsAndRestartsWithoutABacklog()
        {
            var data = Load(Class + "\n" + Second);
            var clock = new EegTimeline(data);
            var skipped = new List<EegDecision>();
            clock.Advance(5, skipped.Add);
            Assert.That(skipped.Single(), Is.SameAs(data.Decisions[0]));
            Assert.That(clock.Current, Is.SameAs(data.Decisions[1]));
            Assert.That(clock.SkippedCount, Is.EqualTo(1));
            Assert.That(clock.ReceivedCount, Is.EqualTo(2));
            clock.Advance(0.5, skipped.Add);
            Assert.That(clock.Current, Is.Null);
            Assert.That(clock.Finished, Is.True);
            clock.Reset();
            Assert.That(clock.ReceivedCount + clock.SkippedCount, Is.Zero);
            clock.Advance(4.5);
            Assert.That(clock.Current, Is.SameAs(data.Decisions[0]));
            clock.Advance(0);
            Assert.That(clock.Position, Is.EqualTo(4.5));
            clock.Advance(0.5);
            Assert.That(clock.Current, Is.SameAs(data.Decisions[1]));
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(double.NaN));
        }

        [TestCase(0.5)]
        [TestCase(1.0)]
        [TestCase(2.0)]
        public void PlaybackSpeedPreservesOrderWithinOnePhysicsStep(double speed)
        {
            var data = EegDecisionReader.Load(Sample("eeg_S002_predictions.jsonl"));
            var clock = new EegTimeline(data);
            var seen = new List<int>();
            double step = 0.02 * speed;
            for (int i = 0; i <= Math.Ceiling(data.Duration / step) && !clock.Finished; i++)
            {
                clock.Advance(step);
                if (clock.Current == null || seen.LastOrDefault() == clock.Current.Seq) continue;
                seen.Add(clock.Current.Seq);
                Assert.That(clock.Position - clock.Current.Time, Is.InRange(0d, step + 1e-10));
            }
            CollectionAssert.AreEqual(data.Decisions.Select(d => d.Seq), seen);
            Assert.That(clock.Finished, Is.True);
            Assert.That(clock.SkippedCount, Is.Zero);
        }
    }
}
