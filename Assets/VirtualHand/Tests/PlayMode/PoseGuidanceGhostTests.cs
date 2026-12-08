// GLM-H17-145 r4 PlayMode acceptance (R3 review): BOTH sides carry a
// display-only clone, the accepted ActualPatternVerifier stays the
// SINGLE operator input owner (Alpha1-4/Tab/C/H/arrows in its Update,
// untouched), and the task-owned PoseGuidanceGhost owns ONLY the G key
// and snapshots the verifier's committed sample (LastExpectedDeg).
// Tests prove: zero authority on BOTH clones, >=2 nonzero unseen
// patterns per side with per-joint mirror parity on LEFT as well as
// RIGHT, actual-bone/score parity with guidance on vs off, the G-only
// key contract, side-switch and lost-clone negatives (scoring path
// unaffected), and a NONTRIVIAL scored scene/trace (scored=true after
// a real 0.5 s+ hold). Software display only - no patient measurement.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class PoseGuidanceGhostTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/PoseGuidanceLab.unity";

        HandJointLab _jointLab;
        ActualPatternVerifier _lab;
        PoseGuidanceGhost _ghost;

        IEnumerator LoadScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            var root = GameObject.Find("PoseGuidanceLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<ActualPatternVerifier>();
            _ghost = root.GetComponent<PoseGuidanceGhost>();
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_lab, "the accepted verifier exists");
            Assert.IsNotNull(_ghost, "the task-owned ghost exists");
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            _ghost.JointLab = _jointLab;
            _ghost.Verifier = _lab;
            _jointLab.Bind();
            yield return null;
            _ghost.EnsureGhostRoot();
            Assert.IsNotNull(_ghost.RootFor(HandSide.Right),
                "the RIGHT display clone resolves in the saved scene");
            Assert.IsNotNull(_ghost.RootFor(HandSide.Left),
                "the LEFT display clone resolves in the saved scene");
        }

        /// <summary>Drives the verifier's own public seam - the exact
        /// call its Update maps the Alpha1-4/Tab keys to - then runs
        /// the accepted manual calibration (per armed side) and one
        /// committed sample so LastExpectedDeg is current, and gives
        /// the ghost one frame to mirror it.</summary>
        IEnumerator ArmCalibrateSample(HandExercisePattern pattern,
            HandSide side)
        {
            Assert.IsTrue(
                _lab.SelectPatternAndSide(pattern, side, 0.5f),
                "the verifier arms " + pattern.PatternId + "/" + side +
                ": " + _lab.LastRefusal);
            Assert.IsTrue(_lab.CaptureActualNeutral(),
                "the accepted manual calibration sweep runs: " +
                _lab.LastRefusal);
            Assert.IsTrue(_lab.SampleAllFifteenBones(),
                "the committed sample populates LastExpectedDeg: " +
                _lab.LastRefusal);
            yield return null; // one ghost.Update -> MirrorVerifierPose
            yield return null;
        }

        /// <summary>Ramps every pattern channel of the real hand to
        /// the target command vector through the verifier's accepted
        /// ramp seam (the same path the arrow keys drive).</summary>
        IEnumerator RampRealToTarget(HandExercisePattern pattern,
            HandSide side, float phase)
        {
            var target = pattern.TargetAt(phase);
            for (int i = 0; i < target.Length; i++)
            {
                if (!HandJointLab.TryGetFlexionChannel(pattern.Channels[i],
                        out int ch))
                    continue;
                float delta = target[i] -
                    _jointLab.GetFlexionControl(side, ch);
                int guard = 0;
                while (Mathf.Abs(_jointLab.GetFlexionControl(side, ch)
                           - target[i]) > 0.02f)
                {
                    Assert.IsTrue(_lab.RampOperatorChannel(ch,
                        delta > 0f ? 0.05f : -0.05f));
                    Assert.That(++guard, Is.LessThan(100));
                    delta = target[i] -
                        _jointLab.GetFlexionControl(side, ch);
                }
                yield return null;
            }
        }

        /// <summary>Per-joint mirror parity: every finite committed
        /// verifier degree equals the ghost's displayed degree.</summary>
        void AssertMirrorParity(HandExercisePattern pattern, HandSide side)
        {
            for (int ch = 0; ch < _ghost.LastGhostDeg.Length; ch++)
            {
                var expected = _lab.LastExpectedDeg[ch];
                if (float.IsNaN(expected)) continue;
                Assert.That(_ghost.LastGhostDeg[ch],
                    Is.EqualTo(expected).Within(0.01f),
                    "ghost channel " + ch + " mirrors the verifier's " +
                    "committed degrees for " + pattern.PatternId + "/" +
                    side);
            }
        }

        /// <summary>Asserts the pattern commits at least one joint at
        /// a NONZERO expected flexion (the R3 nontrivial-display bar).</summary>
        void AssertNonzeroCommit(HandExercisePattern pattern)
        {
            float max = 0f;
            foreach (var d in _lab.LastExpectedDeg)
                if (!float.IsNaN(d) && d > max) max = d;
            Assert.That(max, Is.GreaterThan(1f),
                pattern.PatternId + " commits a nonzero flexion target");
        }

        [UnityTest]
        public IEnumerator Ghost_CarriesZeroAuthority_BothClones()
        {
            yield return LoadScene();
            foreach (var cloneSide in new[]
                     { HandSide.Right, HandSide.Left })
            {
                var root = _ghost.RootFor(cloneSide);
                Assert.IsNotNull(root, "the " + cloneSide +
                    " display clone instantiates");
                StringAssert.Contains("PRESET_REFERENCE", root.name,
                    "the " + cloneSide + " clone carries the reference" +
                    " label");
                // zero authority: no colliders, no rigidbodies, no
                // drivers, no live MonoBehaviour except the ghost itself
                Assert.That(root.GetComponentsInChildren<Collider>(true)
                    .Length, Is.EqualTo(0), cloneSide + " zero colliders");
                Assert.That(root.GetComponentsInChildren<Rigidbody>(true)
                    .Length, Is.EqualTo(0), cloneSide + " zero rigidbodies");
                Assert.That(root.GetComponentsInChildren<HandRigDriver>(true)
                    .Length, Is.EqualTo(0), cloneSide + " zero drivers");
                foreach (var mb in root
                             .GetComponentsInChildren<MonoBehaviour>(true))
                    Assert.IsTrue(mb is PoseGuidanceGhost,
                        "no live script survives on the " + cloneSide +
                        " clone: " + mb.GetType().Name);
            }

            // the REAL hand drives through the authorized control seam
            // while both clones stay display-only
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);
            yield return RampRealToTarget(HandExercisePattern.FullFist(),
                HandSide.Right, 1f);
            yield return new WaitForSecondsRealtime(0.3f);
            var reading = _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.IsTrue(reading.Valid, "the real right hand's thumb " +
                "channel reads through the accepted seam");
            Assert.That(reading.DeltaDeg, Is.GreaterThan(5f),
                "the real hand actually moved while the ghosts stayed " +
                "display-only");
        }

        [UnityTest]
        public IEnumerator VerifierOwnedInput_MirrorParity_BothSides()
        {
            // R3: >=2 nonzero unseen patterns on EACH side with
            // per-joint parity on LEFT as well as RIGHT - the ghost
            // follows the verifier's armed side everywhere, through
            // its own public seams (the keys' exact mapping targets)
            yield return LoadScene();
            var script = new[]
            {
                (HandExercisePattern.FullFist(), HandSide.Right),
                (HandExercisePattern.HookFist(), HandSide.Right),
                (HandExercisePattern.TableHand(), HandSide.Left),
                (HandExercisePattern.HookFist(), HandSide.Left),
            };
            foreach (var (pattern, side) in script)
            {
                yield return ArmCalibrateSample(pattern, side);
                Assert.AreEqual("verifier-mirror", _ghost.PatternId,
                    "the ghost snapshots the verifier state for " +
                    pattern.PatternId + "/" + side);
                Assert.AreEqual(side, _ghost.GhostSide,
                    "the ghost side follows the verifier side");
                Assert.AreEqual(_ghost.RootFor(side),
                    _ghost.GhostRoot,
                    "the ACTIVE clone is the " + side + " one");
                AssertNonzeroCommit(pattern);
                AssertMirrorParity(pattern, side);
            }

            // the guidance screen carries reference + provenance
            // (in-memory only: ARTIFACTS are exported exclusively by
            // the scored-hold test so unscored state never overwrites
            // them - the R4 finding)
            var screen = GameObject.Find("PoseGuidanceLabRoot/" +
                "GuidanceScreen");
            Assert.IsNotNull(screen, "the guidance screen exists");
            var text = screen.GetComponent<TextMesh>().text;
            StringAssert.Contains("PRESET_REFERENCE", text);
            StringAssert.Contains("display only", text);

            // machine-readable trace (the accepted verifier's own)
            string trace = _lab.ExportTrace();
            StringAssert.Contains("softwareOutput", trace);
            StringAssert.Contains("patientMeasurement", trace);
        }

        [UnityTest]
        public IEnumerator GuidanceToggle_ActualBonesAndScore_Unchanged()
        {
            // R3 retained: the actual bone output and the H17-134 score
            // are IDENTICAL with guidance on vs off - the ghost is
            // zero-authority, so the toggle cannot move anything
            yield return LoadScene();
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);
            yield return RampRealToTarget(HandExercisePattern.FullFist(),
                HandSide.Right, 0.5f);
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsTrue(_lab.SampleAllFifteenBones(),
                "guidance-ON sample: " + _lab.LastRefusal);
            float scoreOn = _lab.MaxErrorDeg;
            var bonesOn = (float[])_lab.LastActualDeg.Clone();

            Assert.IsTrue(_ghost.GuidanceEnabled, "guidance starts on");
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsFalse(_ghost.GuidanceEnabled,
                "the G key toggles guidance off");
            Assert.IsFalse(_ghost.GhostRoot.activeSelf,
                "the disabled-ghost mode deactivates the hierarchy");

            yield return new WaitForSecondsRealtime(0.2f);
            Assert.IsTrue(_lab.SampleAllFifteenBones(),
                "guidance-OFF sample: " + _lab.LastRefusal);
            float scoreOff = _lab.MaxErrorDeg;
            var bonesOff = (float[])_lab.LastActualDeg.Clone();

            Assert.AreEqual(scoreOn, scoreOff, 0.5f,
                "the H17-134 score is unchanged with guidance off");
            for (int i = 0; i < bonesOn.Length; i++)
                Assert.AreEqual(bonesOn[i], bonesOff[i], 0.5f,
                    "actual bone " + i + " unchanged with guidance off");

            _ghost.OperatorKey(KeyCode.G);
            Assert.IsTrue(_ghost.GuidanceEnabled,
                "the G key toggles guidance back on");
            Assert.IsTrue(_ghost.GhostRoot.activeSelf,
                "the re-enabled ghost displays again");
        }

        [UnityTest]
        public IEnumerator GhostKey_GOnly_OtherKeysIgnored()
        {
            // r3 regression kept: the ghost's OperatorKey handles ONLY
            // G. Pattern/side keys fed to the ghost are no-ops, never
            // a second selection path.
            yield return LoadScene();
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);

            Assert.IsTrue(_ghost.GuidanceEnabled, "guidance starts on");
            var patternBefore = _ghost.PatternId;
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsFalse(_ghost.GuidanceEnabled, "G toggles off");
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsTrue(_ghost.GuidanceEnabled, "G toggles on");

            foreach (var key in new[]
                     {
                         KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
                         KeyCode.Alpha4, KeyCode.Tab, KeyCode.UpArrow,
                         KeyCode.DownArrow, KeyCode.C, KeyCode.H
                     })
            {
                _ghost.OperatorKey(key);
                Assert.IsTrue(_ghost.GuidanceEnabled,
                    key + " must not touch the guidance display");
                Assert.AreEqual(patternBefore, _ghost.PatternId,
                    key + " must not re-select the ghost pattern");
                Assert.That(_ghost.LastOperatorRefusal,
                    Is.EqualTo(string.Empty),
                    key + " leaves no operator refusal");
            }
            Assert.IsTrue(_lab.IsArmed, "the verifier stays armed");
            Assert.AreEqual(HandSide.Right, _lab.ActiveSide,
                "the verifier side is unchanged by ghost keys");
        }

        [UnityTest]
        public IEnumerator SideSwitch_And_LostClone_Negatives()
        {
            // R3 retained: source-switch + lost-display negatives;
            // artifacts are NOT exported here (nothing this test does
            // is scored, so it must never overwrite scored evidence)
            yield return LoadScene();
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);
            yield return RampRealToTarget(HandExercisePattern.FullFist(),
                HandSide.Right, 0.5f);

            // SOURCE-SWITCH negative: re-arming the OTHER side moves
            // the ghost mirror; no ghost write reaches either real hand
            var rightThumbBefore =
                _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            yield return ArmCalibrateSample(
                HandExercisePattern.HookFist(), HandSide.Left);
            Assert.AreEqual(HandSide.Left, _ghost.GhostSide,
                "the ghost follows the switched source side");
            Assert.AreEqual(_ghost.RootFor(HandSide.Left),
                _ghost.GhostRoot,
                "the active clone is the LEFT one after the switch");
            yield return new WaitForSecondsRealtime(0.2f);
            var rightThumbAfter =
                _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.IsTrue(rightThumbBefore.Valid && rightThumbAfter.Valid);
            Assert.That(
                Mathf.Abs(rightThumbAfter.DeltaDeg -
                          rightThumbBefore.DeltaDeg),
                Is.LessThan(1.5f),
                "the real right hand is untouched across the switch");

            // LOST-DISPLAY negative: destroying the active clone must
            // only cost the DISPLAY - the verifier keeps committing
            // samples and the ghost degrades with a typed refusal
            Object.Destroy(_ghost.RootFor(HandSide.Left));
            yield return null;
            yield return null; // MirrorVerifierPose runs on the dead root
            Assert.IsTrue(_lab.SampleAllFifteenBones(),
                "the verifier still samples after the clone is lost: " +
                _lab.LastRefusal);
            StringAssert.StartsWith("ghost-root-missing",
                _ghost.LastRefusal,
                "the lost clone degrades with a typed refusal");
        }

        /// <summary>Writes the verifier's CURRENT trace to the evidence
        /// dir and asserts the EXPORTED FILE (not just memory) records
        /// a scored verdict with nonzero actual joint values - the R4
        /// finding: artifacts must come from a genuinely scored,
        /// nonzero real-hand hold and must never be overwritten by
        /// earlier unscored tests.</summary>
        void ExportAndAssertScored(string fileName,
            string patternId, HandSide side)
        {
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-145");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, fileName);
            System.IO.File.WriteAllText(path, _lab.ExportTrace());

            // the EXPORTED artifact is what gets asserted
            var text = System.IO.File.ReadAllText(path);
            StringAssert.Contains("\"scored\": true", text,
                fileName + " records the scored verdict");
            StringAssert.Contains("\"pattern\": \"" + patternId + "\"",
                text, fileName + " records the held pattern");
            StringAssert.Contains("\"side\": \"" + side + "\"", text,
                fileName + " records the holding side");
            StringAssert.Contains("\"holdSeconds\": ", text,
                fileName + " records the hold duration");
            Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(
                    text, "actualDeg\": [1-9]"),
                fileName + " carries nonzero actual joint values " +
                "(a real hold, not a neutral display)");
        }

        [UnityTest]
        public IEnumerator ScoredHold_Bilateral_ExportsParsedArtifacts()
        {
            // R4: screenshot + JSON exported from a GENUINELY SCORED
            // nonzero real-hand hold - bilateral (both sides), with
            // score/hold/source/actual joint values in the trace and
            // the visible ghost/actual distinction in the capture
            yield return LoadScene();

            // RIGHT full fist: ramp + sustained hold until scored
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);
            yield return RampRealToTarget(HandExercisePattern.FullFist(),
                HandSide.Right, 0.5f);
            int guard = 0;
            while (!_lab.Scored && guard < 40)
            {
                _lab.EvaluateHold();
                yield return new WaitForSecondsRealtime(0.1f);
                guard++;
            }
            Assert.IsTrue(_lab.Scored,
                "the RIGHT sustained hold scores: " + _lab.LastRefusal);
            ExportAndAssertScored("trace.json",
                "full_fist", HandSide.Right);

            // LEFT hook fist: the bilateral scored hold
            yield return ArmCalibrateSample(
                HandExercisePattern.HookFist(), HandSide.Left);
            yield return RampRealToTarget(HandExercisePattern.HookFist(),
                HandSide.Left, 0.5f);
            guard = 0;
            while (!_lab.Scored && guard < 40)
            {
                _lab.EvaluateHold();
                yield return new WaitForSecondsRealtime(0.1f);
                guard++;
            }
            Assert.IsTrue(_lab.Scored,
                "the LEFT sustained hold scores: " + _lab.LastRefusal);
            ExportAndAssertScored("trace-left.json",
                "hook_fist", HandSide.Left);

            // capture the scored scene: real hands hold BOTH scored
            // poses beside their tinted display clones
            RenderSettings.ambientMode =
                UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight =
                new Color(0.5f, 0.5f, 0.5f, 1f);
            var cam = Camera.main;
            Assert.IsNotNull(cam, "the saved scene has a camera");
            int w = 1024, h = 640;
            var rt = RenderTexture.GetTemporary(w, h, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            cam.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            var png = tex.EncodeToPNG();
            var pngPath = System.IO.Path.Combine(Application.dataPath,
                "..", "evidence", "GLM-H17-145", "scene.png");
            System.IO.File.WriteAllBytes(pngPath, png);
            Object.Destroy(tex);
            Assert.Greater(png.Length, 20000L,
                "a content-rich capture dwarfs a flat quad");
            Assert.IsTrue(System.IO.File.Exists(pngPath),
                "the scored screenshot lands in the evidence dir");
        }
    }
}
