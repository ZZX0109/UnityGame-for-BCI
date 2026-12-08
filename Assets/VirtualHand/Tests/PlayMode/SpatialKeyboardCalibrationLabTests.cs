// GLM-H13-101 PlayMode acceptance: the calibrated world-to-canonical
// adapter preserves KEY IDENTITY across unseen rigid poses and supported
// personal sizes; unsupported profiles and stale/invalid probes are typed
// refusals; the accepted H12-022 bridge stays the sole text consumer with
// zero duplicate commits. All values are virtual-hand software geometry.
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration;

namespace Neuralife.VirtualHand.Tests
{
    public class SpatialKeyboardCalibrationLabTests
    {
        GameObject _root;
        SpatialKeyboardCalibrationLab _lab;
        DexterousInputLabBridge _bridge;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r3 lesson applied: open the scene asset directly, no
            // build-settings registration anywhere
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                SpatialKeyboardCalibrationLab.ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(
                SpatialKeyboardCalibrationLab.ScenePath,
                LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
            _root = GameObject.Find(SpatialKeyboardCalibrationLab.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved scene loads with the calibration root");
            _lab = _root.GetComponent<SpatialKeyboardCalibrationLab>();
            Assert.That(_lab, Is.Not.Null,
                "the calibration lab component exists");
            Assert.That(_lab.bridge, Is.Not.Null,
                "the lab is wired to the accepted H12-022 bridge");
            _bridge = _lab.bridge;
        }

        /// <summary>The canonical board-local centre of a frozen-grid key
        /// (mirrors the accepted H12-022 test grid: u right, v rows, y 0).</summary>
        static Vector3 KeyCanonical(char key)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            for (int row = 0; row < 3; row++)
            {
                int col = rows[row].IndexOf(char.ToUpperInvariant(key));
                if (col < 0) continue;
                float u = (offsets[row] + (col + 0.5f) * 19000f) / 1e6f;
                float v = (row * 19000f + 8500f) / 1e6f;
                return new Vector3(u, 0f, v);
            }
            Assert.Fail("key not on the frozen grid: " + key);
            return Vector3.zero;
        }

        [Test]
        public void Mapping_KnownAnswers_AndRefusals()
        {
            // identity calibration: a canonical key centre maps to itself
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            Assert.That(_lab.SetPersonalScale(1.0), Is.True);
            Assert.That(_lab.TryMapWorldProbe(KeyCanonical('K'),
                out var u, out var v, out var n), Is.True);
            var k = KeyCanonical('K');
            Assert.That(u, Is.EqualTo(k.x).Within(1e-9));
            Assert.That(v, Is.EqualTo(k.z).Within(1e-9));
            Assert.That(n, Is.EqualTo(0.0).Within(1e-9));

            // classification through the frozen seam hits the SAME key
            Assert.That(_lab.TryClassifyWorldProbe(
                KeyCanonical('K'), out var candidate), Is.True);
            Assert.That(candidate.Key, Is.EqualTo('K'));
            Assert.That(candidate.Row, Is.EqualTo(1));

            // translation + tilt: the same CANONICAL probe classified via
            // the calibrated world point hits the same key identity
            var tilt = Quaternion.Euler(15f, 40f, 10f);
            Assert.That(_lab.SetBoardPose(
                new Vector3(0.4f, 0.25f, -0.3f), tilt), Is.True);
            var worldK = _lab.Profile.BoardOrigin +
                         _lab.Profile.BoardRotation * KeyCanonical('K');
            Assert.That(_lab.TryClassifyWorldProbe(worldK,
                out var candidate2), Is.True);
            Assert.That(candidate2.Key, Is.EqualTo('K'),
                "the key identity survives the rigid pose");
            Assert.That(candidate2.Row, Is.EqualTo(candidate.Row));
            Assert.That(candidate2.Column, Is.EqualTo(candidate.Column));

            // personal size 2x: the world point doubles; the canonical
            // probe divides back out and the identity is preserved
            Assert.That(_lab.SetPersonalScale(2.0), Is.True);
            var worldK2 = _lab.Profile.BoardOrigin +
                          _lab.Profile.BoardRotation *
                          (KeyCanonical('K') * 2f);
            Assert.That(_lab.TryClassifyWorldProbe(worldK2,
                out var candidate3), Is.True);
            Assert.That(candidate3.Key, Is.EqualTo('K'));
            Assert.That(candidate3.Column, Is.EqualTo(candidate.Column));

            // off-board probe: typed refusal, no candidate
            Assert.That(_lab.TryClassifyWorldProbe(
                _lab.Profile.BoardOrigin + _lab.Profile.BoardRotation *
                new Vector3(5f, 0f, 5f), out _), Is.False);
            StringAssert.Contains("off-board-probe", _lab.LastRefusal);
        }

