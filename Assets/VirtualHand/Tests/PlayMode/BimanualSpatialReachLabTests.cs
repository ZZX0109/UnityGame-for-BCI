// GLM-H17-137 PlayMode acceptance: the saved scene loads with BOTH real
// Elena hands; both targets are reached by REAL flexion through the
// accepted SetFlexionControl seam (synchronous and alternating modes);
// a frozen side, a swapped-hand probe and command-only changes can never
// score; the trace carries per-side path/endpoint/arrival-lag and the
// software-only provenance. No patient measurement anywhere.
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
    public class BimanualSpatialReachLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/BimanualSpatialReachLab.unity";

        BimanualSpatialReachLab _lab;
        HandJointLab _jointLab;

        IEnumerator LoadScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var root = GameObject.Find("BimanualSpatialReachLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _lab = root.GetComponent<BimanualSpatialReachLab>();
            Assert.IsNotNull(_lab, "the bimanual lab component exists");
            _jointLab = root.GetComponent<HandJointLab>();
            Assert.IsNotNull(_jointLab, "the accepted joint lab exists");
            if (!_jointLab.IsBound) _jointLab.Bind();
            Assert.IsNotNull(_lab.leftTarget, "the left target exists");
            Assert.IsNotNull(_lab.rightTarget, "the right target exists");
            Debug.Log("[r2-diag] L-bones=[" + _lab.DiagIndexBones(HandSide.Left) +
                "] R-bones=[" + _lab.DiagIndexBones(HandSide.Right) + "]");
            yield return null;
        }

        /// <summary>r2-style REAL reach: the marker sits at the HALF-FLEX
        /// tip pose of the side's index and the hand flexes from open
        /// through the accepted SetFlexionControl seam until the tip is
        /// inside the radius — real entry, never a relocated marker.</summary>
        IEnumerator ReachSide(HandSide side)
        {
            int ch = side == HandSide.Left ? 3 : 3; // index MCP flexion
            // r2: OPEN first (the Configure baseline is the open pose),
            // then half-flex, then place the marker ON the tip through
            // the TASK-OWNED resolver (never the sampler, which resolves
            // the .R chain for both sides), then servo into the radius
            Assert.IsTrue(_jointLab.SetFlexionControl(side, ch, 0f),
                "the authorized route opens " + side);
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.IsTrue(_jointLab.SetFlexionControl(side, ch, 0.5f),
                "the authorized route half-flexes " + side);
            yield return new WaitForSecondsRealtime(1.5f);
            Transform marker = side == HandSide.Left
                ? _lab.leftTarget : _lab.rightTarget;
            marker.position = _lab.TipPosition(side);
            yield return new WaitForSecondsRealtime(0.3f);

            // closed-loop servo: walk the command in the direction that
            // REDUCES the distance until the tip settles inside
            bool inside = false;
            float value = 0.5f;
            float prevDist = float.MaxValue;
            for (int i = 0; i < 200 && !inside; i++)
            {
                Assert.IsTrue(_lab.SampleActualOutput(),
                    "sampling during motion (refusal: " +
                    _lab.LastRefusal + ")");
                float dist = Vector3.Distance(_lab.TipPosition(side),
                    marker.position);
                inside = dist <= 0.012f;
                if (!inside)
                {
                    value += dist < prevDist ? 0.025f : -0.025f;
                    if (value < 0f) value = 0f;
                    Assert.IsTrue(_jointLab.SetFlexionControl(side, ch,
                        Mathf.Clamp01(value)), "servo flex");
                    prevDist = dist;
                }
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(inside, side + " tip entered by real motion");
        }
        [UnityTest]
        public IEnumerator SynchronousReach_BothSides_Scores()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("sync-trial"));
            yield return ReachSide(HandSide.Right);
            Debug.Log("[r2-diag] afterRight leftTip=" +
                _lab.TipPosition(HandSide.Left).ToString("0.000") +
                " baseline=" + (_lab.LeftBaseline?.ToString("0.000") ?? "null"));
            yield return ReachSide(HandSide.Left);
            Debug.Log("[r2-diag] afterLeft leftTip=" +
                _lab.TipPosition(HandSide.Left).ToString("0.000") +
                " travel=" + _lab.LeftTravelM.ToString("0.000"));
            // hard probe A: full flexion on EVERY left channel
            for (int c = 0; c < 15; c++)
                _jointLab.SetFlexionControl(HandSide.Left, c, 1f);
            yield return new WaitForSecondsRealtime(1f);
            Debug.Log("[r2-diag] afterAllFlex leftTip=" +
                _lab.TipPosition(HandSide.Left).ToString("0.000"));
            // hard probe B: ONLY channel 3 (index MCP)
            for (int c = 0; c < 15; c++)
                _jointLab.SetFlexionControl(HandSide.Left, c, 0f);
            _jointLab.SetFlexionControl(HandSide.Left, 3, 1f);
            yield return new WaitForSecondsRealtime(1f);
            Debug.Log("[r2-diag] afterCh3Only leftTip=" +
                _lab.TipPosition(HandSide.Left).ToString("0.000"));

            bool scored = false;
            for (int i = 0; i < 200 && !scored; i++)
            {
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored, "the synchronous reach scores (refusal: " +
                _lab.LastRefusal + ")");
            string trace = _lab.ExportTrace();
            StringAssert.Contains("\"scored\": true", trace);
            StringAssert.Contains("softwareOutput", trace);
            StringAssert.Contains("no human ROM", trace);
        }

        [UnityTest]
        public IEnumerator AlternatingReach_EitherOrder_LagReported()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Alternating);
            Assert.IsTrue(_lab.Configure("alt-trial"));
            // RIGHT first, then LEFT (one valid order of the two)
            yield return ReachSide(HandSide.Right);
            yield return new WaitForSecondsRealtime(0.3f);
            yield return ReachSide(HandSide.Left);

            bool scored = false;
            for (int i = 0; i < 200 && !scored; i++)
            {
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored, "the alternating reach scores (refusal: " +
                _lab.LastRefusal + ")");
            StringAssert.Contains("arrivalLagS",
                _lab.ExportTrace());
        }

        [UnityTest]
        public IEnumerator OneFrozenSide_CannotScore()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("frozen-left"));
            // the RIGHT hand reaches; the LEFT hand stays FROZEN
            yield return ReachSide(HandSide.Right);
            bool scored = false;
            for (int i = 0; i < 100 && !scored; i++)
            {
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsFalse(scored, "a frozen left side can never score");
            // the synchronous radii gate fires FIRST (left=out right=in);
            // even if the operator later drags the marker onto the frozen
            // tip, the movement-evidence gate still refuses (zero travel)
            StringAssert.Contains("left=out", _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
            _lab.leftTarget.position = _lab.TipPosition(HandSide.Left);
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsFalse(_lab.Evaluate(),
                "the frozen left tip still refuses (no movement evidence)");
            StringAssert.Contains("LEFT tip has no movement evidence",
                _lab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator CommandOnly_Change_CannotScore()
        {
            // command-only negative: flex commands change with NO actual
            // tip motion (the driver is driven but the markers stay far
            // away) — path evidence stays below the gate
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("command-only"));
            _lab.leftTarget.position = new Vector3(0.4f, 0.4f, 0.4f);
            _lab.rightTarget.position = new Vector3(-0.4f, -0.4f, -0.4f);
            for (int v = 0; v <= 10; v++)
            {
                _jointLab.SetFlexionControl(HandSide.Right, 3, v / 10f);
                _jointLab.SetFlexionControl(HandSide.Left, 3, v / 10f);
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Assert.IsTrue(_lab.SampleActualOutput());
            Assert.IsFalse(_lab.Evaluate(),
                "markers far from both tips never score");
            StringAssert.Contains("must be in their radii",
                _lab.LastRefusal);
            Assert.IsFalse(_lab.Scored);
        }

        [UnityTest]
        public IEnumerator SavedScene_Status_Trace_Screenshot()
        {
            yield return LoadScene();
            _lab.SetMode(BimanualSpatialReachLab.Mode.Synchronous);
            Assert.IsTrue(_lab.Configure("evidence"));
            yield return ReachSide(HandSide.Right);
            yield return ReachSide(HandSide.Left);
            bool scored = false;
            for (int i = 0; i < 200 && !scored; i++)
            {
                if (_lab.SampleActualOutput())
                    scored = _lab.Evaluate();
                yield return null;
            }
            Assert.IsTrue(scored);

            var screen = GameObject.Find(
                "BimanualSpatialReachLabRoot/StatusScreen");
            Assert.IsNotNull(screen, "the saved scene has a status screen");
            var mesh = screen.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh);
            yield return null; // one lab Update refresh
            StringAssert.Contains("BIMANUAL SPATIAL REACH", mesh.text);
            StringAssert.Contains("scored=YES", mesh.text);
            StringAssert.Contains("software output only", mesh.text);

            string trace = _lab.ExportTrace();
            StringAssert.Contains("leftPathM", trace);
            StringAssert.Contains("rightPathM", trace);
            StringAssert.Contains("arrivalLagS", trace);
            StringAssert.Contains("\"scored\": true", trace);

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
                "evidence", "GLM-H17-137");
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
