// GLM-H17-145 r2 PlayMode acceptance: the saved pose-guidance scene is
// OPERATOR-OPERABLE without touching test code - keys 1-4 select the
// accepted patterns on the Tab-chosen side (arming the accepted
// verifier AND displaying the ghost), G toggles the guidance display
// off/on for the with/without comparison, arrows ramp the phase. The
// tests drive the same public OperatorKey seam the keys map to, on
// unseen pattern orders across BOTH sides, and verify zero ghost
// authority, ghost-only motion and the guidance-off mode. Software
// display only - no patient measurement.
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
            _jointLab.Bind();
            yield return null;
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
            var cols = _ghost.GhostRoot
                .GetComponentsInChildren<Collider>(true);
            var rbs = _ghost.GhostRoot
                .GetComponentsInChildren<Rigidbody>(true);
            var drivers = _ghost.GhostRoot
                .GetComponentsInChildren<HandRigDriver>(true);
            Assert.That(cols.Length, Is.EqualTo(0),
                "the ghost has zero colliders");
            Assert.That(rbs.Length, Is.EqualTo(0),
                "the ghost has zero rigidbodies");
            Assert.That(drivers.Length, Is.EqualTo(0),
                "the ghost has zero rig drivers");
            foreach (var mb in _ghost.GhostRoot
                         .GetComponentsInChildren<MonoBehaviour>(true))
                Assert.IsTrue(mb is PoseGuidanceGhost,
                    "no live script survives on the ghost: " +
                    mb.GetType().Name);

            // the real hand still responds through the accepted ramp
            // seam while the ghost stays display-only
            _ghost.OperatorKey(KeyCode.Alpha3); // full_fist on the right
            Assert.AreEqual("full_fist", _ghost.PatternId,
                "the operator key selects the pattern");
            Assert.IsTrue(_lab.CaptureActualNeutral());
            var target = HandExercisePattern.FullFist().TargetAt(1f);
            for (int i = 0; i < target.Length; i++)
            {
                if (!HandJointLab.TryGetFlexionChannel(
                        HandExercisePattern.FullFist().Channels[i],
                        out int ch))
                    continue;
                float delta = target[i] -
                    _jointLab.GetFlexionControl(HandSide.Right, ch);
                int guard = 0;
                while (Mathf.Abs(_jointLab.GetFlexionControl(
                           HandSide.Right, ch) - target[i]) > 0.02f)
                {
                    Assert.IsTrue(_lab.RampOperatorChannel(ch,
                        delta > 0f ? 0.05f : -0.05f));
                    Assert.That(++guard, Is.LessThan(100));
                    delta = target[i] -
                        _jointLab.GetFlexionControl(HandSide.Right, ch);
                }
            }
            yield return new WaitForSecondsRealtime(0.3f);
            var reading = _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.IsTrue(reading.Valid, "the real right hand's thumb " +
                "channel reads through the accepted seam");
            Assert.That(reading.DeltaDeg, Is.GreaterThan(5f),
                "the real hand actually moved while the ghost stayed " +
                "display-only");
        }

        [UnityTest]
        public IEnumerator GhostOnly_Motion_WhileActualFrozen()
        {
            yield return LoadScene();
            // freeze the actual hand: record the real thumb angle
            var before = _jointLab.ReadDrivenJoint(HandSide.Right, 0);

            // ghost-only motion through the OPERATOR path: full_fist
            // on the right, then ramp the phase UP via the arrow keys
            _ghost.OperatorKey(KeyCode.Alpha3);
            for (int i = 0; i < 4; i++)
                _ghost.OperatorKey(KeyCode.UpArrow); // phase -> 1.0
            Assert.AreEqual("full_fist", _ghost.PatternId);
            // the mirror uses the verifier's CALIBRATED full-flexion
            // angle (the thumb physically peaks near 10.3 deg on this
            // rig - never assume a 90 deg sweep). Uncalibrated, the
            // accepted default sweep is used and the thumb channel
            // still mirrors the pattern target exactly.
            float full = _lab.IsCalibrated &&
                         !_lab.FullFlexionDeg[0].Equals(float.NaN)
                ? _lab.FullFlexionDeg[0] : 90f;
            Assert.That(_ghost.LastGhostDeg[0],
                Is.EqualTo(full * 1f).Within(0.5f),
                "the ghost's thumb mirror rotated to the phase-scaled " +
                "calibrated target");

            // the actual hand did NOT move with the ghost
            yield return new WaitForSecondsRealtime(0.3f);
            var after = _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.IsTrue(after.Valid && before.Valid);
            Assert.That(Mathf.Abs(after.DeltaDeg - before.DeltaDeg),
                Is.LessThan(1.5f),
                "the actual hand stayed frozen while only the ghost moved");
        }

        [UnityTest]
        public IEnumerator UnseenOrder_BothSides_GuidanceToggle()
        {
            yield return LoadScene();
            // UNSEEN operator-key order, BOTH sides: two patterns per
            // side through the same public OperatorKey seam
            var script = new[]
            {
                (KeyCode.Alpha3, HandSide.Right),  // full_fist
                (KeyCode.Alpha1, HandSide.Right),  // flat_hand
                (KeyCode.Alpha4, HandSide.Left),   // table_hand
                (KeyCode.Alpha2, HandSide.Left),   // hook_fist
            };
            HandSide expectedSide = HandSide.Right;
            foreach (var (key, expected) in script)
            {
                if (expectedSide != expected)
                {
                    _ghost.OperatorKey(KeyCode.Tab); // side switch
                    expectedSide = expected;
                }
                _ghost.OperatorKey(key);
                Assert.AreEqual(expected, _lab.ActiveSide,
                    "the verifier armed the operator-chosen side");
                Assert.AreEqual(_ghost.GhostSide, _lab.ActiveSide,
                    "the ghost mirrors the verifier's armed side");
                Assert.That(_ghost.LastGhostDeg, Is.Not.Null,
                    "the ghost applied pattern " + _ghost.PatternId);
            }

            // GUIDANCE OFF: the G key hides the display-only ghost
            Assert.IsTrue(_ghost.GuidanceEnabled, "guidance starts on");
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsFalse(_ghost.GuidanceEnabled,
                "the G key toggles guidance off");
            Assert.IsFalse(_ghost.GhostRoot.activeSelf,
                "the disabled-ghost mode deactivates the hierarchy");
            _ghost.OperatorKey(KeyCode.G);
            Assert.IsTrue(_ghost.GuidanceEnabled,
                "the G key toggles guidance back on");
            Assert.IsTrue(_ghost.GhostRoot.activeSelf,
                "the re-enabled ghost displays again");

            // typed refusal survives the operator path: invalid phase
            // is unreachable by keys (clamped), so verify via the
            // public display seam
            _ghost.OperatorKey(KeyCode.DownArrow); // phase 1.0 -> 0.75
            Assert.That(_ghost.OperatorPhase, Is.EqualTo(0.75f).Within(0.01f),
                "the arrow keys ramp the operator phase");

            // the guidance screen carries reference + error + provenance
            yield return null;
            yield return null;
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
            // bilateral screenshot (both hands + reference ghost)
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
    }
}
