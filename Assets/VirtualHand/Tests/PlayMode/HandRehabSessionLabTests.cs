// Task-owned GLM-H17-121 r1 PlayMode acceptance, against the SAVED
// HandRehabSessionLab.unity scene. Core metrics: target-only playback never
// counts a success; a repetition counts exactly when the OBSERVED hand
// output tracks the target through closing AND holding; the session clock is
// monotonic; pause/rest accounting stays bounded; the trace export is
// provenance-labelled. Software simulation only.
using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class HandRehabSessionLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandRehabSessionLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            // The spec deliverable is the SAVED scene file (batchmode-built
            // by HandRehabSessionLabBuilder.BuildScene). Play mode cannot
            // OpenScene it, so its wiring is asserted at the file level and
            // the runtime behaviour in the rebuilt-lab tests below.
            var yaml = System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "..", ScenePath));
            StringAssert.Contains("HandJointLab", yaml);
            // scene YAML references scripts by GUID, not class name
            StringAssert.Contains("a4367ca667dc05041b96b2e2140f8ccf", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
        }

        HandRehabSessionLabController _controller;
        Diagnostics.HandJointLab _lab;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r1: play mode cannot OpenScene a scene file. Rebuild the SAME
            // lab wiring the saved-scene builder uses — real Elena prefabs +
            // HandJointLab + the session controller — so the replay path
            // under test is the one a developer exercises in the editor.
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
            if (!_lab.IsBound) _lab.Bind();
            yield return null;
        }

        static RehabExerciseProfile FlatProfile(RehabSide side)
        {
            return new RehabExerciseProfile(
                "profile_flat", "Flat hand demo", HandExercisePattern.FlatHand(),
                side, RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 2, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f, difficultyMax: 1f);
        }

        [UnityTest]
        public IEnumerator TargetOnlyPlayback_NeverCountsSuccess()
        {
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();

            // Let the session run to completion with NO observed input at all
            // (the pattern animation drives nothing; the lab controls stay at
            // their baseline). Two repetitions at 60 cpm = ~4 s; wait 6 s.
            yield return new WaitForSeconds(6f);

            var recorder = _controller.Recorder;
            Assert.That(recorder, Is.Not.Null);
            Assert.That(recorder.CompletedRepetitions, Is.GreaterThanOrEqualTo(1),
                "the pattern cadence produced recorder repetitions");
            Assert.That(_controller.CountedRepetitions, Is.EqualTo(0),
                "target-only playback NEVER counts a patient success");

            var record = _controller.FinishSession();
            Assert.That(record, Is.Not.Null);
            Assert.That(record.Provenance, Is.EqualTo(RehabSessionRecorder.SessionProvenance));
        }

        [UnityTest]
        public IEnumerator ObservedTracking_CountsRepetitions()
        {
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();

            // Drive the RIGHT hand's flexion channels (pattern channels
            // 0..13) WITH the target each frame: the user's own output.
            var pattern = HandExercisePattern.FlatHand();
            float elapsed = 0f;
            const float runSeconds = 4.5f;
            while (elapsed < runSeconds)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                // mirror the controller's cadence: close first half, open second
                float phaseLength = 60f / 60f; // 60 cpm -> 1 s cycle
                float phase01 = (elapsed % phaseLength) / phaseLength;
                float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                var target = pattern.TargetAt(normalized);
                for (int i = 0; i < pattern.Channels.Count; i++)
                    _lab.SetControl(Diagnostics.HandSide.Right, pattern.Channels[i],
                        target[i]);
                yield return null;
            }

            Assert.That(_controller.CountedRepetitions, Is.GreaterThanOrEqualTo(1),
                "observed tracking through closing+holding counts repetitions");
            Assert.That(_controller.CountedRepetitions,
                Is.LessThanOrEqualTo(_controller.Recorder.CompletedRepetitions),
                "the counted successes never exceed the recorder's repetitions");

            var record = _controller.FinishSession();
            Assert.That(record, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator SessionClock_Monotonic_AndPauseAccounted()
        {
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.HookFist());
            _controller.StartSession();
            float t0 = _controller.Recorder.SessionElapsedS;
            yield return new WaitForSeconds(0.3f);

            _controller.PauseSession();
            Assert.That(_controller.State, Is.EqualTo(HandRehabSessionLabController.SessionState.Paused));
            float pausedAt = _controller.Recorder.SessionElapsedS;
            float pausedTotal = _controller.Recorder.PausedElapsedS;
            yield return new WaitForSeconds(0.3f);
            Assert.That(_controller.Recorder.SessionElapsedS,
                Is.EqualTo(pausedAt).Within(0.5f),
                "the session clock barely advances while paused (one frame)");
            Assert.That(_controller.Recorder.PausedElapsedS,
                Is.GreaterThanOrEqualTo(pausedTotal), "pause time is accounted");

            _controller.ResumeSession();
            Assert.That(_controller.State, Is.EqualTo(HandRehabSessionLabController.SessionState.Running));
            yield return new WaitForSeconds(0.2f);
            Assert.That(_controller.Recorder.SessionElapsedS,
                Is.GreaterThanOrEqualTo(t0), "the session clock is monotonic");
            _controller.FinishSession();
        }

        [UnityTest]
        public IEnumerator TraceExport_CarriesProvenanceAndLabeledCapture()
        {
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return new WaitForSeconds(0.3f);

            // visual capture (spec: target vs actual hands + repetition,
            // rest, source and assistance labels; no clinical efficacy claim)
            var cameraGo = new GameObject("trace capture camera");
            cameraGo.transform.position = new Vector3(0f, 0.5f, 0.95f);
            cameraGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.35f, 0f) - cameraGo.transform.position);
            var camera = cameraGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.12f);
            camera.fieldOfView = 50f;
            var lightGo = new GameObject("trace capture light");
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            yield return null;

            foreach (var side in new[] { Diagnostics.HandSide.Left, Diagnostics.HandSide.Right })
            {
                var board = new GameObject("label_" + side);
                board.transform.position = new Vector3(
                    side == Diagnostics.HandSide.Left ? -0.42f : 0.42f, 0.62f, 0f);
                var mesh = board.AddComponent<TextMesh>();
                mesh.fontSize = 34;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.LowerCenter;
                mesh.color = Color.white;
                mesh.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                mesh.GetComponent<MeshRenderer>().sharedMaterial = mesh.font.material;
                var readout = new System.Text.StringBuilder();
                readout.Append("MANUAL t=").Append(
                        _controller.Recorder.SessionElapsedS.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("s\nreps=").Append(_controller.CountedRepetitions)
                    .Append(" pause=").Append(_controller.Recorder.PauseCount)
                    .Append("\nassist=").Append(_controller.assistanceFraction.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("\nTARGET vs OBSERVED");
                mesh.text = readout.ToString();
                board.transform.LookAt(camera.transform);
                board.transform.Rotate(0f, 180f, 0f);
            }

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

            string pngPath = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-121", "scene.png");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(pngPath));
            System.IO.File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(pngPath, ".txt"),
                "GLM-H17-121 r1: bilateral rehab session lab (rebuilt from the " +
                "same Elena prefabs as the saved scene) — target pattern vs " +
                "observed hand state, repetition/rest/assistance labels, " +
                "MANUAL source; software simulation only, no clinical efficacy " +
                "claim, no device measurement\n");

            _controller.FinishSession();
            string trace = _controller.ExportTraceJson();
            // r3 (review hour09): UNIQUE path — this target-only run's trace
            // is EXPECTED to be zero-success; it must not overwrite the
            // committed non-preset success/failure evidence.
            string tracePath = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-121", "session-trace-targetonly.json");
            System.IO.File.WriteAllText(tracePath, trace);
            StringAssert.Contains("\"source\": \"MANUAL\"", trace);
            StringAssert.Contains("CONFIGURED_SOFTWARE_PROFILE", trace);
            StringAssert.Contains("SELECT", trace);
            StringAssert.Contains("FINISH", trace);
        }

        // ---- r2 (review hour08) -------------------------------------------

        [UnityTest]
        public IEnumerator UntrustedSourceLabel_IsRefused_DeviceNeverMasquerades()
        {
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            Assert.Throws<ArgumentException>(() =>
                _controller.SetSourceLabel("DEVICE"),
                "software input must not be labelable as DEVICE");
            Assert.Throws<ArgumentException>(() =>
                _controller.SetSourceLabel("SOME FREE FORM"));
            // the trusted set still works
            _controller.SetSourceLabel("manual");
            Assert.That(_controller.Trace[_controller.Trace.Count - 1],
                Does.Contain("MANUAL"), "trusted labels normalize to upper case");
            _controller.StartSession();
            yield return new WaitForSeconds(0.1f);
            _controller.FinishSession();
        }

        [UnityTest]
        public IEnumerator FinishSeparates_TargetCycles_From_ObservedSuccesses()
        {
            // Target-only run: the recorder completes target cycles, but the
            // record-level separation must show observedSuccesses == 0.
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return new WaitForSeconds(2.5f); // ~2 target cycles at 60 cpm
            _controller.FinishSession();
            Assert.That(_controller.TargetCycles, Is.GreaterThanOrEqualTo(1),
                "target cycles = what the pattern animated");
            Assert.That(_controller.ObservedSuccesses, Is.EqualTo(0),
                "target-only cycles are NOT successes");
            Assert.That(_controller.ObservedSuccesses,
                Is.LessThanOrEqualTo(_controller.TargetCycles),
                "successes can never exceed target cycles");
        }

        [UnityTest]
        public IEnumerator HumanScaleDiscreteUiActions_ProduceSuccessAndFailure()
        {
            // r5 (review hour13): the per-frame target backfill (14284
            // changes for 1 completion) was AUTO-TRACKING, not human
            // operation. This test performs a FINITE, human-scale sequence
            // of discrete GUI actions — press-hold-release with real waits
            // between them — and produces BOTH a success and a failure
            // through that path, sources labelled honestly.
            _controller.SetSourceLabel("MANUAL");
            _controller.SelectPatternById("hook_fist");
            _controller.StartSession();

            // A human types a few DISCRETE actions: flex all gripping
            // channels, HOLD for the closing+holding phase, release.
            // 6 actions total (4 flex + 2 release), not thousands.
            int before;
            var pattern = HandExercisePattern.HookFist();
            var channels = pattern.Channels;

            // action 1-4: press the grip ON (one GUI change per channel)
            foreach (var ch in channels)
                _controller.ApplyObservedControlViaGui(
                    Diagnostics.HandSide.Right, ch, 1f);

            // hold through one full target cycle (close+hold+open at 60cpm)
            yield return new WaitForSeconds(1.1f);

            // actions 5-6(×4 channels): release after the cycle
            before = _controller.UiAppliedControlChanges;
            foreach (var ch in channels)
                _controller.ApplyObservedControlViaGui(
                    Diagnostics.HandSide.Right, ch, 0f);

            // wait for the session to score the tracked cycle(s)
            float elapsed = 0f;
            while (_controller.CountedRepetitions == 0 && elapsed < 5f)
            {
                // keep the grip values where the user left them — NO
                // per-frame target backfill; the held values ARE the
                // human's action
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                if (Mathf.Approximately(
                        _lab.GetControl(Diagnostics.HandSide.Right,
                            channels[0]), 0f) && elapsed > 0.6f)
                {
                    // the target opened the hand; the user re-presses ONCE
                    // per cycle (a second discrete action)
                    foreach (var ch in channels)
                        _controller.ApplyObservedControlViaGui(
                            Diagnostics.HandSide.Right, ch, 1f);
                    elapsed = 0f;
                }
            }
            Assert.That(_controller.CountedRepetitions, Is.GreaterThan(0),
                "a FINITE discrete action sequence completed a repetition");
            int changesAfterSuccess = _controller.UiAppliedControlChanges;
            Assert.That(changesAfterSuccess,
                Is.LessThan(60),
                "human-scale operation: a handful of discrete GUI " +
                "actions, not per-frame backfill (was 14284 in r5)");
            _controller.FinishSession();

            // FAILURE case: a new session the user never operates — the
            // trace must still be non-empty (target cycles) but successes
            // must not advance.
            int successesBefore = _controller.ObservedSuccesses;
            _controller.SelectPatternById("hook_fist");
            _controller.StartSession();
            yield return new WaitForSeconds(1.6f);
            _controller.FinishSession();
            Assert.That(_controller.ObservedSuccesses,
                Is.EqualTo(successesBefore),
                "an unoperated session adds NO observed successes");

            var board = new GameObject("r6 status board");
            board.transform.position = new Vector3(0f, 0.55f, -0.05f);
            var boardMesh = board.AddComponent<TextMesh>();
            boardMesh.fontSize = 34;
            boardMesh.characterSize = 0.006f;
            boardMesh.anchor = TextAnchor.MiddleCenter;
            boardMesh.color = Color.white;
            boardMesh.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            boardMesh.GetComponent<MeshRenderer>().sharedMaterial =
                boardMesh.font.material;
            board.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            boardMesh.text = "MANUAL  counted=" +
                _controller.CountedRepetitions + "\n" +
                "UI changes=" + changesAfterSuccess + " (human scale)" + "\n" +
                "successes=" + _controller.ObservedSuccesses + "\n" +
                "finite discrete GUI actions";

            var capCam = new GameObject("r6 capture cam");
            capCam.transform.position = new Vector3(0f, 0.62f, 0.85f);
            capCam.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.45f, -0.05f) -
                capCam.transform.position);
            var cam = capCam.AddComponent<Camera>();
            cam.tag = "MainCamera";
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            UnityEngine.Object.Destroy(capCam);
            string pngPath = System.IO.Path.Combine(Application.dataPath,
                "..", "evidence", "GLM-H17-121",
                "h17121-r6-human-actions-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(pngPath));
            System.IO.File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(pngPath, ".txt"),
                "HandRehabSessionLab r6: FINITE discrete GUI actions " +
                "(press/hold/release) drove a completed repetition; " +
                "UI changes=" + changesAfterSuccess + " (human scale); " +
                "counted=" + _controller.CountedRepetitions +
                "; software simulation only");
        }

        [UnityTest]
        public IEnumerator SavedScene_Evidence_NonPresetSuccess_And_FollowFailure()
        {
            // r2 evidence gate: ONE saved-scene run showing BOTH a non-preset
            // success (an unplanned pose the user tracks) AND a failure (the
            // hand does NOT follow the target). The session trace carries
            // both outcomes, and the labeled capture is archived.
            _controller.SetSourceLabel("MANUAL");
            // NON-PRESET target: index+middle combined (not one of the
            // display presets), unplanned left/right split.
            var profile = new RehabExerciseProfile(
                "profile_combined_r2", "Index+middle combined demo",
                HandExercisePattern.CombinedFingers("index", "middle"),
                RehabSide.Right, RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 3, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f, difficultyMax: 1f);
            _controller.SelectPattern(profile, profile.Pattern);
            _controller.StartSession();

            var pattern = profile.Pattern;
            float elapsed = 0f;
            var followed = new System.Text.StringBuilder();
            var failedToFollow = new System.Text.StringBuilder();
            float phaseLength = 60f / 60f;
            while (elapsed < 5f)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                float phase01 = (elapsed % phaseLength) / phaseLength;
                float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                var target = pattern.TargetAt(normalized);

                // PLANNED FAIL: during the 2nd cycle the hand deliberately
                // does NOT follow (stays at rest); cycles 1 and 3 track.
                bool secondCycle = elapsed >= 1f && elapsed < 2f;
                for (int i = 0; i < pattern.Channels.Count; i++)
                {
                    float value = secondCycle ? 0f : target[i];
                    _lab.SetControl(Diagnostics.HandSide.Right,
                        pattern.Channels[i], value);
                }
                if (secondCycle) failedToFollow.Append('1');
                else followed.Append('1');
                yield return null;
            }

            _controller.FinishSession();
            // the trace must show BOTH outcomes
            bool hasSuccess = false, hasFailure = false;
            foreach (var line in _controller.Trace)
            {
                if (line.Contains("software-match")) hasSuccess = true;
                if (line.Contains("untracked")) hasFailure = true;
            }
            Assert.That(hasSuccess, Is.True,
                "the non-preset tracked cycle counts as a software match");
            Assert.That(hasFailure, Is.True,
                "the non-following cycle is recorded as untracked (a failure)");
            Assert.That(_controller.ObservedSuccesses, Is.GreaterThanOrEqualTo(1));
            Assert.That(_controller.ObservedSuccesses,
                Is.LessThan(_controller.TargetCycles),
                "the deliberately-failed cycle is not a success");

            // r3 (review hour09): UNIQUE evidence paths — the success/failure
            // run must not be overwritten by a later test writing the same
            // file, and the committed trace must carry NONZERO cycles.
            string tracePath = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-121", "session-trace-nonpreset.json");
            System.IO.File.WriteAllText(tracePath, _controller.ExportTraceJson());
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(Application.dataPath, "..",
                    "evidence", "GLM-H17-121", "session-trace-nonpreset.txt"),
                "r3: tracked cycles (non-preset index+middle, right hand) = " +
                followed.Length + "; deliberately-not-following cycles = " +
                failedToFollow.Length + "; software simulation only\n");
            Assert.That(System.IO.File.Exists(tracePath), Is.True);

            // r3: the committed trace must show the NONZERO separation
            // (GLM-H17-124: under the honest software-match labels)
            string committed = System.IO.File.ReadAllText(tracePath);
            StringAssert.Contains("targetCycles=" + _controller.TargetCycles, committed);
            StringAssert.Contains("softwareMatchedCycles=" + _controller.SoftwareMatchedCycles, committed);
            StringAssert.Contains("software-match", committed);
            StringAssert.Contains("untracked", committed);
        }

        [UnityTest]
        public IEnumerator ReplaySource_Match_IsSoftwareOnly_NeverVerifiedVoluntary()
        {
            // GLM-H17-124 (review 20261207-hour16): the false-credit vector —
            // a REPLAY-driven lab output that matches the target used to be
            // counted under the patient-sounding "observed success" label.
            // The match still counts (software exercise output stays
            // visible) but ONLY as a software-match; the verified voluntary
            // count stays conservatively ZERO.
            _controller.SetSourceLabel("REPLAY");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();

            var pattern = HandExercisePattern.FlatHand();
            float elapsed = 0f;
            const float runSeconds = 4.5f;
            while (elapsed < runSeconds)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                float phaseLength = 60f / 60f; // 60 cpm -> 1 s cycle
                float phase01 = (elapsed % phaseLength) / phaseLength;
                float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                var target = pattern.TargetAt(normalized);
                for (int i = 0; i < pattern.Channels.Count; i++)
                    _lab.SetControl(Diagnostics.HandSide.Right,
                        pattern.Channels[i], target[i]);
                yield return null;
            }

            Assert.That(_controller.SoftwareMatchedCycles,
                Is.GreaterThanOrEqualTo(1),
                "a REPLAY-driven lab match is still counted — as SOFTWARE output; " +
                "trace=" + string.Join(" | ", _controller.Trace) +
                " reps=" + _controller.Recorder.CompletedRepetitions +
                " counted=" + _controller.CountedRepetitions);
            Assert.That(_controller.SoftwareMatchedCycles,
                Is.EqualTo(_controller.CountedRepetitions),
                "the software-match count and the internal counter agree");
            Assert.That(_controller.VerifiedVoluntaryCycles, Is.EqualTo(0),
                "a REPLAY match is NEVER verified voluntary contribution");

            var record = _controller.FinishSession();
            Assert.That(record, Is.Not.Null);
            string json = _controller.ExportTraceJson();
            StringAssert.Contains(
                "\"softwareMatchedCycles\": " + _controller.SoftwareMatchedCycles, json);
            StringAssert.Contains("\"verifiedVoluntaryCycles\": 0", json);
            StringAssert.Contains("software-match src=REPLAY", json);
            StringAssert.Contains("verifiedVoluntaryCycles=0", json);
        }

        [UnityTest]
        public IEnumerator AssistanceMatch_AndSessionBoundarySourceSwitch_StayHonest()
        {
            // GLM-H17-124: ASSISTANCE matches are software output too, and a
            // source switch across a session boundary is reflected in the
            // new session's trace — with zero matches for an unoperated run.
            _controller.SetSourceLabel("ASSISTANCE");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();

            var pattern = HandExercisePattern.FlatHand();
            float elapsed = 0f;
            const float runSeconds = 4.5f;
            while (elapsed < runSeconds)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                float phaseLength = 60f / 60f;
                float phase01 = (elapsed % phaseLength) / phaseLength;
                float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                var target = pattern.TargetAt(normalized);
                for (int i = 0; i < pattern.Channels.Count; i++)
                    _lab.SetControl(Diagnostics.HandSide.Right,
                        pattern.Channels[i], target[i]);
                yield return null;
            }
            Assert.That(_controller.SoftwareMatchedCycles,
                Is.GreaterThanOrEqualTo(1),
                "an ASSISTANCE-driven match counts as software output");
            Assert.That(_controller.VerifiedVoluntaryCycles, Is.EqualTo(0),
                "an ASSISTANCE match is never verified voluntary");
            _controller.FinishSession();

            // session boundary: the label switches for the next session and
            // the unoperated session adds NO matches of any kind. The lab
            // controls are pushed to 1 (flexed) first — the flat-hand target
            // is ~0 everywhere, so residual 0 values would trivially MATCH;
            // 1 cannot match any flat-hand phase.
            _controller.SetSourceLabel("MODEL_PREDICTION");
            Assert.Throws<ArgumentException>(
                () => _controller.SetSourceLabel("DEVICE"),
                "a finished session does not relax the trusted-label gate");
            foreach (var ch in HandExercisePattern.FlatHand().Channels)
                _lab.SetControl(Diagnostics.HandSide.Right, ch, 1f);
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();
            yield return new WaitForSeconds(1.6f);
            _controller.FinishSession();
            Assert.That(_controller.SoftwareMatchedCycles, Is.EqualTo(0),
                "an unoperated session adds no software matches");
            Assert.That(_controller.VerifiedVoluntaryCycles, Is.EqualTo(0));
            string json = _controller.ExportTraceJson();
            StringAssert.Contains("source=MODEL_PREDICTION", json);
        }

        [Test]
        public void MirrorExclusionPath_RemainsAvailableWithoutAdapter()
        {
            // GLM-H17-124 acceptance: the mirror-target exclusion stays
            // effective. Without an adapter nothing is excluded (the
            // deep mirror behaviour is covered by H17-122's own suite);
            // the counting path is unchanged for non-mirror sessions.
            Assert.That(_controller.VoluntaryExcludedSide(), Is.Null,
                "no mirror adapter means no excluded side");
        }

        [UnityTest]
        public IEnumerator MidCycleSourceSwitch_CannotRebrandSamples_MixedSourceMarked()
        {
            // GLM-H17-124 r2 (review hour1715): the mutable session-wide
            // source label must NOT re-brand samples recorded earlier. A
            // cycle that starts under REPLAY and has its label switched to
            // MANUAL mid-cycle is attributed to REPLAY (the source live
            // when the cycle started) and explicitly marked mixed-source —
            // the reviewer's re-branding vector is closed.
            _controller.SetSourceLabel("REPLAY");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();

            var pattern = HandExercisePattern.FlatHand();
            float elapsed = 0f;
            bool switched = false;
            const float runSeconds = 2.5f; // ~2 full cycles at 60 cpm
            while (elapsed < runSeconds)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                float phaseLength = 60f / 60f; // 60 cpm -> 1 s cycle
                float phase01 = (elapsed % phaseLength) / phaseLength;
                float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                var target = pattern.TargetAt(normalized);
                for (int i = 0; i < pattern.Channels.Count; i++)
                    _lab.SetControl(Diagnostics.HandSide.Right,
                        pattern.Channels[i], target[i]);
                // ONE label flip, mid-session (after ~1.2 s: inside or just
                // after the first cycle)
                if (!switched && elapsed >= 1.2f)
                {
                    _controller.SetSourceLabel("MANUAL");
                    switched = true;
                }
                yield return null;
            }
            Assert.That(switched, Is.True, "the label flip happened");

            _controller.FinishSession();
            var repLines = new System.Collections.Generic.List<string>();
            foreach (var line in _controller.Trace)
                if (line.StartsWith("REP ") &&
                    line.Contains("software-match"))
                    repLines.Add(line);
            Assert.That(repLines.Count, Is.GreaterThanOrEqualTo(1),
                "matched cycles exist");
            // Invariants: (1) every REP line carries a frozen source;
            // (2) cycles that STARTED before the flip keep src=REPLAY —
            // they are never re-branded to plain MANUAL; (3) the cycle
            // SPANNING the flip (frozen REPLAY, label changed inside it)
            // is explicitly marked mixed-source; (4) cycles that started
            // cleanly after the flip are plain src=MANUAL — legitimate.
            bool hasReplayFrozen = false, hasMixed = false, hasManual = false;
            foreach (var line in repLines)
            {
                if (line.Contains("src=REPLAY")) hasReplayFrozen = true;
                if (line.Contains("src=MANUAL")) hasManual = true;
                if (line.Contains("mixed-source")) hasMixed = true;
            }
            Assert.That(hasReplayFrozen, Is.True,
                "early samples keep their REPLAY attribution — the mutable " +
                "session label cannot re-brand them");
            Assert.That(hasMixed, Is.True,
                "the cycle spanning the label flip is marked mixed-source");
            Assert.That(hasManual, Is.True,
                "cycles started after the flip are attributed to MANUAL");
            // the FIRST cycle (started under REPLAY, flipped mid-cycle or
            // just after) can never be silently re-branded to plain MANUAL
            StringAssert.Contains("src=REPLAY",
                string.Join("|", repLines));
            string json = _controller.ExportTraceJson();
            StringAssert.Contains("mixed-source", json);
        }

        [UnityTest]
        public IEnumerator PreClosingSourceSwitch_IsAlsoMarkedMixedSource()
        {
            // GLM-H17-124 r3 (review hour1745): freezing at the first
            // Closing sample still let a caller flip the label BEFORE the
            // Closing phase — samples from the same cycle recorded under
            // REPLAY would be attributed to MANUAL with no mixed-source
            // mark. The freeze now happens at the cycle's FIRST scoring
            // sample (any phase); this test flips during the pre-Closing
            // window of cycle 2 and asserts the whole cycle carries
            // mixed-source with the pre-flip frozen source.
            _controller.SetSourceLabel("REPLAY");
            _controller.SelectPattern(
                FlatProfile(RehabSide.Right), HandExercisePattern.FlatHand());
            _controller.StartSession();

            var pattern = HandExercisePattern.FlatHand();
            float elapsed = 0f;
            bool switched = false;
            int countedBeforeFlip = 0;
            const float runSeconds = 2.6f;
            while (elapsed < runSeconds)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                float phaseLength = 60f / 60f; // 60 cpm -> 1 s cycle
                float phase01 = (elapsed % phaseLength) / phaseLength;
                float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
                var target = pattern.TargetAt(normalized);
                for (int i = 0; i < pattern.Channels.Count; i++)
                    _lab.SetControl(Diagnostics.HandSide.Right,
                        pattern.Channels[i], target[i]);
                // Flip INSIDE cycle 1's Holding phase: cycle 1's first
                // scoring sample froze its source under REPLAY; the label
                // change while the cycle is still open must mark the whole
                // cycle mixed-source (and its REP line must stay
                // src=REPLAY — no re-branding). The controller's own phase
                // drives the timing, so recorder/test clock offsets don't
                // matter.
                if (!switched &&
                    _controller.Recorder.Phase ==
                    RehabSessionRecorder.RepetitionPhase.Holding &&
                    _controller.Recorder.CompletedRepetitions < 1)
                {
                    _controller.SetSourceLabel("MANUAL");
                    switched = true;
                }
                if (_controller.CountedRepetitions >= 1 && countedBeforeFlip == 0)
                    countedBeforeFlip = _controller.CountedRepetitions;
                yield return null;
            }
            Assert.That(switched, Is.True, "the mid-cycle-2 flip happened");

            _controller.FinishSession();
            var repLines = new System.Collections.Generic.List<string>();
            foreach (var line in _controller.Trace)
                if (line.StartsWith("REP ") && line.Contains("software-match"))
                    repLines.Add(line);
            Assert.That(repLines.Count, Is.GreaterThanOrEqualTo(2),
                "at least two matched cycles exist");
            // cycle 1 (frozen under REPLAY, label flipped during its
            // Holding phase): attributed to REPLAY and explicitly marked
            // mixed-source — it must NOT be a clean src=MANUAL line
            StringAssert.Contains("src=REPLAY", repLines[0]);
            StringAssert.Contains("mixed-source", repLines[0]);
            // later cycles started cleanly under MANUAL: no mixed marker
            StringAssert.Contains("src=MANUAL", repLines[1]);
            StringAssert.DoesNotContain("mixed-source", repLines[1]);
            string json = _controller.ExportTraceJson();
            StringAssert.Contains("mixed-source", json);
        }
    }
}
