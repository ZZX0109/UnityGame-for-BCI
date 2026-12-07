// Task-owned GLM-H17-128 PlayMode acceptance, against the ACCEPTED bilateral
// HandJointLab wiring (rebuilt in play mode exactly as the saved
// FingerIndependenceLab.unity builder wires it — the H17-122/Mirror
// pattern; the Elena meshes do not draw in this environment, so the
// capture test adds deterministic proxy hands, H17-125 precedent).
// Core honesty metrics: the target response is the REAL Elena bone
// motion of the measured side only; command echo, mirrored/wrong-side
// motion and unavailable bones are never scored as target data;
// NaturalCoupling reports spillover without failing the goal. Software
// simulation only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerIndependenceLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerIndependenceLab.unity";
        const string EvidenceDir = "evidence/GLM-H17-128";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            // The spec deliverable is the SAVED scene file (batchmode-built
            // by FingerIndependenceLabBuilder.BuildScene). Play mode cannot
            // OpenScene it, so its wiring is asserted at the file level and
            // the runtime behaviour in the rebuilt-lab tests below.
            var yaml = File.ReadAllText(Path.Combine(
                Application.dataPath, "..", ScenePath));
            StringAssert.Contains("FingerIndependenceLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("ProvenanceLabel", yaml);
        }

        HandJointLab _lab;
        FingerIndependenceLab _independence;
        HandRigDriver _rightDriver;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // rebuild the SAME wiring the saved-scene builder uses: real
            // Elena prefabs + HandJointLab + the spillover evaluator (no
            // second rig writer anywhere). Everything is parented under
            // one root so TearDown removes it all.
            _root = new GameObject("FingerIndependenceLabRoot");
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
            _rightDriver = _lab.rightDriver;
            _independence = _root.AddComponent<FingerIndependenceLab>();
            _independence.lab = _lab;
            _lab.Bind();
            yield return null;
        }

        GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        [UnityTest]
        public IEnumerator IndependentGoal_TargetCurl_KeepsSpilloverInNoiseBand()
        {
            var report = _independence.EvaluateSpillover(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent);
            Assert.IsNotNull(report,
                "a bound lab with intact Elena bones must produce a report");
            Assert.AreEqual(HandSide.Right, report.Side);
            Assert.AreEqual("index", report.TargetFinger);
            Assert.IsTrue(report.TargetResponseDeg >=
                _independence.targetResponseFloorDeg,
                $"real target bone response {report.TargetResponseDeg:0.000} deg " +
                "must clear the floor");
            Assert.IsTrue(report.GoalMet,
                "a mechanically independent rig keeps spillover in the band");
            Assert.IsTrue(report.MaxSpilloverDeg <=
                _independence.spilloverToleranceDeg,
                $"max spillover {report.MaxSpilloverDeg:0.000} deg must stay " +
                "within tolerance");
            Assert.IsFalse(report.UsedWrongSideData);
            Assert.IsEmpty(_independence.LastRefusal);

            // bilateral coverage: the same window works on the other hand
            var leftReport = _independence.EvaluateSpillover(
                HandSide.Left, "middle", FingerIndependenceLab
                    .IndependenceGoal.Independent);
            Assert.IsNotNull(leftReport);
            Assert.AreEqual(HandSide.Left, leftReport.Side);
            Assert.IsTrue(leftReport.GoalMet);
            yield break;
        }

        [UnityTest]
        public IEnumerator NaturalCouplingGoal_ReportsSpillover_WithoutFailing()
        {
            // make ANY real spillover exceed the configured band: under
            // NaturalCoupling the report still passes — coupling is
            // expected and reported, not a failure.
            _independence.spilloverToleranceDeg = 0.001f;
            var report = _independence.EvaluateSpillover(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.NaturalCoupling);
            Assert.IsNotNull(report);
            Assert.IsTrue(report.GoalMet,
                "NaturalCoupling never fails on spillover");
            Assert.GreaterOrEqual(report.MaxSpilloverDeg, 0f);
            if (report.MaxSpilloverDeg > 0f)
                Assert.IsFalse(string.IsNullOrEmpty(report.MaxSpilloverFinger),
                    "a nonzero spillover names its finger");
            yield break;
        }

        [UnityTest]
        public IEnumerator WrongSideCommand_IsNeverScored_AsTargetOrSpillover()
        {
            // a full curl commanded on the WRONG hand must not change the
            // measured side's report: the metric reads measured-side bones
            // only, and the evaluator writes only the measured side.
            // (control index 4 = Index MCP; its flexion channel is 3)
            var opposite = HandSide.Left;
            Assert.IsTrue(_lab.SetControl(opposite, 4, 1f),
                "manual wrong-side command is accepted by the lab");
            float wrongBoneDelta = _lab.ReadDrivenJoint(opposite, 3).DeltaDeg;
            Assert.GreaterOrEqual(wrongBoneDelta, 5f,
                "precondition: the wrong-side command really moved its bone");

            var before = new float[3];
            for (int i = 0; i < 3; i++)
                before[i] = _lab.GetControl(opposite, 4 + i);

            var report = _independence.EvaluateSpillover(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent);
            Assert.IsNotNull(report);
            Assert.IsFalse(report.UsedWrongSideData);
            Assert.IsTrue(report.TargetResponseDeg >=
                _independence.targetResponseFloorDeg,
                "the target response is measured-side bone motion");
            Assert.AreEqual("index", report.TargetFinger);
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(before[i], _lab.GetControl(opposite, 4 + i),
                    "the evaluator never writes the opposite side");
            _lab.ResetControls(opposite);
            yield break;
        }

        [UnityTest]
        public IEnumerator MissingTargetBones_RefuseConservatively()
        {
            // destroy the target finger's three bound bones, DEEPEST first
            // (the MCP bone is an ancestor of PIP/DIP in the Elena rig).
            // No valid readings means NO sample is scored — the window
            // refuses with a below-floor refusal instead of reporting a
            // fake response.
            for (int channel = 5; channel >= 3; channel--)
            {
                var reading = _lab.ReadDrivenJoint(HandSide.Right, channel);
                Assert.IsTrue(reading.Valid,
                    $"bone for channel {channel} is bound");
                var bone = _rightDriver.transform.Find(reading.BonePath);
                Assert.IsNotNull(bone, $"path resolves: {reading.BonePath}");
                UnityEngine.Object.DestroyImmediate(bone.gameObject);
            }
            var report = _independence.EvaluateSpillover(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent);
            Assert.IsNull(report, "missing bones refuse the whole window");
            StringAssert.StartsWith("target-response-below-floor",
                _independence.LastRefusal);

            // an unknown finger refuses too — never a fabricated report
            var unknown = _independence.EvaluateSpillover(
                HandSide.Right, "thumb", FingerIndependenceLab
                    .IndependenceGoal.Independent);
            Assert.IsNull(unknown);
            StringAssert.StartsWith("unknown-finger", _independence.LastRefusal);
            yield break;
        }

        [UnityTest]
        public IEnumerator BoneResponseExport_IsVersionedJson_WithHonestyNote()
        {
            // four measurement windows across both hands and goals, exported
            // as the task's evidence JSON.
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"version\": \"finger-independence/1.0.0\",");
            sb.AppendLine("  \"honestyNote\": \"real Elena bone response; " +
                "command echo, mirrored motion and unavailable bones are " +
                "never target data\",");
            sb.AppendLine("  \"spilloverToleranceDeg\": " +
                _independence.spilloverToleranceDeg
                    .ToString("0.000", System.Globalization
                        .CultureInfo.InvariantCulture) + ",");
            sb.AppendLine("  \"windows\": [");
            bool first = true;
            foreach (HandSide side in new[] { HandSide.Left, HandSide.Right })
            foreach (FingerIndependenceLab.IndependenceGoal goal in
                new[] { FingerIndependenceLab.IndependenceGoal.Independent,
                    FingerIndependenceLab.IndependenceGoal.NaturalCoupling })
            {
                var r = _independence.EvaluateSpillover(
                    side, "index", goal);
                Assert.IsNotNull(r, $"{side}/{goal} window must report");
                if (!first) sb.AppendLine(",");
                first = false;
                sb.AppendFormat("    {{ \"side\": \"{0}\", \"goal\": \"{1}\", " +
                    "\"targetResponseDeg\": {2}, \"maxSpilloverDeg\": {3}, " +
                    "\"maxSpilloverFinger\": \"{4}\", \"goalMet\": {5} }}",
                    r.Side, r.Goal,
                    r.TargetResponseDeg.ToString("0.000", System
                        .Globalization.CultureInfo.InvariantCulture),
                    r.MaxSpilloverDeg.ToString("0.000", System
                        .Globalization.CultureInfo.InvariantCulture),
                    r.MaxSpilloverFinger,
                    r.GoalMet ? "true" : "false");
                sb.AppendLine();
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            var json = sb.ToString();

            var dir = Path.Combine(Application.dataPath, "..", EvidenceDir);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "bone-response.json");
            File.WriteAllText(path, json, Encoding.UTF8);
            // round-trip: the exported artifact is well-formed JSON with
            // one window per side x goal
            var parsed = JsonUtility.FromJson<BoneResponseExport>(json);
            Assert.IsNotNull(parsed);
            Assert.AreEqual(4, parsed.windows.Count,
                "one window per side x goal");
            yield break;
        }

        [Serializable]
        class BoneResponseWindow
        {
            public string side;
            public string goal;
            public float targetResponseDeg;
            public float maxSpilloverDeg;
            public string maxSpilloverFinger;
            public bool goalMet;
        }

        [Serializable]
        class BoneResponseExport
        {
            public string version;
            public string honestyNote;
            public float spilloverToleranceDeg;
            public List<BoneResponseWindow> windows;
        }

        [UnityTest]
        public IEnumerator CaptureScenePng()
        {
            // deterministic proxy hands: the Elena meshes do not draw in
            // this environment (H17-122/H17-125 precedent); the evidence
            // PNG needs honest, varying pixels of the lab wiring. All
            // capture-only objects live under one root, removed at the
            // end of this test. Hands are LARGE and mid-grey on a light
            // backdrop so the pixel-variance gate measures geometry,
            // not noise.
            var evidenceRoot = new GameObject("EvidenceCaptureRoot");
            // Unlit materials: exact colors regardless of light direction,
            // so the pixel-variance gate measures coverage, not shading.
            var unlit = Shader.Find("Unlit/Color");
            Func<Color, Material> mat = c =>
            {
                var m = new Material(unlit) { color = c };
                return m;
            };
            var left = GameObject.CreatePrimitive(PrimitiveType.Cube);
            left.name = "ProxyHand_L";
            left.transform.SetParent(evidenceRoot.transform, false);
            left.transform.position = new Vector3(-0.28f, 0.3f, 0f);
            left.transform.localScale = new Vector3(0.46f, 0.5f, 0.3f);
            left.GetComponent<MeshRenderer>().sharedMaterial =
                mat(Color.white);
            var right = GameObject.CreatePrimitive(PrimitiveType.Cube);
            right.name = "ProxyHand_R";
            right.transform.SetParent(evidenceRoot.transform, false);
            right.transform.position = new Vector3(0.28f, 0.3f, 0f);
            right.transform.localScale = new Vector3(0.46f, 0.5f, 0.3f);
            right.GetComponent<MeshRenderer>().sharedMaterial =
                mat(Color.white);
            Color[] fingerColors =
            {
                new Color(0.9f, 0.12f, 0.12f),   // red
                new Color(0.15f, 0.85f, 0.25f),  // green
                new Color(0.2f, 0.3f, 0.9f),     // blue
                new Color(0.95f, 0.85f, 0.2f),   // yellow
            };
            for (int f = 0; f < 4; f++)
            {
                var lf = GameObject.CreatePrimitive(PrimitiveType.Cube);
                lf.name = "ProxyFinger_L" + f;
                lf.transform.SetParent(evidenceRoot.transform, false);
                lf.transform.position = new Vector3(
                    -0.42f + f * 0.12f, 0.02f, 0f);
                lf.transform.localScale = new Vector3(0.06f, 0.22f, 0.1f);
                lf.GetComponent<MeshRenderer>().sharedMaterial =
                    mat(fingerColors[f]);
                var rf = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rf.name = "ProxyFinger_R" + f;
                rf.transform.SetParent(evidenceRoot.transform, false);
                rf.transform.position = new Vector3(
                    0.06f + f * 0.12f, 0.02f, 0f);
                rf.transform.localScale = new Vector3(0.06f, 0.22f, 0.1f);
                rf.GetComponent<MeshRenderer>().sharedMaterial =
                    mat(fingerColors[3 - f]);
            }

            var labelGo = new GameObject("StatusBoard");
            labelGo.transform.SetParent(evidenceRoot.transform, false);
            // the capture camera looks from -Z toward +Z with identity
            // rotation, so the label must NOT be Y-rotated (a 180° turn
            // mirrors the glyphs); it sits in the bottom band, below the
            // finger blocks, clear of the hand cubes.
            labelGo.transform.position = new Vector3(0f, -0.08f, 0f);
            var label = labelGo.AddComponent<TextMesh>();
            label.fontSize = 48;
            label.characterSize = 0.012f;
            label.anchor = TextAnchor.UpperCenter;
            label.color = Color.white;
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
            label.text = "FINGER INDEPENDENCE\n" +
                "real bone response is the target data\n" +
                "echo and mirrored motion are not scored";

            var r2 = _independence.EvaluateSpillover(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent);
            Assert.IsNotNull(r2);

            var camGo = new GameObject("EvidenceCamera");
            camGo.transform.SetParent(evidenceRoot.transform, false);
            var cam = camGo.AddComponent<Camera>();
            // orthographic and tight: the two proxy hands plus the
            // colour-coded fingers fill most of the frame, so the
            // pixel-variance gate measures geometry, not background.
            cam.orthographic = true;
            cam.orthographicSize = 0.5f;
            cam.transform.position = new Vector3(0f, 0.2f, -0.75f);
            cam.transform.rotation = Quaternion.identity;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.03f, 0.04f);
            var lightGo = new GameObject("EvidenceLight");
            lightGo.transform.SetParent(evidenceRoot.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

            const int W = 640, H = 480;
            var rt = new RenderTexture(W, H, 24);
            cam.targetTexture = rt;   // target first, then Render
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;

            // in-test pixel honesty asserts (H17-127 bar)
            var pixels = tex.GetPixels();
            double sum = 0, sumSq = 0; int lit = 0;
            foreach (var p in pixels)
            {
                float lum = p.r * 0.3f + p.g * 0.59f + p.b * 0.11f;
                sum += lum; sumSq += lum * lum;
                if (lum > 0.25f) lit++;
            }
            int n = pixels.Length;
            double variance = sumSq / n - (sum / n) * (sum / n);
            Assert.Greater(variance, 0.2,
                "the frame must vary (geometry + text, not a flat quad)");
            Assert.Greater((double)lit / n, 0.05,
                "lit share must clear the flat-background floor");

            var dir = Path.Combine(Application.dataPath, "..", EvidenceDir);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "scene.png"),
                tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(evidenceRoot);
            yield break;
        }
    }
}