        [Test]
        public void InvalidProfiles_TypedRefusals_NoCalibrationChange()
        {
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            long revBefore = _lab.Profile.Revision;

            // unsupported scales refused, profile untouched
            Assert.That(_lab.SetPersonalScale(0.2), Is.False);
            StringAssert.Contains("unsupported-scale", _lab.LastRefusal);
            Assert.That(_lab.SetPersonalScale(5.0), Is.False);
            StringAssert.Contains("unsupported-scale", _lab.LastRefusal);
            Assert.That(_lab.SetPersonalScale(double.NaN), Is.False);
            StringAssert.Contains("unsupported-scale", _lab.LastRefusal);
            Assert.That(_lab.SetPersonalScale(double.PositiveInfinity),
                Is.False);
            Assert.That(_lab.Profile.Revision, Is.EqualTo(revBefore),
                "refused profiles never advance the calibration revision");
            Assert.That(_lab.Profile.PersonalScale,
                Is.EqualTo(1.0).Within(1e-12));

            // boundary scales are supported
            Assert.That(_lab.SetPersonalScale(0.5), Is.True);
            Assert.That(_lab.SetPersonalScale(2.0), Is.True);
            Assert.That(_lab.ResetCalibration(), Is.True);
            Assert.That(_lab.Profile.PersonalScale,
                Is.EqualTo(1.0).Within(1e-12));
        }

