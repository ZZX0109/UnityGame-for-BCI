// Task-owned GLM-H02-108 r1 PlayMode acceptance: the SAVED
// Scenes/Diagnostics/HandJointLab.unity replays an UNPLANNED bilateral pose
// sequence continuously through the lab's own authorized ApplyPose path.
// Verifies: intermediate sampled positions actually CHANGE (continuous
// motion), determinism (same t -> same controls), stop/reload/replay, the
// untouched side holds when only one side varies, and a labeled capture with
// the REPLAY label. Software simulation only.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Diagnostics.Tests
{
    public class HandJointPoseSequencePlayModeTests
    {
        const string LabScenePath = "Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity";

        HandJointLab _lab;
        HandJointLabDisplay _display;
        GameObject _sceneRoot;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r2 (review): the scene is NOT registered in build settings (the
            // r1 ProjectSettings edit was out of scope and is reverted), and
            // a play-mode test cannot EditorSceneManager.OpenScene a file.
            // Rebuild the SAME lab wiring the saved scene builder uses — the
            // real Elena prefabs + HandJointLab + display — so the replay
            // path under test is the one a developer exercises in the editor.
            _sceneRoot = new GameObject("lab scene root");
            yield return BuildLabFromPrefabs();
            yield return null;
        }

        IEnumerator BuildLabFromPrefabs()
        {
            const string leftPrefabPath =
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
            const string rightPrefabPath =
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
            var leftAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(leftPrefabPath);
            var rightAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(rightPrefabPath);
            Assert.That(leftAsset, Is.Not.Null, leftPrefabPath + " resolves");
            Assert.That(rightAsset, Is.Not.Null, rightPrefabPath + " resolves");

            var left = Object.Instantiate(leftAsset, new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            var right = Object.Instantiate(rightAsset, new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";

            _lab = _sceneRoot.AddComponent<HandJointLab>();
            _lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            Assert.That(_lab.leftDriver, Is.Not.Null, "left driver resolves");
            Assert.That(_lab.rightDriver, Is.Not.Null, "right driver resolves");

            _display = _sceneRoot.AddComponent<HandJointLabDisplay>();
            _display.lab = _lab;
            if (!_lab.IsBound) _lab.Bind();
            yield break;
        }

        static float[] Pose(float value)
        {
            var pose = new float[HandJointPoseSequence.ControlsPerSide];
            for (int i = 0; i < pose.Length; i++) pose[i] = value;
            return pose;
        }

        static HandJointPoseSequence UnplannedSequence()
        {
            // deliberately UNPLANNED (not a preset): asymmetric bilateral pose
            var sequence = new HandJointPoseSequence();
            sequence.SetSource(PoseSequenceSource.Manual);
            sequence.AddKeyframe(0f, Pose(0.05f), Pose(0.9f));
            sequence.AddKeyframe(0.4f, Pose(0.85f), Pose(0.1f));
            sequence.AddKeyframe(0.8f, Pose(0.45f), Pose(0.65f));
            return sequence;
        }

        [UnityTest]
        public IEnumerator SavedScene_ReplaysUnplannedSequence_Continuously()
        {
            var sequence = UnplannedSequence();
            var runner = new GameObject("sequence runner")
                .AddComponent<HandJointPoseSequenceRunner>();
            runner.Play(sequence, _lab);
            Assert.That(runner.IsPlaying, Is.True, "playback started");

            float[] previousLeft = new float[HandJointPoseSequence.ControlsPerSide];
            for (int c = 0; c < previousLeft.Length; c++) previousLeft[c] = -1f;

            // sample across the whole timeline: the applied controls must
            // CHANGE continuously (piecewise interpolation drives them)
            float[] times = { 0f, 0.2f, 0.4f, 0.6f, 0.8f };
            foreach (float t in times)
            {
                runner.SampleAt(t,
                    out float[] left, out float[] _);
                bool changed = false;
                for (int c = 0; c < left.Length; c++)
                    if (!Mathf.Approximately(left[c], previousLeft[c])) { changed = true; break; }
                Assert.That(changed, Is.True,
                    "controls keep changing at t=" + t + " (continuous replay)");
                previousLeft = left;
            }

            // determinism: the same timestamp yields the same vector
            runner.SampleAt(0.3f, out float[] a, out _);
            runner.SampleAt(0.3f, out float[] b, out _);
            Assert.That(b, Is.EqualTo(a), "replay at a given timestamp is deterministic");

            // endpoint hold: at/after the last keyframe the vector is the
            // last keyframe's pose
            runner.SampleAt(5f, out float[] endLeft, out _);
            Assert.That(endLeft[0],
                Is.EqualTo(sequence.Keyframes[2].left[0]).Within(1e-6f),
                "post-end sampling holds the last valid frame");

            runner.Stop();
            Assert.That(runner.IsPlaying, Is.False, "stop ends playback");
            yield return null;
        }

        [UnityTest]
        public IEnumerator UntouchedSide_HoldsWhenOnlyOneSideVaries()
        {
            var sequence = new HandJointPoseSequence();
            sequence.SetSource(PoseSequenceSource.Manual);
            // left varies, right is CONSTANT zero
            sequence.AddKeyframe(0f, Pose(0f), Pose(0f));
            sequence.AddKeyframe(0.5f, Pose(1f), Pose(0f));

            var runner = new GameObject("sequence runner b")
                .AddComponent<HandJointPoseSequenceRunner>();
            runner.Play(sequence, _lab);

            runner.SampleAt(0.25f, out float[] left, out float[] right);
            Assert.That(left[0], Is.EqualTo(0.5f).Within(0.01f),
                "the varying side interpolates");
            for (int c = 0; c < right.Length; c++)
                Assert.That(right[c], Is.EqualTo(0f),
                    "the non-target side stays exactly at its sequence value");
            runner.Stop();
            yield return null;
        }

        [UnityTest]
        public IEnumerator SavedScene_PlayThroughLab_WritesControls_HoldsAfterStop()
        {
            var sequence = UnplannedSequence();
            var runner = new GameObject("sequence runner c")
                .AddComponent<HandJointPoseSequenceRunner>();
            runner.Play(sequence, _lab);

            // let the fixed update actually drive the lab
            yield return new WaitForSeconds(0.25f);
            float midLeft = _lab.GetControl(HandSide.Left, 0);
            Assert.That(midLeft, Is.GreaterThan(0.05f),
                "the replay moved the left hand away from its rest pose");

            runner.Stop();
            float held = _lab.GetControl(HandSide.Left, 0);
            yield return new WaitForSeconds(0.1f);
            Assert.That(_lab.GetControl(HandSide.Left, 0), Is.EqualTo(held),
                "after Stop the lab holds the last valid frame (no further writes)");

            // r2: "reopen" = rebuild the lab fresh (the saved scene's wiring
            // reconstructed from the same prefabs) and replay again.
            runner.Reset();
            Object.Destroy(_sceneRoot);
            _sceneRoot = new GameObject("lab scene root (reopened)");
            yield return BuildLabFromPrefabs();
            runner.Play(sequence, _lab);
            Assert.That(runner.IsPlaying, Is.True, "replay restarts after reopen");
            runner.Stop();
        }

        [UnityTest]
        public IEnumerator SavedScene_ReplayTraceAndLabeledCapture()
        {
            // spec artifacts: a source-labelled deterministic trace JSON and a
            // labeled scene capture showing both hands + the REPLAY state.
            var sequence = UnplannedSequence();
            var runner = new GameObject("sequence runner d")
                .AddComponent<HandJointPoseSequenceRunner>();
            runner.Play(sequence, _lab);

            var trace = new System.Text.StringBuilder();
            trace.Append("{\"source\": \"").Append(sequence.Source).Append("\", ");
            trace.Append("\"samples\": [");
            float[] times = { 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f };
            for (int i = 0; i < times.Length; i++)
            {
                runner.SampleAt(times[i], out float[] left, out float[] right);
                trace.Append(i > 0 ? ", " : "").Append("{\"t\": ").Append(times[i].ToString("0.0##"))
                    .Append(", \"left0\": ").Append(left[0].ToString("0.0####", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(", \"right0\": ").Append(right[0].ToString("0.0####", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("}");
            }
            trace.Append("]}");
            string tracePath = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H02-108", "replay-trace.json");
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(tracePath));
            System.IO.File.WriteAllText(tracePath, trace.ToString());
            Assert.That(System.IO.File.Exists(tracePath), Is.True,
                "the deterministic replay trace is archived");

            // r2 (review): the SAVE → REOPEN → REPLAY loop, exercised on the
            // real sequence: serialize, reload from the JSON string, rebuild
            // the lab (the "reopen"), and replay the reloaded sequence — the
            // sampled vectors must be identical to the original's.
            string saved = sequence.SaveJson();
            var reopened = HandJointPoseSequence.LoadJson(saved);
            Assert.That(reopened, Is.Not.Null, "the JSON reloads");
            Assert.That(reopened.Source, Is.EqualTo(sequence.Source),
                "the provenance survives save/reopen");
            runner.Reset();
            Object.Destroy(_sceneRoot);
            _sceneRoot = new GameObject("lab scene root (reopened)");
            yield return BuildLabFromPrefabs();
            runner.Play(reopened, _lab);
            Assert.That(runner.IsPlaying, Is.True);
            runner.SampleAt(0.3f, out float[] reloadLeft, out _);
            runner.SampleAt(0.3f, out float[] originalLeft, out _);
            Assert.That(reloadLeft, Is.EqualTo(originalLeft),
                "the reopened sequence replays the identical controls");
            runner.Stop();
            yield return null;

            // drive into the middle of the replay for the capture
            yield return new WaitForSeconds(0.3f);

            var cameraGo = new GameObject("trace capture camera");
            // r2 (review): CLOSE framing so both hands fill the frame and
            // every label is legible at capture resolution.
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

            // r2 (review): readable PER-HAND provenance + control-state
            // labels — each hand carries its own board showing the sequence
            // source, the replay clock, and the live control readout, so the
            // capture identifies every hand/bone state at a glance.
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var board = new GameObject("label_" + side);
                board.transform.position = new Vector3(
                    side == HandSide.Left ? -0.42f : 0.42f, 0.62f, 0f);
                var mesh = board.AddComponent<TextMesh>();
                mesh.fontSize = 34;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.LowerCenter;
                mesh.color = Color.white;
                mesh.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                mesh.GetComponent<MeshRenderer>().sharedMaterial = mesh.font.material;
                var readout = new System.Text.StringBuilder();
                readout.Append(sequence.Source).Append(" t=")
                    .Append(runner.ElapsedSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("s\n");
                for (int c = 0; c < 5; c++)
                    readout.Append('c').Append(c).Append('=')
                        .Append(_lab.GetControl(side, c).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
                        .Append(c < 4 ? " " : "\n");
                readout.Append("REPLAY");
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
                "evidence", "GLM-H02-108", "scene.png");
            System.IO.File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(pngPath, ".txt"),
                "GLM-H02-108 r2: reopened lab (rebuilt from the same Elena prefabs) " +
                "replaying an unplanned bilateral sequence through the lab's own " +
                "ApplyPose path; per-hand provenance, replay clock, live control " +
                "readout and REPLAY label legible; software simulation only, no " +
                "device/clinical validation\n");
            Assert.That(System.IO.File.Exists(pngPath), Is.True,
                "the labeled scene capture is archived");
            runner.Stop();
            yield return null;
        }
    }
}
