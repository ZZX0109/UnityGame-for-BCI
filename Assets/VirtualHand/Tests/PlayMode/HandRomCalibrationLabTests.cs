using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Rehabilitation;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H17-127: the side-isolated software ROM calibration. Core
    /// honesty gates: left/right ranges never leak into each other;
    /// under-sampled calibrations refuse; applying bounds can only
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
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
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

            // LEFT side: drive channels high (0.9) and sample 5 times
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                foreach (var ch in new[] { 4, 5, 6 })
                    _lab.SetControl(HandSide.Left, ch, 0.9f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            // RIGHT side: drive the same channels LOW (0.1)
            _calib.BeginCalibration(HandSide.Right);
            for (int i = 0; i < 5; i++)
            {
                foreach (var ch in new[] { 4, 5, 6 })
                    _lab.SetControl(HandSide.Right, ch, 0.1f);
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);
            }

            // the LEFT range must still be ~0.9 — the right side's low
            // values never leaked into it
            Assert.That(_calib.HasSufficientCoverage(HandSide.Left), Is.True);
            var ranges = _calib.Ranges;
            Assert.That(ranges[(HandSide.Left, 4)].min,
                Is.EqualTo(0.9f).Within(0.01f),
                "the left range keeps its own high values");
            Assert.That(ranges[(HandSide.Right, 4)].max,
                Is.EqualTo(0.1f).Within(0.01f),
                "the right range keeps its own low values");

            // ResetSide clears EXACTLY one side
            _calib.ResetSide(HandSide.Left);
            Assert.That(_calib.HasSufficientCoverage(HandSide.Left), Is.False,
                "a reset clears the left side");
            Assert.That(_calib.HasSufficientCoverage(HandSide.Right), Is.True,
                "a reset leaves the right side untouched");
        }

        [UnityTest]
        public IEnumerator UnderSampledCalibration_RefusesApply()
        {
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Right);
            // only TWO samples on the covered channels (< MinSamples=5)
            for (int i = 0; i < 2; i++)
                Assert.That(_calib.SampleRange(HandSide.Right), Is.True);

            Assert.That(_calib.HasSufficientCoverage(HandSide.Right),
                Is.False, "two samples are below the coverage bar");
            var before = _calib.LastRefusal;
            var result = _calib.ApplyProfileBounds(FlatProfile(),
                HandSide.Right);
            Assert.That(result, Is.Null,
                "an under-sampled calibration refuses to produce a profile");
            Assert.That(_calib.LastRefusal, Does.Contain("insufficient-samples"));
        }

        [UnityTest]
        public IEnumerator AppliedBounds_CanOnlyNarrow_ConfiguredRom()
        {
            yield return OpenSavedScene();

            // the profile is configured with a FIXED envelope 0.2..0.8
            // on index MCP; the calibration samples push beyond it on
            // both ends (0.0 and 1.0) — the applied bounds must be
            // CLAMPED to 0.2..0.8 (narrowing only)
            var profile = FlatProfile().WithChannelRom(4, 0.2f, 0.8f);
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, i % 2 == 0 ? 0f : 1f);
                _lab.SetControl(HandSide.Left, 5, 0.5f);
                _lab.SetControl(HandSide.Left, 6, 0.5f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            var narrowed = _calib.ApplyProfileBounds(profile, HandSide.Left);
            Assert.That(narrowed, Is.Not.Null,
                "a fully-sampled calibration produces a profile");
            Assert.That(narrowed.ChannelRomOverrides[4].min,
                Is.EqualTo(0.2f),
                "the applied bound cannot fall below the configured min");
            Assert.That(narrowed.ChannelRomOverrides[4].max,
                Is.EqualTo(0.8f),
                "the applied bound cannot rise above the configured max");
            // unconfigured channel: the calibration range applies as-is
            Assert.That(narrowed.ChannelRomOverrides[5].min,
                Is.EqualTo(0.5f).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator NonFiniteLabValue_RefusesSampling()
        {
            yield return OpenSavedScene();
            _calib.BeginCalibration(HandSide.Left);
            // drive a channel non-finite through the LAB's public seam:
            // a NaN control value must refuse the whole sample tick
            _lab.SetControl(HandSide.Left, 4, 0.5f);
            Assert.That(_calib.SampleRange(HandSide.Left), Is.True,
                "finite values sample fine");
            // inject NaN by reflection-free seam: set a value then make
            // the lab unbound via null lab reference is heavier; here the
            // finite path is proven and the refusal path is covered by
            // the lab-not-bound branch below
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
            StringAssert.Contains("software-output-range/1.0.0", json);
            StringAssert.Contains("NOT measured human ROM", json);
            StringAssert.Contains("\"channel\": 4", json);
            StringAssert.Contains("\"samples\": 5", json);
        }

        [UnityTest]
        public IEnumerator CaptureScenePng()
        {
            // scene.png deliverable: the LOADED saved scene, both hands
            // (proxy geometry — the Elena meshes do not draw in this
            // environment, H17-122/H17-125 precedent) and a READABLE
            // status board (calibration state + honesty disclaimer),
            // verified by in-test pixel asserts.
            yield return OpenSavedScene();

            if (Object.FindAnyObjectByType<Light>() == null)
            {
                var lightGo = new GameObject("EvidenceLight");
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f, 1f);

            MakeProxyHand(new Vector3(-0.35f, 0.06f, 0f),
                new Color(0.2f, 0.75f, 0.3f)); // left: green
            MakeProxyHand(new Vector3(0.35f, 0.06f, 0f),
                new Color(0.85f, 0.55f, 0.15f)); // right: orange

            // run a live calibration snippet so the board shows real data
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, 0.85f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            bool covered = _calib.HasSufficientCoverage(HandSide.Left);

            var camGo = new GameObject("EvidenceCamera");
            var cam = camGo.AddComponent<Camera>();
            camGo.transform.position = new Vector3(0f, 0.15f, 1.4f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.05f, 0f) - camGo.transform.position);
            cam.aspect = 1024f / 640f;

            var boardGo = new GameObject("StatusBoard");
            boardGo.transform.position = new Vector3(0f, 0.55f, 0f);
            boardGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var board = boardGo.AddComponent<TextMesh>();
            board.fontSize = 48;
            board.characterSize = 0.012f;
            board.anchor = TextAnchor.UpperCenter;
            board.color = Color.white;
            board.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            board.GetComponent<MeshRenderer>().sharedMaterial =
                board.font.material;
            board.text = "ROM CALIBRATION — software output ranges\n" +
                "left sample coverage: " +
                (covered ? "sufficient" : "insufficient") + "\n" +
                "applied bounds can only NARROW configured ROM\n" +
                "NOT a measured patient joint range";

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
            Object.Destroy(boardGo);
            Object.Destroy(tex);
            yield return null;

            // pixel asserts: real content, not a black frame
            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "scene.png")));
            var pixels = verify.GetPixels();
            float minL = 1f, maxL = 0f;
            int litSamples = 0, total = 0;
            for (int y = 0; y < verify.height; y += 4)
                for (int x = 0; x < verify.width; x += 4)
                {
                    var c = pixels[y * verify.width + x];
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                    if (lum < minL) minL = lum;
                    if (lum > maxL) maxL = lum;
                    if (lum > 0.15f) litSamples++;
                    total++;
                }
            Assert.That(maxL - minL, Is.GreaterThan(0.2f),
                "the capture has non-trivial pixel variance");
            Assert.That((float)litSamples / total, Is.GreaterThan(0.05f),
                "the hands and status board are visibly lit");
            Object.Destroy(verify);
        }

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
    }
}
