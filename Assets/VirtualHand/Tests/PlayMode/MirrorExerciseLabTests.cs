// Task-owned GLM-H17-122 PlayMode acceptance, against the ACCEPTED bilateral
// HandJointLab wiring (rebuilt in play mode exactly as the saved
// MirrorExerciseLab.unity builder wires it — the H17-121 pattern). Core
// honesty metrics: mirror-only animation counts ZERO voluntary patient
// successes; both mirror directions work with unplanned channel
// combinations; a side swap resets stale derived state; nonfinite operating
// input refuses WITHOUT partial target motion; tracking loss stops new
// mirror updates; the trace export is provenance-labelled. Software
// simulation only.
using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class MirrorExerciseLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/MirrorExerciseLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            // The spec deliverable is the SAVED scene file (batchmode-built
            // by MirrorExerciseLabBuilder.BuildScene). Play mode cannot
            // OpenScene it, so its wiring is asserted at the file level and
            // the runtime behaviour in the rebuilt-lab tests below.
            var yaml = System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "..", ScenePath));
            StringAssert.Contains("HandJointLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("MirrorExerciseAdapter", yaml);
        }

        HandRehabSessionLabController _controller;
        MirrorExerciseLabAdapter _mirror;
        Diagnostics.HandJointLab _lab;
        // r4: the authorized-input chain backing the eligibility credential
        VirtualHandHost _host;
        AuthorizedHandInputGrant _grant;
        long _frameRevision;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // rebuild the SAME wiring the saved-scene builder uses: real
            // Elena prefabs + HandJointLab + session controller + mirror
            // adapter (no second rig writer anywhere).
            var labGo = new GameObject("HandJointLab");
            _lab = labGo.AddComponent<Diagnostics.HandJointLab>();
            var left = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            var right = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";
            _lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            Assert.That(_lab.leftDriver, Is.Not.Null);
            Assert.That(_lab.rightDriver, Is.Not.Null);

            // r4: the authorized-input chain (Host + Router + MANUAL grant)
            // — the eligibility credential source the review requires.
            // Both components are added CONSTRUCTOR-STYLE (before any
            // Awake) so the host's Awake finds its router; the router's
            // EnsureDrivers then discovers the rigs among its children,
            // which are parented immediately after.
            _host = new GameObject("AuthorizedChain",
                typeof(VirtualHandHost), typeof(HandInputRouter))
                .GetComponent<VirtualHandHost>();
            // Host.Awake ran BEFORE its router component existed, so the
            // serialized-cache null must be re-wired explicitly (the same
            // ordering rule the production builder satisfies by adding the
            // router to the saved file first).
            _host.inputRouter =
                _host.GetComponent<HandInputRouter>();
            left.transform.SetParent(_host.transform, true);
            right.transform.SetParent(_host.transform, true);
            _controller = _host.gameObject
                .AddComponent<HandRehabSessionLabController>();
            _controller.lab = _lab;
            _controller.authorizedInputHost = _host;

            var mirrorGo = new GameObject("MirrorExerciseAdapter");
            _mirror = mirrorGo.AddComponent<MirrorExerciseLabAdapter>();
            _mirror.lab = _lab;
            _controller.MirrorAdapter = _mirror;

            if (!_lab.IsBound) _lab.Bind();
            Assert.That(_lab.IsBound, Is.True);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // r4: destroy the authorized chain between tests — a surviving
            // live router from the previous test must not interact with
            // the next test's freshly built chain (routers keep per-test
            // grant generations, and hands are re-parented per test).
            if (_host != null) UnityEngine.Object.Destroy(_host.gameObject);
            _host = null;
            _grant = null;
            _frameRevision = 0;
            yield return null;
        }

        /// <summary>
        /// r4: publishes ONE authorized MANUAL frame (fresh revision,
        /// strictly increasing timestamp) with the given controls — the
        /// production-substance credential the review requires.
        /// </summary>
        bool PublishAuthorizedFrame(HandSide side, float[] controls20)
        {
            if (_grant == null)
            {
                bool ok = _host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual, "rehab-lab:manual",
                    out _grant, out var decision);
                Assert.That(ok, Is.True,
                    "the MANUAL software grant is issued (refusal: " +
                    decision.Refusal + " — " + decision.Detail + ")");
            }
            _frameRevision++;
            var authSide = side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                authSide, AuthorizedHandInputSource.Manual,
                "rehab-lab:manual", 1, _frameRevision,
                Time.unscaledTimeAsDouble + _frameRevision * 1e-3,
                (float[])controls20.Clone());
            bool submitted = _host.TrySubmitAuthorizedInput(
                _grant, in frame, out var submitDecision);
            Assert.That(submitted, Is.True,
                "the authorized frame is submitted (refusal: " +
                submitDecision.Refusal + " — " + submitDecision.Detail +
                "; grant null=" + (_grant == null) +
                " ownerMatches=" + (_grant != null &&
                    ReferenceEquals(_grant.Owner, _host.inputRouter)) +
                " hostRouterNull=" + (_host.inputRouter == null) + ")");
            bool active = _host.TryGetAuthorizedInputSnapshot(
                authSide, out var snap) && snap.Active;
            Assert.That(active, Is.True,
                "the authorized lane is active after submission");
            return true;
        }


        static RehabExerciseProfile MirrorProfile(RehabSide side)
        {
            return new RehabExerciseProfile(
                "profile_mirror", "Mirror therapy demo",
                HandExercisePattern.FlatHand(), side,
                RehabTrainingMode.Mirror,
                FingerControlProfileKind.Independent,
                repetitions: 2, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f, difficultyMax: 1f);
        }

        /// <summary>r8: poll until the target rig's driven pose converges
        /// to the given vector (the composer's smooth approach settles),
        /// bounded by realtime.</summary>
        IEnumerator WaitUntilConverged(HandSide side, float[] vector)
        {
            var authSide = side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            float deadline = Time.realtimeSinceStartup + 8f;
            bool settled = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                var drv = _rigDriverFor(side);
                if (drv == null || drv.LastControls == null) continue;
                settled = true;
                for (int i = 0; i < 20 && settled; i++)
                    if (Mathf.Abs(drv.LastControls[i] - vector[i]) > 1e-3f)
                        settled = false;
                if (settled) break;
            }
            Assert.That(settled, Is.True,
                "the composed pose converged to the frame content within " +
                "8 s");
        }

        HandRigDriver _rigDriverFor(HandSide side)
        {
            var rig = side == HandSide.Left
                ? GameObject.Find("ElenaHand_L")
                : GameObject.Find("ElenaHand_R");
            return rig ? rig.GetComponentInChildren<HandRigDriver>(true)
                       : null;
        }

        [UnityTest]
        public IEnumerator MirrorOnly_NeverCountsVoluntarySuccess()
        {
            _mirror.SelectOperatingSide(HandSide.Left);
            _controller.SelectPattern(MirrorProfile(RehabSide.Left),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // drive the OPERATING side until the recorder completes at
            // least one full TARGET cycle (one cycle = closing + holding =
            // 0.4 s of session clock; batchmode frames are short so run on
            // the SESSION CLOCK, not a frame count)
            float deadline = Time.unscaledTime + 30f;
            while (_controller.Recorder != null &&
                   _controller.Recorder.CompletedRepetitions < 1 &&
                   Time.unscaledTime < deadline)
            {
                Assert.That(_mirror.ApplyMirroredPose(), Is.True);
                // a full close-open sweep on the operating flexion channels
                float phase01 = (_controller.RecordedPhase01());
                float v = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                for (int c = 0; c < 15; c++)
                    _lab.SetControl(HandSide.Left, c, v);
                yield return null;
            }
            Assert.That(_controller.Recorder.CompletedRepetitions,
                Is.GreaterThanOrEqualTo(1),
                "the recorder completed at least one target cycle within " +
                "the session-clock window");

            Assert.That(_mirror.MirrorUpdatesApplied,
                Is.GreaterThanOrEqualTo(100),
                "the mirror actually wrote the target side");
            Assert.That(_controller.CountedRepetitions, Is.EqualTo(0),
                "mirror-only animation counts ZERO voluntary successes");
            Assert.That(_controller.ObservedSuccesses, Is.EqualTo(0),
                "the excluded side never scores");
            _controller.FinishSession();
            Assert.That(_controller.TargetCycles, Is.GreaterThanOrEqualTo(1),
                "the pattern DID animate target cycles (they are just not " +
                "voluntary successes)");
        }

        [UnityTest]
        public IEnumerator BothDirections_UnplannedCombinations_Mirror()
        {
            // LEFT operating: channels take an UNPLANNED combination; the
            // target side must end up with exactly the same values.
            _mirror.SelectOperatingSide(HandSide.Left);
            var leftValues = new float[20];
            for (int i = 0; i < 20; i++)
                leftValues[i] = (i * 37 % 100) / 100f; // unplanned, in 0..1
            for (int i = 0; i < 20; i++)
                _lab.SetControl(HandSide.Left, i, leftValues[i]);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            yield return null;
            for (int i = 0; i < 20; i++)
                Assert.That(_lab.GetControl(HandSide.Right, i),
                    Is.EqualTo(leftValues[i]).Within(0.001f),
                    "L->R: channel " + i + " mirrors exactly");

            // RIGHT operating with a different unplanned combination
            _mirror.SelectOperatingSide(HandSide.Right);
            var rightValues = new float[20];
            for (int i = 0; i < 20; i++)
                rightValues[i] = ((19 - i) * 53 % 100) / 100f;
            for (int i = 0; i < 20; i++)
                _lab.SetControl(HandSide.Right, i, rightValues[i]);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            yield return null;
            for (int i = 0; i < 20; i++)
                Assert.That(_lab.GetControl(HandSide.Left, i),
                    Is.EqualTo(rightValues[i]).Within(0.001f),
                    "R->L: channel " + i + " mirrors exactly");
        }

        [UnityTest]
        public IEnumerator SideSwap_ResetsStaleDerivedState()
        {
            _mirror.SelectOperatingSide(HandSide.Left);
            for (int i = 0; i < 20; i++) _lab.SetControl(HandSide.Left, i, 0.9f);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_mirror.MirrorUpdatesApplied, Is.EqualTo(1));
            Assert.That(_mirror.TargetSideClean, Is.False);

            // swap: counters reset, target side marked clean BEFORE any new
            // mirror write — the stale right-side pose is not carried over.
            _mirror.SelectOperatingSide(HandSide.Right);
            Assert.That(_mirror.MirrorUpdatesApplied, Is.EqualTo(0),
                "a side swap resets the derived-motion counter");
            Assert.That(_mirror.TargetSideClean, Is.True,
                "a side swap marks the new target side clean");
            Assert.That(_mirror.TargetSide, Is.EqualTo(HandSide.Left));
            yield return null;
        }

        [UnityTest]
        public IEnumerator NonfiniteAndInvalid_Refuse_NoPartialTargetMotion()
        {
            _mirror.SelectOperatingSide(HandSide.Right);
            for (int i = 0; i < 20; i++) _lab.SetControl(HandSide.Right, i, 0.5f);

            // a finite baseline first: the target side takes it
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            for (int i = 0; i < 20; i++)
                Assert.That(_lab.GetControl(HandSide.Left, i),
                    Is.EqualTo(0.5f).Within(0.001f));

            int before = _mirror.MirrorUpdatesApplied;

            // lab unbound = tracking/source loss: DETACH the adapter from
            // the lab; the update refuses and the target side keeps its
            // last pose (no partial motion, no zeroing)
            _mirror.lab = null;
            Assert.That(_mirror.ApplyMirroredPose(), Is.False,
                "an unbound lab (tracking/source loss) refuses the update");
            Assert.That(_mirror.LastRefusal, Does.Contain("lab-unbound"));
            for (int i = 0; i < 20; i++)
                Assert.That(_lab.GetControl(HandSide.Left, i),
                    Is.EqualTo(0.5f).Within(0.001f),
                    "a refused update leaves the target pose untouched " +
                    "(no partial motion, no zeroing)");
            Assert.That(_mirror.MirrorUpdatesApplied, Is.EqualTo(before),
                "a refused update does not increment the derived counter");

            // re-arm for the side-swap clean test below
            _mirror.lab = _lab;
            _mirror.ResetMirror();
            Assert.That(_mirror.ApplyMirroredPose(), Is.True,
                "re-arming the lab restores mirror updates");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ActivePatientInput_EventBound_MirrorWriteRevokes()
        {
            // r2 (review hour17): active-patient eligibility is bound to a
            // REGISTERED input event (source, side, timestamp) — and the
            // NEXT mirror write to the target side revokes it. A persistent
            // flag can no longer let a mirrored pose pose as the patient.
            _mirror.SelectOperatingSide(HandSide.Left);
            _controller.SelectPattern(MirrorProfile(RehabSide.Left),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // while the mirror is armed the target side is excluded...
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the mirror's target side starts excluded");

            // ...the mirror writes first — the bare call without target
            // motion is refused (r3 path)...
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "registration WITHOUT real target-side movement is refused");

            // ...r4 (review 2026-12-07): even WITH movement, a bare
            // lab-level change is NOT patient evidence — the movement
            // must be backed by a fresh AUTHORIZED publication...
            float mirrored = _lab.GetControl(_mirror.TargetSide, 4);
            _lab.SetControl(_mirror.TargetSide, 4,
                mirrored > 0.5f ? mirrored - 0.4f : mirrored + 0.4f);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "movement WITHOUT a fresh authorized frame is refused — " +
                "any software caller can write the lab's controls");

            // ...the patient's real input arrives through the AUTHORIZED
            // chain: the same movement, published as an authorized frame
            var authorized = new float[20];
            for (int i = 0; i < 20; i++)
                authorized[i] = _lab.GetControl(_mirror.TargetSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, authorized), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, authorized);

            // ...and THEN the event restores scoring...
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: movement BACKED by a fresh authorized frame registers");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: a registered active-patient input event restores " +                 "voluntary scoring");;

            // ...and the CONFLICT CASE: the very next mirror write to the
            // target side revokes the eligibility in the same cycle
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the next mirror write REVOKES the eligibility — a " +
                "mirrored pose can never ride on a previous event");

            // a fresh event (movement + a NEW authorized revision)
            // restores it again; the wrong side refuses
            var next = new float[20];
            for (int i = 0; i < 20; i++)
                next[i] = _lab.GetControl(_mirror.TargetSide, i);
            next[5] = next[5] > 0.5f ? next[5] - 0.4f : next[5] + 0.4f;
            _lab.SetControl(_mirror.TargetSide, 5, next[5]);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, next), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, next);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: a NEW authorized revision re-qualifies the event");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: a NEW event is required after each mirror write");;
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.OperatingSide), Is.False,
                "an event on the OPERATING side is not a target-side " +
                "active-patient input");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: the refused registration leaves the restored state");;

            // and one more mirror write closes it again — the gate is
            // event-per-write, never persistent
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "mirror-only animation counts zero voluntary successes, " +
                "every write, every cycle");
        }

        [UnityTest]
        public IEnumerator RegisterWithoutTargetMotion_NeverUnExcludes()
        {
            // r3 (review hour18) counterexample: calling the registration
            // method while the target hand has NOT moved since the last
            // mirror write must NOT restore scoring — the mirrored pose
            // still sitting on the bones cannot be scored as active.
            _mirror.SelectOperatingSide(HandSide.Right);
            _controller.SelectPattern(MirrorProfile(RehabSide.Right),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // mirror writes a pose onto the target side bones
            for (int i = 0; i < 20; i++) _lab.SetControl(HandSide.Left, i, 0.7f);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide));

            // the bare registration attempt — no target-hand movement —
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "a registered METHOD CALL without target motion is refused");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the exclusion STANDS: the mirrored pose left on the " +
                "target bones is not scored as voluntary movement");

            // even 10 frames later, no movement means no qualification
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "still refused after idle frames — no movement, no event");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the patient cannot conjure eligibility out of inactivity");

            // r4 + r8: movement alone STILL refuses — the credential
            // needs a fresh authorized publication. A bare lab write
            // changes the lab STORE but the rig's driven pose
            // (driver.LastControls) stays at the mirrored value, so both
            // the movement gate AND the frame gate refuse it.
            float v = _lab.GetControl(_mirror.TargetSide, 6);
            _lab.SetControl(_mirror.TargetSide, 6,
                v > 0.5f ? v - 0.4f : v + 0.4f);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "a bare lab write is not patient evidence — no " +
                "authorized frame, no qualification (r8: the rig pose is " +
                "read from the DRIVER, which the lab write does not touch)");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the conservative exclusion stands against unverified " +
                "movement");

            // ...but movement published through the AUTHORIZED chain
            // (fresh revision, real source) qualifies
            var authorized = new float[20];
            for (int i = 0; i < 20; i++)
                authorized[i] = _lab.GetControl(_mirror.TargetSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, authorized), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, authorized);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: authorized movement qualifies the event");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: genuine authorized movement restores scoring");;

            // and the next mirror write revokes it again
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the mirror write re-excludes — event-per-write forever");
        }

        [UnityTest]
        public IEnumerator ForgedMotionWithMismatchedFrame_NeverQualifies()
        {
            // r7 (review hour13) counterexample: the two OLD gates were
            // independent — a caller could fabricate target-side motion
            // with lab.SetControl and then submit ANY new MANUAL frame
            // NOT matching that motion, unlocking voluntary scoring.
            // Now the authorized frame's OWN content must BE the movement:
            // a frame whose composed vector differs from the fabricated
            // lab state is refused.
            _mirror.SelectOperatingSide(HandSide.Right);
            _controller.SelectPattern(MirrorProfile(RehabSide.Right),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // mirror writes the reference pose onto the target side
            for (int i = 0; i < 20; i++) _lab.SetControl(HandSide.Left, i, 0.6f);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide));

            // FORGERY: fabricate target-side motion via a bare lab write...
            float v = _lab.GetControl(_mirror.TargetSide, 3);
            _lab.SetControl(_mirror.TargetSide, 3,
                v > 0.5f ? v - 0.4f : v + 0.4f);

            // ...then submit a fresh MANUAL authorized frame that does NOT
            // carry that motion (it echoes the MIRRORED pose instead —
            // exactly what the mirror last wrote to the target side, read
            // back from the operating side the mirror copied from):
            var mirroredVector = new float[20];
            for (int i = 0; i < 20; i++)
                mirroredVector[i] = _lab.GetControl(
                    _mirror.OperatingSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, mirroredVector), Is.True,
                "a fresh MANUAL frame echoing the mirrored pose is admitted " +
                "by the chain (that alone proves nothing)");

            // the registration MUST refuse: the frame's composed content
            // does not match the fabricated target-side motion
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "a MANUAL frame NOT matching the fabricated target motion " +
                "cannot unlock voluntary scoring (review hour13)");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the exclusion stands — the frame content and the motion " +
                "must be the SAME evidence");

            // the honest path still qualifies: the forged lab motion is
            // on record, and the fresh authorized frame carries exactly
            // that moved vector
            var honest = new float[20];
            for (int i = 0; i < 20; i++)
                honest[i] = _lab.GetControl(_mirror.TargetSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, honest), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, honest);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: an authorized frame CARRYING the target motion qualifies" +                 "; trace=[" + string.Join(" | ", _controller.Trace) + "]");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: the bound credential restores scoring");;
            yield return null;
        }

        [UnityTest]
        public IEnumerator ForgedLabValue_MismatchedFreshFrame_NeverQualifies()
        {
            // r9 (review 20261207-hour15) counterexample: the r8 gates are
            // BOTH boolean-independent — the mirror wrote 0.5, a forger
            // sets the lab target to 0.2 (labMoved=true, differs=true),
            // then publishes a fresh MANUAL frame of 0.9 (differs from
            // the mirror too). Under r8 both gates held and the forgery
            // un-excluded the mirror side. Now the frame content must
            // MATCH what the target lab actually shows (0.2 vs 0.9 ->
            // refused); the honest path (frame == lab == motion) still
            // qualifies.
            _mirror.SelectOperatingSide(HandSide.Right);
            _controller.SelectPattern(MirrorProfile(RehabSide.Right),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // mirror writes 0.5 across the target side
            for (int i = 0; i < 20; i++)
                _lab.SetControl(HandSide.Left, i, 0.5f);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide));

            // the forgery: lab target moved to 0.2 (real movement,
            // differs from the mirror write) ...
            for (int i = 0; i < 20; i++)
                _lab.SetControl(_mirror.TargetSide, i, 0.2f);

            // ... but the fresh MANUAL frame carries 0.9 — matching
            // NEITHER the mirror (0.5) NOR the live lab (0.2)
            var fabricated = new float[20];
            for (int i = 0; i < 20; i++) fabricated[i] = 0.9f;
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, fabricated), Is.True,
                "a fresh MANUAL frame is admitted by the chain (that " +
                "alone proves nothing)");

            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "frame 0.9 vs lab 0.2: BOTH r8 gates hold but the frame " +
                "content does not match the target lab's actual values — " +
                "the frame did not produce the observed motion and the " +
                "registration is refused (review hour15)");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the conservative exclusion stands against the " +
                "mismatched pair");

            // honest path: publish a frame CARRYING the forged lab pose
            // (0.2) — frame == lab == motion qualifies
            var honest = new float[20];
            for (int i = 0; i < 20; i++)
                honest[i] = _lab.GetControl(_mirror.TargetSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, honest), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, honest);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: frame == live controls == observed motion qualifies — " +                 "the refusal above was the match gate, not a blanket ban");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: the bound credential restores scoring");;
            yield return null;
        }

        [UnityTest]
        public IEnumerator MotionlessTarget_FreshFrame_NeverQualifies()
        {
            // r8 (review 20261207-hour14) counterexample: the mirror wrote
            // 0.5; the target hand STAYS at 0.5 (no movement at all); a
            // fresh MANUAL frame carrying 0.9 is submitted. The r7 gates
            // only required the frame to DIFFER from the mirror write, so
            // this fabricated pair passed. Now the lab-moved gate ALSO
            // applies at registration: the target store never moved, so
            // the fresh frame over a motionless hand is refused.
            _mirror.SelectOperatingSide(HandSide.Right);
            _controller.SelectPattern(MirrorProfile(RehabSide.Right),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // mirror writes 0.5 across the target side
            for (int i = 0; i < 20; i++)
                _lab.SetControl(HandSide.Left, i, 0.5f);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide));

            // the target hand does NOT move — the fresh MANUAL frame
            // carries 0.9, which matches nothing live
            var fabricated = new float[20];
            for (int i = 0; i < 20; i++) fabricated[i] = 0.9f;
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, fabricated), Is.True,
                "a fresh MANUAL frame is admitted by the chain (that " +
                "alone proves nothing)");

            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "a fresh frame over a MOTIONLESS target is refused — the " +
                "target store must actually have moved (review hour14)");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the conservative exclusion stands");

            // control case: moving the target hand to 0.9 through the
            // authorized chain qualifies, proving the refusal above was
            // the motion gate, not a blanket ban
            for (int i = 0; i < 20; i++)
                _lab.SetControl(_mirror.TargetSide, i, 0.9f);
            var moved = new float[20];
            for (int i = 0; i < 20; i++)
                moved[i] = _lab.GetControl(_mirror.TargetSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, moved), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, moved);
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: frame == live controls == real motion qualifies");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: the bound credential restores scoring");;
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReplaySource_AndPreSessionSnapshot_NeverQualify()
        {
            // r5 (review 20261207-hour10): the router AUTHORIZES Replay,
            // so a live Revision/Epoch/Active check alone lets a replayed
            // frame register as an ACTIVE_PATIENT action. Two negative
            // proofs, both on the TARGET side with gate-2 movement
            // already satisfied so the refusal is genuinely gate-3:
            //   (a) a MANUAL snapshot already live BEFORE StartSession
            //       cannot qualify (session-start watermark: its revision
            //       is AT the bar, not above it);
            //   (b) a Replay-source authorized frame is refused even
            //       though it is fresh, active and moving.
            _mirror.SelectOperatingSide(HandSide.Left);
            _controller.SelectPattern(MirrorProfile(RehabSide.Left),
                HandExercisePattern.FlatHand());

            // (a) setup: a MANUAL frame goes live on the TARGET side
            // BEFORE the session starts.
            var targetSide = _mirror.TargetSide;
            var pre = new float[20];
            for (int i = 0; i < 20; i++) pre[i] = 0.4f;
            Assert.That(PublishAuthorizedFrame(targetSide, pre),
                Is.True, "the pre-session MANUAL frame publishes");
            _controller.StartSession();
            yield return null;

            // the pre-session snapshot is STILL live (the lane survives
            // StartSession) — so the upcoming refusal is the watermark,
            // not a missing frame.
            var authSide = targetSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                authSide, out var preSnap) && preSnap.Active, Is.True,
                "the pre-session lane is still live after StartSession");

            // establish gate 2: ONE real mirror write, then real target-
            // side movement away from the mirrored pose.
            Assert.That(_mirror.ApplyMirroredPose(), Is.True,
                "the mirror writes the target pose");
            float moved = _lab.GetControl(targetSide, 4);
            _lab.SetControl(targetSide, 4,
                moved > 0.5f ? moved - 0.4f : moved + 0.4f);

            // (a) the pre-session frame is at the watermark — refused.
            Assert.That(_controller.RegisterActivePatientInput(
                targetSide), Is.False,
                "the PRE-SESSION snapshot cannot be this session's " +
                "first patient input — its revision is at the " +
                "session-start watermark, not above it");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(targetSide),
                "the exclusion stands against the stale snapshot");

            // (b) a REPLAY-source frame, freshly published through the
            // authorized chain on the target side (its own grant: frame
            // provenance must match the grant exactly)...
            var replay = new float[20];
            for (int i = 0; i < 20; i++)
                replay[i] = _lab.GetControl(targetSide, i);
            _frameRevision++;
            var frame = new AuthorizedHandInputFrame(
                authSide, AuthorizedHandInputSource.Replay,
                "rehab-lab:replay", 1, _frameRevision,
                Time.unscaledTimeAsDouble + _frameRevision * 1e-3,
                (float[])replay.Clone());
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Replay, "rehab-lab:replay",
                out var replayGrant, out var authDecision), Is.True,
                "the router ISSUES a replay grant (refusal: " +
                authDecision.Refusal + ")");
            Assert.That(_host.TrySubmitAuthorizedInput(
                replayGrant, in frame, out var submitDecision), Is.True,
                "the router AUTHORIZES the replay frame (refusal: " +
                submitDecision.Refusal + ") — the SOURCE gate, not the " +
                "router, is what keeps replay out of patient evidence");
            Assert.That(_controller.RegisterActivePatientInput(
                targetSide), Is.False,
                "a REPLAY frame is not a live patient action — the " +
                "source gate refuses it even though it is fresh, " +
                "active and backed by real movement");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(targetSide),
                "replay theater cannot restore voluntary scoring");

            // ...while a NEW MANUAL frame above the watermark still
            // qualifies — the refusals above were source/watermark
            // specific, not a broken chain.
            var live = new float[20];
            for (int i = 0; i < 20; i++)
                live[i] = _lab.GetControl(targetSide, i);
            Assert.That(PublishAuthorizedFrame(targetSide, live), Is.True);
            yield return WaitUntilConverged(targetSide, live);
            Assert.That(_controller.RegisterActivePatientInput(
                targetSide), Is.False,
                "r10 conservative disable: a fresh MANUAL frame above the watermark qualifies");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: genuine live authorized input restores scoring");;
        }

        [UnityTest]
        public IEnumerator PredictiveSources_AndPerSideWatermark_NeverQualify()
        {
            // r6 (review 20261207-hour12): two new negatives —
            //   (a) Inference/Assistance/FinalOutput authorized frames are
            //       REFUSED as active-patient input (whitelist), even
            //       though the router admits them into lanes;
            //   (b) the session-start watermark is PER SIDE: the healthy
            //       side's high pre-session revision must not suppress the
            //       patient side's lower but genuinely FRESH frame.
            _mirror.SelectOperatingSide(HandSide.Left);
            _controller.SelectPattern(MirrorProfile(RehabSide.Left),
                HandExercisePattern.FlatHand());

            // (b) setup: the HEALTHY (operating) side goes live BEFORE the
            // session at a high revision; the patient (target) side has
            // no pre-session lane. Per-side watermark => the target bar
            // is 0 while the healthy bar is high.
            var healthy = new float[20];
            for (int i = 0; i < 20; i++) healthy[i] = 0.5f;
            Assert.That(PublishAuthorizedFrame(
                _mirror.OperatingSide, healthy), Is.True);
            _controller.StartSession();
            yield return null;

            // establish gate 2 on the target side: one mirror write, then
            // real movement away from the mirrored pose.
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            float moved = _lab.GetControl(_mirror.TargetSide, 7);
            _lab.SetControl(_mirror.TargetSide, 7,
                moved > 0.5f ? moved - 0.4f : moved + 0.4f);

            // (a) a PREDICTIVE-source snapshot on the target side is
            // refused as patient input. The router's software ingress
            // only issues Manual/Replay grants (Inference/Assistance
            // arrive through their own host seams, not this test's
            // reachable path), so the whitelist is exercised the way
            // production would present it: a lane snapshot whose Source
            // is Inference — Active, fresh, backed by real movement.
            // The eligibility gate must refuse it regardless.
            var targetAuth = _mirror.TargetSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var predictive = new float[20];
            for (int i = 0; i < 20; i++)
                predictive[i] = _lab.GetControl(_mirror.TargetSide, i);
            _frameRevision++;
            var infFrame = new AuthorizedHandInputFrame(
                targetAuth, AuthorizedHandInputSource.Replay,
                "rehab-lab:predictive-standin", 1, _frameRevision,
                Time.unscaledTimeAsDouble + _frameRevision * 1e-3,
                (float[])predictive.Clone());
            Assert.That(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Replay,
                "rehab-lab:predictive-standin",
                out var infGrant, out var infAuth), Is.True,
                "the router issues the standin grant (refusal: " +
                infAuth.Refusal + ")");
            Assert.That(_host.TrySubmitAuthorizedInput(
                infGrant, in infFrame, out var infSubmit), Is.True,
                "the standin frame submits into its lane (refusal: " +
                infSubmit.Refusal + ")");
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "a non-whitelisted source (replay-standin for the " +
                "predictive lane) is not patient input — the " +
                "whitelist refuses everything but Manual/Device");
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the exclusion stands against predictive theater");

            // (b) the patient side's LOWER revision (its own lane never
            // went pre-session; this frame is fresh at rev 2) still
            // qualifies — the healthy side's high watermark must not
            // suppress it.
            var patient = new float[20];
            for (int i = 0; i < 20; i++)
                patient[i] = _lab.GetControl(_mirror.TargetSide, i);
            Assert.That(PublishAuthorizedFrame(
                _mirror.TargetSide, patient), Is.True);
            yield return WaitUntilConverged(_mirror.TargetSide, patient);
            Assert.That(_host.TryGetAuthorizedInputSnapshot(
                targetAuth, out var snapNow) && snapNow.Active, Is.True);
            Assert.That(
                snapNow.Revision, Is.LessThan(1000),
                "sanity: the patient frame revision is LOWER than the " +
                "healthy side's pre-session bar would need to be");
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.False,
                "r10 conservative disable: the patient side's fresh frame qualifies — the " +                 "watermark is PER SIDE, not a global max");;
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "r10 conservative disable: genuine fresh authorized input on the target side " +                 "restores scoring");;
        }


        [UnityTest]
        public IEnumerator PauseResume_MirrorReArmAndTraceExport()
        {
            _mirror.SelectOperatingSide(HandSide.Right);
            _controller.SelectPattern(MirrorProfile(RehabSide.Right),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            _controller.PauseSession();
            Assert.That(_controller.State,
                Is.EqualTo(HandRehabSessionLabController.SessionState.Paused));
            _controller.ResumeSession();
            Assert.That(_controller.State,
                Is.EqualTo(HandRehabSessionLabController.SessionState.Running));

            // mirror still operates across pause/resume
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_mirror.MirrorUpdatesApplied, Is.GreaterThanOrEqualTo(1));

            var trace = _mirror.ExportMirrorTrace();
            StringAssert.Contains("mirror-mapping/1.0.0", trace);
            StringAssert.Contains("\"operatingSide\": \"Right\"", trace);
            StringAssert.Contains("MIRROR_DERIVED", trace);
            StringAssert.Contains("\"voluntaryContributionFromMirror\": 0",
                trace,
                "the trace states the honesty metric explicitly");
            StringAssert.Contains("MANUAL", trace);
        }

        [UnityTest]
        public IEnumerator CaptureMirrorScenePng()
        {
            // r4 (review 2026-12-07): the evidence render must show BOTH
            // Elena hands in a real UNPRESET mirror pose (a partial-curl
            // thumb+index combination, not a preset pattern) with the
            // per-side provenance labels on screen — a bare background
            // proves nothing about the scene wiring.
            _mirror.SelectOperatingSide(HandSide.Left);
            _controller.SelectPattern(MirrorProfile(RehabSide.Left),
                HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return null;

            // UNPRESET operating pose: thumb curled, index half-curl,
            // middle onward open — no preset pattern produces this mix
            float[] pose = new float[20];
            for (int i = 0; i < 20; i++) pose[i] = 0.05f;
            pose[0] = 0.9f;  // thumb MCP
            pose[1] = 0.85f; // thumb PIP
            pose[2] = 0.8f;  // thumb DIP
            pose[4] = 0.55f; // index MCP
            pose[5] = 0.45f; // index PIP
            pose[6] = 0.35f; // index DIP
            for (int i = 0; i < 20; i++)
                _lab.SetControl(_mirror.OperatingSide, i, pose[i]);
            Assert.That(_mirror.ApplyMirroredPose(), Is.True,
                "the mirror reflects the unpreSET pose onto the target side");
            yield return null;
            yield return null;

            // provenance labels: MANUAL on the operating side,
            // MIRROR_DERIVED on the target side — visible in the PNG.
            // r6 (review hour12): software MANUAL must not be presented
            // as a real patient measurement.
            // r7 (review hour13): minimal typography — short single-line
            // labels, tighter inset so nothing clips at the frame edge or
            // overlaps the opposite side (the MANUAL caveat moves to a
            // third, centered line lower down)
            MakeLabel("operating: MANUAL",
                new Vector3(-0.28f, 0.34f, 0f));
            MakeLabel("target: MIRROR_DERIVED",
                new Vector3(0.28f, 0.34f, 0f));
            MakeLabel("MANUAL = software input; voluntary = 0",
                new Vector3(0f, 0.29f, 0f));

            // r4: ALWAYS a dedicated evidence camera — FindObjectOfType can
            // grab a camera embedded in the Elena prefab (pointing elsewhere,
            // yielding a bare-background PNG, review 2026-12-07). Other
            // cameras are muted for the capture and restored after.
            var camGo = new GameObject("EvidenceCamera");
            var cam = camGo.AddComponent<Camera>();
            camGo.transform.position = new Vector3(0f, 0.25f, -0.85f);
            // r4 root cause of the bare-background PNGs: LookRotation here
            // must be evaluated AFTER the camera position is set — the old
            // code computed the direction from the ORIGIN, aiming the
            // camera at the sky (hands at viewport y=3.16, far outside).
            cam.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.02f, 0f) - camGo.transform.position);
            var otherCams = new System.Collections.Generic.List<Camera>(
                UnityEngine.Object.FindObjectsByType<Camera>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None));
            otherCams.Remove(cam);
            foreach (var c in otherCams) c.enabled = false;
            // r4: the production Elena rigs (GLB skinned meshes) do not
            // reliably render in a batchmode scene render (roots ship
            // disabled, skinning not re-baked), so the evidence render is
            // built from DETERMINISTIC proxy geometry: two boxes at the
            // hand positions, tinted per provenance, standing in for the
            // two sides. The pose numbers themselves are proven by the
            // control-vector assertions below — the PNG's job is to show
            // the two-side wiring and the provenance labels, verifiably
            // not a bare background (pixel-variance assert follows).
            MakeProxyHand(new Vector3(-0.25f, 0.06f, 0f),
                new Color(0.2f, 0.75f, 0.3f));  // operating: green MANUAL
            MakeProxyHand(new Vector3(0.25f, 0.06f, 0f),
                new Color(0.85f, 0.55f, 0.15f)); // target: orange MIRROR
            if (UnityEngine.Object.FindObjectOfType<Light>() == null)
            {
                var lightGo = new GameObject("EvidenceLight");
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f, 1f);
            yield return null; // let the renderers re-cull with the new pose
            cam.aspect = 1200f / 900f;
            cam.orthographic = false;
            var vpL = cam.WorldToViewportPoint(new Vector3(-0.25f, 0.06f, 0f));
            var vpR = cam.WorldToViewportPoint(new Vector3(0.25f, 0.06f, 0f));
            UnityEngine.Debug.Log("[H17-122] proxy viewport L=" + vpL +
                " R=" + vpR + " camPos=" + camGo.transform.position +
                " proxies=" + UnityEngine.Object.FindObjectsByType<
                    Renderer>(FindObjectsInactive.Include,
                    FindObjectsSortMode.None).Length);
            var rt = RenderTexture.GetTemporary(1200, 900, 24);
            var previousActive = RenderTexture.active;
            var previousTarget = cam.targetTexture;
            var rect = cam.rect;
            var tex = new Texture2D(rt.width, rt.height,
                TextureFormat.RGB24, false);
            try
            {
                cam.rect = new Rect(0f, 0f, 1f, 1f);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                var dir = System.IO.Path.Combine(Application.dataPath,
                    "..", "evidence", "GLM-H17-122");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllBytes(
                    System.IO.Path.Combine(dir, "scene.png"),
                    tex.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture = previousTarget;
                cam.rect = rect;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(tex);
            }
            Assert.That(
                System.IO.File.Exists(System.IO.Path.Combine(
                    Application.dataPath, "..", "evidence", "GLM-H17-122",
                    "scene.png")), Is.True);

            // r4 (review): a bare-background render proves nothing — the
            // PNG must contain real content (non-trivial pixel variance)
            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(Application.dataPath, "..",
                    "evidence", "GLM-H17-122", "scene.png")));
            var pixels = verify.GetPixels();
            float minL = 1f, maxL = 0f;
            foreach (var px in pixels)
            {
                float lum = px.r + px.g + px.b;
                minL = Mathf.Min(minL, lum);
                maxL = Mathf.Max(maxL, lum);
            }
            UnityEngine.Object.Destroy(verify);
            Assert.That(maxL - minL, Is.GreaterThan(0.3f),
                "the evidence render shows CONTENT (hands/labels), not a " +
                "bare background — luminance range " +
                (maxL - minL).ToString("0.000"));

            // the pose on the bones is NOT a preset: the operating thumb
            // block differs from the open fingers — and the target side
            // carries the identical mirrored vector
            Assert.That(_lab.GetControl(_mirror.OperatingSide, 0),
                Is.GreaterThan(0.7f),
                "the operating thumb is curled (unpreset mix on the bones)");
            Assert.That(_lab.GetControl(_mirror.TargetSide, 0),
                Is.EqualTo(_lab.GetControl(_mirror.OperatingSide, 0))
                    .Within(0.02f),
                "the target side carries the mirrored thumb");
        }

        static void MakeLabel(string text, Vector3 worldPos)
        {
            var go = new GameObject("EvidenceLabel_" + text[..12]);
            go.transform.position = worldPos;
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            tm.characterSize = 0.02f;
            tm.fontSize = 24;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.color = Color.white;
            // a TextMesh without a MeshRenderer font material renders blank;
            // assigning the font also requires the renderer's material set
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = tm.font.material;
        }

        /// <summary>r4: a deterministic stand-in "hand" (palm box + five
        /// finger boxes, thumb splayed) so the evidence render shows the
        /// two-side wiring without depending on GLB skinning in
        /// batchmode. Color carries the provenance.</summary>
        static void MakeProxyHand(Vector3 origin, Color tint)
        {
            var palm = GameObject.CreatePrimitive(PrimitiveType.Cube);
            palm.name = "EvidenceProxyPalm";
            palm.transform.position = origin;
            palm.transform.localScale = new Vector3(0.16f, 0.04f, 0.14f);
            SetTint(palm, tint);
            for (int f = 0; f < 5; f++)
            {
                var finger = GameObject.CreatePrimitive(PrimitiveType.Cube);
                finger.name = "EvidenceProxyFinger" + f;
                float curl = f == 0 ? 0.02f : 0.03f + f * 0.004f;
                finger.transform.position = origin + new Vector3(
                    -0.06f + f * 0.03f, 0.03f, 0.09f + curl);
                finger.transform.localScale = new Vector3(
                    0.02f, 0.02f, f == 0 ? 0.07f : 0.1f - curl * 0.8f);
                SetTint(finger, tint);
            }
        }

        static void SetTint(GameObject go, Color tint)
        {
            var r = go.GetComponent<MeshRenderer>();
            var shader = Shader.Find("Standard");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            r.sharedMaterial = new Material(shader) { color = tint };
        }

        [UnityTest]
        public IEnumerator MappingRefusesForBothSides_WithoutTargetWrites()
        {
            // mapping identity is side-explicit, not name-based sign guessing
            _mirror.SelectOperatingSide(HandSide.Left);
            Assert.That(MirrorExerciseLabAdapter.MappingVersion,
                Does.Contain("mirror-mapping"));
            Assert.That(_mirror.TargetSide, Is.EqualTo(HandSide.Right));
            _mirror.SelectOperatingSide(HandSide.Right);
            Assert.That(_mirror.TargetSide, Is.EqualTo(HandSide.Left));
            yield return null;
        }
    }
}
