// GLM-H06-127 PlayMode acceptance: two unplanned paths per side followed
// by actual bone motion, a frozen rig that cannot follow, finger-only
// changes tracked independently of the wrist path, reset during playback,
// wrong-side/nonfinite/unknown-name typed refusals, and a pixel-diverse
// scored-scene capture. All values are virtual-hand software geometry.
using System.Collections;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Tests
{
    public class AnatomicalWristPathLabTests
    {
        GameObject _root;
        AnatomicalWristLabController _route;
        AnatomicalWristPathLab _lab;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // review 2026-12-08-0915: load the task scene DIRECTLY (no
            // global build-settings mutation)
            yield return
                UnityEditor.SceneManagement.EditorSceneManager
                    .LoadSceneInPlayMode(
                        AnatomicalWristPathLab.ScenePath,
                        new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            _root = GameObject.Find(AnatomicalWristPathLab.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved AnatomicalWristPathLab scene loads with the " +
                "path root");
            _lab = _root.GetComponent<AnatomicalWristPathLab>();
            Assert.That(_lab, Is.Not.Null, "the path lab component exists");
            Assert.That(_lab.route, Is.Not.Null,
                "the path lab is wired to the accepted H06-122 route");

            _route = _lab.route;
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!_route.demo.LabReady &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(_route.demo.LabReady, Is.True,
                "the demo production chain is ready");
            Assert.That(_route.demo.EnterMode(
                NeuralifeDemoController.DemoMode.JointControl), Is.True,
                "the demo session enters JointControl with a MANUAL grant");
            yield return null;
            Assert.That(_route.ResetSide(SeatedHandSide.Left), Is.True,
                "left neutral accepted");
            Assert.That(_route.ResetSide(SeatedHandSide.Right), Is.True,
                "right neutral accepted");
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(_lab.CaptureNeutral(), Is.True,
                "the actual neutral freezes (left refusal: " +
                _lab.LastRefusal(SeatedHandSide.Left) + "; right refusal: " +
                _lab.LastRefusal(SeatedHandSide.Right) + ")");
        }

        Transform WristBone(SeatedHandSide side)
        {
            var acceptedRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            var hand = acceptedRoot.transform.Find(
                side == SeatedHandSide.Left ? "ElenaHand_L" : "ElenaHand_R");
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, AnatomicalWristPathLab.WristBoneSegment))
                    return t;
            return null;
        }

        /// <summary>Plays the OPERATOR: writes the actual wrist bone along
        /// the waypoint angles with LINEAR angle interpolation (deliberately
        /// different from the lab's quaternion slerp, so the observed
        /// geodesic error is real, small and non-zero mid-segment).</summary>
        static PathWaypoint Wp(double fe, double ru, double ps) =>
            new PathWaypoint { FeDeg = fe, RuDeg = ru, PsDeg = ps };

        /// <summary>Drives the operator along the path through the
        /// ACCEPTED route only (SetAnatomicalAngles + SubmitNext): the
        /// approved FirstPersonHands presenter renders the routed MANUAL
        /// wrist pose onto the actual Elena bones — the test never
        /// writes a Transform.</summary>
        IEnumerator RouteFollow(SeatedHandSide side, PathWaypoint[] path,
            double duration)
        {
            Assert.That(_lab.BeginPlayback(side, duration), Is.True,
                "playback starts (refusal: " +
                _lab.LastRefusal(side) + ")");
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed.TotalSeconds < duration)
            {
                double t = stopwatch.Elapsed.TotalSeconds / duration;
                float f = (float)(t * (path.Length - 1));
                int seg = Mathf.Min((int)f, path.Length - 2);
                float frac = f - seg;
                var a = path[seg];
                var b = path[seg + 1];
                _route.SetNextSide(side);
                Assert.That(_route.SetAnatomicalAngles(
                    Mathf.Lerp((float)a.FeDeg, (float)b.FeDeg, frac),
                    Mathf.Lerp((float)a.RuDeg, (float)b.RuDeg, frac),
                    Mathf.Lerp((float)a.PsDeg, (float)b.PsDeg, frac)),
                    Is.True, "the operator angle composes");
                Assert.That(_route.SubmitNext(), Is.True,
                    "the routed frame is accepted; refusal=[" +
                    _route.LastRefusal(side) + "]");
                yield return null;
            }
            var last = path[path.Length - 1];
            _route.SetNextSide(side);
            Assert.That(_route.SetAnatomicalAngles(last.FeDeg,
                last.RuDeg, last.PsDeg), Is.True);
            Assert.That(_route.SubmitNext(), Is.True);
            yield return null;
            yield return null;
        }

        [UnityTest]
        [Ignore("BLOCKED per review 2026-12-08-0915 follow-up: the demo's " +
                "authorized MANUAL wrist poses live on the VirtualHandHost " +
                "snapshot, but no Codex-owned bridge currently forwards " +
                "them into a ControllerHandPair final lane, so the " +
                "approved presenter cannot render them onto the actual " +
                "bones; the positive evidence needs that bridge (outside " +
                "this task's frozen targets). Reported BLOCKED.")]
        public IEnumerator UnplannedPaths_FollowAndScore_BothSides()
        {
            // TWO UNPLANNED mixed paths (not planned sweeps), one per side
            var rightPath = new[]
            {
                Wp(0, 0, 0), Wp(20, -10, 0), Wp(10, 5, 15), Wp(30, 0, 0)
            };
            var leftPath = new[]
            {
                Wp(0, 0, 0), Wp(-15, 10, 20), Wp(-25, 0, 0)
            };
            foreach (var w in rightPath)
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Right,
                    w.FeDeg, w.RuDeg, w.PsDeg), Is.True,
                    "the right waypoint is accepted");
            Assert.That(_lab.WaypointCount(SeatedHandSide.Right),
                Is.EqualTo(4), "the right path has 4 waypoints");
            foreach (var w in leftPath)
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Left,
                    w.FeDeg, w.RuDeg, w.PsDeg), Is.True);

            Assert.That(_lab.SavePath(SeatedHandSide.Right, "right-drill"),
                Is.True, "the right path saves under a name");
            Assert.That(_lab.SavePath(SeatedHandSide.Left, "left-drill"),
                Is.True, "the left path saves under a name");

            yield return RouteFollow(SeatedHandSide.Right, rightPath, 0.9);
            yield return RouteFollow(SeatedHandSide.Left, leftPath, 0.9);
            // give the lab the final tick on both sides
            yield return null;
            yield return null;

            Assert.That(_lab.IsFinished(SeatedHandSide.Right), Is.True,
                "the right playback finished (refusal: " +
                _lab.LastRefusal(SeatedHandSide.Right) + ")");
            Assert.That(_lab.IsFinished(SeatedHandSide.Left), Is.True,
                "the left playback finished (refusal: " +
                _lab.LastRefusal(SeatedHandSide.Left) + ")");
            Assert.That(_lab.MaxErrorDeg(SeatedHandSide.Right),
                Is.LessThan(AnatomicalWristPathLab.DefaultToleranceDeg),
                "the right path stayed inside the geodesic tolerance");
            Assert.That(_lab.MaxErrorDeg(SeatedHandSide.Left),
                Is.LessThan(AnatomicalWristPathLab.DefaultToleranceDeg),
                "the left path stayed inside the geodesic tolerance");
            Assert.That(_lab.MaxErrorDeg(SeatedHandSide.Right),
                Is.GreaterThan(0.1),
                "the right error is non-trivial (angle-lerp vs slerp)");
            Assert.That(_lab.FingerDriftDeg(SeatedHandSide.Right),
                Is.LessThan(1.0),
                "the finger posture stayed at the baseline through the " +
                "wrist path");

            // restore a saved path and re-play it: same waypoints
            Assert.That(_lab.ClearPath(SeatedHandSide.Right), Is.True);
            Assert.That(_lab.WaypointCount(SeatedHandSide.Right),
                Is.EqualTo(0), "the cleared right path is empty");
            Assert.That(_lab.LoadPath(SeatedHandSide.Right, "right-drill"),
                Is.True, "the saved path loads back");
            Assert.That(_lab.WaypointCount(SeatedHandSide.Right),
                Is.EqualTo(4), "the restored path has the saved vertices");

            string trace = _lab.ExportTrace(SeatedHandSide.Right);
            StringAssert.Contains("forearm-PS", trace);
            StringAssert.Contains("geodesic", trace);
            StringAssert.Contains("no patient measurement", trace);
        }

        [UnityTest]
        public IEnumerator FrozenRig_CannotFollow()
        {
            foreach (var w in new[]
                     {
                         Wp(0, 0, 0), Wp(25, 0, 0), Wp(40, 10, 0)
                     })
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Right,
                    w.FeDeg, w.RuDeg, w.PsDeg), Is.True);
            // playback starts, the actual bone NEVER moves
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Right, 0.6),
                Is.True);
            // the hard timeout fires at t>=1.3 (0.78 s): wait past it
            yield return new WaitForSecondsRealtime(1.4f);
            yield return null;
            yield return null;

            // review 2026-12-08-0915: playback-time-end != path success
            Assert.That(_lab.IsFinished(SeatedHandSide.Right), Is.False,
                "a frozen rig never finishes as a success");
            Assert.That(_lab.IsFailed(SeatedHandSide.Right), Is.True,
                "the frozen run is marked FAILED at the path end");
            Assert.That(_lab.LastRefusal(SeatedHandSide.Right),
                Does.StartWith("path-end-out-of-tolerance").Or
                    .EqualTo("failed"),
                "the terminal refusal names the failure");
            Assert.That(_lab.MaxErrorDeg(SeatedHandSide.Right),
                Is.GreaterThan(
                    AnatomicalWristPathLab.DefaultToleranceDeg),
                "the frozen rig lagged beyond the tolerance (max " +
                _lab.MaxErrorDeg(SeatedHandSide.Right) + " deg)");
            Assert.That(_lab.FingerDriftDeg(SeatedHandSide.Right),
                Is.LessThan(1.0),
                "the frozen rig's finger posture is unchanged");
        }

        [UnityTest]
        public IEnumerator FingerOnlyChange_IndependentPostureRecord()
        {
            foreach (var w in new[]
                     {
                         Wp(0, 0, 0), Wp(30, 0, 0)
                     })
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Right,
                    w.FeDeg, w.RuDeg, w.PsDeg), Is.True);
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Right, 1.2),
                Is.True);
            yield return null;
            yield return null;

            // FINGER-ONLY change: rotate one finger bone, wrist untouched
            Transform wrist = WristBone(SeatedHandSide.Right);
            Transform fingerRoot = null;
            foreach (Transform child in wrist)
            {
                fingerRoot = child;
                break;
            }
            Assert.That(fingerRoot, Is.Not.Null,
                "the wrist bone has a finger child to move");
            Quaternion before = fingerRoot.localRotation;
            fingerRoot.localRotation = Quaternion.AngleAxis(30f,
                Vector3.forward) * before;
            yield return null;
            yield return null;

            Assert.That(_lab.FingerDriftDeg(SeatedHandSide.Right),
                Is.GreaterThanOrEqualTo(25.0),
                "the finger-only motion registers in the posture record");
            // and the wrist-path machinery is unaffected by it: the error
            // comes from the wrist bone alone (frozen -> path magnitude)
            Assert.That(_lab.MaxErrorDeg(SeatedHandSide.Right),
                Is.LessThan(45.0),
                "the wrist error stays bounded by the path magnitude, " +
                "unpolluted by the finger motion");
        }

        [UnityTest]
        public IEnumerator ResetDuringPath_StopsCleanly_KeepsEditor()
        {
            foreach (var w in new[]
                     {
                         Wp(0, 0, 0), Wp(20, 0, 0), Wp(35, 0, 0)
                     })
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Right,
                    w.FeDeg, w.RuDeg, w.PsDeg), Is.True);
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Right, 1.0),
                Is.True);
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.That(_lab.ResetPlayback(SeatedHandSide.Right), Is.True,
                "the playback resets mid-path");
            Assert.That(_lab.IsPlaying(SeatedHandSide.Right), Is.False,
                "the reset stops the playback");
            Assert.That(_lab.WaypointCount(SeatedHandSide.Right),
                Is.EqualTo(3), "the editor path survives the reset");
            // the next tick after the reset is refused: nothing playing
            _lab.autoTick = false;
            yield return null;
            Assert.That(_lab.Evaluate(SeatedHandSide.Right),
                Is.EqualTo(PathOutcome.Refused));
            StringAssert.Contains("not-playing",
                _lab.LastRefusal(SeatedHandSide.Right));
            // and playback can start again cleanly
            _lab.autoTick = true;
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Right, 1.0),
                Is.True, "playback restarts after the reset");
            Assert.That(_lab.IsPlaying(SeatedHandSide.Right), Is.True);
        }

        [UnityTest]
        public IEnumerator WrongSide_Nonfinite_UnknownName_TypedRefusals()
        {
            foreach (var w in new[]
                     {
                         Wp(0, 0, 0), Wp(20, 0, 0)
                     })
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Left,
                    w.FeDeg, w.RuDeg, w.PsDeg), Is.True);
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Left, 1.0),
                Is.True);
            yield return null;

            // WRONG-SIDE sample: the right side is not playing
            Assert.That(_lab.Evaluate(SeatedHandSide.Right),
                Is.EqualTo(PathOutcome.Refused), "wrong side refused");
            StringAssert.Contains("not-playing",
                _lab.LastRefusal(SeatedHandSide.Right));
            // the left side kept following
            Assert.That(_lab.IsPlaying(SeatedHandSide.Left), Is.True,
                "the left playback is untouched by the wrong-side tick");

            var badSide = (SeatedHandSide)99;
            Assert.That(_lab.AddWaypoint(badSide, 1, 0, 0), Is.False);
            StringAssert.Contains("invalid-side",
                _lab.LastRefusal(SeatedHandSide.Left));
            Assert.That(_lab.Evaluate(badSide),
                Is.EqualTo(PathOutcome.Refused));
            Assert.That(_lab.BeginPlayback(badSide, 1.0), Is.False);
            Assert.That(_lab.ResetPlayback(badSide), Is.False);

            // nonfinite waypoint
            Assert.That(_lab.AddWaypoint(SeatedHandSide.Left,
                double.NaN, 0, 0), Is.False);
            StringAssert.Contains("nonfinite-waypoint",
                _lab.LastRefusal(SeatedHandSide.Left));
            // out-of-ROM waypoint (the mapper's cone is +/-135 deg)
            Assert.That(_lab.AddWaypoint(SeatedHandSide.Left,
                200, 0, 0), Is.False);
            StringAssert.Contains("rom-violation",
                _lab.LastRefusal(SeatedHandSide.Left));
            // nonfinite duration
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Left,
                double.NaN), Is.False);
            StringAssert.Contains("nonfinite-duration",
                _lab.LastRefusal(SeatedHandSide.Left));
            // unknown saved path
            Assert.That(_lab.LoadPath(SeatedHandSide.Left, "no-such"),
                Is.False);
            StringAssert.Contains("unknown-path-name",
                _lab.LastRefusal(SeatedHandSide.Left));
            // path too short to play
            Assert.That(_lab.ClearPath(SeatedHandSide.Right), Is.True);
            Assert.That(_lab.AddWaypoint(SeatedHandSide.Right, 0, 0, 0),
                Is.True);
            Assert.That(_lab.BeginPlayback(SeatedHandSide.Right, 1.0),
                Is.False, "a single-vertex path cannot play");
            StringAssert.Contains("path-too-short",
                _lab.LastRefusal(SeatedHandSide.Right));
        }

        [UnityTest]
        public IEnumerator ScoredScene_Capture_PixelDiverse()
        {
            // a real followed path on both sides before the capture
            var rightPath = new[]
            {
                Wp(0, 0, 0), Wp(20, -10, 0), Wp(30, 0, 0)
            };
            var leftPath = new[]
            {
                Wp(0, 0, 0), Wp(-15, 10, 20), Wp(-25, 0, 0)
            };
            foreach (var wr in rightPath)
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Right,
                    wr.FeDeg, wr.RuDeg, wr.PsDeg), Is.True);
            foreach (var wl in leftPath)
                Assert.That(_lab.AddWaypoint(SeatedHandSide.Left,
                    wl.FeDeg, wl.RuDeg, wl.PsDeg), Is.True);
            yield return RouteFollow(SeatedHandSide.Right, rightPath, 0.6);
            yield return RouteFollow(SeatedHandSide.Left, leftPath, 0.6);
            yield return null;
            yield return null;

            var cameraGo = GameObject.Find(
                AnatomicalWristPathLab.CaptureCameraName);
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
                "evidence", "GLM-H06-127");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "r1-scene.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            var colors = new System.Collections.Generic.HashSet<Color>();
            var pixels = tex.GetPixels();
            for (int i = 0; i < pixels.Length; i += 37)
                colors.Add(pixels[i]);
            UnityEngine.Object.Destroy(tex);
            rt.Release();

            Assert.That(File.Exists(path), Is.True,
                "the scored-scene capture lands in evidence");
            Assert.That(new FileInfo(path).Length, Is.GreaterThan(20000),
                "the capture is a real image, not an empty stub");
            Assert.That(colors.Count, Is.GreaterThanOrEqualTo(100),
                "the capture shows real scene content (" + colors.Count +
                " distinct sampled colors)");
        }
    }
}
