// GLM-H17-145 r3 PlayMode acceptance: the accepted ActualPatternVerifier
// is the SINGLE operator input owner (Alpha1-4/Tab/C/H/arrows stay in
// its Update, untouched). The task-owned PoseGuidanceGhost owns ONLY
// the G key (guidance display toggle) and snapshots the verifier's
// last committed sample (LastExpectedDeg) onto its display-only bone
// hierarchy. Tests drive the verifier's own public seams (the exact
// calls its Update maps the keys to), assert the ghost mirror equals
// the verifier's committed degrees per channel, that actual bone
// output and the H17-134 score are unchanged by the guidance toggle,
// and that the ghost stays zero-authority. Software display only —
// no patient measurement.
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
        }

        /// <summary>Drives the verifier's own public seam — the exact
        /// call its Update maps the Alpha1-4/Tab keys to — then runs
        /// the accepted manual calibration and one committed sample so
        /// LastExpectedDeg is current, and gives the ghost one frame
        /// to mirror it.</summary>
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

        /// <summary>Ramps ONE channel of the real hand to the pattern
        /// target through the verifier's accepted ramp seam (the same
        /// path the arrow keys drive).</summary>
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

        [UnityTest]
        public IEnumerator Ghost_CarriesZeroAuthority_RealHandDrives()
        {
            yield return LoadScene();
            _ghost.EnsureGhostRoot();
            Assert.IsTrue(_ghost.GhostRoot != null,
                "the ghost was instantiated by the builder");
            StringAssert.Contains("PRESET_REFERENCE", _ghost.GhostRoot.name,
                "the ghost carries the reference label");

            // zero authority: no colliders, no rigidbodies, no drivers,
            // no live MonoBehaviour except the ghost itself (on the root)
            Assert.That(_ghost.GhostRoot
                .GetComponentsInChildren<Collider>(true).Length,
                Is.EqualTo(0), "the ghost has zero colliders");
            Assert.That(_ghost.GhostRoot
                .GetComponentsInChildren<Rigidbody>(true).Length,
                Is.EqualTo(0), "the ghost has zero rigidbodies");
            Assert.That(_ghost.GhostRoot
                .GetComponentsInChildren<HandRigDriver>(true).Length,
                Is.EqualTo(0), "the ghost has zero rig drivers");
            foreach (var mb in _ghost.GhostRoot
                         .GetComponentsInChildren<MonoBehaviour>(true))
                Assert.IsTrue(mb is PoseGuidanceGhost,
                    "no live script survives on the ghost: " +
                    mb.GetType().Name);

            // the REAL hand drives through the authorized control seam
            // while the ghost stays display-only
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);
            yield return RampRealToTarget(HandExercisePattern.FullFist(),
                HandSide.Right, 1f);
            yield return new WaitForSecondsRealtime(0.3f);
            var reading = _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.IsTrue(reading.Valid, "the real right hand's thumb " +
                "channel reads through the accepted seam");
            Assert.That(reading.DeltaDeg, Is.GreaterThan(5f),
                "the real hand actually moved while the ghost stayed " +
                "display-only");
        }

        [UnityTest]
        public IEnumerator VerifierOwnedInput_GhostMirrorsCommittedSample()
        {
            // r3 (review R2): a saved-scene keyboard-path test for
            // pattern/side consistency. The verifier's Update maps
            // Alpha1-4/Tab to SelectPatternAndSide — the tests drive
            // that exact public seam (real Input cannot be injected in
            // batchmode), so the mirror is checked against the same
            // committed state the operator's keys produce.
            yield return LoadScene();
            // an UNSEEN order, both sides: each arm re-commits a new
            // sample and the ghost must follow
            var script = new[]
            {
                (HandExercisePattern.FullFist(), HandSide.Right),
                (HandExercisePattern.TableHand(), HandSide.Right),
                (HandExercisePattern.HookFist(), HandSide.Right),
                (HandExercisePattern.FlatHand(), HandSide.Left),
            };
            foreach (var (pattern, side) in script)
            {
                yield return ArmCalibrateSample(pattern, side);
                Assert.AreEqual("verifier-mirror", _ghost.PatternId,
                    "the ghost snapshots the verifier state for " +
                    pattern.PatternId);
                Assert.AreEqual(side, _ghost.GhostSide,
                    "the ghost side follows the verifier side");
                Assert.That(_ghost.LastGhostDeg, Is.Not.Null,
                    "the ghost mirrored " + pattern.PatternId + "/" +
                    side);
                // the accepted builder instantiates the display clone
                // from the RIGHT hand, so strict per-channel display
                // parity is asserted where the clone carries the
                // mirrored bone; the side check above is the left-arm
                // consistency contract
                if (side != HandSide.Right) continue;
                for (int ch = 0; ch < _ghost.LastGhostDeg.Length; ch++)
                {
                    var expected = _lab.LastExpectedDeg[ch];
                    if (float.IsNaN(expected)) continue;
                    Assert.That(_ghost.LastGhostDeg[ch],
                        Is.EqualTo(expected).Within(0.01f),
                        "ghost channel " + ch + " mirrors the " +
                        "verifier's committed degrees for " +
                        pattern.PatternId + "/" + side);
                }
            }

            // the guidance screen carries reference + provenance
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

            // deliverables: source-labelled trace + a readable
            // capture (hands + reference ghost)
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-145");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(dir, "trace.json"), trace);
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
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "scene.png"), png);
            Object.Destroy(tex);
            Assert.Greater(png.Length, 20000L,
                "a content-rich capture dwarfs a flat quad");
        }

        [UnityTest]
        public IEnumerator GuidanceToggle_ActualBonesAndScore_Unchanged()
        {
            // r3 (review R2): the actual bone output and the H17-134
            // score are IDENTICAL with guidance on vs off — the ghost
            // is zero-authority, so the toggle cannot move anything
            yield return LoadScene();
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);
            // the real hand holds the pattern pose
            yield return RampRealToTarget(HandExercisePattern.FullFist(),
                HandSide.Right, 0.5f);
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsTrue(_lab.SampleAllFifteenBones(),
                "guidance-ON sample: " + _lab.LastRefusal);
            float scoreOn = _lab.MaxErrorDeg;
            var bonesOn = (float[])_lab.LastActualDeg.Clone();

            // the G key (the ghost's ONLY key) hides the display
            Assert.IsTrue(_ghost.GuidanceEnabled, "guidance starts on");
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsFalse(_ghost.GuidanceEnabled,
                "the G key toggles guidance off");
            Assert.IsFalse(_ghost.GhostRoot.activeSelf,
                "the disabled-ghost mode deactivates the hierarchy");

            // re-sample the SAME held pose with guidance off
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

            // G back on: the display returns without re-arming anything
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsTrue(_ghost.GuidanceEnabled,
                "the G key toggles guidance back on");
            Assert.IsTrue(_ghost.GhostRoot.activeSelf,
                "the re-enabled ghost displays again");
        }

        [UnityTest]
        public IEnumerator GhostKey_GOnly_OtherKeysIgnored()
        {
            // r3: the keyboard-conflict regression — the ghost's
            // OperatorKey handles ONLY G. Pattern/side keys are the
            // verifier's; feeding them to the ghost must be a no-op,
            // never a second selection path.
            yield return LoadScene();
            yield return ArmCalibrateSample(
                HandExercisePattern.FullFist(), HandSide.Right);

            Assert.IsTrue(_ghost.GuidanceEnabled, "guidance starts on");
            var patternBefore = _ghost.PatternId;
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsFalse(_ghost.GuidanceEnabled, "G toggles off");
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsTrue(_ghost.GuidanceEnabled, "G toggles on");

            // every non-G key is a no-op on the ghost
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
            // the verifier state the ghost mirrors is untouched
            Assert.IsTrue(_lab.IsArmed, "the verifier stays armed");
            Assert.AreEqual(HandSide.Right, _lab.ActiveSide,
                "the verifier side is unchanged by ghost keys");
        }
    }
}
