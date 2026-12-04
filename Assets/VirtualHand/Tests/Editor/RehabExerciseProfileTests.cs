using System;
using NUnit.Framework;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H17-120: reusable rehab exercise profiles, dose accounting,
    /// pause recording and a difficulty policy bounded by the configured
    /// envelope. Finger-control profiles stay orthogonal to training modes.
    /// </summary>
    public sealed class RehabExerciseProfileTests
    {
        static RehabExerciseProfile Profile(
            float difficultyMin = 0.2f, float difficultyMax = 0.8f,
            int repetitions = 10, float holdSeconds = 2f, float restSeconds = 1f)
        {
            return new RehabExerciseProfile(
                "rehab_profiles/test", "Test profile",
                HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.NaturalCoupled,
                repetitions, holdSeconds, restSeconds, 12f,
                difficultyMin, difficultyMax);
        }

        // ------------------------------------------------------------------
        // Finger control x training mode orthogonality
        // ------------------------------------------------------------------

        [Test]
        public void FingerControl_IsOrthogonalToTrainingMode()
        {
            foreach (RehabTrainingMode mode in Enum.GetValues(typeof(RehabTrainingMode)))
            foreach (FingerControlProfileKind control in
                     Enum.GetValues(typeof(FingerControlProfileKind)))
            {
                var profile = new RehabExerciseProfile(
                    "p/" + mode + "/" + control, "p",
                    HandExercisePattern.HookFist(), RehabSide.Both,
                    mode, control, 5, 1f, 1f, 10f, 0f, 1f);
                Assert.That(profile.TrainingMode, Is.EqualTo(mode));
                Assert.That(profile.FingerControl, Is.EqualTo(control));
            }
        }

        // ------------------------------------------------------------------
        // Pattern templates
        // ------------------------------------------------------------------

        [Test]
        public void Patterns_TargetContinuouslyInterpolate()
        {
            var pattern = HandExercisePattern.FullFist();
            var open = pattern.TargetAt(0f);
            var closed = pattern.TargetAt(1f);
            var mid = pattern.TargetAt(0.5f);
            Assert.That(open[0], Is.EqualTo(0f).Within(1e-5f));
            Assert.That(closed[0], Is.EqualTo(1f).Within(1e-5f));
            Assert.That(mid[0], Is.EqualTo(0.5f).Within(1e-5f));
            // Out-of-range phases clamp, never throw.
            Assert.That(pattern.TargetAt(-3f)[0], Is.EqualTo(0f).Within(1e-5f));
            Assert.That(pattern.TargetAt(2f)[0], Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void Patterns_CoverPrescribedBasicExercises()
        {
            Assert.That(HandExercisePattern.FlatHand(), Is.Not.Null);
            Assert.That(HandExercisePattern.HookFist(), Is.Not.Null);
            Assert.That(HandExercisePattern.FullFist(), Is.Not.Null);
            Assert.That(HandExercisePattern.TableHand(), Is.Not.Null);
            foreach (string finger in new[] { "index", "middle", "ring", "little" })
                Assert.That(HandExercisePattern.SingleFinger(finger), Is.Not.Null);
            Assert.That(HandExercisePattern.CombinedFingers("index", "middle"), Is.Not.Null);
            Assert.That(HandExercisePattern.ThumbOppositionSequence().Count,
                Is.EqualTo(4), "opposition sequence drives all four fingers");
            Assert.Throws<ArgumentException>(() => HandExercisePattern.SingleFinger("pinky_toe"));
        }

        // ------------------------------------------------------------------
        // Dose and pause recording
        // ------------------------------------------------------------------

        [Test]
        public void SessionRecorder_CountsRepetitionsAndSets()
        {
            var recorder = new RehabSessionRecorder(Profile(repetitions: 3), "s1");
            int completions = 0;
            for (int i = 0; i < 1000; i++)
                if (recorder.Step(0.25f))
                    completions++;
            Assert.That(completions, Is.GreaterThanOrEqualTo(3));
            Assert.That(recorder.CompletedSets, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void SessionRecorder_PauseSuspendsDoseAndIsRecorded()
        {
            var recorder = new RehabSessionRecorder(Profile(repetitions: 1), "s2");
            while (!recorder.Step(0.25f))
                ; // first repetition completes
            float activeBeforePause = recorder.ActiveElapsedS;

            recorder.Pause();
            Assert.That(recorder.IsPaused, Is.True);
            for (int i = 0; i < 10; i++)
                recorder.Step(0.25f);
            Assert.That(recorder.ActiveElapsedS, Is.EqualTo(activeBeforePause).Within(1e-4f),
                "paused time must not advance active dose");
            Assert.That(recorder.PauseCount, Is.EqualTo(1));

            recorder.Resume();
            float sessionBefore = recorder.SessionElapsedS;
            recorder.Step(0.25f);
            Assert.That(recorder.SessionElapsedS, Is.GreaterThan(sessionBefore));

            var record = recorder.BuildRecord();
            Assert.That(record.Provenance, Is.EqualTo(RehabSessionRecorder.SessionProvenance));
            Assert.That(record.Provenance, Is.EqualTo("CONFIGURED_SOFTWARE_PROFILE"));
            Assert.That(record.PauseCount, Is.EqualTo(1));
            Assert.That(record.PausedElapsedS, Is.GreaterThan(0f));
        }

        // ------------------------------------------------------------------
        // Difficulty policy envelope
        // ------------------------------------------------------------------

        [Test]
        public void DifficultyPolicy_IsBoundedByConfiguredEnvelope()
        {
            var profile = Profile(difficultyMin: 0.2f, difficultyMax: 0.8f);
            var recorder = new RehabSessionRecorder(profile, "s3");
            recorder.ApplyDifficultyPolicy(2f);
            Assert.That(recorder.Difficulty, Is.EqualTo(0.8f),
                "policy may never exceed the configured maximum");
            recorder.ApplyDifficultyPolicy(-1f);
            Assert.That(recorder.Difficulty, Is.EqualTo(0.2f),
                "policy may never fall below the configured minimum");
            Assert.That(profile.ClampDifficulty(0.5f), Is.EqualTo(0.5f));
        }

        // ------------------------------------------------------------------
        // Validation
        // ------------------------------------------------------------------

        [Test]
        public void ProfileValidation()
        {
            Assert.Throws<ArgumentNullException>(() => new RehabExerciseProfile(
                "id", "name", null, RehabSide.Left, RehabTrainingMode.Active,
                FingerControlProfileKind.Independent, 5, 1f, 1f, 10f, 0f, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RehabExerciseProfile(
                "id", "name", HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.Independent,
                0, 1f, 1f, 10f, 0f, 1f), "dose must prescribe repetitions");
            Assert.Throws<ArgumentOutOfRangeException>(() => new RehabExerciseProfile(
                "id", "name", HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.Independent,
                5, 1f, 1f, 10f, 1f, 0.5f), "difficulty max must not undercut min");
        }

        // ------------------------------------------------------------------
        // r2 (review): finiteness gates — NaN/Infinity must be refused,
        // never silently poision dose state
        // ------------------------------------------------------------------

        [Test]
        public void ProfileConstructor_RefusesNonFiniteDoseAndDifficulty()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new RehabExerciseProfile(
                "id", "name", HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.Independent,
                5, float.NaN, 1f, 10f, 0f, 1f), "NaN hold is refused");
            Assert.Throws<ArgumentOutOfRangeException>(() => new RehabExerciseProfile(
                "id", "name", HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.Independent,
                5, 1f, float.PositiveInfinity, 10f, 0f, 1f), "infinite rest is refused");
            Assert.Throws<ArgumentOutOfRangeException>(() => new RehabExerciseProfile(
                "id", "name", HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.Independent,
                5, 1f, 1f, float.NaN, 0f, 1f), "NaN cadence is refused");
            Assert.Throws<ArgumentOutOfRangeException>(() => new RehabExerciseProfile(
                "id", "name", HandExercisePattern.FullFist(), RehabSide.Left,
                RehabTrainingMode.Active, FingerControlProfileKind.Independent,
                5, 1f, 1f, 10f, float.NaN, 1f), "NaN difficulty min is refused");
        }

        [Test]
        public void ChannelRomOverride_RefusesNonFiniteBounds()
        {
            var profile = Profile();
            Assert.Throws<ArgumentOutOfRangeException>(
                () => profile.WithChannelRom(3, float.NaN, 1f),
                "NaN ROM override min is refused");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => profile.WithChannelRom(3, 0f, float.PositiveInfinity),
                "infinite ROM override max is refused");
        }

        [Test]
        public void ClampDifficulty_RefusesNonFiniteRequest()
        {
            var profile = Profile(difficultyMin: 0.2f, difficultyMax: 0.8f);
            Assert.Throws<ArgumentOutOfRangeException>(
                () => profile.ClampDifficulty(float.NaN),
                "NaN difficulty request must be refused, not clamped");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => profile.ClampDifficulty(float.PositiveInfinity),
                "infinite difficulty request must be refused, not clamped");
        }

        [Test]
        public void Step_RefusesNonFiniteDt()
        {
            var recorder = new RehabSessionRecorder(Profile(repetitions: 2), "sNaN");
            Assert.Throws<ArgumentOutOfRangeException>(() => recorder.Step(float.NaN),
                "NaN dt must be refused");
            Assert.Throws<ArgumentOutOfRangeException>(() => recorder.Step(float.PositiveInfinity),
                "infinite dt must be refused");
            // Dose state untouched by the refused steps.
            Assert.That(recorder.CompletedRepetitions, Is.EqualTo(0));
            Assert.That(recorder.SessionElapsedS, Is.EqualTo(0f).Within(1e-6f));
        }

        // ------------------------------------------------------------------
        // Rework 3 (hour18 counterexample): two finite float.MaxValue deltas
        // must not overflow the accumulators to Infinity — the resulting
        // sums are prevalidated and an overflowing dt is refused with the
        // state fully preserved.
        // ------------------------------------------------------------------

        [Test]
        public void R3_Step_RefusesFiniteHugeDeltas_ThatWouldOverflow()
        {
            var recorder = new RehabSessionRecorder(Profile(repetitions: 2), "sOverflow");
            Assert.That(recorder.Step(float.MaxValue), Is.False,
                "the first huge delta just opens the closing phase");
            float sessionAfterFirst = recorder.SessionElapsedS;
            float activeAfterFirst = recorder.ActiveElapsedS;
            Assert.That(float.IsInfinity(sessionAfterFirst) || float.IsNaN(sessionAfterFirst), Is.False,
                "one huge delta stays finite");

            // The SECOND MaxValue overflows every accumulator: refused.
            Assert.Throws<ArgumentOutOfRangeException>(() => recorder.Step(float.MaxValue),
                "an overflowing finite dt is refused");

            // State preserved exactly as after the first step.
            Assert.That(recorder.SessionElapsedS, Is.EqualTo(sessionAfterFirst));
            Assert.That(recorder.ActiveElapsedS, Is.EqualTo(activeAfterFirst));
            Assert.That(recorder.CompletedRepetitions, Is.EqualTo(0));
            Assert.That(recorder.Phase, Is.EqualTo(RehabSessionRecorder.RepetitionPhase.Closing));
            Assert.That(float.IsInfinity(recorder.SessionElapsedS), Is.False,
                "no Infinity ever lands in a public accumulator");

            // The recorder keeps working with sane deltas afterwards.
            Assert.That(recorder.Step(0.1f), Is.False);
            Assert.That(recorder.SessionElapsedS,
                Is.EqualTo(sessionAfterFirst + 0.1f).Within(1e-3f));
        }

        [Test]
        public void R3_Step_PausedAccumulator_OverflowIsRefusedStatePreserved()
        {
            var recorder = new RehabSessionRecorder(Profile(repetitions: 2), "sPaused");
            recorder.Pause();
            recorder.Step(float.MaxValue);
            float pausedAfterFirst = recorder.PausedElapsedS;
            Assert.That(float.IsInfinity(pausedAfterFirst), Is.False);

            Assert.Throws<ArgumentOutOfRangeException>(() => recorder.Step(float.MaxValue),
                "the paused accumulator overflow is refused too");
            Assert.That(recorder.PausedElapsedS, Is.EqualTo(pausedAfterFirst));
            Assert.That(recorder.SessionElapsedS, Is.EqualTo(pausedAfterFirst));
        }
    }
}
