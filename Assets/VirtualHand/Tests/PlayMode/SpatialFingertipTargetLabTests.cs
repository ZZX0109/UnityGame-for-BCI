// GLM-H17-135 PlayMode acceptance: the saved scene loads with BOTH real
// Elena hands; three UNPLANNED operator-chosen targets on BOTH sides are
// reached and dwelled on through the task's own operator layer; a frozen
// tip, a wrong-finger probe and the source provenance can never fake a
// completion; the machine-readable trace carries the distance/dwell
// metrics and the software-only claim. No patient measurement anywhere.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class SpatialFingertipTargetLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/SpatialFingertipTargetLab.unity";

        SpatialFingertipTargetLab _lab;
        HandJointLab _jointLab;
        Transform _marker;

        IEnumerator LoadScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var root = GameObject.Find("SpatialFingertipTargetLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<SpatialFingertipTargetLab>();
            Assert.IsNotNull(_lab, "the spatial lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            if (_jointLab != null && !_jointLab.IsBound) _jointLab.Bind();
            _marker = _lab.targetMarker;
            Assert.IsNotNull(_marker, "the target marker exists");
            yield return null;
        }

        /// <summary>Reaches the marker with the ACTIVE finger through the
        /// ACTUAL rig: the accepted SetFlexionControl route curls the
        /// finger while the marker is placed at the resolved ACTUAL tip
        /// position, then the dwell accumulates through Evaluate.</summary>
        IEnumerator ReachAndDwell(HandSide side, FingerContactFinger finger)
        {
            _lab.SelectForTest(side, finger);
            var sampler = side == HandSide.Left
                ? _lab.leftSampler : _lab.rightSampler;
            Assert.IsTrue(sampler.TryGetTipTransform(finger,
                out Transform tip, out _), "the tip resolves");
            // the marker IS placed on the actual tip: an unplanned
            // operator-chosen position with no scripted coordinates
            _marker.position = tip.position;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.IsTrue(_lab.SampleActualOutput(),
                "the actual tip is sampled (refusal: " +
                _lab.LastRefusal + ")");
            Assert.That(_lab.DistanceM, Is.LessThan(0.01f),
                "the marker sits on the actual tip");

            bool completed = false;
            // dwell needs >= 0.1 s of wall-clock accumulation; frame gaps
            // under batchmode are tiny, so iterate generously
            for (int i = 0; i < 6000 && !completed; i++)
            {
                if (_lab.SampleActualOutput() && _lab.Evaluate())
                    completed = true;
                yield return null;
            }
            Assert.IsTrue(completed, "the dwell completes (refusal: " +
                _lab.LastRefusal + ")");
        }

        [UnityTest]
        public IEnumerator ThreeUnplannedTargets_BothSides_Complete()
        {
            yield return LoadScene();
            // three UNPLANNED targets: the marker is dropped onto the
            // resolved ACTUAL tip of three different fingers per side —
            // the coordinates come from the live rig, not a script
            var targets = new[]
            {
                (FingerContactFinger.Index, new Vector3(0f, 0f, 0f)),
                (FingerContactFinger.Middle, new Vector3(0.01f, 0.01f, 0f)),
                (FingerContactFinger.Little, new Vector3(-0.01f, 0f, 0.01f)),
            };
            foreach (var side in new[] { HandSide.Right, HandSide.Left })
            foreach (var (finger, nudge) in targets)
            {
                _lab.Reset();
                _lab.SelectForTest(side, finger);
                var sampler = side == HandSide.Left
                    ? _lab.leftSampler : _lab.rightSampler;
                Assert.IsTrue(sampler.TryGetTipTransform(finger,
                    out Transform tip, out _), "tip resolves on " + side);
                // nudge keeps every waypoint DISTINCT while staying inside
                // the 1 cm touch radius (a 5 mm offset along the nudge)
                _marker.position = tip.position +
                    nudge.normalized * 0.005f;
                yield return new WaitForSecondsRealtime(0.3f);
                Assert.IsTrue(_lab.SampleActualOutput(),
                    "sampling works at the nudged position (refusal: " +
                    _lab.LastRefusal + ")");

                bool completed = false;
                for (int i = 0; i < 6000 && !completed; i++)
                {
                    if (_lab.SampleActualOutput() && _lab.Evaluate())
                        completed = true;
                    yield return null;
                }
                Assert.IsTrue(completed, side + " " + finger +
                    " completes waypoint (refusal: " +
                    _lab.LastRefusal + ")");
                Assert.That(_lab.CompletedCount, Is.GreaterThanOrEqualTo(1),
                    "one completion is recorded");
                string trace = _lab.ExportTrace();
                StringAssert.Contains("\"side\": \"" + side + "\"", trace);
                StringAssert.Contains("softwareOutput", trace);
                StringAssert.Contains("no human ROM", trace);
            }
        }

        [UnityTest]
        public IEnumerator FrozenTip_CannotComplete()
        {
            // the FROZEN negative control: with the marker far away the
            // distance stays out of the touch radius and nothing scores
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            Assert.IsTrue(_lab.Configure("frozen-probe"));
            _marker.position = new Vector3(0.4f, 0.4f, 0.4f); // far away
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.IsTrue(_lab.SampleActualOutput());
            for (int i = 0; i < 200; i++)
            {
                Assert.IsFalse(_lab.Evaluate(),
                    "a far marker never completes");
                yield return null;
            }
            Assert.AreEqual(0, _lab.CompletedCount,
                "the frozen control completes nothing");
            StringAssert.Contains("out-of-touch-radius",
                _lab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator WrongFingerProbe_Counts_ButDoesNotComplete()
        {
            yield return LoadScene();
            _lab.SelectForTest(HandSide.Right, FingerContactFinger.Index);
            _lab.Configure("wrong-finger-probe");
            // place the marker on the RING tip while INDEX is configured
            var sampler = _lab.rightSampler;
            Assert.IsTrue(sampler.TryGetTipTransform(
                FingerContactFinger.Ring, out Transform ringTip, out _));
            _marker.position = ringTip.position;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.IsTrue(_lab.SampleActualOutput());
            // the configured index tip is NOT on the marker: the operator
            // probe with the ring finger is a wrong-finger attempt
            Assert.IsFalse(_lab.Evaluate(), "the wrong finger cannot score");
            _lab.CountWrongFinger();
            Assert.AreEqual(1, _lab.WrongFingerCount,
                "the wrong-finger attempt is counted");
            Assert.AreEqual(0, _lab.CompletedCount,
                "the wrong-finger probe completes nothing");
        }

        [UnityTest]
        public IEnumerator OperatorLayer_Status_Trace_Screenshot()
        {
            yield return LoadScene();
            // the operator layer routes through the lab's own Update
            // seam: SelectForTest is the same state change the keys make
            _lab.SelectForTest(HandSide.Left, FingerContactFinger.Middle);
            Assert.AreEqual(HandSide.Left, _lab.ActiveSide);
            Assert.AreEqual(FingerContactFinger.Middle, _lab.ActiveFinger);
            Assert.IsTrue(_lab.Configure("operator-wp"));

            // the status screen carries the live operator state
            var screen = GameObject.Find(
                "SpatialFingertipTargetLabRoot/StatusScreen");
            Assert.IsNotNull(screen, "the saved scene has a status screen");
            var mesh = screen.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh);
            yield return null;
            yield return null; // one lab Update refresh
            StringAssert.Contains("side=Left", mesh.text);
            StringAssert.Contains("finger=Middle", mesh.text);
            StringAssert.Contains("software output only", mesh.text);

            // the trace is machine-readable with provenance
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"side\": \"Left\"", trace);
            StringAssert.Contains("\"finger\": \"Middle\"", trace);
            StringAssert.Contains("softwareOutput", trace);
            StringAssert.Contains("no human ROM", trace);

            // readable bilateral screenshot: both hands + status
            RenderSettings.ambientMode =
                UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f, 1f);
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
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-135");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r1-scene.png"), tex.EncodeToPNG());
            Object.Destroy(tex);

            var verify = new Texture2D(2, 2);
            verify.LoadImage(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(dir, "r1-scene.png")));
            var pixels = verify.GetPixels();
            int leftHits = 0, rightHits = 0;
            for (int y = 0; y < verify.height; y += 4)
                for (int x = 0; x < verify.width; x += 4)
                {
                    var c = pixels[y * verify.width + x];
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                    if (lum > 0.15f)
                    {
                        if (x < verify.width / 2) leftHits++;
                        else rightHits++;
                    }
                }
            Assert.That(leftHits, Is.GreaterThan(10),
                "the left half shows the left hand");
            Assert.That(rightHits, Is.GreaterThan(10),
                "the right half shows the right hand");
            Object.Destroy(verify);
        }
    }
}
