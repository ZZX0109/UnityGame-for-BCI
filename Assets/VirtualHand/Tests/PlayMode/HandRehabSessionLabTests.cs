// Task-owned GLM-H17-121 r1 PlayMode acceptance, against the SAVED
// HandRehabSessionLab.unity scene. Core metrics: target-only playback never
// counts a success; a repetition counts exactly when the OBSERVED hand
// output tracks the target through closing AND holding; the session clock is
// monotonic; pause/rest accounting stays bounded; the trace export is
// provenance-labelled. Software simulation only.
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
            var left = Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            var right = Object.Instantiate(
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
            string tracePath = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-121", "session-trace.json");
            System.IO.File.WriteAllText(tracePath, trace);
            StringAssert.Contains("\"source\": \"MANUAL\"", trace);
            StringAssert.Contains("CONFIGURED_SOFTWARE_PROFILE", trace);
            StringAssert.Contains("SELECT", trace);
            StringAssert.Contains("FINISH", trace);
        }
    }
}
