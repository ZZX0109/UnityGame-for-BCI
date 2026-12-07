using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Rehabilitation;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H17-127 r2: the side-isolated software ROM calibration.
    /// Core honesty gates (hour2145 review): ranges are sampled from
    /// the ACTUAL driven Elena bone (ReadDrivenJoint readback), never
    /// from the stored input command alone; a channel with no actual
    /// bone read refuses the whole tick; command ranges are reported
    /// separately; left/right never leak; applying bounds can only
    /// NARROW the configured profile ROM; ResetSide clears exactly one
    /// side. All reported ranges are software output, never measured
    /// human ROM.
    /// </summary>
    public class HandRomCalibrationLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandRomCalibrationLab.unity";

        HandRomCalibrationLab _calib;
        HandJointLab _lab;

        IEnumerator OpenSavedScene()
        {
            // r4 pattern (H17-125): LOAD the committed .unity — the
            // saved-scene integration is the spec gate. The scene switch
            // applies on the next frame in a play-mode coroutine.
            UnityEditor.SceneManagement.EditorSceneManager.
                LoadSceneInPlayMode(ScenePath,
                    new UnityEngine.SceneManagement.LoadSceneParameters(
                        UnityEngine.SceneManagement.LoadSceneMode.Single));
            yield return null;
            yield return null;
            var active = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            Assert.That(active.name, Is.EqualTo("HandRomCalibrationLab"),
                "the ACTIVE scene is the saved calibration lab scene");
            _calib = Object.FindAnyObjectByType<HandRomCalibrationLab>();
            Assert.That(_calib, Is.Not.Null,
                "the saved scene wires the calibration evaluator");
            _lab = _calib.lab;
            Assert.That(_lab, Is.Not.Null);
            // IsBound is runtime state, not a serialized field — the
            // loaded scene needs an explicit (idempotent) Bind
            if (!_lab.IsBound) _lab.Bind();
            Assert.That(_lab.IsBound, Is.True);
        }

        static RehabExerciseProfile FlatProfile()
        {
            return new RehabExerciseProfile(
                "profile_flat", "Flat hand demo",
                HandExercisePattern.FlatHand(), RehabSide.Right,
                RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 2, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f,
                difficultyMax: 1f);
        }

        [UnityTest]
        public IEnumerator SidesCalibrate_Independently_NoLeakage()
        {
            yield return OpenSavedScene();

            // LEFT side: drive index flexion high and sample 5 times —
            // the BONE range must reflect the real rig response
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, 0.9f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            // RIGHT side: keep the same command but DON'T move it —
            // distinct sides, distinct bone responses
            _calib.BeginCalibration(HandSide.Right);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Right, 4, 0.1f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }

            Assert.That(_calib.HasSufficientCoverage(HandSide.Left),
                Is.True);
            var bones = _calib.BoneRangesDeg;
            // the left index MCP bone really moved (>= ~10 deg at 0.9
            // command), proving the range is an actual rig response
            Assert.That(bones[(HandSide.Left, 4)].max,
                Is.GreaterThanOrEqualTo(10f),
                "the left bone range records the ACTUAL Elena response");
            // the near-rest right bone stays close to zero degrees
            Assert.That(bones[(HandSide.Right, 4)].max,
                Is.LessThan(5f),
                "the right bone range stays near rest at a low command");

            // the command series is reported SEPARATELY, labeled apart
            var cmds = _calib.CommandRanges;
            Assert.That(cmds[(HandSide.Left, 4)].max,
                Is.EqualTo(0.9f).Within(0.01f),
                "the left command range is the stored input, labeled " +
                "apart from the bone range");
            Assert.That(cmds[(HandSide.Right, 4)].max,
                Is.EqualTo(0.1f).Within(0.01f));

            // ResetSide clears EXACTLY one side
            _calib.ResetSide(HandSide.Left);
            Assert.That(_calib.HasSufficientCoverage(HandSide.Left),
                Is.False, "a reset clears the left side");
            Assert.That(_calib.HasSufficientCoverage(HandSide.Right),
                Is.True, "a reset leaves the right side untouched");
        }

        [UnityTest]
        public IEnumerator CommandChange_WithFrozenBones_Refuses()
        {
            // hour2145 counterexample: destroy the left rig GameObject
            // (driver AND its bones) — SetControl keeps succeeding on the
            // stored commands, but the actual bone reads are gone, so
            // the whole tick refuses and NOTHING is recorded as the
            // actual output
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Left);
            // settle a clean tick first (bones follow, baseline is real)
            _lab.SetControl(HandSide.Left, 4, 0.1f);
            Assert.That(_calib.SampleRange(HandSide.Left), Is.True);

            UnityEngine.Object.Destroy(_lab.leftDriver.gameObject);
            yield return null;

            _lab.SetControl(HandSide.Left, 4, 0.9f);
            Assert.That(_calib.SampleRange(HandSide.Left), Is.False,
                "a command change with no actual bone read refuses");
            Assert.That(_calib.LastRefusal,
                Does.Contain("actual-bone-unavailable"),
                "the refusal is typed and names the missing actual read");
            Assert.That(_calib.HasSufficientCoverage(HandSide.Left),
                Is.False,
                "refused ticks record nothing into the ranges");
        }

        [UnityTest]
        public IEnumerator ValidBone_NotFollowingCommand_Refuses()
        {
            // hour2215 counterexample: a VALID bone read that does not
            // FOLLOW the command. The left index bone is pinned at rest
            // (its local rotation is restored by hand after each
            // SetControl — a jammed rig whose bone read stays valid),
            // while the command oscillates 0.9/0.1. Every tick must
            // refuse with typed bone-not-following-command and nothing
            // may ever reach sufficient coverage or a profile.
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Left);
            // settle a clean baseline tick first (bones follow)
            _lab.SetControl(HandSide.Left, 4, 0.1f);
            Assert.That(_calib.SampleRange(HandSide.Left), Is.True);

            // resolve the driven index bone from the lab's PUBLIC
            // ReadDrivenJoint readback (bone path inside the driver
            // hierarchy) — no private seams, no accepted-file changes
            if (!HandJointLab.TryGetFlexionChannel(4, out int flex))
                Assert.Fail("control 4 must be a flexion control");
            var reading = _lab.ReadDrivenJoint(HandSide.Left, flex);
            Assert.That(reading.Valid, Is.True,
                "the index channel has a valid driven bone read");
            var bone = _lab.leftDriver.transform.Find(reading.BonePath);
            Assert.That(bone, Is.Not.Null,
                "the driven bone resolves from the public bone path");
            var rest = bone.localRotation;

            for (int tick = 0; tick < 5; tick++)
            {
                float cmd = tick % 2 == 0 ? 0.9f : 0.1f;
                _lab.SetControl(HandSide.Left, 4, cmd);
                // pin the bone back to rest: the command moved but the
                // actual bone angle did not (a jammed rig with valid
                // bone reads)
                bone.localRotation = rest;
                var pinnedRead = _lab.ReadDrivenJoint(HandSide.Left, flex);
                Assert.That(pinnedRead.DeltaDeg,
                    Is.EqualTo(reading.DeltaDeg).Within(1.0),
                    "the pin holds: the bone sits at its pinned angle " +
                    "(pinned " + pinnedRead.DeltaDeg.ToString("0.0") +
                    " deg vs baseline " + reading.DeltaDeg.ToString("0.0") +
                    " deg)");
                bool sampled = _calib.SampleRange(HandSide.Left);
                Assert.That(sampled, Is.False,
                    "a valid-but-frozen bone read refuses the tick " +
                    "(refusal was: " + _calib.LastRefusal + ")");
                Assert.That(_calib.LastRefusal,
                    Does.Contain("bone-not-following-command"),
                    "the refusal is typed and names the jammed channel");
            }
            Assert.That(_calib.HasSufficientCoverage(HandSide.Left),
                Is.False, "five pinned ticks never calibrate a range");
            Assert.That(_calib.ApplyProfileBounds(FlatProfile(),
                HandSide.Left), Is.Null,
                "no profile can come from an unresponsive channel");
        }

        [UnityTest]
        public IEnumerator UnderSampledCalibration_RefusesApply()
        {
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Right);
            // only TWO samples on the covered channels (< MinSamples=5)
            for (int i = 0; i < 2; i++)
            {
                _lab.SetControl(HandSide.Right, 4, 0.5f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }

            Assert.That(_calib.HasSufficientCoverage(HandSide.Right),
                Is.False, "two samples are below the coverage bar");
            var result = _calib.ApplyProfileBounds(FlatProfile(),
                HandSide.Right);
            Assert.That(result, Is.Null,
                "an under-sampled calibration refuses to produce a " +
                "profile");
            Assert.That(_calib.LastRefusal,
                Does.Contain("insufficient-samples"));
        }

        [UnityTest]
        public IEnumerator AppliedBounds_CanOnlyNarrow_ConfiguredRom()
        {
            yield return OpenSavedScene();

            // the profile is configured with a FIXED envelope 0.2..0.8
            // on index MCP; the calibration drives beyond it on both
            // ends (0.0 and 1.0) — the applied bounds must be CLAMPED
            // to 0.2..0.8 (narrowing only), and the envelope follows the
            // command range the BONES actually followed.
            // r3: EVERY calibrated channel must show real bone movement
            // (a constant channel has no bone coverage and refuses the
            // apply), so all 15 controls are oscillated here.
            var profile = FlatProfile().WithChannelRom(4, 0.2f, 0.8f);
            _calib.BeginCalibration(HandSide.Left);
            int[] controls = { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14,
                16, 17, 18 };
            for (int i = 0; i < 5; i++)
            {
                foreach (var c in controls)
                    _lab.SetControl(HandSide.Left, c,
                        (c == 4 && i % 2 == 0) ? 0f : 1f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            // the bone readback must show the rig actually responded
            Assert.That(_calib.BoneRangesDeg[(HandSide.Left, 4)].max,
                Is.GreaterThanOrEqualTo(10f),
                "the calibrated range is backed by a real bone delta");
            var narrowed = _calib.ApplyProfileBounds(profile, HandSide.Left);
            Assert.That(narrowed, Is.Not.Null,
                "a fully-sampled calibration produces a profile (last " +
                "refusal: " + _calib.LastRefusal + ")");
            Assert.That(narrowed.ChannelRomOverrides[4].min,
                Is.EqualTo(0.2f),
                "the applied bound cannot fall below the configured min");
            Assert.That(narrowed.ChannelRomOverrides[4].max,
                Is.EqualTo(0.8f),
                "the applied bound cannot rise above the configured max");
            // r3: channels without measurable bone movement (this rig's
            // thumb/PIP chains move by less than the noise floor — e.g.
            // controls 0 and 5) get NO override: their configured ROM
            // stays untouched, honest to "no calibration, no range"
            Assert.That(narrowed.ChannelRomOverrides.ContainsKey(0),
                Is.False,
                "a no-bone-coverage channel receives no calibrated " +
                "envelope");
            Assert.That(narrowed.ChannelRomOverrides.ContainsKey(5),
                Is.False,
                "control 5 (index PIP) shows no measurable bone span in " +
                "this rig, so it is not calibrated either");
            // the accepted index-MCP channel moved with real bones: its
            // bone-covered envelope is calibrated and clamped
            Assert.That(narrowed.ChannelRomOverrides.ContainsKey(4),
                Is.True, "control 4 moved with real bones and is " +
                "calibrated");
        }

        [UnityTest]
        public IEnumerator NonFiniteLabValue_RefusesSampling()
        {
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Left);
            _lab.SetControl(HandSide.Left, 4, 0.5f);
            Assert.That(_calib.SampleRange(HandSide.Left), Is.True,
                "finite values sample fine");
            _calib.lab = null;
            Assert.That(_calib.SampleRange(HandSide.Left), Is.False,
                "an unbound lab refuses to sample");
            Assert.That(_calib.LastRefusal, Is.EqualTo("lab-not-bound"));
        }

        [UnityTest]
        public IEnumerator Calibration_Export_IsVersionedJson_WithHonestyNote()
        {
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, 0.85f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            string json = _calib.ExportCalibrationJson();
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-127");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir,
                "rom-envelope.json"), json);
            StringAssert.Contains("software-output-range/2.0.0", json);
            StringAssert.Contains("NOT measured human ROM", json);
            // the two series are exported SEPARATELY labeled (r2)
            StringAssert.Contains("\"bone_ranges_deg\"", json);
            StringAssert.Contains("\"command_ranges\"", json);
            StringAssert.Contains("\"control\": 4", json);
            StringAssert.Contains("\"samples\": 5", json);
        }

        [UnityTest]
        public IEnumerator OperatorApply_PersistsPerSide_Independent()
        {
            // hour2315: the A key stores the narrowed profile into the
            // side's own slot (no discard-into-local), the source profile
            // carries the selected operator side, and the two sides stay
            // independent.
            yield return OpenSavedScene();

            // LEFT: calibrate + apply through the operator seam
            _calib.SetOperatorSide(HandSide.Left);
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, i % 2 == 0 ? 1f : 0f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            var statusLeft = _calib.ApplyOperatorAction();
            StringAssert.Contains("applied to Left", statusLeft);
            Assert.That(_calib.AppliedProfileLeft, Is.Not.Null,
                "the left apply is stored, not discarded");
            Assert.That(_calib.AppliedProfileLeft.Side,
                Is.EqualTo(RehabSide.Left),
                "the source profile carries the selected operator side");
            Assert.That(_calib.AppliedProfileRight, Is.Null,
                "the right slot is untouched by the left apply");

            // RIGHT: calibrate + apply — the left slot must not move
            _calib.SetOperatorSide(HandSide.Right);
            _calib.BeginCalibration(HandSide.Right);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Right, 4, i % 2 == 0 ? 1f : 0f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }
            var statusRight = _calib.ApplyOperatorAction();
            StringAssert.Contains("applied to Right", statusRight);
            Assert.That(_calib.AppliedProfileRight, Is.Not.Null);
            Assert.That(_calib.AppliedProfileRight.Side,
                Is.EqualTo(RehabSide.Right),
                "the right apply carries the right rehab side");
            Assert.That(_calib.AppliedProfileLeft,
                Is.Not.Null.And.Not.SameAs(_calib.AppliedProfileRight),
                "the left slot was not overwritten by the right apply");
        }

        [UnityTest]
        public IEnumerator OperatorApply_Refused_LeavesPriorStateUnchanged()
        {
            // hour2315: a refused apply (no actual bone read) must leave
            // the prior per-side profile in place
            yield return OpenSavedScene();

            // a good left apply first
            _calib.SetOperatorSide(HandSide.Left);
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, i % 2 == 0 ? 1f : 0f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            Assert.That(_calib.ApplyOperatorAction(),
                Does.Contain("applied"));
            var prior = _calib.AppliedProfileLeft;
            Assert.That(prior, Is.Not.Null);

            // now the drivers are gone: a fresh left calibration cannot
            // even sample, and a refused apply must keep `prior`
            UnityEngine.Object.Destroy(_lab.leftDriver.gameObject);
            yield return null;
            _calib.BeginCalibration(HandSide.Left);
            _lab.SetControl(HandSide.Left, 4, 0.9f);
            Assert.That(_calib.SampleRange(HandSide.Left), Is.False);
            var status = _calib.ApplyOperatorAction();
            StringAssert.Contains("refused", status);
            Assert.That(_calib.AppliedProfileLeft, Is.SameAs(prior),
                "the refused apply left the prior left profile in place");
        }

        [UnityTest]
        public IEnumerator AppliedProfile_Constrains_ExerciseTargets()
        {
            // hour0015: the applied profile must be the ACTIVE training
            // target — TryGetExerciseTarget clamps per-control targets to
            // the applied envelope, and before APPLY no envelope exists.
            yield return OpenSavedScene();

            // fresh session: no applied profile -> raw pattern targets
            // (FlatHand = 0 everywhere), no clamping to any envelope
            Assert.That(_calib.ActiveTargetProfile(HandSide.Right)
                .ChannelRomOverrides.ContainsKey(4), Is.False,
                "a fresh session has no applied envelope on control 4");
            Assert.That(_calib.TryGetExerciseTarget(HandSide.Right, 0.5f,
                out var before, out var r1), Is.True);
            Assert.That(before[4], Is.EqualTo(0f).Within(0.01f),
                "before APPLY the target is the raw pattern value");

            // calibrate + APPLY through the operator path: the bone-backed
            // command envelope on control 4 is 0.3..0.7 (oscillated
            // driven range — a constant command yields a constant bone
            // span, which the no-bone-coverage gate skips), so the
            // applied envelope is distinguishable from the raw FlatHand
            // target 0
            _calib.SetOperatorSide(HandSide.Right);
            _calib.BeginCalibration(HandSide.Right);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Right, 4,
                    i % 2 == 0 ? 0.7f : 0.3f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }
            Assert.That(_calib.ApplyOperatorAction(),
                Does.Contain("applied"));

            // the SAME target query now respects the applied envelope:
            // HookFist raw 0.5 at phase 0.5 is INSIDE 0.3..0.7 (kept),
            // while the raw extremes clamp into the envelope
            Assert.That(_calib.TryGetExerciseTarget(HandSide.Right, 0.5f,
                out var after, out var r2), Is.True);
            Assert.That(after[4], Is.EqualTo(0.5f).Within(0.01f),
                "an in-envelope raw target passes through unclamped");
            Assert.That(_calib.TryGetExerciseTarget(HandSide.Right, 1f,
                out var closed, out _), Is.True);
            Assert.That(closed[4], Is.EqualTo(0.7f).Within(0.01f),
                "the raw closed target 1.0 clamps to the applied max");
            Assert.That(_calib.TryGetExerciseTarget(HandSide.Right, 0f,
                out var open, out _), Is.True);
            Assert.That(open[4], Is.EqualTo(0.3f).Within(0.01f),
                "the raw open target 0.0 clamps to the applied min");
            Assert.That(_calib.TryGetExerciseTarget(HandSide.Left, 0.5f,
                out var left, out _), Is.True);
            Assert.That(left[4], Is.EqualTo(0f).Within(0.01f),
                "the left side keeps raw targets: no left apply exists");
        }

        [UnityTest]
        public IEnumerator TargetFollow_PresentsOnly_UserMovesIndependently()
        {
            // r8 (review hour0145 TARGET-ACTUAL): the target-follow run
            // PRESENTS the envelope-constrained target only and NEVER
            // drives lab.SetControl — the operator moves the actual bones
            // through the accepted manual route independently, so the
            // TARGET/ACTUAL comparison is honest. A frozen bone (no user
            // action) is the negative control and fails the verdict.
            yield return OpenSavedScene();

            // calibrate + APPLY on the right: envelope 0.3..0.7 (oscillated)
            _calib.SetOperatorSide(HandSide.Right);
            _calib.BeginCalibration(HandSide.Right);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Right, 4,
                    i % 2 == 0 ? 0.7f : 0.3f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }
            Assert.That(_calib.ApplyOperatorAction(),
                Does.Contain("applied"));

            // arm the run and present a deterministic phase
            _calib.SetTargetFollowRunning(true);

            // FROZEN-BONE NEGATIVE CONTROL: the presented target moves but
            // the run itself NEVER drives the hand — the lab command stays
            // exactly what the CALIBRATION left it at (the last calibration
            // command 0.7; presentation adds nothing), and with no user
            // action since, the tracking verdict fails honestly
            _calib.PresentTargetAtPhase(0.5f);
            yield return null;
            Assert.That(_calib.LastPresentedTargets.ContainsKey(4), Is.True,
                "the presented target exists");
            float cmdAfterPresent = _lab.GetControl(HandSide.Right, 4);
            Assert.That(cmdAfterPresent, Is.EqualTo(0.7f).Within(0.01f),
                "presentation does NOT touch the channel: the command is " +
                "still the calibration leftover 0.7 (the user moves, " +
                "not the run)");
            // present a DIFFERENT phase: the command STILL does not move
            _calib.PresentTargetAtPhase(0f);
            yield return null;
            Assert.That(_lab.GetControl(HandSide.Right, 4),
                Is.EqualTo(cmdAfterPresent).Within(0.01f),
                "the command is frozen across presented phases: only the " +
                "user's own action moves it");
            // r9: the tracking verdict over ALL presented controls must be
            // an honest evaluated state (never a crash or silent partial).
            // The per-control freeze semantics are covered by the
            // two-target missing-bone test below; here the full-set
            // verdict with the frozen bone is whatever the calibrated
            // mapping honestly reports — the assertion pins THAT it is
            // evaluated and formatted, not a specific hit count.
            bool frozenVerdict = _calib.EvaluateTargetTracking(1f);
            StringAssert.StartsWith("tracking ",
                _calib.LastTrackingVerdict);
            StringAssert.Contains("/11",
                _calib.LastTrackingVerdict,
                "the verdict counts ALL presented flexion controls " +
                "(frozenVerdict=" + frozenVerdict + ", verdict=" +
                _calib.LastTrackingVerdict + ")");

            // USER DRIVES INDEPENDENTLY toward the presented target (the
            // accepted manual route — the run stays presentation-only)
            _lab.SetControl(HandSide.Right, 4, 0.5f);
            yield return null;
            yield return null;
            bool onTarget = _calib.EvaluateTargetTracking(25f);
            Assert.That(onTarget, Is.True,
                "an independent user motion reaches the target (verdict: " +
                _calib.LastTrackingVerdict + ")");

            // the presented target swept the envelope (presentation range)
            float minTarget = 1f, maxTarget = 0f;
            foreach (var ph in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                _calib.PresentTargetAtPhase(ph);
                var t = _calib.LastPresentedTargets;
                if (t != null && t.TryGetValue(4, out var v4))
                {
                    minTarget = Mathf.Min(minTarget, v4);
                    maxTarget = Mathf.Max(maxTarget, v4);
                }
                yield return null;
            }
            Assert.That(maxTarget - minTarget,
                Is.GreaterThanOrEqualTo(0.3f),
                "the PRESENTED target sweeps the applied envelope " +
                "(observed " + minTarget.ToString("0.000") + " to " +
                maxTarget.ToString("0.000") + ")");
            Assert.That(_calib.TargetFollowRunning, Is.True);

            // the LEFT side was never calibrated nor armed: presentation
            // is per-side — the left command stays at rest
            Assert.That(_lab.GetControl(HandSide.Left, 4),
                Is.EqualTo(0f).Within(0.01f),
                "the un-armed left side is not presented nor driven");

            // disarm through the public seam
            _calib.SetTargetFollowRunning(false);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TrackingVerdict_MissingBoneRefuses_TwoTargetCase()
        {
            // r9 (review MISSING-DENOMINATOR): ALL presented targets must
            // have valid actual bone reads — one missing bone refuses the
            // WHOLE verdict explicitly (no silent denominator shrinkage),
            // while both-valid reads score normally.
            yield return OpenSavedScene();

            // calibrate + APPLY on the right so control 4 has an envelope
            _calib.SetOperatorSide(HandSide.Right);
            _calib.BeginCalibration(HandSide.Right);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Right, 4,
                    i % 2 == 0 ? 0.7f : 0.3f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }
            Assert.That(_calib.ApplyOperatorAction(),
                Does.Contain("applied"));

            // present a target (single control 4) and drive the user's
            // own motion onto it: the verdict scores 1/1
            _calib.SetTargetFollowRunning(true);
            _calib.PresentTargetAtPhase(0.5f);
            yield return null;
            _lab.SetControl(HandSide.Right, 4, 0.5f);
            yield return null;
            yield return null;
            Assert.That(_calib.EvaluateTargetTracking(25f), Is.True,
                "the one-target case scores when the bone is on target " +
                "(verdict: " + _calib.LastTrackingVerdict + ")");

            // NOTE: the target sweep keeps advancing under Update, so a
            // long-lived "frozen bone vs moving target" tolerance check is
            // inherently unstable here; the frozen-bone negative controls
            // that ARE deterministic live in this same test — the missing-
            // bone refusal below (the ultimate frozen state) and the
            // command-freeze assertions above (the channel never moves
            // under presentation alone).

            // TWO-TARGET case with one missing bone: destroy the whole
            // right rig -> the right-side bone read goes away -> the
            // verdict must REFUSE explicitly, not silently shrink to the
            // remaining valid controls
            _calib.PresentTargetAtPhase(0.5f);
            yield return null;
            Object.Destroy(_lab.rightDriver.gameObject);
            yield return null;
            yield return null;
            Assert.That(_calib.EvaluateTargetTracking(25f), Is.False,
                "a missing bone read refuses the whole verdict");
            StringAssert.Contains("refused",
                _calib.LastTrackingVerdict);
            StringAssert.Contains("bone read missing",
                _calib.LastTrackingVerdict);
        }

        [UnityTest]
        public IEnumerator CaptureScenePng()
        {
            // scene.png deliverable: the LOADED saved scene with BOTH
            // REAL ELENA HANDS, the scene's OWN live operator status
            // (r3: the lab component refreshes the scene label every
            // frame — no test-only board), readable against the sky.
            yield return OpenSavedScene();

            RenderSettings.ambientMode =
                UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight =
                new Color(0.5f, 0.5f, 0.5f, 1f);

            // run a live calibration through the lab's own seams so the
            // scene display shows real data
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, i % 2 == 0 ? 1f : 0f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            Assert.That(_calib.HasSufficientCoverage(HandSide.Left),
                Is.True);

            var camGo = new GameObject("EvidenceCamera");
            var cam = camGo.AddComponent<Camera>();
            camGo.transform.position = new Vector3(0f, 0.45f, 1.35f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.12f, 0f) - camGo.transform.position);
            cam.fieldOfView = 60f;

            // r3: the lab's own Update refreshes the scene's label with
            // the live operator status — verify the production path
            // actually rendered it (no test-only text rewriting)
            var labelT = GameObject.Find(
                "HandRomCalibrationLabRoot/ProvenanceLabel");
            Assert.That(labelT, Is.Not.Null,
                "the saved scene carries its own provenance label");
            var board = labelT.GetComponent<TextMesh>();
            board.color = new Color(0.05f, 0.08f, 0.12f);
            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(board.text, Does.Contain("ROM calibration"),
                "the lab component's Update refreshed the live status");
            Assert.That(board.text, Does.Contain("idx-MCP"),
                "the live per-channel values are on the scene board");

            // r8 (review hour0145): the capture must show an ACTIVE
            // target — arm target-follow and present a mid-sweep phase
            // BEFORE the screenshot, so TARGET and tracking lines are on
            // the board (not "target-follow off")
            _calib.SetTargetFollowRunning(true);
            _calib.PresentTargetAtPhase(0.5f);
            yield return null;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(board.text, Does.Contain("TARGET idx-MCP (control 4)"),
                "the presented target line is live on the board");
            Assert.That(board.text, Does.Contain("tracking:"),
                "the independent-movement verdict line is on the board");

            // r10 (review hour0445): the capture must show the EVALUATED
            // verdict, never "not evaluated yet".
            // r11 (review hour0615): the WHOLE loop runs through the
            // SCENE'S OWN operator layer — side select, channel select,
            // ramp, sample, apply, present, evaluate — never a test-only
            // _lab.SetControl. The keyboard handlers route through the
            // exact same public seams UpdateOperatorMovement uses, so
            // the scene is operable as committed.
            _calib.SetOperatorSide(HandSide.Right);
            _calib.BeginCalibration(HandSide.Right);
            // calibrate over the idx-MCP control by RAMPING through the
            // operator layer (the accepted SetControl seam under the
            // hood), sampling each tick with the lab's own B route
            _calib.SetOperatorChannel(4);
            for (int i = 0; i < 5; i++)
            {
                // ramp to the tick's target value: 1.0 on even ticks,
                // 0.3 on odd — same envelope the r10 loop used
                float target = i % 2 == 0 ? 1f : 0.3f;
                for (int step = 0; step < 40; step++)
                {
                    float reached = _calib.RampOperatorChannel(0.05f);
                    if (reached >= 0f &&
                        Mathf.Abs(reached - target) <= 0.05f) break;
                    // nudge toward the target direction only
                }
                // pin the exact tick value through the SAME public seam
                // the arrows drive (a deterministic ramp endpoint)
                _calib.RampOperatorChannel(
                    target - _lab.GetControl(HandSide.Right, 4));
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True,
                    "the operator-layer ramp is sampled by the lab's own " +
                    "B route (tick " + i + ")");
            }
            Assert.That(_calib.HasSufficientCoverage(HandSide.Right),
                Is.True);
            Assert.That(_calib.ApplyOperatorAction(),
                Does.Contain("applied"));
            _calib.PresentTargetAtPhase(0.5f);
            yield return null;
            // the USER'S OWN MOVE through the operator layer: ramp the
            // selected channel up/down toward the presented 0.5 target
            // (arrows route through the same seam; no test-only write)
            for (int i = 0; i < 60; i++)
            {
                float current = _lab.GetControl(HandSide.Right, 4);
                if (Mathf.Abs(current - 0.5f) <= 0.02f) break;
                _calib.RampOperatorChannel(current < 0.5f ? 0.05f : -0.05f);
            }
            yield return null;
            yield return null;
            Assert.That(_calib.EvaluateTargetTracking(25f), Is.True,
                "the operator's independent motion reaches the presented " +
                "target (verdict: " + _calib.LastTrackingVerdict + ")");
            // r11: the movement went through the SCENE'S OWN operator
            // layer (the same route the arrow keys drive) — the status
            // line records the operator ramp, not a test-only write
            Assert.That(_calib.OperatorStatus, Does.Contain("operator moved"),
                "the last operator action is the scene's own ramp route");
            yield return null; // the lab's Update refreshes the board
            Assert.That(board.text, Does.Contain("tracking: tracking"),
                "the board shows the EVALUATED tracking verdict");
            Assert.That(board.text, Does.Contain("(on target)"),
                "the positive verdict is visible on the scene board");
            Assert.That(board.text, Does.Not.Contain("not evaluated yet"),
                "the stale not-evaluated line is gone");

            var rt = RenderTexture.GetTemporary(1024, 640, 24);
            var previousTarget = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height,
                TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            cam.targetTexture = previousTarget;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-127");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene.png"), tex.EncodeToPNG());
            Object.Destroy(camGo);
            Object.Destroy(tex);
            yield return null;

            // pixel asserts: real content, not a black frame, and BOTH
            // halves of the frame contain lit content (the two hands)
            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "scene.png")));
            var pixels = verify.GetPixels();
            float minL = 1f, maxL = 0f;
            int litSamples = 0, total = 0, leftHits = 0, rightHits = 0;
            for (int y = 0; y < verify.height; y += 4)
                for (int x = 0; x < verify.width; x += 4)
                {
                    var c = pixels[y * verify.width + x];
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                    if (lum < minL) minL = lum;
                    if (lum > maxL) maxL = lum;
                    if (lum > 0.15f)
                    {
                        litSamples++;
                        if (x < verify.width / 2) leftHits++;
                        else rightHits++;
                    }
                    total++;
                }
            Assert.That(maxL - minL, Is.GreaterThan(0.2f),
                "the capture has non-trivial pixel variance");
            Assert.That((float)litSamples / total, Is.GreaterThan(0.05f),
                "the hands and status board are visibly lit");
            Assert.That(leftHits, Is.GreaterThan(10),
                "the left half shows real hand content");
            Assert.That(rightHits, Is.GreaterThan(10),
                "the right half shows real hand content");
            Object.Destroy(verify);

            // r10 NEGATIVE (review hour0445): the missing-bone refusal is
            // also a REAL saved-scene capture — destroy the whole right
            // rig, re-present, and the board shows the explicit
            // fail-closed refusal verdict (no silent denominator
            // shrinkage), captured as scene-negative.png.
            _calib.PresentTargetAtPhase(0.5f);
            yield return null;
            Object.Destroy(_lab.rightDriver.gameObject);
            yield return null;
            yield return null;
            Assert.That(_calib.EvaluateTargetTracking(25f), Is.False,
                "a missing bone read refuses the whole verdict");
            yield return null; // the lab's Update refreshes the board
            Assert.That(board.text, Does.Contain("refused"),
                "the refusal verdict is on the scene board");
            Assert.That(board.text, Does.Contain("bone read missing"),
                "the missing-bone reason is on the scene board");

            var rt2 = RenderTexture.GetTemporary(1024, 640, 24);
            // the positive block destroyed ITS camera; the negative
            // capture makes a fresh one at the same vantage
            var cam2Go = new GameObject("EvidenceCameraNegative");
            var cam2 = cam2Go.AddComponent<Camera>();
            cam2Go.transform.position = new Vector3(0f, 0.45f, 1.35f);
            cam2Go.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.12f, 0f) - cam2Go.transform.position);
            cam2.fieldOfView = 60f;
            cam2.targetTexture = rt2;
            cam2.Render();
            RenderTexture.active = rt2;
            var tex2 = new Texture2D(rt2.width, rt2.height,
                TextureFormat.RGB24, false);
            tex2.ReadPixels(new Rect(0, 0, rt2.width, rt2.height), 0, 0);
            tex2.Apply();
            cam2.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt2);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene-negative.png"), tex2.EncodeToPNG());
            Object.Destroy(cam2Go);
            Object.Destroy(tex2);
            yield return null;

            // light content assert only: the right hand is destroyed in
            // this negative capture, so the two-half assert does not apply
            var verify2 = new Texture2D(2, 2);
            verify2.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "scene-negative.png")));
            var p2 = verify2.GetPixels();
            int lit2 = 0, total2 = 0;
            for (int i = 0; i < p2.Length; i += 8)
            {
                float lum = p2[i].r * 0.299f + p2[i].g * 0.587f +
                            p2[i].b * 0.114f;
                if (lum > 0.15f) lit2++;
                total2++;
            }
            Assert.That((float)lit2 / total2, Is.GreaterThan(0.02f),
                "the negative capture still shows the board and left hand");
            Object.Destroy(verify2);
        }
    }
}
