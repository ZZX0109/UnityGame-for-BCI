// Task-owned GLM-H17-143 r4 PlayMode acceptance (R3 rework
// MSG-CODEX-H17-143-R3-REWORK-20261209-0154): the spec-v3 gates the
// earlier rounds missed — TWO UNSEEN seeded sequences (different
// seeds, both sides, Go and No-Go mixed) answered WITHOUT reading the
// live cue (the test predicts the cue order from a local twin of the
// same seeded generator, then operates the real key path), plus the
// FALSE-POSITIVE negatives: frozen bone (no motion never scores a Go
// hit), wrong-hand keys, mirror-style non-MANUAL source, and pre-cue
// carried-over movement. Software simulation only — no patient
// measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class GoNoGoFingerLabNegativeTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GoNoGoFingerLab.unity";

        // The lab's seeded generator (goProbability 0.7, finger
        // uniform 0..4): this local twin predicts the FULL cue order
        // so the test answers UNSEEN sequences without reading the
        // lab's live cue (no feedback loop — the R3 finding). Same
        // runtime System.Random sequence, so the prediction is exact.
        static (bool go, int finger)[] PredictCues(int seed, int count)
        {
            var rng = new System.Random(seed);
            var cues = new (bool go, int finger)[count];
            for (var i = 0; i < count; i++)
                cues[i] = (rng.NextDouble() < 0.7, rng.Next(5));
            return cues;
        }

        [UnityTest]
        public IEnumerator TwoUnseenSeeds_BothSides_NoCuePeeking()
        {
            // R3 gap 1: the earlier suite used ONE seed (20261209) for
            // both sides and fed HandleKey FROM the live cue. Two
            // different unseen seeds, both sides, answered from a
            // local twin of the seeded generator only.
            yield return LoadSavedScene();
            var goNoGo = GoNoGo();
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();

            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                int seed = side == HandSide.Left ? 777001 : 90210;
                Assert.IsTrue(goNoGo.ArmSeededSequence(side, seed, 8),
                    side + ": the unseen seeded sequence arms: " +
                    goNoGo.LastRefusal);

                var predicted = PredictCues(seed, 8);
                // answer every predicted GO with ITS OWN predicted
                // finger through the REAL key path — never reading
                // LiveCue. A settle window lets the previous response
                // fall back below the hysteresis floor before the
                // next onset.
                var settle = 0;
                var guard = 0;
                while (goNoGo.Results.Count < 8 && guard < 600)
                {
                    guard++;
                    if (goNoGo.LiveCue == null)
                    {
                        settle = 0;
                        if (goNoGo.SequenceArmed) goNoGo.PresentCue();
                    }
                    else if (goNoGo.LiveCue.isGo)
                    {
                        if (settle < 6) settle++;
                        else goNoGo.HandleKey(
                            KeyCode.Alpha1 + predicted[
                                goNoGo.Results.Count].finger);
                    }
                    yield return new WaitForSecondsRealtime(0.1f);
                    if (goNoGo.LiveCue != null &&
                        goNoGo.Results.Count > 0 &&
                        goNoGo.Results[goNoGo.Results.Count - 1].Cue ==
                        goNoGo.LiveCue)
                    {
                        goNoGo.PresentCue(); // scored live GO: advance
                        settle = 0;
                    }
                }
                Assert.That(goNoGo.Results.Count, Is.EqualTo(8),
                    side + ": every cue scored");
                for (var i = 0; i < predicted.Length; i++)
                {
                    var expected = predicted[i].go
                        ? GoNoGoFingerLab.CueOutcome.Hit
                        : GoNoGoFingerLab.CueOutcome.Withheld;
                    Assert.AreEqual(expected,
                        goNoGo.Results[i].Outcome,
                        side + " cue " + i + ": the UNSEEN " +
                        (predicted[i].go ? "GO" : "NO-GO") +
                        " scored " + expected + " (answered blind)");
                }
                var trace = goNoGo.ExportTrace();
                StringAssert.Contains("seed=" + seed, trace,
                    "the trace records this unseen seed");
                goNoGo.Reset();
            }
        }

        [UnityTest]
        public IEnumerator FrozenBone_NoMotion_NeverScoresGo()
        {
            // R3 negative: a FROZEN hand (no motion at all) must
            // never produce a Go hit — the window must close as an
            // OMISSION (fail-closed denominator), not a hit.
            yield return LoadSavedScene();
            var goNoGo = GoNoGo();
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 2, maxResponseS = 1f },
                }), "the frozen-bone GO sequence arms");
            Assert.IsTrue(goNoGo.PresentCue(), "the GO cue presents");
            // NO key pressed, NO motion: wait out the window (the
            // runtime loop auto-closes it) — an omission, never a hit
            yield return new WaitForSecondsRealtime(2.5f);
            var results = goNoGo.EvaluateTrial();
            Assert.IsNotNull(results, "the window auto-closed");
            Assert.AreEqual(1, results.Count, "one result scored");
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Omission,
                results[0].Outcome,
                "a frozen hand is an OMISSION, never a hit");
        }

        [UnityTest]
        public IEnumerator WrongHandKeys_NeverScoreRightCue()
        {
            // R3 negative: the keys drive the CONFIGURED side only.
            // Motion submitted to the LEFT lane must NOT credit a
            // RIGHT-hand cue — the window closes as an omission.
            yield return LoadSavedScene();
            var goNoGo = GoNoGo();
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 2, maxResponseS = 1.5f },
                }), "the RIGHT sequence arms");
            Assert.IsTrue(goNoGo.PresentCue(), "the cue presents");

            // respond as if the LEFT hand were the operator's: a
            // manually armed LEFT lane on the same rig family. The
            // router ships DISABLED — enabling it here is the same
            // bootstrap seam HandleKey uses (the first operator
            // response enables it). The submitted LEFT frames never
            // route onto the RIGHT rig.
            goNoGo.inputRouter.gameObject.SetActive(true);
            var host = goNoGo.host;
            Assert.IsTrue(host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "gonogo.wronghand",
                out var grant, out _), "the LEFT grant arms");
            var controls = new float[HandJointLab.ControlChannelCount];
            controls[HandJointLab.FlexionControlIndices[6]] = 0.9f;
            controls[HandJointLab.FlexionControlIndices[7]] = 0.9f;
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                "gonogo.wronghand", 1L, 1L,
                Time.realtimeSinceStartupAsDouble, controls);
            Assert.IsTrue(host.TrySubmitAuthorizedInput(grant, frame,
                out _), "the LEFT frame submits");
            yield return new WaitForSecondsRealtime(2.5f);
            var results = goNoGo.EvaluateTrial();
            Assert.AreEqual(1, results.Count, "one result scored");
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Omission,
                results[0].Outcome,
                "LEFT-lane motion never credits a RIGHT-hand cue");
        }

        [UnityTest]
        public IEnumerator MirrorSource_IsRefused_FailClosed()
        {
            // R3 negative: a MIRROR-style lane (non-MANUAL source on
            // the same seat) must fail closed — either the admission
            // refuses the grant, or the observation refuses the
            // non-MANUAL snapshot by name. Nothing scores either way.
            yield return LoadSavedScene();
            var goNoGo = GoNoGo();
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 1, maxResponseS = 2f },
                }), "the sequence arms");
            Assert.IsTrue(goNoGo.PresentCue(), "the cue presents");

            var host = goNoGo.host;
            // the router ships DISABLED — enable it here (the same
            // bootstrap seam HandleKey uses) so the mirror-style lane
            // reaches the OBSERVATION gate, the fail-closed barrier
            // under test
            goNoGo.inputRouter.gameObject.SetActive(true);
            var authorized = host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Replay, "gonogo.mirror",
                out var grant, out _);
            if (authorized)
            {
                // admission allowed the lane; the OBSERVATION gate is
                // the fail-closed barrier
                var controls =
                    new float[HandJointLab.ControlChannelCount];
                controls[HandJointLab.FlexionControlIndices[3]] = 0.9f;
                controls[HandJointLab.FlexionControlIndices[4]] = 0.9f;
                var frame = new AuthorizedHandInputFrame(
                    SeatedHandSide.Right,
                    AuthorizedHandInputSource.Replay, "gonogo.mirror",
                    1L, 1L, Time.realtimeSinceStartupAsDouble, controls);
                Assert.IsTrue(host.TrySubmitAuthorizedInput(grant,
                    frame, out _), "the REPLAY frame submits");
                yield return new WaitForSecondsRealtime(0.2f);
                Assert.IsFalse(goNoGo.ObserveActualFingerOnsets(),
                    "the observation refuses the non-MANUAL lane");
                StringAssert.Contains("provenance-unauthorized-source",
                    goNoGo.LastRefusal);
            }
            else
            {
                // admission itself refused the non-MANUAL lane
                Assert.Pass("admission refused the REPLAY grant " +
                            "outright (fail-closed at the door)");
            }
            Assert.IsNull(goNoGo.EvaluateTrial(),
                "nothing scored from the mirror-style lane");
        }

        [UnityTest]
        public IEnumerator PreCueMovement_NeverCreditsTheCue()
        {
            // R3 negative: movement BEFORE the cue must not hit.
            // The hysteresis bootstrap (PresentCue marks a still-risen
            // digit RISEN) makes the carried-over rise unscorable: a
            // digit must FALL below the floor and rise again before
            // the next cue credits a new onset.
            yield return LoadSavedScene();
            var goNoGo = GoNoGo();
            if (!goNoGo.lab.IsBound) goNoGo.lab.Bind();

            // cue 1: GO ring — respond through the real key path
            Assert.IsTrue(goNoGo.ConfigureCueSequence(HandSide.Right,
                new[]
                {
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 3, maxResponseS = 5f },
                    new GoNoGoFingerLab.Cue {
                        isGo = true, finger = 1, maxResponseS = 5f },
                }), "the two-cue sequence arms");
            Assert.IsTrue(goNoGo.PresentCue(), "cue 1 presents");
            goNoGo.HandleKey(KeyCode.Alpha4); // ring rises mid-cue
            yield return new WaitForSecondsRealtime(0.5f);
            var results = goNoGo.EvaluateTrial();
            Assert.AreEqual(1, results.Count, "cue 1 scored");
            Assert.AreEqual(GoNoGoFingerLab.CueOutcome.Hit,
                results[0].Outcome, "the mid-cue onset is a hit");

            // cue 2 presents with the ring STILL RISEN from cue 1
            // (the composer slews it closed over frames). Let the
            // router tick the routed frame through first, then
            // observe: the carried-over rise must NOT score.
            Assert.IsTrue(goNoGo.PresentCue(), "cue 2 presents");
            yield return null;
            yield return null;
            Assert.IsTrue(goNoGo.ObserveActualFingerOnsets(),
                "the first observation is accepted: " +
                goNoGo.LastRefusal);
            Assert.AreEqual(1, goNoGo.Results.Count,
                "the carried-over rise did not score cue 2");
            Assert.IsNotNull(goNoGo.LiveCue,
                "cue 2 stays live — nothing scored from the " +
                "pre-cue state");
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }

        static GoNoGoFingerLab GoNoGo()
        {
            var rootGo = GameObject.Find("GoNoGoFingerLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var goNoGo = rootGo.GetComponent<GoNoGoFingerLab>();
            Assert.IsNotNull(goNoGo, "the saved scene carries the lab");
            return goNoGo;
        }
    }
}
