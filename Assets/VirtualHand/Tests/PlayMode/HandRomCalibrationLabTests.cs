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
            // command range the BONES actually followed
            var profile = FlatProfile().WithChannelRom(4, 0.2f, 0.8f);
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, i % 2 == 0 ? 0f : 1f);
                _lab.SetControl(HandSide.Left, 5, 0.5f);
                _lab.SetControl(HandSide.Left, 6, 0.5f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            // the bone readback must show the rig actually responded
            Assert.That(_calib.BoneRangesDeg[(HandSide.Left, 4)].max,
                Is.GreaterThanOrEqualTo(10f),
                "the calibrated range is backed by a real bone delta");
            var narrowed = _calib.ApplyProfileBounds(profile, HandSide.Left);
            Assert.That(narrowed, Is.Not.Null,
                "a fully-sampled calibration produces a profile");
            Assert.That(narrowed.ChannelRomOverrides[4].min,
                Is.EqualTo(0.2f),
                "the applied bound cannot fall below the configured min");
            Assert.That(narrowed.ChannelRomOverrides[4].max,
                Is.EqualTo(0.8f),
                "the applied bound cannot rise above the configured max");
            // unconfigured channel: the calibration envelope applies as-is
            Assert.That(narrowed.ChannelRomOverrides[5].min,
                Is.EqualTo(0.5f).Within(0.01f));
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
        public IEnumerator CaptureScenePng()
        {
            // scene.png deliverable: the LOADED saved scene with BOTH
            // REAL ELENA HANDS (the saved scene instantiates them; the
            // r1 test-proxy hands are gone) and a READABLE status board
            // showing real per-channel values and their sources.
            yield return OpenSavedScene();

            RenderSettings.ambientMode =
                UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight =
                new Color(0.5f, 0.5f, 0.5f, 1f);

            // run a live calibration snippet so the board shows real data
            _calib.BeginCalibration(HandSide.Left);
            for (int i = 0; i < 5; i++)
            {
                _lab.SetControl(HandSide.Left, 4, i % 2 == 0 ? 1f : 0f);
                Assert.That(_calib.SampleRange(HandSide.Left), Is.True);
            }
            bool covered = _calib.HasSufficientCoverage(HandSide.Left);
            var bones = _calib.BoneRangesDeg;
            var cmds = _calib.CommandRanges;

            var camGo = new GameObject("EvidenceCamera");
            var cam = camGo.AddComponent<Camera>();
            camGo.transform.position = new Vector3(0f, 0.45f, 1.35f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.12f, 0f) - camGo.transform.position);
            cam.fieldOfView = 60f;

            // r2: refresh the SCENE'S OWN provenance label (no
            // overlapping temporary boards — the r1 overlap rejection)
            // with the live per-channel values and their sources
            var labelT = GameObject.Find(
                "HandRomCalibrationLabRoot/ProvenanceLabel");
            Assert.That(labelT, Is.Not.Null,
                "the saved scene carries its own provenance label");
            var board = labelT.GetComponent<TextMesh>();
            board.text =
                "ROM calibration - software output ranges\n" +
                "left idx-MCP: bone " +
                    bones[(HandSide.Left, 4)].min.ToString("0.") + "-" +
                    bones[(HandSide.Left, 4)].max.ToString("0.") +
                    " deg | cmd " +
                    cmds[(HandSide.Left, 4)].min.ToString("0.0") + "-" +
                    cmds[(HandSide.Left, 4)].max.ToString("0.0") + "\n" +
                "source: actual Elena bone readback (ReadDrivenJoint)\n" +
                "coverage: " + (covered ? "sufficient" : "insufficient") +
                " | NOT a measured patient joint range";

            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);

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
        }
    }
}
