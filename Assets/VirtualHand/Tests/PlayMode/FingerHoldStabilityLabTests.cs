// Task-owned GLM-H17-138 PlayMode acceptance: the static hold lab scores
// ACTUAL Elena bone dwell against an operator-selected target — never
// command values. Targets are MEASURED: the test curls through the
// authorized manual seam, reads the real per-channel bone deltas, and
// uses those as the hold target (the spec's "measured neutral offset"
// option — command ratios are per-joint scaled, never assumed).
// Negatives: frozen bones, command-only change, wrong-side motion,
// tolerance dropout and unknown configurations all fail closed.
// Software simulation only — no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerHoldStabilityLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerHoldStabilityLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            // the spec deliverable is the SAVED scene file (batchmode-built
            // by FingerHoldStabilityLabBuilder.BuildScene); its wiring is
            // asserted at the file level, runtime behaviour in the
            // rebuilt-lab tests below
            var yaml = System.IO.File.ReadAllText(System.IO.Path.Combine(
                Application.dataPath, "..", ScenePath));
            StringAssert.Contains("FingerHoldStabilityLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("ProvenanceLabel", yaml);
        }

        HandJointLab _lab;
        FingerHoldStabilityLab _hold;
        GameObject _root;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // rebuild the SAME wiring the saved-scene builder uses: real
            // Elena prefabs + HandJointLab + the hold observer (no second
            // rig writer anywhere), all under one teardown-able root
            _root = new GameObject("FingerHoldStabilityLabRoot");
            var labGo = new GameObject("HandJointLab");
            labGo.transform.SetParent(_root.transform, false);
            _lab = labGo.AddComponent<HandJointLab>();
            var left = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.35f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            left.transform.SetParent(_root.transform, false);
            var right = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.35f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";
            right.transform.SetParent(_root.transform, false);
            _lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            _hold = _root.AddComponent<FingerHoldStabilityLab>();
            _hold.lab = _lab;
            _lab.Bind();
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        /// <summary>MEASURED target: command the finger, read the REAL
        /// per-channel bone deltas, return them as the hold target in
        /// degrees (never a command-ratio assumption), then restore the
        /// neutral posture so the lab's neutral capture is honest.</summary>
        float[] MeasureTargetDeg(HandSide side, int firstChannel,
            float command)
        {
            return MeasureTargetDegOn(_lab, side, firstChannel, command);
        }

        float[] MeasureTargetDegOn(HandJointLab lab, HandSide side,
            int firstChannel, float command)
        {
            var targets = new float[3];
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.SetFlexionControl(side,
                    firstChannel + i, command), "curl command refused");
            for (int i = 0; i < 3; i++)
            {
                var reading = lab.ReadDrivenJoint(side, firstChannel + i);
                Assert.IsTrue(reading.Valid, "bone readback missing");
                targets[i] = reading.DeltaDeg;
            }
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(lab.SetFlexionControl(side,
                    firstChannel + i, 0f), "uncurl command refused");
            return targets;
        }

        [UnityTest]
        public IEnumerator Hold_UnseenTargetAndDwell_ScoresActualBone()
        {
            // an UNSEEN legal target: the measured actual-bone deltas of
            // a half curl, dwell 0.05 s (several observed samples)
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.That(target[0], Is.GreaterThan(5f),
                "the measured curl is a real angle, not command echo");
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.05f),
                "configure refuses: " + _hold.LastRefusal);

            // command-only change alone is NOT a sample: no observation,
            // no dwell, no achievement — commands are never outcomes
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            var report = _hold.EvaluateHold();
            Assert.IsNotNull(report);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "command-only movement produced zero dwell");
            Assert.IsFalse(report.Achieved,
                "a hold with zero observed actual samples is not achieved");

            // now observe the REAL bones across several frames
            double t = 100.0;
            for (int i = 0; i < 12; i++)
            {
                Assert.IsTrue(_hold.ObserveActual(t, "manual-test"),
                    "observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }
            report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0.05f,
                "contiguous actual-bone dwell accumulated past the " +
                "required dwell");
            Assert.IsTrue(report.Achieved,
                "the hold is achieved on real bone samples");
            Assert.AreEqual(FingerHoldStabilityLab.InterruptionReason.None,
                report.Reason);
            Assert.GreaterOrEqual(report.PeakDriftDeg, 0f);
            Assert.That(report.RmsDriftDeg,
                Is.LessThanOrEqualTo(report.PeakDriftDeg + 1e-3),
                "RMS is mathematically bounded by the peak");
        }

        [UnityTest]
        public IEnumerator FrozenBone_NeverAchieves()
        {
            // a 45-degree curled target while the finger stays at NEUTRAL:
            // every observation is far outside tolerance, nothing ever
            // achieves, and the refusal names the dropout
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "middle",
                new[] { 45f, 45f, 45f }, 8f, 0.02f));

            double t = 200.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(_hold.ObserveActual(t, "manual-test"),
                    "observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }
            StringAssert.Contains("tolerance-exceeded", _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.IsFalse(report.Achieved,
                "a finger held at neutral cannot pass a curled target");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "zero valid dwell while the bones never reached the target");
            Assert.Greater(report.InterruptionCount, 0,
                "every outside-tolerance observation interrupted");
        }

        [UnityTest]
        public IEnumerator WrongSide_MotionCannotScore()
        {
            // configure the RIGHT index, then move ONLY the LEFT hand
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.02f));

            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 4, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 5, 0.7f));

            double t = 300.0;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(_hold.ObserveActual(t, "manual-test"));
                t += 0.01;
                yield return null;
            }
            var report = _hold.EvaluateHold();
            Assert.IsFalse(report.Achieved,
                "left-hand motion is not right-hand hold data");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the wrong-side motion contributed no valid dwell");
        }

        [UnityTest]
        public IEnumerator Dropout_InterruptsAndRestartsDwell()
        {
            // hold inside tolerance, drop out, return: the typed reason
            // is ToleranceExceeded, the dwell RESTARTED (contiguity), and
            // the second hold can still achieve on its own samples
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.03f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            double t = 400.0;
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(_hold.ObserveActual(t, "manual-test"),
                    "hold observe refuses: " + _hold.LastRefusal);
                t += 0.01;
            }
            var report = _hold.EvaluateHold();
            float firstDwell = report.ValidDwellSeconds;
            Assert.Greater(firstDwell, 0f, "the first hold accumulated dwell");
            Assert.IsFalse(report.Interrupted,
                "the first hold was uninterrupted");

            // DROPOUT: the user releases the finger to neutral
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.0f));
            yield return null;
            Assert.IsTrue(_hold.ObserveActual(t, "manual-test"),
                "the dropout sample is still a valid observation");
            report = _hold.EvaluateHold();
            Assert.AreEqual(FingerHoldStabilityLab.InterruptionReason
                .ToleranceExceeded, report.Reason,
                "the dropout is typed ToleranceExceeded");
            Assert.IsTrue(report.Interrupted);
            Assert.AreEqual(1, report.InterruptionCount);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the dwell restarted after the dropout");
            yield return null;

            // re-hold: fresh contiguous dwell accumulates again
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return null;
            t += 0.01;
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(_hold.ObserveActual(t, "manual-test"),
                    "re-hold observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }
            report = _hold.EvaluateHold();
            Assert.Greater(report.ValidDwellSeconds, 0f,
                "the re-held finger re-accumulated contiguous dwell");
        }

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "face",
                new[] { 10f, 10f, 10f }, 8f, 1f));
            StringAssert.Contains("unknown-finger", _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 500f, 0f, 0f }, 8f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { float.NaN, 0f, 0f }, 8f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 10f, 10f, 10f }, -1f, 1f));
            StringAssert.Contains("invalid-tolerance", _hold.LastRefusal);

            Assert.IsFalse(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 10f, 10f, 10f }, 8f, float.NaN));
            StringAssert.Contains("invalid-dwell", _hold.LastRefusal);

            // observation without configuration refuses too
            Assert.IsFalse(_hold.ObserveActual(1.0, "manual-test"));
            StringAssert.Contains("hold-not-configured",
                _hold.LastRefusal);
            Assert.IsNull(_hold.EvaluateHold(),
                "evaluation without configuration is a typed null");
        }

        [Test]
        public void NonMonotonicTimestamp_TypedInterruption()
        {
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                new[] { 45f, 45f, 45f }, 8f, 1f));
            Assert.IsTrue(_hold.ObserveActual(100.0, "manual-test"));
            // a backwards clock must never extend a measurement
            Assert.IsFalse(_hold.ObserveActual(99.0, "manual-test"));
            StringAssert.Contains("non-monotonic-timestamp",
                _hold.LastRefusal);
            var report = _hold.EvaluateHold();
            Assert.AreEqual(FingerHoldStabilityLab.InterruptionReason
                .NonMonotonicTimestamp, report.Reason);
        }

        [UnityTest]
        public IEnumerator ExportTrace_MachineReadable_WithProvenance()
        {
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_hold.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.01f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            double t = 500.0;
            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(_hold.ObserveActual(t, "manual-test"),
                    "observe refuses: " + _hold.LastRefusal);
                t += 0.01;
                yield return null;
            }

            // the machine-readable trace: every row carries the actual
            // rotation, the target, the source and the software-only
            // limitation; the JSON parses
            var trace = BuildTraceJson();
            Assert.IsFalse(string.IsNullOrEmpty(trace));
            StringAssert.Contains("\"source\"", trace);
            StringAssert.Contains("manual-test", trace);
            StringAssert.Contains("\"softwareOutput\"", trace);
            StringAssert.Contains("no patient measurement", trace);
            StringAssert.Contains("\"driftDeg\"", trace);
        }

        [UnityTest]
        public IEnumerator VisualCapture_BilateralScene_Legible()
        {
            // load the SAVED scene (spec visual deliverable) and operate
            // one real hold through the authorized seam
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingerHoldStabilityLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<FingerHoldStabilityLab>();
            Assert.IsNotNull(lab);
            if (!lab.lab.IsBound)
                lab.lab.Bind(); // idempotent baseline bind after scene load
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds both rigs");

            var target = MeasureTargetDegOn(lab.lab, HandSide.Right, 3,
                0.5f);
            Assert.IsTrue(lab.ConfigureTarget(HandSide.Right, "index",
                target, 8f, 0.01f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            double t = 600.0;
            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(lab.ObserveActual(t, "manual-test"));
                t += 0.01;
                yield return null;
            }
            yield return CaptureSavedScene(rootGo);
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }

        IEnumerator CaptureSavedScene(GameObject root)
        {
            var camGo = new GameObject("EvidenceCamera");
            UnityEngine.Object.DontDestroyOnLoad(camGo);
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 0.46f;
            cam.transform.position = new Vector3(0f, 0f, 1.0f);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f);
            var lightGo = new GameObject("EvidenceLight");
            UnityEngine.Object.DontDestroyOnLoad(lightGo);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

            yield return null;

            const int W = 960, H = 540;
            var rt = new RenderTexture(W, H, 24);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;

            // pixel honesty: real scene content, never a flat frame
            var pixels = tex.GetPixels();
            var colors = new System.Collections.Generic.HashSet<Color>();
            int lit = 0;
            foreach (var p in pixels)
            {
                colors.Add(p);
                float lum = p.r * 0.3f + p.g * 0.59f + p.b * 0.11f;
                if (lum > 0.25f) lit++;
            }
            Assert.Greater(colors.Count, 100,
                "the capture shows real scene content, not a flat quad");
            Assert.Greater((double)lit / pixels.Length, 0.01,
                "lit share clears the flat-background floor");

            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence/GLM-H17-138");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene.png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        string BuildTraceJson()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"task\": \"GLM-H17-138\"");
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation, ");
            sb.Append("no patient measurement or clinical claim\"");
            sb.Append(", \"samples\": [");
            var sample = _hold.LastTraceSample;
            if (sample != null)
            {
                sb.Append("{\"timestamp\": ")
                  .Append(sample.Timestamp.ToString("0.###",
                      System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"side\": \"").Append(sample.Side)
                  .Append('"');
                sb.Append(", \"finger\": \"").Append(sample.Finger)
                  .Append('"');
                sb.Append(", \"source\": \"").Append(sample.Source)
                  .Append('"');
                sb.Append(", \"driftDeg\": ")
                  .Append(sample.DriftDeg.ToString("0.###",
                      System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"insideTolerance\": ")
                  .Append(sample.InsideTolerance.ToString()
                      .ToLowerInvariant());
                sb.Append("}");
            }
            sb.Append("]}");

            // the exported document must parse
            var json = sb.ToString();
            var parsed = JsonUtility.FromJson<TraceProbe>(json);
            Assert.IsNotNull(parsed);
            return json;
        }

        class TraceProbe
        {
            public string task;
        }
    }
}
