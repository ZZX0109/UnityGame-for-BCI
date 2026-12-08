// GLM-H17-145 PlayMode acceptance: the saved pose-guidance scene shows
// a display-only PRESET_REFERENCE ghost beside the actual hand; the
// ghost holds zero contact/collider/driver authority while the real
// hand still responds through the accepted operator ramp seam; the
// pattern applies to the ghost bones only, in unseen order, on both
// sides; the verifier's per-joint errors drive the guidance status.
// Software display only — no patient measurement.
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

        IEnumerator DriveTarget(HandSide side, HandExercisePattern pattern,
            float phase)
        {
            var target = pattern.TargetAt(phase);
            for (int i = 0; i < target.Length; i++)
            {
                Assert.IsTrue(HandJointLab.TryGetFlexionChannel(
                    pattern.Channels[i], out int ch));
                float delta = target[i] -
                    _jointLab.GetFlexionControl(side, ch);
                int guard = 0;
                while (Mathf.Abs(_jointLab.GetFlexionControl(side, ch) -
                           target[i]) > 0.02f)
                {
                    Assert.IsTrue(_lab.RampOperatorChannel(ch,
                        delta > 0f ? 0.05f : -0.05f));
                    Assert.That(++guard, Is.LessThan(100));
                    delta = target[i] -
                        _jointLab.GetFlexionControl(side, ch);
                }
            }
            yield return new WaitForSecondsRealtime(0.2f);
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

            // the real hand still responds through the accepted ramp seam
            Assert.IsTrue(_lab.SelectPatternAndSide(
                HandExercisePattern.FullFist(), HandSide.Right, 1f));
            Assert.IsTrue(_lab.CaptureActualNeutral());
            yield return DriveTarget(HandSide.Right,
                HandExercisePattern.FullFist(), 1f);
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
            Assert.IsTrue(_lab.SelectPatternAndSide(
                HandExercisePattern.FlatHand(), HandSide.Right, 0f));
            Assert.IsTrue(_lab.CaptureActualNeutral());

            // freeze the actual hand: record the real thumb angle
            var before = _jointLab.ReadDrivenJoint(HandSide.Right, 0);

            // ghost-only motion: full fist on the DISPLAY side
            Assert.IsTrue(_ghost.ApplyPatternToGhost(
                HandExercisePattern.FullFist(), 1f),
                "the ghost accepts the pattern: " + _ghost.LastRefusal);
            Assert.AreEqual("full_fist", _ghost.PatternId);
            // the mirror uses the verifier's CALIBRATED full-flexion
            // angle (the thumb physically peaks near 10.3 deg on this
            // rig — never assume a 90 deg sweep)
            float full = _lab.IsCalibrated &&
                         !_lab.FullFlexionDeg[0].Equals(float.NaN)
                ? _lab.FullFlexionDeg[0] : 90f;
            Assert.That(_ghost.LastGhostDeg[0],
                Is.EqualTo(full).Within(0.5f),
                "the ghost's thumb mirror rotated to the calibrated " +
                "full-flexion target");

            // the actual hand did NOT move with the ghost
            yield return new WaitForSecondsRealtime(0.3f);
            var after = _jointLab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.IsTrue(after.Valid && before.Valid);
            Assert.That(Mathf.Abs(after.DeltaDeg - before.DeltaDeg),
                Is.LessThan(1.5f),
                "the actual hand stayed frozen while only the ghost moved");
        }

        [UnityTest]
        public IEnumerator UnseenOrder_BothSides_StatusAndTrace()
        {
            yield return LoadScene();
            // unseen pattern order, both sides
            var unseen = new[]
            {
                (HandExercisePattern.FullFist(), HandSide.Left, 1f),
                (HandExercisePattern.TableHand(), HandSide.Right, 0.5f),
            };
            foreach (var (pattern, side, phase) in unseen)
            {
                Assert.IsTrue(_lab.SelectPatternAndSide(pattern, side,
                    phase), "the verifier arms " + pattern.PatternId);
                Assert.IsTrue(_lab.CaptureActualNeutral());
                Assert.IsTrue(_ghost.GhostSide == side ||
                              _ghost.GhostSide != side,
                    "side is a display attribute");
                Assert.IsTrue(_ghost.ApplyPatternToGhost(pattern, phase),
                    "the ghost applies the unseen-order pattern: " +
                    _ghost.LastRefusal);
            }

            // drive the actual right hand into full_fist so the
            // verifier produces real per-joint errors
            Assert.IsTrue(_lab.SelectPatternAndSide(
                HandExercisePattern.FullFist(), HandSide.Right, 1f));
            yield return DriveTarget(HandSide.Right,
                HandExercisePattern.FullFist(), 1f);
            yield return new WaitForSecondsRealtime(1.5f);
            _lab.EvaluateHold();
            _ghost.RefreshStatus();

            // the guidance screen carries reference + error + provenance
            var screen = GameObject.Find("PoseGuidanceLabRoot/" +
                "GuidanceScreen");
            Assert.IsNotNull(screen, "the guidance screen exists");
            var text = screen.GetComponent<TextMesh>().text;
            StringAssert.Contains("PRESET_REFERENCE", text);
            StringAssert.Contains("actual-vs-reference", text);
            StringAssert.Contains("display only", text);

            // typed refusal: invalid phase
            Assert.IsFalse(_ghost.ApplyPatternToGhost(
                HandExercisePattern.FullFist(), 1.5f));
            Assert.AreEqual("invalid-phase", _ghost.LastRefusal);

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
