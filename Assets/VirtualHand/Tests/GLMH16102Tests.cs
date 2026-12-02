using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Control;
using Neuralife.VirtualHand.Feedback;
using Neuralife.VirtualHand.H15;
using Neuralife.VirtualHand.Experiments.Embodied;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H16-102: embodied testbed over the accepted H15 governor and
    /// H16-101 cue delivery. Frozen acceptance: nine unique condition ids
    /// with correct source/mode labels; mirror never enters the measured
    /// command path; inference is never relabelled; stop/veto/lost-
    /// tracking suppresses output; delayed/jittered cues preserve
    /// requested, injected and observed timestamps separately.
    /// </summary>
    public class GLMH16102Tests
    {
        private static JointCommandLimits Limits()
        {
            var romMin = Filled(0f);
            var romMax = Filled(1f);
            var vmax = Filled(1000f);
            var amax = Filled(1000f);
            var dof = Filled(JointDofKind.Flexion);
            dof[1] = JointDofKind.Spread;
            return new JointCommandLimits(romMin, romMax, vmax, amax, dof);
        }

        private static T[] Filled<T>(T value)
        {
            var a = new T[20];
            for (int i = 0; i < a.Length; i++) a[i] = value;
            return a;
        }

        private static float[] Vec(float v)
        {
            var a = new float[20];
            for (int i = 0; i < a.Length; i++) a[i] = v;
            return a;
        }

        // ---- nine unique ids and correct labels ----------------------------

        [Test]
        public void NineConditions_UniqueIds_CorrectLabels()
        {
            var ids = GLMH16102Runtime.AllConditionIds();
            Assert.AreEqual(9, ids.Count);
            var set = new System.Collections.Generic.HashSet<string>(ids);
            Assert.AreEqual(9, set.Count, "all nine condition ids are unique");

            foreach (var mode in new[] { AssistanceMode.UserAutonomous,
                AssistanceMode.OnDemandAssistance, AssistanceMode.FullAssistance })
            {
                Assert.IsTrue(GLMH16102Runtime.CanDriveMeasuredPath(
                    GLMH16102Runtime.SourceSyntheticMeasured));
                Assert.IsTrue(GLMH16102Runtime.CanDriveMeasuredPath(
                    GLMH16102Runtime.SourceInferredIntent));
                Assert.IsFalse(GLMH16102Runtime.CanDriveMeasuredPath(
                    GLMH16102Runtime.SourceMirroredDisplayOnly));
                Assert.IsFalse(GLMH16102Runtime.GrantsContactPermission(
                    GLMH16102Runtime.SourceMirroredDisplayOnly),
                    "mirror never grants contact permission");
            }
        }

        [Test]
        public void SourceLabels_NeverRelabelled()
        {
            StringAssert.Contains("NOT a real sensor measurement",
                GLMH16102Runtime.SourceLabel(
                    GLMH16102Runtime.SourceSyntheticMeasured));
            StringAssert.Contains("never relabelled as measured",
                GLMH16102Runtime.SourceLabel(
                    GLMH16102Runtime.SourceInferredIntent));
            StringAssert.Contains("never enters the measured",
                GLMH16102Runtime.SourceLabel(
                    GLMH16102Runtime.SourceMirroredDisplayOnly));
        }

        // ---- mirror never reaches the measured path --------------------------

        [Test]
        public void MirrorCondition_NeverDrivesGovernor()
        {
            var cues = new GLMH16101Runtime();
            var mirror = new GLMH16102ConditionRunner(
                AssistanceMode.FullAssistance,
                GLMH16102Runtime.SourceMirroredDisplayOnly, cues, Limits());

            var record = mirror.StepTrial(Vec(0.8f), Vec(0.8f), Vec(0.2f),
                1f, 1f, 1.0, emitCue: false);
            Assert.AreEqual("mirror-display-only-no-measured-path",
                record.Refusal);
            Assert.IsFalse(record.Produced);
            Assert.IsNull(record.FinalOutput,
                "the mirrored condition must not produce a measured command");
            Assert.AreEqual(0, mirror.Governor.StepsRequested,
                "the governor must never see mirrored values as input");
        }

        [Test]
        public void MeasuredAndInferred_CanDrive_Governor()
        {
            var cues = new GLMH16101Runtime();
            foreach (var source in new[] {
                GLMH16102Runtime.SourceSyntheticMeasured,
                GLMH16102Runtime.SourceInferredIntent })
            {
                var runner = new GLMH16102ConditionRunner(
                    AssistanceMode.OnDemandAssistance, source, cues, Limits());
                var record = runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f),
                    0.5f, 1f, 1.0, emitCue: false);
                Assert.IsTrue(record.Produced,
                    source + " drives the measured command path");
                Assert.AreEqual(1, runner.Governor.StepsRequested);
                Assert.IsNotNull(record.FinalOutput);
            }
        }

        // ---- stop / lost tracking suppress output ---------------------------

        [Test]
        public void StopLatch_SuppressesOutput_UntilExplicitResume()
        {
            var cues = new GLMH16101Runtime();
            var runner = new GLMH16102ConditionRunner(
                AssistanceMode.OnDemandAssistance,
                GLMH16102Runtime.SourceSyntheticMeasured, cues, Limits());
            runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f), 0.5f, 1f,
                1.0, emitCue: false);

            runner.RequestStop(1.1);
            var stopped = runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f),
                0.5f, 1f, 1.2, emitCue: false);
            Assert.IsFalse(stopped.Produced, "stopped: no new command");
            Assert.AreEqual(H15101Refusal.StoppedLatch, stopped.Refusal);

            // Resume is explicit and separately recorded in the ledger.
            var resume = runner.Resume(1.3);
            Assert.IsTrue(resume.Accepted);
            var resumed = runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f),
                0.5f, 1f, 1.4, emitCue: false);
            Assert.IsTrue(resumed.Produced, "explicit resume restores output");

            var kinds = new System.Collections.Generic.List<string>();
            foreach (var e in runner.GovernorEvents) kinds.Add(e.Kind);
            Assert.IsTrue(kinds.Contains("STOP"));
            Assert.IsTrue(kinds.Contains("RESUME"),
                "resume is separately recorded in the ledger");
        }

        [Test]
        public void LostTracking_SuppressesOutput_AndLaterResumeWorks()
        {
            var cues = new GLMH16101Runtime();
            var runner = new GLMH16102ConditionRunner(
                AssistanceMode.OnDemandAssistance,
                GLMH16102Runtime.SourceSyntheticMeasured, cues, Limits());
            runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f), 0.5f, 1f,
                1.0, emitCue: false);

            // Invalid measurement: lost tracking latch, no command.
            var lost = runner.StepTrial(null, Vec(0.5f), Vec(0.5f), 0.5f, 1f,
                1.1, emitCue: false);
            Assert.IsFalse(lost.Produced);
            Assert.AreEqual(H15101Refusal.LostTracking, lost.Refusal);

            // Still suppressed while latched.
            var suppressed = runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f),
                0.5f, 1f, 1.2, emitCue: false);
            Assert.IsFalse(suppressed.Produced, "no ghost events while latched");

            // Explicit resume, then output works again.
            runner.Resume(1.3);
            var recovered = runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f),
                0.5f, 1f, 1.4, emitCue: false);
            Assert.IsTrue(recovered.Produced);
        }

        // ---- cue timestamps stay separate ------------------------------------

        [Test]
        public void CueDeliveries_KeepRequestedInjectedObservedSeparate()
        {
            var cues = new GLMH16101Runtime();
            var runner = new GLMH16102ConditionRunner(
                AssistanceMode.FullAssistance,
                GLMH16102Runtime.SourceSyntheticMeasured, cues, Limits());
            runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f), 1f, 1f,
                1.0, emitCue: true);
            runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f), 1f, 1f,
                1.1, emitCue: true);
            runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f), 1f, 1f,
                1.2, emitCue: true);

            var deliveries = runner.DrainCueDeliveries(now: 5.0);
            Assert.GreaterOrEqual(deliveries.Count, 1,
                "at least one cue delivery was recorded");
            foreach (var d in deliveries)
            {
                Assert.GreaterOrEqual(d.ObservedTime + 1e-9, d.InjectedTime,
                    "observed is never before the injected schedule");
                Assert.AreNotEqual(double.NaN, d.RequestedTime);
            }
        }

        // ---- append-only ledger determinism ----------------------------------

        [Test]
        public void TrialRecords_AppendOnly_Deterministic()
        {
            var cues = new GLMH16101Runtime();
            var runner = new GLMH16102ConditionRunner(
                AssistanceMode.UserAutonomous,
                GLMH16102Runtime.SourceSyntheticMeasured, cues, Limits());
            for (int i = 0; i < 5; i++)
                runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f), 0f, 1f,
                    1.0 + 0.02 * i, emitCue: false);
            Assert.AreEqual(5, runner.Records.Count);
            var snapshot = runner.Records[2];
            for (int i = 0; i < 5; i++)
                runner.StepTrial(Vec(0.9f), Vec(0.9f), Vec(0.9f), 0f, 1f,
                    2.0 + 0.02 * i, emitCue: false);
            Assert.AreEqual(10, runner.Records.Count, "append-only growth");
            Assert.AreSame(snapshot, runner.Records[2],
                "existing records are immutable (append-only)");
        }
        // ---- r2 (hb-20261202-1814): immutable lineage + no post-stop cues ----

        [Test]
        public void R2_RecordArraysAreDefensiveCopies()
        {
            var cues = new GLMH16101Runtime();
            var runner = new GLMH16102ConditionRunner(
                AssistanceMode.OnDemandAssistance,
                GLMH16102Runtime.SourceSyntheticMeasured,
                cues, Limits());
            var record = runner.StepTrial(Vec(0.5f), Vec(0.5f), Vec(0.5f),
                0.5f, 1f, 1.0, emitCue: false);

            // A caller mutating the returned arrays can no longer rewrite
            // the record: UserCommand/AssistanceCommand/FinalOutput are
            // private copies. AssistanceCommand and FinalOutput are distinct
            // arrays (no aliasing) even though they started equal.
            Assert.AreNotSame(record.AssistanceCommand, record.FinalOutput,
                "assistance and final output must not alias one array");
            float final0 = record.FinalOutput[0];
            record.FinalOutput[0] = 99f;
            Assert.AreEqual(final0, record.AssistanceCommand[0], 0.0001f,
                "mutating the FinalOutput copy cannot bleed into AssistanceCommand");
        }

        [Test]
        public void R2_NoCueAfterRequestStop_MirrorBranchGated()
        {
            var cues = new GLMH16101Runtime();
            var runner = new GLMH16102ConditionRunner(
                AssistanceMode.FullAssistance,
                GLMH16102Runtime.SourceMirroredDisplayOnly, cues, Limits());

            // Pre-stop mirror cue is allowed (display-only).
            runner.StepTrial(Vec(0.8f), Vec(0.8f), Vec(0.2f),
                0.5f, 1f, 1.0, emitCue: true);
            int cuesBefore = runner.Records.Count(
                r => r.CueChannel != null);
            Assert.AreEqual(1, cuesBefore, "the pre-stop cue was emitted");

            runner.RequestStop(1.5);

            // Post-stop mirror branch: the cue is GATED (refusal extended).
            var record = runner.StepTrial(Vec(0.8f), Vec(0.8f), Vec(0.2f),
                0.5f, 1f, 2.0, emitCue: true);
            StringAssert.Contains("stopped", record.Refusal,
                "the post-stop cue bypass is typed, not silent");
            Assert.IsNull(record.CueChannel,
                "no cue may bypass a stopped governor");
        }

    }
}
