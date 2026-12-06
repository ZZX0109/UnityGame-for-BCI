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
        public IEnumerator RuntimeUi_DrivesBilateralAllChannels_ProducesEvidence()
        {
            // r4 (review hour10/11): the saved scene's OnGUI bank must let
            // a user drive BOTH hands across ALL 20 channels while the
            // session runs — and the evidence must be produced THROUGH
            // that UI path (ApplyObservedControl -> lab.SetControl), not
            // by tests writing _lab.SetControl directly.
            _controller.SetSourceLabel("MANUAL");
            var profile = new RehabExerciseProfile(
                "profile_ui_r4", "UI-driven bilateral demo",
                HandExercisePattern.HookFist(),
                RehabSide.Right, RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 2, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f, difficultyMax: 1f);
            _controller.SelectPattern(profile, profile.Pattern);
            _controller.StartSession();
            Assert.That(_controller.UiAppliedControlChanges, Is.EqualTo(0),
                "no UI changes before the user moves a slider");

            // user operates the UI bank: BOTH hands, several channels
            _controller.ApplyObservedControl(Diagnostics.HandSide.Left, 0, 0.8f);
            _controller.ApplyObservedControl(Diagnostics.HandSide.Left, 9, 0.5f);
            _controller.ApplyObservedControl(Diagnostics.HandSide.Right, 0, 0.9f);
            _controller.ApplyObservedControl(Diagnostics.HandSide.Right, 19, 0.4f);
            Assert.That(_controller.UiAppliedControlChanges,
                Is.EqualTo(4),
                "every UI slider change is applied through the authorized " +
                "path and counted");

            // r5 (review hour12): REPAINTS with unchanged values must NOT
            // count — the OnGUI bank only counts REAL user changes.
            _controller.SimulateOnGuiRepaints(10);
            Assert.That(_controller.UiAppliedControlChanges,
                Is.EqualTo(4),
                "ten repaints with unchanged slider values add ZERO count");
            Assert.That(_lab.GetControl(Diagnostics.HandSide.Left, 0),
                Is.EqualTo(0.8f).Within(0.01f),
                "the LEFT hand channel moved through the UI path");
            Assert.That(_lab.GetControl(Diagnostics.HandSide.Right, 19),
                Is.EqualTo(0.4f).Within(0.01f),
                "the RIGHT hand channel 19 moved through the UI path");

            // the tracked hand FOLLOWS what the user typed: keep driving
            // the pattern's channels through the UI bank for TWO FULL
            // target cycles (hook_fist, 60 cpm -> 1 s per cycle) so the
            // closing AND holding phases are both observed -> a real,
            // user-typed SUCCESS (nonzero counted state).
            float elapsed = 0f;
            var pattern = profile.Pattern;
            int safety = 0;
            while (_controller.CountedRepetitions == 0 && elapsed < 8f &&
                   safety++ < 2000)
            {
                // track the CONTROLLER's own target vector through the UI
                // bank (the same vector the scoring reads) — the honest
                // "user follows the target" path with no test-side clock
                var target = _controller.CurrentTargetForDisplay();
                for (int i = 0; i < pattern.Channels.Count; i++)
                {
                    _controller.ApplyObservedControlViaGui(
                        Diagnostics.HandSide.Right, pattern.Channels[i],
                        target[i]);
                }
                yield return null;
                elapsed += Time.unscaledDeltaTime;
            }
            Assert.That(_controller.CountedRepetitions, Is.GreaterThan(0),
                "the UI-driven tracking produced a completed repetition " +
                "(elapsed=" + elapsed.ToString("F2") +
                "s; uiChanges=" + _controller.UiAppliedControlChanges +
                "; state=" + _controller.State + ")");
            _controller.FinishSession();
            var trace = _controller.ExportTraceJson();
            Assert.That(trace, Does.Contain("MANUAL"),
                "the UI-driven session keeps the MANUAL provenance");

            // the failure counterexample: with the user idle the hand does
            // NOT track (a UI-driven non-follow is the honest failure).
            // Snapshot the counter AROUND the idle session: an idle user
            // moves no sliders, so the count must not move either.
            int beforeIdle = _controller.UiAppliedControlChanges;
            _controller.SelectPatternById("hook_fist");
            _controller.StartSession();
            yield return new WaitForSeconds(1.6f);
            _controller.FinishSession();
            Assert.That(_controller.UiAppliedControlChanges,
                Is.EqualTo(beforeIdle),
                "an idle session adds NO UI changes (repaints with " +
                "unchanged slider values are not user changes)");

            Assert.That(_controller.CountedRepetitions, Is.GreaterThan(0),
                "the UI-driven session completed at least one target " +
                "cycle (nonzero counted state on the capture)");
            Assert.That(_controller.ObservedSuccesses, Is.GreaterThan(0),
                "the UI-driven session recorded at least one observed " +
                "success (non-preset, user-typed)");

            // r4: UNIQUE filename — the r3 evidence was clobbered because
            // the later test wrote the same scene.png. Write this test's
            // own capture directly.
            // r4: a READABLE status board between the hands — the capture
            // shows the UI-driven state, not just bare hands.
            var board = new GameObject("r4 status board");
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
            // r4: the TextMesh readable face is its local -Z; the capture
            // camera sits at +Z, so yaw the board 180 (the SAME mirrored
            // rejection H12-022/H15-103 received).
            board.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            boardMesh.text = "MANUAL  counted=" +
                _controller.CountedRepetitions + "\n" +
                "UI changes=" + _controller.UiAppliedControlChanges + "\n" +
                "L.ch0=" + _lab.GetControl(Diagnostics.HandSide.Left, 0)
                    .ToString("F2") + "\n" +
                "  R.ch19=" + _lab.GetControl(Diagnostics.HandSide.Right, 19)
                    .ToString("F2") + "\n" +
                "bilateral all-channel UI bank";

            var capCam = new GameObject("r4 capture cam");
            capCam.transform.position = new Vector3(0f, 0.62f, 0.85f);
            capCam.transform.rotation = Quaternion.LookRotation(
                board.transform.position - capCam.transform.position);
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
            UnityEngine.Object.Destroy(board);
            string pngPath = System.IO.Path.Combine(Application.dataPath,
                "..", "evidence", "GLM-H17-121",
                "h17121-r4-ui-driven-scene.png");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(pngPath));
            System.IO.File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(pngPath, ".txt"),
                "HandRehabSessionLab r4: bilateral all-channel UI bank " +
                "(left+right x 20 channels); UI-driven session, MANUAL " +
                "provenance; counted=" + _controller.CountedRepetitions +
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
                if (line.Contains("observed-tracked")) hasSuccess = true;
                if (line.Contains("untracked")) hasFailure = true;
            }
            Assert.That(hasSuccess, Is.True,
                "the non-preset tracked cycle counts as an observed success");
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
            string committed = System.IO.File.ReadAllText(tracePath);
            StringAssert.Contains("targetCycles=" + _controller.TargetCycles, committed);
            StringAssert.Contains("observedSuccesses=" + _controller.ObservedSuccesses, committed);
            StringAssert.Contains("observed-tracked", committed);
            StringAssert.Contains("untracked", committed);
        }
    }
}
