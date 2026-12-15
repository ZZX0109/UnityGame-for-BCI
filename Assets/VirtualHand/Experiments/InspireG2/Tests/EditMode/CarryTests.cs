using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class CarryTests
    {
        Mechanism model;
        [SetUp] public void Init() => model = Mechanism.Load();

        static Setup Config(bool cylinder) => new Setup
        {
            movable = true, fixture = cylinder ? Fixture.Cylinder : Fixture.Foam,
            wrap = cylinder, thickness = cylinder ? .100f : .026f, diameter = .038f,
            mass = .060f, friction = .85f
        };

        static Row Step(Session session, Setup setup, float[] q, int frame, string fault = null)
        {
            var input = new Sample { source = "MANUAL", time = frame * .025, frame = frame, manual = q, fault = fault };
            return session.Run(input, input.time, false, setup);
        }

        // Motions are input commands only. No object transform, contact flag or success event is injected.
        List<Row> Run(string trial, TextWriter trace = null, float mass = .060f, float mu = .85f)
        {
            var rig = new Session(model);
            var cfg = Config(trial.StartsWith("cylinder_"));
            cfg.mass = mass;
            cfg.friction = mu;
            var open = new float[13];
            var closed = trial == "empty" ? open :
                cfg.wrap ? GraspPose.Wrap(model, cfg) : GraspPose.Tripod(model, cfg);
            Assert.True(model.Legal(closed));
            var rows = new List<Row>(300);
            void Stage(string phase, int frames, float[] command)
            {
                for (int k = 0; k < frames; k++)
                {
                    var row = Step(rig, cfg, command, rows.Count);
                    Assert.NotNull(row.motion, trial + " missing movement snapshot at " + rows.Count);
                    rows.Add(row);
                    trace?.WriteLine(MotionCsv.Line(trial, phase, row));
                }
            }
            Stage("ready", 32, open);
            cfg.request = cfg.wrap ? "Wrap" : "Tripod";
            Stage("close", 80, closed);
            cfg.handGoal = .080f * Vector3.forward;
            Stage("lift", 60, closed);
            cfg.handGoal += .100f * Vector3.up;
            Stage("carry", 68, closed);
            if (trial.EndsWith("_slip"))
            {
                cfg.friction = .02f;
                Stage("slip", 60, closed);
            }
            else if (trial == "lost")
            {
                cfg.offline = true;
                Stage("lost", 60, closed);
            }
            else
            {
                cfg.request = "Release";
                Stage("release", 60, open);
            }
            return rows;
        }

        static void Verify(string trial, List<Row> rows)
        {
            var frames = rows.Select(r => r.motion).ToArray();
            Assert.AreEqual(300, frames.Length, trial);
            foreach (var r in rows)
            {
                var f = r.motion;
                string id = trial + " at " + r.input.frame;
                Assert.True(Retarget.Finite(f.hand) && Retarget.Finite(f.position) && Retarget.Finite(f.velocity), id);
                Assert.GreaterOrEqual(f.position.z, -.00001f, id + " below support plane");
                Assert.False(f.released && f.dropped, id + " ambiguous terminal");
                if (f.supported) Assert.Less(f.position.z, .001f, id + " overhead support");
                if (f.grip)
                {
                    Assert.True(r.target.valid && r.feedback.valid, id + " invalid input or feedback");
                    Assert.GreaterOrEqual(f.contacts, 2, id + " no opposing contact");
                }
            }
            var end = frames.Last();
            Assert.True(end.supported && !end.grip, trial + " did not settle on support");
            Assert.Less(end.velocity.magnitude, .002f, trial + " not at rest");
            Assert.Greater(frames.Max(f => f.hand.z), .06f, trial + " hand lift absent");
            Assert.Greater(frames.Max(f => f.hand.y), .08f, trial + " hand translation absent");
            if (trial == "empty")
            {
                Assert.False(frames.Any(f => f.grip || f.released || f.dropped), "A request alone created ownership");
                Assert.Less(frames.Max(f => f.position.magnitude), .001f, "Open hand moved the object");
                return;
            }

            // Detect the trajectory independently of command phase and frame indices.
            var raised = frames.Where(f => !f.supported && f.grip && f.position.z > .04f).ToArray();
            Assert.Greater(raised.Length, 20, trial + " no sustained unsupported lift");
            Assert.Greater(raised.Max(f => f.position.y) - raised.First().position.y,
                .05f, trial + " no carry while airborne");
            Assert.True(frames.Any(f => !f.grip && !f.supported && f.velocity.z < -.05f),
                trial + " no free descent");
            Assert.Greater(end.position.y, .05f, trial + " lost transported displacement");
            if (trial.EndsWith("_carry"))
            {
                Assert.AreEqual(1, frames.Count(f => f.released), trial + " release event count");
                Assert.False(frames.Any(f => f.dropped), trial + " dropped during controlled release");
                Assert.Greater(frames.Single(f => f.released).position.z, .03f, trial + " released on table");
            }
            else
            {
                Assert.AreEqual(1, frames.Count(f => f.dropped), trial + " drop event count");
                Assert.False(frames.Any(f => f.released), trial + " abnormal loss reported as release");
                if (trial == "lost")
                {
                    Assert.True(rows.Any(r => !r.feedback.valid && r.motion.dropped), "Disconnect did not drop");
                    Assert.False(rows.Any(r => !r.feedback.valid && r.motion.grip), "Offline grip");
                }
                else
                {
                    Assert.True(frames.Any(f => f.slipping), trial + " slip not observable");
                    Assert.Greater(frames.Max(f => f.slip), .004f, trial + " inadequate relative slip");
                }
            }
        }

        [Test] public void MotionMatrix()
        {
            Directory.CreateDirectory("Results/InspireG2");
            var runs = new Dictionary<string, List<Row>>();
            using (var trace = new StreamWriter("Results/InspireG2/motion.csv"))
            {
                trace.WriteLine(MotionCsv.Header);
                foreach (string trial in new[]{"box_carry","cylinder_carry","box_slip","cylinder_slip","empty","lost"})
                    runs.Add(trial, Run(trial, trace));
            }
            // Keep all trials for inspection even if an assertion fails on the first one.
            foreach (var run in runs) Verify(run.Key, run.Value);
        }

        [TestCase("box_carry")]
        [TestCase("cylinder_carry")]
        public void TractionBudgetMatters(string trial)
        {
            float Lift(float mass, float friction) => Run(trial, null, mass, friction).Max(r => r.motion.position.z);
            Assert.Greater(Lift(.060f, .85f), .04f);
            Assert.Less(Lift(.060f, 0), .003f, "Zero friction must not carry against gravity");
            Assert.Less(Lift(1f, .08f), .003f, "Heavy slippery object attached without traction");
        }

        [Test] public void SingleFingerCannotAcquireEvenWithRequestedTripod()
        {
            var session = new Session(model);
            var cfg = Config(false);
            cfg.request = "Tripod";
            var target = GraspPose.Tripod(model, cfg);
            var q = new float[13];
            foreach (int i in Bench.Drives[1]) q[i] = target[i];
            bool touched = false;
            for (int i = 0; i < 140; i++)
            {
                if (i == 75) cfg.handGoal = Vector3.forward * .065f;
                var row = Step(session, cfg, q, i);
                touched |= row.feedback.contacts[1].touching;
                Assert.False(row.motion.grip);
                Assert.Less(row.motion.position.z, .003f);
            }
            Assert.True(touched, "Negative control did not reach the object");
        }

        [Test] public void InputLossWithLiveFeedbackMustNotRetainGrip()
        {
            var session = new Session(model);
            var cfg = Config(false);
            var q = GraspPose.Tripod(model, cfg);
            Row held = null;
            for (int i = 0; i < 150; i++)
            {
                if (i == 80) cfg.handGoal = Vector3.forward * .065f;
                held = Step(session, cfg, q, i);
            }
            Assert.True(held.motion.grip && !held.motion.supported);
            var loss = Step(session, cfg, q, 150, "tracking lost");
            Assert.False(loss.target.valid);
            Assert.True(loss.feedback.valid);
            Assert.False(loss.motion.grip);
            Assert.True(loss.motion.dropped);
            Assert.True(held.motion.grip, "Prior frame mutated after loss");
            for (int i = 151; i < 180; i++)
            {
                var row = Step(session, cfg, q, i, "tracking lost");
                Assert.False(row.motion.grip || row.motion.dropped || row.motion.released, "Repeated terminal event");
            }
        }

        [Test] public void RegraspOnTableAfterOpeningWithPalmStillTouching()
        {
            var session = new Session(model);
            var cfg = Config(true);
            var closed = GraspPose.Wrap(model, cfg);
            var open = new float[13];
            int frame = 0;
            Row last = null;
            int releases = 0;
            void Hold(float[] command, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    last = Step(session, cfg, command, frame++);
                    Assert.Less(last.motion.hand.magnitude, .00001f);
                    Assert.True(last.motion.supported);
                    Assert.False(last.motion.dropped);
                    if (last.motion.released) releases++;
                }
            }
            Hold(open, 32);
            Hold(closed, 80);
            Assert.True(last.motion.grip, "First wrap");
            Hold(open, 48);
            Assert.AreEqual(1, releases);
            Assert.False(last.motion.grip);
            Assert.True(last.feedback.contacts.Any(c => c.part == "palm" && c.touching));
            Assert.False(last.feedback.contacts.Any(c => c.finger < 5 && c.touching));
            Hold(closed, 80);
            Assert.True(last.motion.grip && last.feedback.wrapContact, "Second wrap");
            Assert.AreEqual(1, releases);
        }

        [Test] public void MotionRecordingRoundTrip()
        {
            const string root = "Results/InspireG2/";
            Directory.CreateDirectory(root);
            var original = Run("box_slip");
            using (var w = new StreamWriter(root + "motion.jsonl"))
            {
                foreach (var r in original)
                {
                    r.session = "synthetic-box-slip";
                    r.code = System.Environment.GetEnvironmentVariable("G2_SHA");
                    r.inputHash = Recording.InputHash(r.input);
                    w.WriteLine(JsonUtility.ToJson(r));
                }
            }
            var replay = Recording.Load(root + "motion.jsonl", model);
            Assert.AreEqual(300, replay.Length);
            Assert.True(replay.Any(r => r.motion.slipping));
            Assert.AreEqual(1, replay.Count(r => r.motion.dropped));
            var rebuilt = new Session(model);
            for (int i = 0; i < replay.Length; i++)
            {
                var row = replay[i];
                Assert.AreEqual(3, row.version);
                Assert.AreEqual(i, row.input.frame);
                var next = rebuilt.Recompute(row, false);
                Assert.AreNotSame(row.motion, next.motion);
                foreach (var f in new[] { row.motion, next.motion })
                {
                    var a = original[i].motion;
                    Assert.AreEqual(a.state, f.state, "State at frame " + i);
                    Assert.AreEqual(a.grip, f.grip);
                    Assert.AreEqual(a.supported, f.supported);
                    Assert.AreEqual(a.slipping, f.slipping);
                    Assert.AreEqual(a.dropped, f.dropped);
                    Assert.AreEqual(a.released, f.released);
                    Assert.AreEqual(a.contacts, f.contacts);
                    Assert.Less(Vector3.Distance(a.hand, f.hand), .00001f);
                    Assert.Less(Vector3.Distance(a.position, f.position), .00001f);
                    Assert.Less(Vector3.Distance(a.velocity, f.velocity), .0001f);
                    Assert.AreEqual(a.slip, f.slip, .00001f);
                    Assert.AreEqual(a.limitN, f.limitN, .0001f);
                }
            }

            string tmp = root + System.Guid.NewGuid().ToString("N") + ".csv";
            string csv = root + "motion-export.csv";
            Recording.Csv(tmp, replay);
            File.Copy(tmp, csv, true);
            File.Delete(tmp);
            using (var reader = new StreamReader(csv))
            {
                StringAssert.EndsWith(",motion_json", reader.ReadLine());
                foreach (var row in replay)
                {
                    string json = JsonUtility.ToJson(row.motion).Replace("\"", "\"\"");
                    StringAssert.EndsWith(",\"" + json + "\"", reader.ReadLine());
                    for (int j = 1; j < 13; j++) StringAssert.EndsWith(",,", reader.ReadLine());
                }
                Assert.IsNull(reader.ReadLine());
            }

            var held = replay.First(r => r.motion.grip && r.motion.position.z > .04f);
            void Reject(string label, System.Action<Row> change)
            {
                var bad = JsonUtility.FromJson<Row>(JsonUtility.ToJson(held));
                change(bad);
                Assert.Throws<InvalidDataException>(() => Recording.Validate(bad, model, -1), label);
            }
            Reject("invalid mass", r => r.setup.mass = 0);
            Reject("invalid friction", r => r.setup.friction = -1);
            Reject("unsafe wrist target", r => r.setup.handGoal.z = .5f);
            Reject("missing snapshot", r => r.motion = null);
            Reject("fixed v2 with movable config", r => r.version = 2);
            Reject("unsupported geometry", r => r.setup.fixture = Fixture.Probe);
            Reject("support in flight", r => r.motion.supported = true);
            Reject("no contacts", r => r.motion.contacts = 0);
            Reject("simultaneous release and drop", r => r.motion.released = r.motion.dropped = true);
            Reject("negative distance", r => r.motion.slip = -.001f);
            Reject("below table", r => r.motion.position.z = -.01f);
            Reject("nonfinite speed", r => r.motion.velocity.z = float.NaN);
        }
    }
}
