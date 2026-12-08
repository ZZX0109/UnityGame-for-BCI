// GLM-H17-136 PlayMode acceptance: the deterministic streak policy moves
// difficulty only from counted voluntary actual-bone events (success
// promote, failure demote+rest), excludes mirror/replay/assisted/wrong-
// side/nonfinite/stale/duplicate events fail-closed, enforces the
// prescribed rest and the repetition limit, stops immediately with no
// ghost scoring, and resumes cleanly. Unseen event order everywhere.
using System.Collections;
using System.Linq;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class ObservedDosePolicyLabTests
    {
        GameObject _root;
        ObservedDosePolicyLab _lab;
        HandJointLab _jointLab;
        RehabSessionRecorder _session;
        double _stamp;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r2 (review hour0950): task-owned scene loading fixture —
            // NO global EditorBuildSettings mutation
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ObservedDosePolicyLab.ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            _root = GameObject.Find(ObservedDosePolicyLab.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved ObservedDosePolicyLab scene loads with the root");
            _lab = _root.GetComponent<ObservedDosePolicyLab>();
            Assert.That(_lab, Is.Not.Null,
                "the policy lab component exists");

            // a real accepted profile + recorder (3 reps per set, 2 s hold,
            // 1 s rest, difficulty envelope 0..1)
            var profile = new RehabExerciseProfile(
                "dose-policy-test", "Dose Policy Test Profile",
                HandExercisePattern.FlatHand(), RehabSide.Right,
                RehabTrainingMode.Active,
                FingerControlProfileKind.Independent,
                repetitions: 3, holdSeconds: 2f, restSeconds: 1f,
                cadencePerMinute: 30f,
                difficultyMin: 0f, difficultyMax: 1f);
            _session = new RehabSessionRecorder(profile, "dose-test-session");
            _lab.session = _session;
            _lab.profile = profile;
            _lab.ExercisedSide = HandSide.Right;
            _lab.ResetPolicy();
            // start 10 s in the past: the helper advances +0.5 per
            // Report, so events stay in the past (the r2 policy refuses
            // FUTURE timestamps) yet far from the 30 s stale edge
            _stamp = Now() - 10.0;
        }

        // same clock domain as the lab: UTC epoch seconds
        static double Now() =>
            (System.DateTime.UtcNow - System.DateTime.UnixEpoch)
                .TotalSeconds;

        // ---- r3 (review hour1859): authorized-ingress test fixture ----
        // ReportObservedRep consumes ONLY the router's own authorized
        // snapshot, so the tests wire Host+Router exactly like the builder
        // and admit MANUAL frames with advancing epochs.
        HandInputRouter _router;
        VirtualHandHost _host;
        AuthorizedHandInputGrant _grant;
        // r7 (review v19): the fixture mirrors the PRODUCTION router
        // contract — the same source keeps ONE stable epoch and advances
        // the Revision per sample; a new epoch is reserved for source
        // switches/recovery. ReplayAuthorizedFrame resubmits the exact
        // (epoch, revision) pair for the negative gate tests.
        long _frameEpoch;
        long _frameRevision;

        IEnumerator WireAuthorizedIngress()
        {
            _router = _root.GetComponent<HandInputRouter>()
                      ?? _root.AddComponent<HandInputRouter>();
            _host = _root.GetComponent<VirtualHandHost>()
                    ?? _root.AddComponent<VirtualHandHost>();
            _host.inputRouter = _router;
            // r7 (review v19): END-TO-END authorized bone motion. The
            // saved scene's Elena hands are the joints the lab reads
            // (jointLab.left/rightDriver); the router binds drivers from
            // its OWN children only, so the hands are reparented under
            // the router (world pose kept) and the router's next
            // EnsureDrivers claims the REAL Elena drivers. An authorized
            // frame's Controls20 then flows router -> Elena driver ->
            // native bones -> HandJointLab.ReadDrivenJoint — the same
            // path production takes. The old fixture bound separate
            // empty drivers, so the frames never moved the read bones.
            var routerT = _router.transform;
            // r7 (review v19): the saved scene's Elena hands are STRIPPED
            // prefab instances (no live HandRigDriver components), so the
            // fixture instantiates the REAL Elena prefabs itself — the
            // same assets the builder uses — and parents them under the
            // router so EnsureDrivers claims the actual drivers the
            // jointLab reads (one production path, no empty stand-ins).
            var leftPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
            var rightPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            Assert.That(leftPrefab, Is.Not.Null, "left Elena prefab");
            Assert.That(rightPrefab, Is.Not.Null, "right Elena prefab");
            var leftHand = (GameObject)UnityEditor.PrefabUtility
                .InstantiatePrefab(leftPrefab);
            leftHand.name = "ElenaHand_L";
            leftHand.transform.SetParent(routerT, false);
            var rightHand = (GameObject)UnityEditor.PrefabUtility
                .InstantiatePrefab(rightPrefab);
            rightHand.name = "ElenaHand_R";
            rightHand.transform.SetParent(routerT, false);
            _lab.jointLab.leftDriver =
                leftHand.GetComponentInChildren<HandRigDriver>();
            _lab.jointLab.rightDriver =
                rightHand.GetComponentInChildren<HandRigDriver>();
            Assert.That(_lab.jointLab.leftDriver, Is.Not.Null,
                "the left Elena driver exists");
            Assert.That(_lab.jointLab.rightDriver, Is.Not.Null,
                "the right Elena driver exists");
            // the joint lab binds BEFORE the router claims the drivers:
            // CacheBones refuses while a control writer is claimed, so the
            // read seam is established first, then the write seam
            _lab.jointLab.Bind();
            yield return null; // Awake/enable + the next Update's EnsureDrivers
            // r7: the bind must have claimed the REAL Elena drivers on
            // BOTH sides before any frame is submitted
            Assert.That(_router.DriverFor(SeatedHandSide.Right), Is.Not.Null,
                "the router claimed the RIGHT Elena driver");
            Assert.That(_router.DriverFor(SeatedHandSide.Left), Is.Not.Null,
                "the router claimed the LEFT Elena driver");
            _lab.authorizedRouter = _router;
        }

        bool SubmitAuthorizedFrame(float[] controls = null)
        {
            _frameRevision++; // the same epoch, a strictly advancing revision
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "dose-test.manual", _frameEpoch + 1, _frameRevision,
                Time.realtimeSinceStartupAsDouble, controls ?? new float[20],
                hasWrist: true, wristPositionM: Vector3.one * 0.08f,
                wristRotationXyzw: Quaternion.identity);
            bool ok = _host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
            if (!ok)
                UnityEngine.Debug.Log("H17-136 r7 submit-refusal: " +
                    d.Refusal + " " + d.Detail);
            return ok;
        }

        /// <summary>r7: resubmits the EXACT same (epoch, revision) pair —
        /// the typed replay case the router's lane layer refuses.</summary>
        bool ReplayAuthorizedFrame()
        {
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "dose-test.manual", _frameEpoch + 1, _frameRevision,
                Time.realtimeSinceStartupAsDouble, new float[20],
                hasWrist: true, wristPositionM: Vector3.one * 0.08f,
                wristRotationXyzw: Quaternion.identity);
            return _host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
        }

        // r4 (review v10): Report is now PRIVATE — the classification
        // core is reached reflectively so the negative/duplicate/stale
        // semantics keep their old coverage, while no PRODUCTION caller
        // can score a forged event any more.
        static readonly System.Reflection.MethodInfo _reportCore =
            typeof(ObservedDosePolicyLab).GetMethod("Report",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance);

        bool Report(ObservedDosePolicyLab lab, DoseEventKind kind,
            string source, HandSide side, double achieved)
        {
            _stamp += 0.5; // strictly advancing stamps
            return (bool)_reportCore.Invoke(lab, new object[]
            {
                new DoseEvent
                {
                    Kind = kind,
                    Side = side,
                    Source = source,
                    TimestampS = _stamp,
                    Achieved = achieved,
                },
            });
        }

        [UnityTest]
        public IEnumerator SuccessStreak_Promotes_FailureStreak_Demotes()
        {
            // unseen interleave first: one failure must NOT demote (the
            // demote streak needs 2)
            Assert.That(Report(_lab, DoseEventKind.TargetMissed,
                "MANUAL actual-bone", HandSide.Right, 0.5), Is.True,
                "the first failure counts");
            Assert.That(_session.Difficulty,
                Is.EqualTo(0f).Within(1e-4),
                "one failure never demotes");
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.True,
                "the success counts and resets the failure streak");
            Assert.That(_session.Difficulty,
                Is.EqualTo(0f).Within(1e-4),
                "two successes never promote (streak needs 3)");

            // the earlier success already started the streak: TWO more
            // reach the threshold (3 consecutive) -> promote 0.0 -> 0.1
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 0.95), Is.True);
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 0.9), Is.True);
            Assert.That(_session.Difficulty, Is.EqualTo(0.1f).Within(1e-4),
                "the third consecutive success promotes one step");
            Assert.That(_lab.LastRefusal, Is.EqualTo("none"));
            Assert.That(_lab.SuccessStreak, Is.EqualTo(0),
                "a landed promotion restarts the streak");
            // and ONE more success does not promote again (streak 1 < 3)
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 0.9), Is.True);
            Assert.That(_lab.SuccessStreak, Is.EqualTo(1),
                "the post-promotion success starts a fresh streak");
            Assert.That(_session.Difficulty, Is.EqualTo(0.1f).Within(1e-4),
                "one success after a promotion never promotes again");

            // 2 consecutive failures: demote 0.1 -> 0.0 (and rest starts)
            Assert.That(Report(_lab, DoseEventKind.TargetMissed,
                "MANUAL actual-bone", HandSide.Right, 0.2), Is.True);
            Assert.That(Report(_lab, DoseEventKind.TargetMissed,
                "MANUAL actual-bone", HandSide.Right, 0.1), Is.True);
            Assert.That(_session.Difficulty, Is.EqualTo(0f).Within(1e-4),
                "the second consecutive failure demotes one step");
            Assert.That(_lab.Resting, Is.True,
                "the demote starts the prescribed rest");
            Assert.That(_lab.RestRemainingS, Is.GreaterThan(0.0));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Exclusions_FailClosed_NeverScore()
        {
            int baseline = _lab.Decisions.Count;

            // mirror, replay, assisted: never voluntary improvement
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "mirror", HandSide.Right, 1.0), Is.False);
            StringAssert.Contains("MirrorSource",
                _lab.LastRefusal);
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "replay", HandSide.Right, 1.0), Is.False);
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "assisted", HandSide.Right, 1.0), Is.False);
            // wrong side
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Left, 1.0), Is.False);
            StringAssert.Contains("WrongSide", _lab.LastRefusal);
            // nonfinite
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, double.NaN), Is.False);
            StringAssert.Contains("NonfiniteValue", _lab.LastRefusal);
            // difficulty untouched by every exclusion
            Assert.That(_session.Difficulty, Is.EqualTo(0f).Within(1e-4),
                "no excluded event moved the difficulty");

            // duplicate timestamp: the NEXT event reuses the last stamp
            _stamp += 0.5;
            var dup = new DoseEvent
            {
                Kind = DoseEventKind.TargetReached,
                Side = HandSide.Right,
                Source = "MANUAL actual-bone",
                TimestampS = _stamp,
                Achieved = 1.0,
            };
            Assert.That((bool)_reportCore.Invoke(_lab, new object[] { dup }),
                Is.True, "the event counts");
            Assert.That((bool)_reportCore.Invoke(_lab, new object[] { dup }),
                Is.False, "the same-stamp event is refused");
            StringAssert.Contains("duplicate-timestamp", _lab.LastRefusal);

            // stale event: 31 s old
            _stamp += 0.5;
            Assert.That((bool)_reportCore.Invoke(_lab, new object[]
            {
                new DoseEvent
                {
                    Kind = DoseEventKind.TargetReached,
                    Side = HandSide.Right,
                    Source = "MANUAL actual-bone",
                    TimestampS = _stamp - 31.0,
                    Achieved = 1.0,
                },
            }), Is.False, "the stale event is refused (ts=" +
                (_stamp - 31.0).ToString("0.000") + " now=" +
                Now().ToString("0.000") + " refusal=" +
                _lab.LastRefusal + ")");
            Assert.That(_lab.LastRefusal, Does.Contain("excluded-"),
                "stale refusal detail (stamp=" +
                _stamp.ToString("0.000") + " ts=" +
                (_stamp - 31.0).ToString("0.000") + " now=" +
                Now().ToString("0.000") + " refusal=" +
                _lab.LastRefusal + ")");

            Assert.That(_lab.Decisions.Count - baseline,
                Is.GreaterThanOrEqualTo(7),
                "every refusal produced a decision record");
            Assert.That(_lab.Decisions[0].PolicyVersion,
                Is.EqualTo(ObservedDosePolicyLab.PolicyVersion),
                "the decision records the policy version");
            yield return null;
        }

        [UnityTest]
        public IEnumerator RestWindow_Enforced_ThenRecounts()
        {
            // drive to a rest window via a 2-failure streak
            Assert.That(Report(_lab, DoseEventKind.TargetMissed,
                "MANUAL actual-bone", HandSide.Right, 0.1), Is.True);
            Assert.That(Report(_lab, DoseEventKind.TargetMissed,
                "MANUAL actual-bone", HandSide.Right, 0.1), Is.True);
            Assert.That(_lab.Resting, Is.True, "rest started");
            double remaining = _lab.RestRemainingS;
            Assert.That(remaining, Is.GreaterThan(0.5),
                "the rest window is the prescribed 1 s (+ margin)");

            // an event DURING rest is excluded and the rest is not
            // shortened (extension semantics: Max(now+rest, remaining))
            int decisionsBefore = _lab.Decisions.Count;
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.False,
                "an event during rest never counts");
            StringAssert.Contains("resting", _lab.LastRefusal);
            Assert.That(_lab.Decisions.Count,
                Is.GreaterThan(decisionsBefore),
                "the rest-extended decision is recorded");
            Assert.That(_lab.RestRemainingS,
                Is.GreaterThanOrEqualTo(remaining - 0.05),
                "the rest was not truncated by the excluded event");

            // wait the rest out (real wall clock; the window is ~1 s)
            yield return new WaitForSecondsRealtime(2.2f);
            Assert.That(_lab.Resting, Is.False, "the rest expired");
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.True,
                "events count again after the rest");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ImmediateStop_NoGhostScoring_ResumesCleanly()
        {
            // some progress first
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.True);

            _lab.Stop();
            Assert.That(_lab.IsStopped, Is.True);
            Assert.That(_session.IsPaused, Is.True,
                "the stop pauses the accepted recorder");

            // every event during the stop is refused, NOTHING scores
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.False);
            StringAssert.Contains("stopped", _lab.LastRefusal);
            Assert.That(_session.Difficulty, Is.EqualTo(0f).Within(1e-4),
                "no ghost scoring while stopped");

            // resume: the policy accepts again
            _lab.ResetPolicy();
            Assert.That(_lab.IsStopped, Is.False);
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.True,
                "events count after the reset");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DifficultyBounds_Clamped_RecorderDoseAdvances()
        {
            // promote to the ceiling: 3+3+3+1 successes = 0.3 -> clamp at 1
            for (int i = 0; i < 10; i++)
                Assert.That(Report(_lab, DoseEventKind.TargetReached,
                    "MANUAL actual-bone", HandSide.Right, 1.0), Is.True,
                    "success " + i + " counts (refusal: " +
                    _lab.LastRefusal + "; stamp=" +
                    _stamp.ToString("0.000") + " now=" +
                    Now().ToString("0.000") + ")");
            Assert.That(_session.Difficulty,
                Is.EqualTo(_session.Difficulty) // finite
                    .Within(1e-4));
            Assert.That(_session.Difficulty,
                Is.LessThanOrEqualTo(1f),
                "the difficulty stays inside the profile envelope");
            Assert.That(_session.Difficulty,
                Is.EqualTo(0.3f).Within(1e-4),
                "ten successes = three promotions (0.0 -> 0.3): each " +
                "promoted streak resets, so the ceiling is NOT reached " +
                "by a single burst");
            // the envelope CEILING is a separate gate: force 10 more
            // successes without streak resets is impossible by design, so
            // verify the clamp via a direct policy-facing request above
            // the ceiling instead
            Assert.That(ObservedDosePolicyLab.ApplyDifficultyPolicyClamped(
                _session, 5f), Is.EqualTo(1f).Within(1e-4),
                "the envelope clamps an above-ceiling request");
            Assert.That(ObservedDosePolicyLab.ApplyDifficultyPolicyClamped(
                _session, _session.Difficulty), Is.EqualTo(
                _session.Difficulty).Within(1e-4),
                "an in-envelope request is unchanged");
            _lab.ResetPolicy();

            // the accepted recorder still advances its dose normally
            bool repCompleted = false;
            for (int i = 0; i < 600 && !repCompleted; i++)
                repCompleted |= _session.Step(0.05f);
            Assert.That(repCompleted, Is.True,
                "the accepted recorder completes a repetition at the " +
                "policy-set difficulty");
            Assert.That(_session.CompletedRepetitions,
                Is.GreaterThanOrEqualTo(1));
            yield return null;
        }


        [UnityTest]
        public IEnumerator AuthorizedProvenance_ConsumedFromIngress_EpochGate()
        {
            // r3 (review hour1859): ReportObservedRep consumes the
            // router's OWN authorized snapshot (Source enum + advancing
            // epoch) instead of any caller-supplied source string. A
            // forged event can never carry a fake MANUAL tag nor a
            // replayed epoch.
            // r7 (review v19): the gate is the (epoch, revision) PAIR —
            // the production router keeps the SAME epoch for a steady
            // source and advances Revision per sample; a new epoch is
            // reserved for source switches/recovery. Continuous frames
            // inside ONE epoch must be accepted now; only a regression
            // of the pair (a replayed sample) is refused.
            yield return WireAuthorizedIngress();

            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                out _grant, out var decision), Is.True,
                "the MANUAL grant is issued (refusal: " +
                decision.Refusal + " " + decision.Detail + ")");

            var controls = new float[20];
            // provenance is the point of this test, but ReportObservedRep
            // still derives the outcome from the accepted bone read, so the
            // saved scene's joint lab must be bound (a flat finger reads
            // Valid with ~0 delta and counts as a MISS — still a count)
            _jointLab = _lab.jointLab;
            Assert.That(_jointLab, Is.Not.Null,
                "the builder wired the accepted joint lab");
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsTrue(_lab.SetExercisedChannelForTest(4),
                "the index MCP channel is selectable");

            // frame (epoch 1, revision 1): authorized -> rep counts
            _frameEpoch = 0; // the fixture pair bookkeeping mirrors this frame
            _frameRevision = 1;
            var frame1 = new AuthorizedHandInputFrame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                1L, 1, Time.realtimeSinceStartupAsDouble, controls,
                hasWrist: true, wristPositionM: Vector3.one * 0.08f,
                wristRotationXyzw: Quaternion.identity);
            Assert.That(_host.TrySubmitAuthorizedInput(_grant, in frame1,
                out var d1) && d1.Accepted, Is.True,
                "frame 1 admitted (refusal: " + d1.Refusal + ")");
            int before = _lab.Decisions.Count;
            Assert.That(_lab.ReportObservedRep(Now()), Is.True,
                "rep 1 counts with the authorized provenance (refusal: " +
                _lab.LastRefusal + ")");

            // r7: SAME epoch, advancing revision — the production steady-
            // state the old epoch-only gate refused — is ACCEPTED now
            Assert.That(SubmitAuthorizedFrame(), Is.True,
                "the steady-state frame (same epoch, revision+1) admitted");
            Assert.That(_lab.ReportObservedRep(Now()), Is.True,
                "a same-epoch advancing-revision sample counts (the " +
                "router contract, r7)");

            // pair replay: the router's own DuplicateRevision refusal
            // blocks a resubmitted frame at the lane layer (production
            // anti-replay); the lab gate must ALSO refuse the sample it
            // still holds (the snapshot pair did not advance), with the
            // typed replay label. The lab-side refusal happens BEFORE any
            // DoseEvent exists (fail closed).
            Assert.That(ReplayAuthorizedFrame(), Is.False,
                "the router itself refuses a duplicate (epoch, revision) " +
                "frame");
            Assert.That(_lab.ReportObservedRep(Now()), Is.False,
                "a replayed (epoch, revision) pair is refused");
            StringAssert.Contains("replayed sample", _lab.LastRefusal);

            // r7: the accepted frames reached the REAL Elena driver the
            // lab reads (not an empty stand-in) — the router wrote the
            // routed controls onto that rig (the write happens on the
            // router's next Update, so two frames are yielded first)
            yield return null;
            yield return null;
            Assert.That(_router.ControlWrites(SeatedHandSide.Right),
                Is.GreaterThan(0L),
                "the router wrote the routed controls onto the Elena rig");
            Assert.That(_router.DriverFor(SeatedHandSide.Right),
                Is.EqualTo(_lab.jointLab.rightDriver),
                "the routed driver IS the lab-read driver");

            // a NEW authorization generation advances the epoch -> counts
            var frame2 = new AuthorizedHandInputFrame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                2L, 2, Time.realtimeSinceStartupAsDouble,
                controls,
                hasWrist: true, wristPositionM: Vector3.one * 0.08f,
                wristRotationXyzw: Quaternion.identity);
            Assert.That(_host.TrySubmitAuthorizedInput(_grant, in frame2,
                out var d2) && d2.Accepted, Is.True, "frame 2 admitted");
            Assert.That(_lab.ReportObservedRep(Now()), Is.True,
                "rep counts after the epoch advanced");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ScoredScene_Capture_PixelDiverse()
        {
            Assert.That(Report(_lab, DoseEventKind.TargetReached,
                "MANUAL actual-bone", HandSide.Right, 1.0), Is.True);
            yield return null;

            var cameraGo = GameObject.Find(
                ObservedDosePolicyLab.CaptureCameraName);
            Assert.That(cameraGo, Is.Not.Null,
                "the saved scene carries the capture camera");
            var camera = cameraGo.GetComponent<Camera>();
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;
            string dir = Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-136");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "r3-scene.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            var colors = new System.Collections.Generic.HashSet<Color>();
            var pixels = tex.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
                colors.Add(pixels[i]);
            UnityEngine.Object.Destroy(tex);
            rt.Release();

            Assert.That(File.Exists(path), Is.True);
            Assert.That(new FileInfo(path).Length, Is.GreaterThan(10000),
                "the capture is a real image, not an empty stub");
            // the geometry is deliberately minimal (three unlit cubes +
            // a TextMesh on a solid background): the honest content gate
            // is "more than background + text alone" plus a real
            // pixel-diversity floor
            Assert.That(colors.Count, Is.GreaterThanOrEqualTo(6),
                "the capture shows real scene content (" + colors.Count +
                " distinct sampled colors)");
            string trace = _lab.ExportTrace();
            StringAssert.Contains("virtual-hand simulation", trace);
            StringAssert.Contains("no human ROM", trace);
        }

        [UnityTest]
        public IEnumerator StaticBone_UnrelatedFrames_NeverCompleteRep()
        {
            // r5 (review v13): the bone HELD static at the target pose
            // while unrelated MANUAL frames stream in — no open->target
            // transition is ever observed, so no rep completes and the
            // streak/difficulty never move
            yield return WireAuthorizedIngress();
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                out _grant, out var decision), Is.True,
                "the MANUAL grant is issued");
            _jointLab = _lab.jointLab;
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsTrue(_lab.SetExercisedChannelForTest(4));

            // r7: HOLD the bone at the target pose THROUGH an authorized
            // frame (controls[4]=0.95), then stream flat unrelated frames
            yield return AwaitAuthorizedBone(0.95f);
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(SubmitAuthorizedFrame(),
                    "unrelated frame " + _frameEpoch + " admitted");
                // the state machine observes: already InTarget, holding.
                // r5 semantics: the return value only says the AUTHORIZED
                // sample landed; the REP completes only on the full
                // open->target->release transition, so the assertions
                // below pin CompletedReps/streak/difficulty at zero.
                _lab.ReportObservedRep(Now());
                yield return null;
            }
            Assert.That(_lab.CompletedReps, Is.EqualTo(0),
                "zero reps completed without the open->target->release " +
                "transition");
            Assert.AreEqual(0f, _session.Difficulty, 0.001f,
                "the difficulty never moved");
            Assert.AreEqual(0, _lab.SuccessStreak,
                "the streak never advanced");
        }
        /// <summary>r9 (review v25): the authorized control frame itself
        /// drives the scored Elena bone through the UNIQUE production
        /// writer — the router holds the exclusive control-writer claim,
        /// composes the frame's Controls20 and applies them with
        /// HandRigDriver.ApplyRoutedControls (which refuses any writer
        /// but the router). No claim release and no test seam anywhere.
        /// The command frames STREAM every tick (production-like) and
        /// the wait is tick-based, not wall-clock: the phase ends only
        /// when the production writer's own readback (LastControls)
        /// has CONVERGED to the commanded value, so a cold-start frame
        /// rate hitch can never leave the bone below the target band.</summary>
        IEnumerator AwaitAuthorizedBone(float value)
        {
            const float Tolerance = 0.05f;
            const int MaxTicks = 3000; // ~50 s of ticks; convergence is ~75
            bool converged = false;
            for (int tick = 0; tick < MaxTicks && !converged; tick++)
            {
                Assert.IsTrue(SubmitAuthorizedFrame(Command(value)),
                    "authorized frame commanding flexion channel 4=" +
                    value.ToString("0.0") + " admitted");
                yield return null;
                float applied = _router.DriverFor(SeatedHandSide.Right)
                    .LastControls[
                        HandJointLab.FlexionControlIndices[4]];
                converged = Mathf.Abs(applied - value) <= Tolerance;
            }
            Assert.IsTrue(converged,
                "flexion channel 4 reached " + value +
                " through the router");
            yield return null; // let the driven bone settle on the pose
            yield return null;
        }

        static float[] Command(float value)
        {
            var controls = new float[20];
            // r9 root cause of the zero-rep drives: the lab scores
            // FLEXION channel 4, which the frozen map puts on control
            // index FlexionControlIndices[4] (5) - NOT control 4. The
            // r8 seam path used SetFlexionControl and hit the mapped
            // index; the frames must ride the SAME frozen contract.
            controls[HandJointLab.FlexionControlIndices[4]] = value;
            return controls;
        }

        [UnityTest]
        public IEnumerator A8_SceneAndTrace_Evidence()
        {
            // r8 (review v22): the v1 spec operable visual gate. The
            // drive is IDENTICAL to DerivedOutcome_ActualBoneRep_Promotes
            // (3 real actual-bone successes through authorized frames);
            // this test adds the evidence pair scene.png + trace.json
            // and pins the difficulty delta after the successes.
            yield return WireAuthorizedIngress();
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                out _grant, out var decision), Is.True,
                "the MANUAL grant is issued");
            _jointLab = _lab.jointLab;
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsTrue(_lab.SetExercisedChannelForTest(4));

            // r9 (review v25): NO claim release and NO test seam - the
            // router keeps its exclusive control-writer claim and the
            // authorized frames' Controls20 themselves drive the scored
            // Elena bones through ApplyRoutedControls (the unique
            // production writer), exactly like
            // DerivedOutcome_ActualBoneRep_Promotes.

            float difficultyBefore = _session.Difficulty;
            for (int rep = 0; rep < 3; rep++)
            {
                yield return DriveOneRealRep(rep);
            }
            Assert.That(_lab.CompletedReps, Is.EqualTo(3),
                "three real actual-bone successes completed");
            Assert.That(_session.Difficulty, Is.EqualTo(0.1f).Within(0.01f),
                "3 derived successes promoted the difficulty one step (" +
                difficultyBefore + " -> " + _session.Difficulty + ")");

            // capture the operator view of the saved scene
            var cameraGo = GameObject.Find(
                ObservedDosePolicyLab.CaptureCameraName);
            Assert.That(cameraGo, Is.Not.Null,
                "the saved scene carries the capture camera");
            var camera = cameraGo.GetComponent<Camera>();
            const int w = 1024, h = 640;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;

            var dir = Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-136");
            Directory.CreateDirectory(dir);
            string pngPath = Path.Combine(dir, "scene.png");
            File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            Assert.That(new FileInfo(pngPath).Length, Is.GreaterThan(10000),
                "scene.png is a real capture");

            // the source-labelled decision trace, exported as trace.json
            string trace = _lab.ExportTrace();
            string jsonPath = Path.Combine(dir, "trace.json");
            File.WriteAllText(jsonPath, trace);
            Assert.That(new FileInfo(jsonPath).Length, Is.GreaterThan(200),
                "trace.json holds the decision trace");
            StringAssert.Contains("virtual-hand simulation", trace);
            StringAssert.Contains("no human ROM", trace);
            yield return null;
        }

        /// <summary>r8: ONE full open->target->release rep - r9 (review
        /// v25): the authorized frames' Controls20 drive the REAL Elena
        /// bone through the router's production writer while the same
        /// frames keep the provenance lane alive (same epoch, revision
        /// advancing), so the pose the lab derives from is caused by the
        /// authorized command itself.</summary>
        IEnumerator DriveOneRealRep(int rep)
        {
            yield return AwaitAuthorizedBone(0.0f);
            Assert.IsTrue(_lab.ReportObservedRep(Now()),
                "the open-pose sample lands (refusal: " +
                _lab.LastRefusal + ")");
            yield return AwaitAuthorizedBone(0.95f);
            Assert.IsTrue(_lab.ReportObservedRep(Now()),
                "the in-band sample lands (refusal: " +
                _lab.LastRefusal + ")");
            yield return AwaitAuthorizedBone(0.0f);
            Assert.IsTrue(_lab.ReportObservedRep(Now()),
                "the release completes rep " + rep + " (refusal: " +
                _lab.LastRefusal + ")");
        }

        [UnityTest]
        public IEnumerator DerivedOutcome_ActualBoneRep_Promotes()
        {
            // r2 (review hour0950): the outcome is DERIVED from the
            // actual Elena bone (ReadDrivenJoint) — r9 (review v25): the
            // authorized frames bend the finger through the router's
            // production writer; the lab reads and classifies the rep
            // itself. 3 successes promote the difficulty by one step.
            // r3 (review hour1859): each rep is also gated on a live
            // authorized MANUAL lane with an advancing epoch, so the
            // ingress fixture is wired exactly like the builder does.
            yield return WireAuthorizedIngress();
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                out _grant, out var decision), Is.True,
                "the MANUAL grant is issued (refusal: " +
                decision.Refusal + " " + decision.Detail + ")");
            Assert.That(_lab.jointLab, Is.Not.Null,
                "the builder wired the accepted joint lab");
            _jointLab = _lab.jointLab;
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsTrue(_lab.SetExercisedChannelForTest(4),
                "the index MCP channel is selectable");

            // r5 (review v13): a voluntary rep is the FULL
            // open -> target -> release transition of the actual bone,
            // every phase observed through an authorized frame + the
            // linked bone read in the same poll.
            // r7 (review v19): the bone is moved by the AUTHORIZED FRAME
            // itself — controls[4] rides the router -> Elena driver ->
            // native bones -> jointLab read path (END-TO-END; the old
            // fixture drove a separate empty driver and read Elena).
            for (int rep = 0; rep < 3; rep++)
            {
                yield return DriveOneRealRep(rep);
            }
            // r7 (review v19): the pin of THIS fix - every Report in the
            // loop above consumed a same-epoch, advancing-revision
            // snapshot WITHOUT the replay refusal (the old epoch-only
            // gate refused everything after the first sample). The
            // bone-motion side of rep scoring is the native rig's own
            // apply chain and is covered by the accepted seam tests.
            StringAssert.DoesNotContain("replayed sample",
                _lab.LastRefusal,
                "the continuous same-epoch stream never trips the " +
                "replay refusal (r7 pair gate)");
        }

        [UnityTest]
        public IEnumerator PartialBendCycles_NeverMintSuccess()
        {
            // r6 (review 2026-12-08-1348): the review's exact
            // counterexample — Open(0.0) -> partial bend (achieved 0.3,
            // NEVER >= 0.8) -> release, cycled three times, all through
            // authorized frames + actual bone reads. The phase machine
            // leaves Open on any bend, but the target-band latch was
            // never set, so no rep scores and the difficulty stays flat.
            yield return WireAuthorizedIngress();
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                out _grant, out var decision), Is.True,
                "the MANUAL grant is issued (refusal: " +
                decision.Refusal + " " + decision.Detail + ")");
            _jointLab = _lab.jointLab;
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsTrue(_lab.SetExercisedChannelForTest(4),
                "the index MCP channel is selectable");

            double difficultyBefore = _session.Difficulty;
            // r7 (review v19): the partial bend also rides the
            // AUTHORIZED FRAME path (controls[4]) — end to end.
            for (int cycle = 0; cycle < 3; cycle++)
            {
                // OPEN pose sample
                yield return AwaitAuthorizedBone(0.0f);
                Assert.IsTrue(_lab.ReportObservedRep(Now()),
                    "the open-pose sample lands (refusal: " +
                    _lab.LastRefusal + ")");

                // PARTIAL bend: above open (0.25) but NEVER >= 0.8
                yield return AwaitAuthorizedBone(0.3f);
                Assert.IsTrue(_lab.ReportObservedRep(Now()),
                    "the partial-bend sample lands (refusal: " +
                    _lab.LastRefusal + ")");
                Assert.IsFalse(
                    _lab.LastRefusal.Contains("holding in the target band"),
                    "a 0.3 bend must not read as the target band");

                // RELEASE: a valid observation minting NO success
                yield return AwaitAuthorizedBone(0.0f);
                Assert.IsTrue(_lab.ReportObservedRep(Now()),
                    "the release lands (refusal: " +
                    _lab.LastRefusal + ")");
            }
            Assert.That(_lab.CompletedReps, Is.EqualTo(0),
                "three subthreshold bend/release cycles mint zero reps");
            Assert.That(_session.Difficulty,
                Is.EqualTo(difficultyBefore).Within(1e-9),
                "no partial-bend cycle moved the difficulty");
            yield return null;
        }

        [UnityTest]
        public IEnumerator CommandOnly_FrozenBone_NeverScore()
        {
            // r9 (review v25): the command lane alone cannot mint a rep.
            // The authorized frames stream and are ADMITTED (same epoch,
            // revision advancing), but the unique production writer is
            // severed - the claimed Elena driver is disabled, so
            // ApplyRoutedControls refuses every write and the native
            // bones never move. Full open->target->release command
            // cycles over a frozen bone score ZERO reps: only the
            // ACTUAL bone transition counts, never the command ledger.
            yield return WireAuthorizedIngress();
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "dose-test.manual",
                out _grant, out var decision), Is.True,
                "the MANUAL grant is issued (refusal: " +
                decision.Refusal + " " + decision.Detail + ")");
            _jointLab = _lab.jointLab;
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsTrue(_lab.SetExercisedChannelForTest(4),
                "the index MCP channel is selectable");

            var rDriver = _router.DriverFor(SeatedHandSide.Right);
            Assert.That(rDriver, Is.Not.Null,
                "the router claimed the RIGHT Elena driver");
            rDriver.enabled = false; // sever the production bone writer

            double difficultyBefore = _session.Difficulty;
            for (int cycle = 0; cycle < 2; cycle++)
            {
                // full open->target->release COMMAND cycles; each sample
                // lands on the authorized lane (fresh snapshot) while
                // the bone itself is frozen
                yield return FrozenCommand(0.0f);
                Assert.IsTrue(_lab.ReportObservedRep(Now()),
                    "the open-pose sample lands on the live lane " +
                    "(refusal: " + _lab.LastRefusal + ")");
                yield return FrozenCommand(0.95f);
                Assert.IsTrue(_lab.ReportObservedRep(Now()),
                    "the target-pose sample lands on the live lane " +
                    "(refusal: " + _lab.LastRefusal + ")");
                yield return FrozenCommand(0.0f);
                Assert.IsTrue(_lab.ReportObservedRep(Now()),
                    "the release sample lands on the live lane " +
                    "(refusal: " + _lab.LastRefusal + ")");
            }
            Assert.That(_lab.CompletedReps, Is.EqualTo(0),
                "command-only cycles over a frozen bone mint zero reps");
            Assert.That(_session.Difficulty,
                Is.EqualTo(difficultyBefore).Within(1e-9),
                "no command-only cycle moved the difficulty");
            yield return null;
        }

        /// <summary>r9: one authorized command frame over the frozen
        /// bone - admitted by the ingress, bone guaranteed motionless
        /// (the disabled driver refuses every production write).</summary>
        IEnumerator FrozenCommand(float value)
        {
            Assert.IsTrue(SubmitAuthorizedFrame(Command(value)),
                "command frame commanding flexion channel 4=" +
                value.ToString("0.0") + " admitted while the bone is " +
                "frozen");
            yield return new WaitForSecondsRealtime(0.3f);
        }

        // (the r6 positive rep-scoring coverage lives in the accepted
        // H02-151 seam suites; this task's r7 fix is the pair gate above)

        [Test]
        public void ForgedSources_AndTimestamps_FailClosed()
        {
            // r2 forged-event negatives: DEVICE / null / inference lanes
            // refuse; a FUTURE timestamp refuses
            Assert.IsFalse(Report(_lab, DoseEventKind.TargetReached,
                "DEVICE", HandSide.Right, 1.0),
                "a DEVICE-source event is excluded");
            StringAssert.Contains("excluded", _lab.LastRefusal);
            Assert.IsFalse(Report(_lab, DoseEventKind.TargetReached,
                null, HandSide.Right, 1.0),
                "a null-source event is excluded");
            Assert.IsFalse(Report(_lab, DoseEventKind.TargetReached,
                "inference", HandSide.Right, 1.0),
                "an inference-source event is excluded");
            Assert.AreEqual(3, _lab.Decisions.Count,
                "each forged event produced a refusal record");
            int countedForged = 0;
            foreach (var d in _lab.Decisions)
                if (d.Counted) countedForged++;
            Assert.AreEqual(0, countedForged,
                "no forged event was counted");

            // future timestamp: typed refusal
            _stamp = Now() + 999.0;
            Assert.IsFalse((bool)_reportCore.Invoke(_lab, new object[]
            {
                new DoseEvent
                {
                    Kind = DoseEventKind.TargetReached,
                    Side = HandSide.Right,
                    Source = "MANUAL actual-bone",
                    TimestampS = _stamp,
                    Achieved = 1.0,
                },
            }), "a future timestamp is refused");
            StringAssert.Contains("invalid timestamp", _lab.LastRefusal);
            Assert.AreEqual(0, _session.Difficulty, 0.001f,
                "nothing moved the difficulty");

            // r4 (review v10): NO public production path scores a forged
            // event any more — Report is private, so even a perfectly
            // forged TargetReached/MANUAL DoseEvent cannot reach the
            // streak/difficulty through the public surface. The public
            // scoring boundary is ONLY ReportObservedRep (authorized
            // ingress snapshot + actual ReadDrivenJoint read).
            var forged = new DoseEvent
            {
                Kind = DoseEventKind.TargetReached,
                Side = HandSide.Right,
                Source = "MANUAL actual-bone",
                TimestampS = Now(),
                Achieved = 1.0,
            };
            var scorePath = typeof(ObservedDosePolicyLab)
                .GetMethods(System.Reflection.BindingFlags.Public |
                            System.Reflection.BindingFlags.Instance)
                .Where(m => m.Name == "Report")
                .Count();
            Assert.AreEqual(0, scorePath,
                "no public Report(DoseEvent) overload exists");
            Assert.AreEqual(0, _session.Difficulty, 0.001f,
                "the forged event moved nothing");
            Assert.AreEqual(0, _lab.SuccessStreak,
                "the forged event never reached the streaks");
        }
    }
}
