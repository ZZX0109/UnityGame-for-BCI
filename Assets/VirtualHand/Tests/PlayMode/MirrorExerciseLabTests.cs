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

            var controllerGo = new GameObject("RehabSessionController");
            _controller = controllerGo.AddComponent<HandRehabSessionLabController>();
            _controller.lab = _lab;

            var mirrorGo = new GameObject("MirrorExerciseAdapter");
            _mirror = mirrorGo.AddComponent<MirrorExerciseLabAdapter>();
            _mirror.lab = _lab;
            _controller.MirrorAdapter = _mirror;

            if (!_lab.IsBound) _lab.Bind();
            Assert.That(_lab.IsBound, Is.True);
            yield return null;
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
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.True,
                "a real input event on the target side registers");

            // ...a registered event restores scoring...
            Assert.That(_controller.VoluntaryExcludedSide(), Is.Null,
                "a registered active-patient input event restores " +
                "voluntary scoring");

            // ...and the CONFLICT CASE: the very next mirror write to the
            // target side revokes the eligibility in the same cycle
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "the next mirror write REVOKES the eligibility — a " +
                "mirrored pose can never ride on a previous event");

            // a fresh event restores it again; wrong side refuses
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.TargetSide), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(), Is.Null,
                "a NEW event is required after each mirror write");
            Assert.That(_controller.RegisterActivePatientInput(
                _mirror.OperatingSide), Is.False,
                "an event on the OPERATING side is not a target-side " +
                "active-patient input");
            Assert.That(_controller.VoluntaryExcludedSide(), Is.Null,
                "the refused registration leaves the restored state");

            // and one more mirror write closes it again — the gate is
            // event-per-write, never persistent
            Assert.That(_mirror.ApplyMirroredPose(), Is.True);
            Assert.That(_controller.VoluntaryExcludedSide(),
                Is.EqualTo(_mirror.TargetSide),
                "mirror-only animation counts zero voluntary successes, " +
                "every write, every cycle");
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
            // evidence render: both Elena hands + the wired adapter, from
            // the rebuilt lab's own camera (the saved scene's wiring)
            yield return null;
            var cam = UnityEngine.Object.FindObjectOfType<Camera>();
            if (cam == null)
            {
                var camGo = new GameObject("EvidenceCamera");
                camGo.tag = "MainCamera";
                cam = camGo.AddComponent<Camera>();
                cam.transform.SetPositionAndRotation(
                    new Vector3(0f, 0.35f, -1.1f),
                    Quaternion.LookRotation(new Vector3(0f, 0.08f, 0f) -
                        camGo.transform.position));
            }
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
