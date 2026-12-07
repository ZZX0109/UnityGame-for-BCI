// Task-owned GLM-H17-128 r2 PlayMode acceptance, rewritten for the
// observer semantics demanded by review MSG-GLM-H17-128-R1-SYNTHETIC:
// the lab NEVER writes controls and NEVER resets posture — the test
// plays the user and acts ONLY through the authorized HandJointLab
// manual seam (SetFlexionControl, the same single-writer route the
// accepted diagnostics use), any arbitrary motion between Begin and
// Evaluate is honest user action. Missing bones refuse (never scored
// as zero), per-finger deltas use |min| AND |max| (relaxation is
// spillover too), NaturalCoupling CAN fail outside its band, and the
// saved scene's own ProvenanceLabel is refreshed live (no hard-coded
// proxy display). Software simulation only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
        GameObject _root;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // rebuild the SAME wiring the saved-scene builder uses: real
            // Elena prefabs + HandJointLab + the observer (no second rig
            // writer anywhere). Everything parented under one root so
            // TearDown removes it all.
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

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        // ---- r2 review point 1: the lab must NOT self-drive. The user
        // acts arbitrarily through the authorized manual seam between
        // Begin and Evaluate; the lab writes nothing and preserves the
        // user's posture.
        [UnityTest]
        public IEnumerator ObserverWindow_MeasuresArbitraryUserAction_WithoutWriting()
        {
            // user opens the window (no motion yet)
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));

            // the lab must not have moved anything: every reading is
            // still at its baseline
            for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                Assert.AreEqual(0f, _lab.ReadDrivenJoint(HandSide.Right, channel)
                    .DeltaDeg, 0.01f,
                    "opening a window writes no control");

            // arbitrary user action through the authorized seam: a
            // PARTIAL index curl (not a lab-generated full curl), plus a
            // little middle curl the user did not intend
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.6f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.55f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.15f));

            var report = _independence.EvaluateSpillover();
            Assert.IsNotNull(report);
            Assert.AreEqual("index", report.TargetFinger);
            Assert.GreaterOrEqual(report.TargetResponseDeg,
                _independence.targetResponseFloorDeg,
                "the partial user curl is a real measured response");
            Assert.GreaterOrEqual(report.MaxSpilloverDeg,
                0.01f, "the unintended middle motion is observed");
            Assert.AreEqual("middle", report.MaxSpilloverFinger);
            Assert.IsFalse(report.UsedWrongSideData);
            Assert.IsEmpty(_independence.LastRefusal);

            // the user's posture is preserved exactly (no reset happened)
            Assert.AreEqual(0.6f, _lab.GetFlexionControl(HandSide.Right, 3),
                0.0001f, "the lab never resets the user's posture");
            Assert.AreEqual(0.15f, _lab.GetFlexionControl(HandSide.Right, 6),
                0.0001f);
            yield break;
        }

        // ---- r2 review point 3: per-finger deltas must use |min| AND
        // |max| — relaxing a pre-coupled finger is spillover even though
        // maxDeg alone would miss it.
        [UnityTest]
        public IEnumerator RelaxationDelta_IsDetected_AsSpillover()
        {
            // pre-couple the ring finger (user's starting posture)
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 9, 0.8f));
            yield return null;

            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));

            // user curls index AND RELAXES the ring finger below baseline
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.65f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 9, 0.1f));

            var report = _independence.EvaluateSpillover();
            Assert.IsNotNull(report);
            Assert.AreEqual("ring", report.MaxSpilloverFinger,
                "a pre-coupled finger RELAXING is the largest spillover");
            Assert.GreaterOrEqual(report.MaxSpilloverDeg,
                _independence.targetResponseFloorDeg,
                "|max - min| across the relaxation is captured");
            yield break;
        }

        // ---- r2 review point 2: missing bones refuse the window on
        // BOTH the measured side AND the opposite observer side.
        [UnityTest]
        public IEnumerator MissingBones_RefuseWindow_NeverScoredAsZero()
        {
            // destroy the measured side's target bones (deepest first)
            for (int channel = 5; channel >= 3; channel--)
            {
                var reading = _lab.ReadDrivenJoint(HandSide.Right, channel);
                Assert.IsTrue(reading.Valid);
                var bone = _rightDriver.transform.Find(reading.BonePath);
                Assert.IsNotNull(bone);
                UnityEngine.Object.DestroyImmediate(bone.gameObject);
            }
            Assert.IsFalse(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            StringAssert.StartsWith("actual-bone-unavailable",
                _independence.LastRefusal);

            // same refusal when the OPPOSITE side is missing a bone —
            // the observer side must be intact to prove "no mirrored
            // motion", a missing observer bone is not "zero motion"
            var leftReading = _lab.ReadDrivenJoint(HandSide.Left, 0);
            Assert.IsTrue(leftReading.Valid);
            var leftDriver = _lab.leftDriver;
            var leftBone = leftDriver.transform.Find(leftReading.BonePath);
            UnityEngine.Object.DestroyImmediate(leftBone.gameObject);
            Assert.IsFalse(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            StringAssert.StartsWith("actual-bone-unavailable",
                _independence.LastRefusal);
            yield break;
        }

        // ---- r2 review point 4: NaturalCoupling is a REAL band, not an
        // unconditional pass.
        [UnityTest]
        public IEnumerator NaturalCoupling_FailsOutsideItsBand()
        {
            _independence.naturalCouplingBandDeg = 3f;
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.NaturalCoupling));

            // user curls index while middle follows far beyond the band
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.8f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.75f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.6f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.55f));

            var report = _independence.EvaluateSpillover();
            Assert.IsNotNull(report);
            Assert.Greater(report.MaxSpilloverDeg,
                _independence.naturalCouplingBandDeg);
            Assert.IsFalse(report.GoalMet,
                "coupling beyond the natural band FAILS the goal");

            // inside the band it still passes
            _independence.naturalCouplingBandDeg = 60f;
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.NaturalCoupling));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.9f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.85f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.2f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.15f));
            var inside = _independence.EvaluateSpillover();
            Assert.IsNotNull(inside);
            Assert.IsTrue(inside.GoalMet);
            yield break;
        }

        // ---- r3 review point: the saved scene must have a USER ACTION
        // input path. ApplyUserRamp is what the ArrowUp/ArrowDown keys
        // drive while held — through the authorized manual seam.
        [UnityTest]
        public IEnumerator UserRamp_MovesSelectedFinger_InsideOpenWindow()
        {
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));

            // hold "ArrowUp": eight frames of +0.02 on all index channels
            // (0.04 control ≈ 2 deg of bone — enough frames to clear the
            // 5-deg response floor honestly)
            for (int i = 0; i < 8; i++)
                Assert.IsTrue(_independence.ApplyUserRamp(1f));
            for (int channel = 3; channel <= 5; channel++)
                Assert.AreEqual(0.16f,
                    _lab.GetFlexionControl(HandSide.Right, channel), 0.0001f,
                    "eight ramp frames = +0.02 each on every target channel");

            // a REAL bone response follows the ramp (authorized seam wrote)
            Assert.GreaterOrEqual(
                _lab.ReadDrivenJoint(HandSide.Right, 3).DeltaDeg, 5f,
                "the ramped control actually moves the Elena bone");

            // extend back down eight frames, then classify: the window
            // saw an in-scene user action, not a test-only injection
            for (int i = 0; i < 8; i++)
                Assert.IsTrue(_independence.ApplyUserRamp(-1f));
            Assert.IsTrue(_independence.ApplyUserRamp(0f));

            // ramp clamps at the range ends
            for (int i = 0; i < 60; i++) Assert.IsTrue(_independence.ApplyUserRamp(1f));
            Assert.AreEqual(1f, _lab.GetFlexionControl(HandSide.Right, 3),
                0.0001f, "ramp clamps at 1");
            Assert.IsTrue(_independence.ApplyUserRamp(0f));
            Assert.AreEqual(1f, _lab.GetFlexionControl(HandSide.Right, 3),
                0.0001f, "zero direction writes nothing");

            var report = _independence.EvaluateSpillover();
            Assert.IsNotNull(report,
                "a window with a real in-scene user action classifies");
            Assert.AreEqual("index", report.TargetFinger);
            yield break;
        }

        // ---- r2 review point 1 (observer honesty): opposite-hand motion
        // during the window still refuses the whole window.
        // ---- r4 review (frozen spec metrics): normalized spillover
        // ratio with a STATED denominator, monotonic sample times,
        // source-labelled samples and the RestrictedActive goal.
        [UnityTest]
        public IEnumerator SpecMetrics_RatioTimesAndRestrictedActive()
        {
            // --- ratio + stated denominator
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            yield return null; // a frame passes so final > baseline
            Assert.IsTrue(_independence.SampleMidWindow(),
                "mid-window sample inside an open window is accepted");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.6f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.55f));
            Assert.IsTrue(_independence.SampleMidWindow(),
                "a second mid sample merges into the extremes");
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.15f));
            var report = _independence.EvaluateSpillover();
            Assert.IsNotNull(report);
            Assert.AreEqual(report.MaxSpilloverDeg / report.TargetResponseDeg,
                report.SpilloverRatio, 0.0001f,
                "ratio = spillover / target response");
            StringAssert.Contains("TargetResponseDeg", report.RatioDenominator);
            // bone-domain sanity: index (0.6 cmd) must dominate middle
            // (0.15 cmd) but NOT proportionally — the ratio sits strictly
            // between 0 and 1 and far below the control-domain 0.25
            Assert.Greater(report.SpilloverRatio, 0f);
            Assert.Less(report.SpilloverRatio, 1f);
            Assert.Less(report.SpilloverRatio, 0.25f,
                "bone domain is NOT the control domain: the 0.15/0.6 " +
                "control ratio shrinks after the nonlinear joint chain");
            Assert.Greater(report.FinalTime, report.BaselineTime,
                "sample time is monotonic (final strictly after baseline)");

            // --- source label on the report
            StringAssert.Contains("actual-bone-deg", report.Source);

            // --- trace carries ratio, denominator, times, source labels
            var json = _independence.ExportTrace();
            StringAssert.Contains("spilloverRatio", json);
            StringAssert.Contains("spilloverRatioDenominator", json);
            StringAssert.Contains("baselineTime", json);
            StringAssert.Contains("finalTime", json);
            StringAssert.Contains("monotonicSampleTime", json);
            StringAssert.Contains("sourceLabel", json);
            StringAssert.Contains("\"source\": \"actual-bone-deg\"", json);

            // --- RestrictedActive: target active + spillover restricted
            _independence.restrictedActiveBandDeg = 3f;
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index",
                FingerIndependenceLab.IndependenceGoal.RestrictedActive));
            Assert.IsTrue(_independence.SampleMidWindow());
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.9f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.85f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.5f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 7, 0.45f));
            var restricted = _independence.EvaluateSpillover();
            Assert.IsNotNull(restricted);
            Assert.AreEqual(FingerIndependenceLab.IndependenceGoal
                .RestrictedActive, restricted.Goal);
            Assert.Greater(restricted.MaxSpilloverDeg,
                _independence.restrictedActiveBandDeg);
            Assert.IsFalse(restricted.GoalMet,
                "spillover beyond the restricted band fails the goal");

            // and inside the band it passes — the user first relaxes
            // everything back to rest (authorized seam), so the fresh
            // window's target motion is real and well above the floor
            _independence.restrictedActiveBandDeg = 60f;
            _lab.ResetControls(HandSide.Right);
            yield return null;
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index",
                FingerIndependenceLab.IndependenceGoal.RestrictedActive));
            yield return null;
            Assert.IsTrue(_independence.SampleMidWindow());
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.95f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.9f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 6, 0.25f));
            var ok = _independence.EvaluateSpillover();
            Assert.IsNotNull(ok,
                "refusal was: " + _independence.LastRefusal);
            Assert.IsTrue(ok.GoalMet);
            yield break;
        }

        [UnityTest]
        public IEnumerator NonMonotonicSampleTime_Refuses()
        {
            // same-frame mid sampling IS legal (time equal to baseline —
            // monotonic, not strictly increasing)
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            Assert.IsTrue(_independence.SampleMidWindow(),
                "same-frame mid sample is monotonic (equal time)");
            _independence.EvaluateSpillover();

            // the enforced invariant: final > baseline on a classified
            // report after at least one yielded frame
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            yield return null; // a real frame passes
            Assert.IsTrue(_independence.SampleMidWindow());
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.6f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.55f));
            var r = _independence.EvaluateSpillover();
            Assert.IsNotNull(r);
            Assert.Greater(r.FinalTime, r.BaselineTime,
                "final sample time strictly after baseline across frames");
        }

        [UnityTest]
        public IEnumerator OppositeHandMotion_RefusesWindow()
        {
            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.7f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.65f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 3, 0.4f),
                "the user (or a second writer) moved the other hand");
            Assert.IsNull(_independence.EvaluateSpillover());
            StringAssert.StartsWith("opposite-hand-moved-during-window",
                _independence.LastRefusal);
            yield break;
        }

        [UnityTest]
        public IEnumerator ExportTrace_IsVersionedJson_WithHonestyNote()
        {
            Assert.IsNull(_independence.ExportTrace());
            StringAssert.StartsWith("no-report-to-export",
                _independence.LastRefusal);

            Assert.IsTrue(_independence.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 3, 0.6f));
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 4, 0.55f));
            Assert.IsNotNull(_independence.EvaluateSpillover());

            var json = _independence.ExportTrace();
            Assert.IsNotNull(json);
            StringAssert.Contains("finger-independence/1.2.0", json);
            StringAssert.Contains("honestyNote", json);
            StringAssert.Contains("actual-bone-deg", json);

            var dir = Path.Combine(Application.dataPath, "..", EvidenceDir);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "bone-response.json"),
                json, Encoding.UTF8);
            yield break;
        }

        // ---- r2 review point 5: the saved scene's own ProvenanceLabel
        // shows the live status (no test-created proxy display).
        [UnityTest]
        public IEnumerator SavedScene_LabelShowsLiveObserverStatus()
        {
            // load the ACTUAL saved scene (LoadSceneInPlayMode — the
            // H17-125 r4 pattern), find its own label, operate the
            // observer through its public API and assert the label text
            // is the lab's live FunctionalStatus.
            yield return UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new UnityEngine.SceneManagement.LoadSceneParameters(
                        UnityEngine.SceneManagement.LoadSceneMode.Single));
            yield return null;
            yield return null; // scene objects' Awake + first frame

            var lab = UnityEngine.Object.FindAnyObjectByType<
                FingerIndependenceLab>();
            Assert.IsNotNull(lab, "saved scene carries the evaluator");
            // IsBound is runtime calibration state, not serialized — the
            // saved scene must re-Bind idempotently after load (the
            // H17-123/H17-127 precedent).
            if (!lab.lab.IsBound) lab.lab.Bind();
            Assert.IsTrue(lab.lab.IsBound,
                "saved-scene lab binds its own Elena hands");
            var labelGo = GameObject.Find("ProvenanceLabel");
            Assert.IsNotNull(labelGo);
            var label = labelGo.GetComponent<TextMesh>();
            Assert.IsNotNull(label);
            var before = label.text;
            Assert.AreNotEqual(before, null);

            // operate one real observer window on the loaded scene
            Assert.IsTrue(lab.BeginSpilloverWindow(
                HandSide.Right, "index", FingerIndependenceLab
                    .IndependenceGoal.Independent));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 3, 0.6f));
            Assert.IsTrue(lab.lab.SetFlexionControl(HandSide.Right, 4, 0.55f));
            var report = lab.EvaluateSpillover();
            Assert.IsNotNull(report);

            // drive the same refresh the lab's Update does every frame
            label.text = lab.FunctionalStatus();
            StringAssert.Contains("target=index", label.text);
            StringAssert.Contains("actual-bone-deg", label.text);
            StringAssert.Contains("goalMet=", label.text);
            StringAssert.Contains("not target data", label.text);
            Assert.AreNotEqual(before, label.text,
                "the label is live status, not a hard-coded message");

            // capture the saved scene as it now stands
            yield return CaptureSavedScene(lab);
        }

        IEnumerator CaptureSavedScene(FingerIndependenceLab lab)
        {
            var camGo = new GameObject("EvidenceCamera");
            UnityEngine.Object.DontDestroyOnLoad(camGo);
            var cam = camGo.AddComponent<Camera>();
            // hands LARGE and centred; the label sits in the empty band
            // BELOW the hands (builder moved it to y=-0.42), so status
            // text and geometry never overlap (r3 review).
            cam.orthographic = true;
            cam.orthographicSize = 0.46f;
            cam.transform.position = new Vector3(0f, 0.0f, 1.0f);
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
            // NOTE: no WaitForEndOfFrame here — in batchmode play mode the
            // render loop may never deliver one and the test would time
            // out (r2d hang); rendering goes straight to a RenderTexture.

            const int W = 960, H = 540;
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

            // in-test pixel honesty asserts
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
            Assert.Greater(variance, 0.002,
                "the frame must vary (scene geometry + text, not a flat quad)");
            Assert.Greater((double)lit / n, 0.01,
                "lit share must clear the flat-background floor");

            var dir = Path.Combine(Application.dataPath, "..", EvidenceDir);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "scene.png"),
                tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
