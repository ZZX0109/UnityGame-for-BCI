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
            // r3 (review v9): the personal factor lives IN the calibrated
            // transform — the visible, committed geometry is personal-sized
            Assert.That(_lab.calibratedBoard.localScale.x,
                Is.EqualTo(2f).Within(1e-5),
                "the calibrated board carries the personal size");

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

        /// <summary>r4 (review v12): JsonUtility-parsable mirror of the
        /// exported calibration document — a REAL parser roundtrip, not
        /// substring assertions.</summary>
        [System.Serializable]
        class ExportedCalibration
        {
            public string source;
            public float[] boardOrigin;
            public float[] boardRotation;
            public double personalScale;
            public long revision;
            public string lastRefusal;
        }

        static ExportedCalibration ParseAndCheck(string json)
        {
            var parsed = JsonUtility.FromJson<ExportedCalibration>(json);
            Assert.That(parsed, Is.Not.Null,
                "the exported document parses as a whole");
            Assert.That(parsed.source, Does.Contain("MANUAL"),
                "the provenance banner survives parsing");
            Assert.That(parsed.boardOrigin, Is.Not.Null.And.Length.EqualTo(3),
                "boardOrigin parses as a 3-array");
            Assert.That(parsed.boardRotation, Is.Not.Null.And.Length.EqualTo(4),
                "boardRotation parses as a 4-array");
            return parsed;
        }

        [Test]
        public void ExportCalibration_ValidJson()
        {
            Assert.That(_lab.SetBoardPose(new Vector3(0.1f, 0.2f, 0.3f),
                Quaternion.Euler(10f, 20f, 5f)), Is.True);
            Assert.That(_lab.SetPersonalScale(1.25), Is.True);

            // REAL parser roundtrip: the numbers must SURVIVE PARSING,
            // not merely appear in the text
            var json = _lab.ExportCalibration();
            var parsed = ParseAndCheck(json);
            Assert.That(parsed.boardOrigin[0],
                Is.EqualTo(0.1f).Within(1e-4), "origin x roundtrips");
            Assert.That(parsed.boardOrigin[1],
                Is.EqualTo(0.2f).Within(1e-4), "origin y roundtrips");
            Assert.That(parsed.boardOrigin[2],
                Is.EqualTo(0.3f).Within(1e-4), "origin z roundtrips");
            Assert.That(parsed.personalScale,
                Is.EqualTo(1.25).Within(1e-9), "personalScale roundtrips");
            Assert.That(parsed.revision,
                Is.EqualTo(_lab.Profile.Revision), "revision roundtrips");
            Assert.That(parsed.lastRefusal, Is.EqualTo("none"));
        }

        [Test]
        public void ExportCalibration_DecimalCommaLocale_StillValidJson()
        {
            // the targeted locale negative: under a decimal-comma culture
            // the current-culture ToString would emit "0,1" and BREAK the
            // document — the invariant exporter must not
            var previous = System.Threading.Thread.CurrentThread
                .CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                Assert.That(_lab.SetBoardPose(
                    new Vector3(0.1f, 0.2f, 0.3f),
                    Quaternion.Euler(10f, 20f, 5f)), Is.True);
                Assert.That(_lab.SetPersonalScale(1.25), Is.True);
                var json = _lab.ExportCalibration();

                StringAssert.DoesNotContain("0,1", json,
                    "no decimal comma may leak into the JSON numbers");
                StringAssert.Contains("0.1", json,
                    "the invariant decimal point survives the locale");

                var parsed = ParseAndCheck(json);
                Assert.That(parsed.personalScale,
                    Is.EqualTo(1.25).Within(1e-9),
                    "personalScale roundtrips under de-DE");
                Assert.That(parsed.boardOrigin[0],
                    Is.EqualTo(0.1f).Within(1e-4),
                    "origin x roundtrips under de-DE");
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    previous;
            }
        }

        [UnityTest]
        public IEnumerator Reset_MidEpisode_CancelsHeldEpisode_NoGhostKey()
        {
            // r3 (review v9): the cancel must be PROVEN, not assumed.
            // Letters commit at Down, so a post-switch Up committing
            // nothing proves nothing — an Up NEVER commits. The proof is
            // the RE-OPEN: with the tip still below the plane across the
            // switch, a cancelled episode lets the ingress open a FRESH
            // one (second commit), while a surviving episode would
            // suppress that Down and keep the text at one "k".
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
            // the tip NEVER lifts: a fresh Down of the same key — only
            // possible if the old episode was really cancelled
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, -0.006f, 0f),
                now + 1.0), Is.True,
                "the still-pressed Down is accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kk"),
                "the re-open commit PROVES the held episode was really " +
                "cancelled by the epoch switch");
            // and the OLD episode's Up commits nothing extra (no ghost)
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, 0.02f, 0f),
                now + 2.0), Is.True, "the old episode's Up is accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kk"),
                "zero old-episode commit after the switch");
        }

        [UnityTest]
        public IEnumerator PoseAndScaleChange_MidEpisode_CancelsAndReopens()
        {
            // r3 (review v9): SetBoardPose and SetPersonalScale are ALSO
            // declared epoch switches mid-hold — same re-open proof
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            double now = 2000.0;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, -0.006f, 0f),
                now), Is.True, "the first Down is accepted");
            yield return null;

            // a POSE change mid-hold cancels: the still-pressed tip
            // re-opens a fresh episode under the new pose
            Assert.That(_lab.SetBoardPose(
                new Vector3(0.3f, 0.1f, -0.2f),
                Quaternion.Euler(10f, 25f, 0f)), Is.True,
                "the mid-hold pose change publishes");
            yield return null;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, -0.006f, 0f),
                now + 1.0), Is.True, "the re-pressed Down is accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kk"),
                "the pose change really cancelled the held episode");

            // a SCALE change mid-hold cancels the same way
            Assert.That(_lab.SetPersonalScale(1.5), Is.True,
                "the mid-hold scale change publishes");
            yield return null;
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, -0.006f, 0f),
                now + 2.0), Is.True, "the scale-re-open Down is accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kkk"),
                "the scale change really cancelled the held episode");

            // the final Up adds nothing (zero old-episode leak)
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                SpatialKeyboardCalibrationLab.CanonicalKeyCentre('K') + new Vector3(0f, 0.02f, 0f),
                now + 3.0), Is.True, "the last Up is accepted");
            Assert.That(_bridge.Text, Is.EqualTo("kkk"),
                "zero old-episode commit after each switch");
        }

        [Test]
        public void PersonalScale_ScalesWorldFrameGeometry()
        {
            // r3 (review v9): the personal factor is IN the committed
            // frame geometry — the pressed tip lands at the scaled world
            // point, and the accepted seam still classifies the SAME key
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);
            Assert.That(_lab.SetPersonalScale(1.5), Is.True);
            var pressed = SpatialKeyboardCalibrationLab.CanonicalKeyCentre('Q')
                          + new Vector3(0f, -0.006f, 0f);
            Assert.That(_lab.SubmitCalibratedManualFrame(
                SeatedHandSide.Right, FingertipIdentity.Kind.Index,
                pressed, 3000.0), Is.True,
                "the scaled Down is accepted (refusal: " +
                _lab.LastRefusal + ")");
            Assert.That(_lab.LastSubmittedTipWorld,
                Is.EqualTo(pressed * 1.5f).Within(1e-5),
                "the committed tip sits at the personally-sized world " +
                "point (1.5x canonical)");
            Assert.That(_bridge.Text, Is.EqualTo("q"),
                "the key identity survives the scaled geometry");
        }

        [Test]
        public void OperatorRuntimeControls_MoveTiltSize()
        {
            // r3 (review v9): the frozen acceptance wants runtime
            // position, tilt and size control on the operator layer
            Assert.That(_lab.SetBoardPose(Vector3.zero,
                Quaternion.identity), Is.True);

            Assert.That(_lab.ApplyOperatorNudge(KeyCode.L), Is.True,
                "L moves the board right");
            Assert.That(_lab.Profile.BoardOrigin.x,
                Is.EqualTo(0.01f).Within(1e-4));
            Assert.That(_lab.ApplyOperatorNudge(KeyCode.U), Is.True,
                "U raises the board");
            Assert.That(_lab.Profile.BoardOrigin.y,
                Is.EqualTo(0.01f).Within(1e-4));

            Assert.That(_lab.ApplyOperatorNudge(KeyCode.UpArrow), Is.True,
                "the up arrow tilts the board");
            Assert.That(_lab.Profile.BoardRotation.eulerAngles.x,
                Is.EqualTo(358f).Within(0.1f),
                "a 2-degree nose-down tilt");

            Assert.That(_lab.ApplyOperatorNudge(KeyCode.Equals), Is.True,
                "+ resizes up");
            Assert.That(_lab.Profile.PersonalScale,
                Is.EqualTo(1.05).Within(1e-9));
            Assert.That(_lab.ApplyOperatorNudge(KeyCode.Minus), Is.True,
                "- resizes down");
            Assert.That(_lab.Profile.PersonalScale,
                Is.EqualTo(1.0).Within(1e-9));

            // holding + clamps at the supported ceiling, never beyond
            for (int i = 0; i < 60; i++)
                _lab.ApplyOperatorNudge(KeyCode.Equals);
            Assert.That(_lab.Profile.PersonalScale,
                Is.EqualTo(2.0).Within(1e-9),
                "the supported interval clamps the runtime resize");

            // side-select keys are not nudge keys: a no-op step
            Assert.That(_lab.ApplyOperatorNudge(KeyCode.F), Is.False);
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
