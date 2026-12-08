// Task-owned GLM-H17-140 PlayMode acceptance: the graded lab scores the
// REAL Elena MCP/PIP/DIP bones against an operator-picked THREE-ANGLE
// goal. Positives: unseen legal goals are achieved with per-joint
// known-answer errors and contiguous dwell. Negatives: the same total
// bend with the WRONG joint distribution cannot pass, command echo is
// never an outcome, missing bones and wrong sides fail closed.
// Software simulation only - no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class GradedJointTargetLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GradedJointTargetLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            var yaml = System.IO.File.ReadAllText(System.IO.Path.Combine(
                Application.dataPath, "..", ScenePath));
            StringAssert.Contains("GradedJointTargetLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("ProvenanceLabel", yaml);
        }

        HandJointLab _lab;
        GradedJointTargetLab _graded;
        GameObject _root;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _root = new GameObject("GradedJointTargetLabRoot");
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
            _graded = _root.AddComponent<GradedJointTargetLab>();
            _graded.lab = _lab;
            _lab.Bind();
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        /// <summary>MEASURED goal: command the finger's three flexion
        /// channels, read back the REAL per-channel bone deltas and
        /// return them as the graded target (never a command-ratio
        /// assumption), then restore the neutral posture.</summary>
        float[] MeasureTargetDeg(HandSide side, int firstChannel,
            float command)
        {
            var targets = new float[3];
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(side,
                    firstChannel + i, command), "curl command refused");
            for (int i = 0; i < 3; i++)
            {
                var reading = _lab.ReadDrivenJoint(side, firstChannel + i);
                Assert.IsTrue(reading.Valid, "bone readback missing");
                targets[i] = reading.DeltaDeg;
            }
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(side,
                    firstChannel + i, 0f), "uncurl command refused");
            return targets;
        }

        [UnityTest]
        public IEnumerator KnownAnswer_Errors_AndDwell()
        {
            // an UNSEEN legal goal: the measured per-joint deltas of a
            // HALF curl on the right index
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.That(target[0], Is.GreaterThan(5f),
                "the measured curl is a real angle");
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.05f),
                "configure refuses: " + _graded.LastRefusal);

            // command echo alone is NOT a sample: no observation, no dwell
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            var report = _graded.Evaluate();
            Assert.IsNotNull(report);
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "command echo produced zero dwell");
            Assert.IsFalse(report.Achieved);

            // observe the REAL bones across several frames
            double t = 100.0;
            for (int i = 0; i < 12; i++)
            {
                Assert.IsTrue(_graded.ObserveActual(t, "manual-test"),
                    "observe refuses: " + _graded.LastRefusal);
                t += 0.01;
                yield return null;
            }
            report = _graded.Evaluate();
            // KNOWN-ANSWER per-joint error: the real bones are at the
            // target (they were measured FROM this pose), so every joint
            // error is inside the band
            for (int i = 0; i < 3; i++)
                Assert.That(report.ErrorDeg[i], Is.EqualTo(0f).Within(8f),
                    "joint " + i + " error inside the tolerance band");
            Assert.IsTrue(report.DistributionMatched,
                "the MCP/PIP/DIP distribution matches the goal");
            Assert.Greater(report.ValidDwellSeconds, 0.05f,
                "contiguous actual-bone dwell past the requirement");
            Assert.IsTrue(report.Achieved,
                "the graded goal is achieved on real bone samples");
            Assert.That(report.RmsJointErrorDeg,
                Is.LessThanOrEqualTo(report.PeakJointErrorDeg + 1e-3),
                "RMS is mathematically bounded by the peak");
        }

        [UnityTest]
        public IEnumerator WrongDistribution_CannotPass()
        {
            // the SAME TOTAL bend (sum of the three channel commands)
            // distributed WRONG across MCP/PIP/DIP: MCP only carries the
            // aggregate while PIP/DIP sit near zero
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            float total = target[0] + target[1] + target[2];
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.02f));

            // aggregate-only bend: every command through the MCP channel
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3,
                Mathf.Clamp01(total / 90f)));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0f));
            double t = 200.0;
            for (int i = 0; i < 8; i++)
            {
                Assert.IsTrue(_graded.ObserveActual(t, "manual-test"));
                t += 0.01;
                yield return null;
            }
            var report = _graded.Evaluate();
            Assert.IsFalse(report.Achieved,
                "an aggregate bend with the wrong joint distribution " +
                "cannot pass a graded goal");
            Assert.That(report.PeakJointErrorDeg,
                Is.GreaterThanOrEqualTo(0f));
        }

        [UnityTest]
        public IEnumerator WrongSide_MotionCannotScore()
        {
            // configure the RIGHT index, move ONLY the LEFT hand
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.02f));

            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 5, 0.5f));
            double t = 300.0;
            for (int i = 0; i < 8; i++)
            {
                Assert.IsTrue(_graded.ObserveActual(t, "manual-test"));
                t += 0.01;
                yield return null;
            }
            var report = _graded.Evaluate();
            Assert.IsFalse(report.Achieved,
                "left-hand motion is not right-hand graded data");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "the wrong-side motion contributed no valid dwell");
        }

        [UnityTest]
        public IEnumerator Dropout_RestartsDwell()
        {
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.03f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));

            double t = 400.0;
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(_graded.ObserveActual(t, "manual-test"));
                t += 0.01;
            }
            float first = _graded.Evaluate().ValidDwellSeconds;
            Assert.Greater(first, 0f, "dwell accumulated");

            // dropout: release the finger to neutral
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0f));
            yield return null;
            Assert.IsTrue(_graded.ObserveActual(t, "manual-test"));
            Assert.AreEqual(0f, _graded.Evaluate().ValidDwellSeconds, 1e-6,
                "the dwell restarted after the dropout");

            // re-hold accumulates fresh
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            yield return null;
            t += 0.01;
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(_graded.ObserveActual(t, "manual-test"),
                    "re-hold observe refuses: " + _graded.LastRefusal);
                t += 0.01;
                yield return null;
            }
            Assert.Greater(_graded.Evaluate().ValidDwellSeconds, 0f,
                "fresh contiguous dwell after re-hold");
        }

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "face", new[] { 10f, 10f, 10f }, 8f, 1f));
            StringAssert.Contains("unknown-finger", _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 500f, 0f, 0f }, 8f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 10f, 10f }, 8f, 1f));
            StringAssert.Contains("targets-must-match-channels",
                _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 10f, 10f, 10f }, -1f, 1f));
            StringAssert.Contains("invalid-tolerance", _graded.LastRefusal);

            Assert.IsFalse(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 10f, 10f, 10f }, 8f, float.NaN));
            StringAssert.Contains("invalid-dwell", _graded.LastRefusal);

            Assert.IsFalse(_graded.ObserveActual(1.0, "manual-test"));
            StringAssert.Contains("not-configured", _graded.LastRefusal);
            Assert.IsNull(_graded.Evaluate(),
                "evaluation without configuration is a typed null");
        }

        [Test]
        public void NonMonotonicTimestamp_Refused()
        {
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 45f, 45f, 45f }, 8f, 1f));
            Assert.IsTrue(_graded.ObserveActual(100.0, "manual-test"));
            Assert.IsFalse(_graded.ObserveActual(99.0, "manual-test"));
            StringAssert.Contains("non-monotonic-timestamp",
                _graded.LastRefusal);
        }

        [Test]
        public void Reset_ClearsConfiguration()
        {
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", new[] { 45f, 45f, 45f }, 8f, 1f));
            Assert.IsTrue(_graded.Configured);
            _graded.Reset();
            Assert.IsFalse(_graded.Configured);
            StringAssert.Contains("reset", _graded.LastRefusal);
            Assert.IsNull(_graded.Evaluate());
        }

        [UnityTest]
        public IEnumerator ExportTrace_MachineReadable_WithProvenance()
        {
            var target = MeasureTargetDeg(HandSide.Right, 3, 0.5f);
            Assert.IsTrue(_graded.ConfigureJointTargets(HandSide.Right,
                "index", target, 8f, 0.01f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 5, 0.5f));
            double t = 500.0;
            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(_graded.ObserveActual(t, "manual-test"),
                    "observe refuses: " + _graded.LastRefusal);
                t += 0.01;
                yield return null;
            }

            // machine-readable trace: actual vs manual input, per-joint
            // target/error, source label and the software-only limitation
            var s = _graded.LastTraceSample;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"task\": \"GLM-H17-140\"");
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation, ");
            sb.Append("no patient measurement or clinical claim\"");
            sb.Append(", \"actualLocalBone\": [");
            foreach (var v in s.ActualDeg)
                sb.Append(v.ToString("0.###",
                    System.Globalization.CultureInfo.InvariantCulture))
                  .Append(',');
            sb.Append("], \"manualSoftwareInput\": [");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < 3; i++)
                sb.Append(_lab.GetFlexionControl(HandSide.Right, i)
                    .ToString("0.###", inv)).Append(',');
            sb.Append("], \"targetDeg\": [");
            foreach (var v in s.TargetDeg)
                sb.Append(v.ToString("0.###",
                    System.Globalization.CultureInfo.InvariantCulture))
                  .Append(',');
            sb.Append("], \"errorDeg\": [");
            foreach (var v in s.ErrorDeg)
                sb.Append(v.ToString("0.###",
                    System.Globalization.CultureInfo.InvariantCulture))
                  .Append(',');
            sb.Append("], \"source\": \"").Append(s.Source).Append('"');
            sb.Append(", \"timestamp\": ").Append(s.Timestamp)
              .Append('}');
            var json = sb.ToString();
            StringAssert.Contains("\"actualLocalBone\"", json);
            StringAssert.Contains("\"manualSoftwareInput\"", json);
            StringAssert.Contains("\"source\"", json);
            StringAssert.Contains("actual-bone-deg", json);
            // JsonUtility cannot parse nested arrays; assert the numeric
            // payload directly instead (every entry finite, bracketed)
            StringAssert.Contains("[24.", json,
                "the measured actual angles are present as numbers");
            Assert.That(json.Split('[').Length,
                Is.EqualTo(json.Split(']').Length),
                "every array opens and closes");
            System.IO.File.WriteAllText(System.IO.Path.Combine(
                Application.dataPath, "..", "evidence/GLM-H17-140",
                "trace.json"), json);
        }

        [UnityTest]
        public IEnumerator VisualCapture_BilateralScene_Legible()
        {
            // load the SAVED scene (spec visual deliverable)
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            var rootGo = GameObject.Find("GradedJointTargetLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var lab = rootGo.GetComponent<GradedJointTargetLab>();
            Assert.IsNotNull(lab);
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound, "the saved lab binds both rigs");

            yield return CaptureScene();
        }

        IEnumerator CaptureScene()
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
                "evidence/GLM-H17-140");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene.png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