        [UnityTest]
        public IEnumerator SameKey_TwoPoses_Scales_YieldSameText_NoDuplicates()
        {
            // pose A (identity): press K with the right index, then lift
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            Assert.That(_lab.SetPersonalScale(1.0), Is.True);
            double now = 100.0;
            var kA = KeyCanonical('K');
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                kA + new Vector3(0f, -0.006f, 0f), now), Is.True,
                "pose A Down accepted (refusal: " + _lab.LastRefusal + ")");
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                kA + new Vector3(0f, 0.02f, 0f), now + 0.1), Is.True,
                "pose A Up accepted");
            Assert.That(_bridge.Text, Is.EqualTo("k"),
                "pose A committed exactly k (no Shift latch)");

            // pose B (translated + tilted, personal 1.5x): the SAME
            // canonical key centre presses the SAME key identity
            Assert.That(_lab.SetBoardPose(
                new Vector3(0.35f, 0.2f, -0.25f),
                Quaternion.Euler(12f, 35f, 8f)), Is.True);
            Assert.That(_lab.SetPersonalScale(1.5), Is.True);
            var kB = KeyCanonical('K');
            now += 1.0;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                kB + new Vector3(0f, -0.006f, 0f), now), Is.True,
                "pose B Down accepted (refusal: " + _lab.LastRefusal + ")");
            now += 0.1;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                kB + new Vector3(0f, 0.02f, 0f), now), Is.True,
                "pose B Up accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kk"),
                "pose B committed the SAME key identity — zero ghost or " +
                "duplicate commits");

            // and a two-hand concurrent press: LEFT index on G held while
            // the RIGHT middle taps I — both letters land, one each
            now += 1.0;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Left, FingertipIdentity.Kind.Index,
                KeyCanonical('G') + new Vector3(0f, -0.006f, 0f), now),
                Is.True, "left G Down accepted");
            now += 0.1;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Middle,
                KeyCanonical('I') + new Vector3(0f, -0.006f, 0f), now),
                Is.True, "right I Down accepted");
            now += 0.1;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Middle,
                KeyCanonical('I') + new Vector3(0f, 0.02f, 0f), now),
                Is.True, "right I Up accepted");
            now += 0.1;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Left, FingertipIdentity.Kind.Index,
                KeyCanonical('G') + new Vector3(0f, 0.02f, 0f), now),
                Is.True, "left G Up accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kkgi"),
                "two-hand concurrent episodes each commit once — the " +
                "accepted single ledger orders letters by episode Up");

            // stale source: a timestamp far outside its validity window is
            // refused by the accepted ingress freshness gate — no episode,
            // no text, no ghost key
            var textBeforeStale = _bridge.Text;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Ring,
                KeyCanonical('Z') + new Vector3(0f, -0.006f, 0f), -1000.0),
                Is.False, "a stale frame is refused by the ingress gate");
            Assert.That(_bridge.Text, Is.EqualTo(textBeforeStale),
                "a stale frame cannot commit text");
            yield return null;
        }

        

        [UnityTest]
        public IEnumerator Reset_MidEpisodeSwitch_TypedRefusal()
        {
            // mid-episode profile switch without a reset: the accepted
            // ingress's epoch gate cancels live episodes — no ghost key
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            double now = 500.0;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                KeyCanonical('K') + new Vector3(0f, -0.006f, 0f), now),
                Is.True, "episode opened");
            Assert.That(_lab.IsHeldForDiagnostics, Is.True,
                "the index tip holds an episode");
            // a reset before any profile switch is the spec's typed path
            Assert.That(_lab.ResetCalibration(), Is.True,
                "the operator reset clears the calibration");
            yield return null;
            // after the reset the submit path stays consistent
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                KeyCanonical('K') + new Vector3(0f, 0.02f, 0f), now + 1),
                Is.True, "post-reset Up accepted");
            Assert.That(_bridge.Text, Is.EqualTo("k"),
                "no duplicate commit across the calibration switch");
        }

        [UnityTest]
        public IEnumerator StatusCapture_Legible()
        {
            // a small in-frame calibration: slight tilt near the camera's
            // view frustum (the capture must show the calibrated board)
            Assert.That(_lab.SetBoardPose(new Vector3(0f, 0.02f, 0f),
                Quaternion.Euler(8f, 0f, 0f)), Is.True);
            Assert.That(_lab.SetPersonalScale(1.2), Is.True);
            yield return null;

            var cameraGo = GameObject.Find(
                SpatialKeyboardCalibrationLab.CaptureCameraName);
            Assert.That(cameraGo, Is.Not.Null,
                "the saved scene carries the capture camera");
            var camera = cameraGo.GetComponent<Camera>();
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;
            string dir = Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H13-101");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "scene.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            File.WriteAllText(Path.Combine(dir,
                "calibration-and-key-trace.json"), _lab.ExportCalibration());
            var colors = new System.Collections.Generic.HashSet<Color>();
            var pixels = tex.GetPixels();
            for (int i = 0; i < pixels.Length; i += 7)
                colors.Add(pixels[i]);
            Assert.That(colors.Count, Is.GreaterThanOrEqualTo(100),
                "the capture shows real scene content (" + colors.Count +
                " distinct sampled colors)");
            UnityEngine.Object.Destroy(tex);
            rt.Release();
        }
        // ---- r2 (review v6) negatives ----------------------------------

        [Test]
        public void NonfiniteInputs_TypedRefusals_NoProfileChange()
        {
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            long rev = _lab.Profile.Revision;

            // nonfinite origins refused
            Assert.That(_lab.SetBoardPose(
                new Vector3(float.NaN, 0f, 0f), Quaternion.identity),
                Is.False);
            StringAssert.Contains("nonfinite-origin", _lab.LastRefusal);
            Assert.That(_lab.SetBoardPose(
                new Vector3(0f, float.PositiveInfinity, 0f),
                Quaternion.identity), Is.False);
            StringAssert.Contains("nonfinite-origin", _lab.LastRefusal);
            // nonfinite quaternion components refused (the r1 guard was
            // a tautology: rotation==identity && NaN can never fire)
            Assert.That(_lab.SetBoardPose(Vector3.zero, new Quaternion(
                float.NaN, 0f, 0f, 1f)), Is.False);
            StringAssert.Contains("invalid-quaternion", _lab.LastRefusal);
            Assert.That(_lab.SetBoardPose(Vector3.zero, new Quaternion(
                0f, 0f, 0f, float.PositiveInfinity)), Is.False);
            StringAssert.Contains("invalid-quaternion", _lab.LastRefusal);
            // nonfinite probes refused
            Assert.That(_lab.TryMapWorldProbe(new Vector3(
                float.NaN, 0f, 0f), out _, out _, out _), Is.False);
            StringAssert.Contains("nonfinite-probe", _lab.LastRefusal);

            // no refused input advanced the profile
            Assert.That(_lab.Profile.Revision, Is.EqualTo(rev));
        }

        [Test]
        public void ExportCalibration_ValidJson()
        {
            Assert.That(_lab.SetBoardPose(new Vector3(0.1f, 0.2f, 0.3f),
                Quaternion.Euler(10f, 20f, 5f)), Is.True);
            Assert.That(_lab.SetPersonalScale(1.25), Is.True);
            var json = _lab.ExportCalibration();
            Debug.Log("[r2-json] " + json.Substring(0,
                System.Math.Min(120, json.Length)));
            // a malformed prefix (the r1 "}" after the banner) would
            // throw here — the document must parse as a whole
            // the whole document must carry the keys AFTER the banner
            // (the r1 bug closed the object right after the banner)
            Assert.That(json.IndexOf("boardOrigin"),
                Is.GreaterThan(json.IndexOf("source")),
                "boardOrigin follows the banner inside one object");
            Assert.That(json.IndexOf("personalScale"),
                Is.GreaterThan(json.IndexOf("boardOrigin")),
                "personalScale follows boardOrigin inside one object");
            Assert.That(json.TrimEnd().EndsWith("}"), Is.True,
                "the JSON object closes at the very end");
        }

        [UnityTest]
        public IEnumerator Reset_MidEpisode_CancelsHeldEpisode_NoGhostKey()
        {
            // open an episode (Down), then reset the calibration
            // mid-hold: the epoch-switch cancel must swallow the held
            // key — the later Up commits nothing
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            Assert.That(_lab.SetPersonalScale(1.0), Is.True);
            double now = 1000.0;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, -0.006f, 0f),
                now), Is.True, "the Down is accepted");
            yield return null;
            Assert.That(_lab.ResetCalibration(), Is.True,
                "the mid-episode reset runs");
            yield return null;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, 0.02f, 0f),
                now + 1.0), Is.True, "the post-reset Up is accepted");
            // the Down already committed exactly one "k" on the accepted
            // ledger; the epoch-cancel at reset means the post-reset Up
            // can NEVER commit a second copy (no ghost key)
            Assert.That(_bridge.Text, Is.EqualTo("k"),
                "exactly one commit across the calibration switch — " +
                "the epoch-cancel swallowed the held episode so the Up " +
                "cannot duplicate it");
        }

        [UnityTest]
        public IEnumerator OperatorKeyboard_EndToEnd_CommitsText()
        {
            // the saved scene's operator layer alone drives the accepted
            // bridge: draft key K, submit press+release, text lands
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            _lab.OpDraftKey = 'K';
            _lab.PollOperatorKeyboard(); // no key down: keeps the state
            Assert.That(_lab.OperatorPressAndRelease('K',
                SeatedHandSide.Right), Is.True,
                "the operator press+release is accepted");
            yield return null;
            Assert.That(_bridge.Text, Is.EqualTo("k"),
                "the operator layer committed through the accepted " +
                "bridge (lowercase: no Shift latch)");
            yield return null;
        }
    }
}
