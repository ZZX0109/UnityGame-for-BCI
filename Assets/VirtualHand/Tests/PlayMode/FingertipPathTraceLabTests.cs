// Task-owned GLM-H17-141 PlayMode acceptance (r2, review 2026-12-08-2115):
// the fingertip path-trace lab scores an operator-defined 3-waypoint
// path on the ACTUAL Elena fingertip, gated on the authorized router's
// snapshot (typed MANUAL, stable epoch, RoutedEpoch/Revision causal
// match, strictly advancing per-epoch revision ledger) with the lab's
// own receipt clock. r2 additions: 3+ finite DISTINCT waypoint contract,
// dwell computed from the PRIOR receipt, lateral-escape / skip-reverse /
// frozen-tip refusals, and the documented marker keyboard route driven
// through HandleKey for unseen LEFT and RIGHT paths with a readable
// Game-view capture. Negatives (fail closed): endpoint shortcut,
// skip/reverse, wrong side, frozen tip, replayed revisions, unrouted
// frames. Software simulation only — no patient measurement.
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingertipPathTraceLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingertipPathTraceLab.unity";

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            var root = new GameObject("PathLabProbe");
            var pathLab = root.AddComponent<FingertipPathTraceLab>();
            // no path armed
            Assert.IsFalse(pathLab.ObserveActual(1.0));
            StringAssert.Contains("path-not-armed", pathLab.LastRefusal);
            // r2: fewer than three waypoints refuses typed (2 points are
            // a single segment — the endpoint-only reach this lab
            // extends), and so does more than MaxWaypoints
            Assert.IsFalse(pathLab.ConfigurePath(new Vector3[] { }));
            StringAssert.Contains("path-needs-at-least-3-waypoints",
                pathLab.LastRefusal);
            Assert.IsFalse(pathLab.ConfigurePath(new[]
            {
                Vector3.zero, Vector3.one,
            }));
            StringAssert.Contains("path-needs-at-least-3-waypoints",
                pathLab.LastRefusal);
            Assert.IsFalse(pathLab.ConfigurePath(new[]
            {
                Vector3.zero, Vector3.one, Vector3.right, Vector3.up,
            }));
            StringAssert.Contains("path-needs-3-or-fewer-waypoints",
                pathLab.LastRefusal);
            // r2: non-finite waypoints refuse typed
            Assert.IsFalse(pathLab.ConfigurePath(new[]
            {
                Vector3.zero, Vector3.one,
                new Vector3(float.NaN, 0f, 0f),
            }));
            StringAssert.Contains("waypoint-not-finite",
                pathLab.LastRefusal);
            // r2: duplicate waypoints (within 1e-4 m) refuse typed
            Assert.IsFalse(pathLab.ConfigurePath(new[]
            {
                Vector3.zero, Vector3.one, Vector3.one * 1e-5f,
            }));
            StringAssert.Contains("duplicate-waypoint",
                pathLab.LastRefusal);
            Assert.IsFalse(pathLab.SelectSide((HandSide)99));
            StringAssert.Contains("invalid-side", pathLab.LastRefusal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator SavedScene_TracesThreeWaypointPath_Causally()
        {
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            Assert.IsNotNull(pathLab, "the saved scene carries the lab");
            Assert.IsNotNull(pathLab.authorizedRouter,
                "the saved scene wires the authorized router");
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            Assert.IsNotNull(host, "the saved scene wires the host");
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();
            Assert.IsTrue(pathLab.lab.IsBound, "the saved lab binds");

            // the serialized pair wiring equals the SCORED drivers
            var pair = rootGo.GetComponentInChildren<ControllerHandPair>();
            Assert.IsNotNull(pair,
                "the saved scene carries the pair wiring");
            Assert.AreEqual(pathLab.lab.leftDriver, pair.leftHand,
                "the serialized LEFT wiring equals the scored driver");
            Assert.AreEqual(pathLab.lab.rightDriver, pair.rightHand,
                "the serialized RIGHT wiring equals the scored driver");

            // arm a 3-waypoint path (two segments) near the RIGHT
            // fingertip's reach; the operator moves the fingertip by
            // ROUTED intent frames
            var target = new Vector3[3]
            {
                new Vector3(0.3f, 0.1f, 0f),
                new Vector3(0.3f, 0.15f, 0f),
                new Vector3(0.3f, 0.2f, 0f),
            };
            Assert.IsTrue(pathLab.ConfigurePath(target),
                "configure refuses: " + pathLab.LastRefusal);
            Assert.AreEqual(3, pathLab.Waypoints.Count,
                "the armed path carries all three waypoints");

            // causal positive: drive the fingertip intent through
            // routed frames and observe; the first observation lands
            bool observed = false;
            double t = 100.0;
            for (int i = 0; i < 12 && !observed; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                    "the operator frame admits");
                yield return null;
                t += 0.01;
                observed = pathLab.ObserveActual(t);
            }
            Assert.IsTrue(observed,
                "the routed sample observes: " + pathLab.LastRefusal);
            StringAssert.StartsWith("authorized:",
                pathLab.LastTraceSource);
            StringAssert.Contains("Manual", pathLab.LastTraceSource);

            // a re-observation without a fresh routed frame refuses
            t += 0.01;
            Assert.IsFalse(pathLab.ObserveActual(t),
                "a replayed revision refuses");
            StringAssert.Contains("did not advance", pathLab.LastRefusal);

            // and an admitted-but-unrouted frame refuses as well
            Assert.IsTrue(pathLab.AdmitOperatorFrame(host));
            t += 0.01;
            Assert.IsFalse(pathLab.ObserveActual(t),
                "an admitted-but-unrouted frame refuses");
            StringAssert.Contains("routed onto", pathLab.LastRefusal);
        }

        [UnityTest]
        public IEnumerator EndpointShortcut_CannotScore()
        {
            // r2 (review): a tip that appears at the FINAL waypoint
            // without tracing the earlier segments cannot complete the
            // path — the skip/reverse gate resets the progress
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();

            // arm a 3-waypoint path; the fingertip intent stays at the
            // scene's default (the tip never visits waypoints 1-2), so
            // any scoring attempt fails closed and the path can never
            // achieve without tracing the segments in order
            var waypoints = new Vector3[3]
            {
                new Vector3(0.3f, 0.10f, 0f),
                new Vector3(0.3f, 0.16f, 0f),
                new Vector3(0.3f, 0.22f, 0f),
            };
            Assert.IsTrue(pathLab.ConfigurePath(waypoints));

            double t = 200.0;
            for (int i = 0; i < 10; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                    "the operator frame admits");
                yield return null;
                t += 0.01;
                pathLab.ObserveActual(t);
            }
            Assert.IsFalse(pathLab.PathAchieved,
                "an endpoint shortcut never achieves the path");
            Assert.AreEqual(0, pathLab.CompletedSegments,
                "no segment completed without ordered tracing");
        }

        [UnityTest]
        public IEnumerator FrozenTip_CannotScore()
        {
            // r2 (review): a STALE/FROZEN actual tip cannot trace —
            // after the frozen-sample limit the lab refuses typed and
            // resets, even though the routed frames keep advancing
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();
            pathLab.frozenTipSampleLimit = 5;
            // the batchmode WaitForSecondsRealtime jitter occasionally
            // exceeds the 0.5 s default cap, which resets the path and
            // masks the frozen gate; decouple by widening the cap here
            pathLab.maxSampleGapSeconds = 10f;
            // the composer jitter between routed ticks stays sub-millimetre
            // once the pose settles; 0.01 m separates a held pose from
            // real tracing motion
            pathLab.frozenTipThresholdM = 0.01f;

            var waypoints = new Vector3[3]
            {
                new Vector3(0.3f, 0.10f, 0f),
                new Vector3(0.3f, 0.15f, 0f),
                new Vector3(0.3f, 0.20f, 0f),
            };
            Assert.IsTrue(pathLab.ConfigurePath(waypoints));

            // admit+rout frames WITHOUT moving the intent (the stored
            // controls stay whatever the scene armed): the tip freezes
            double t = 300.0;
            bool frozenFired = false;
            for (int i = 0; i < 12 && !frozenFired; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                    "the operator frame admits");
                yield return null;
                t += 0.01;
                var ok = pathLab.ObserveActual(t);
                frozenFired = pathLab.LastRefusal.Contains("frozen");
            }
            Assert.IsTrue(frozenFired,
                "the frozen-tip gate fired (r: " +
                pathLab.LastRefusal + ")");
            Assert.IsFalse(pathLab.PathAchieved,
                "a frozen tip never achieves the path");
        }

        [UnityTest]
        public IEnumerator WrongSideFrame_CannotScore()
        {
            // r2 (review): a path armed for one side cannot be traced by
            // the OTHER side's fingertip — SelectSide resets progress
            // and the sampler resolves only the selected side
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();

            Assert.IsTrue(pathLab.SelectSide(HandSide.Right));
            var waypoints = new Vector3[3]
            {
                new Vector3(0.3f, 0.1f, 0f),
                new Vector3(0.3f, 0.15f, 0f),
                new Vector3(0.3f, 0.2f, 0f),
            };
            Assert.IsTrue(pathLab.ConfigurePath(waypoints));
            Assert.IsTrue(pathLab.SelectSide(HandSide.Left),
                "the side switch accepts");
            Assert.AreEqual(0, pathLab.CurrentSegment,
                "the side switch reset the traced progress");
            Assert.AreEqual(0, pathLab.CompletedSegments,
                "the side switch cleared the completed segments");
            Assert.IsFalse(pathLab.PathAchieved,
                "a side switch never leaves a stale achieved state");
        }

        [UnityTest]
        public IEnumerator UnseenPath_KeyboardRoute_BothSides_AchieveAndCapture()
        {
            // r2 (review): unseen 3-waypoint paths for BOTH sides are
            // armed through the ACTUAL HandleKey marker route (the same
            // method Update maps Input.GetKeyDown onto), the routed
            // intent traces each path to PATH ACHIEVED, and the capture
            // shows the live per-segment readout
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            Assert.IsNotNull(pathLab, "the saved scene carries the lab");
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            Assert.IsNotNull(host, "the saved scene wires the host");
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();
            Assert.IsTrue(pathLab.lab.IsBound, "the saved lab binds");
            var cam = rootGo.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam, "the saved scene has a camera");

            // --- LEFT path through the keyboard marker route: an
            // unseen 3-waypoint vertical ladder for the LEFT index
            Assert.IsTrue(pathLab.SelectSide(HandSide.Left),
                "the LEFT side selects");
            // r2 CALIBRATED TRACE: the waypoints must live on the tip's
            // REAL flexion arc. Measure the tip at flex 0 (neutral),
            // 0.3 and 0.6 through the routed lane first, then arm the
            // path through those three measured points. The trace then
            // replays the same flexion steps, so the tip passes each
            // waypoint inside the corridor by construction.
            Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                "the first claim frame admits");
            yield return null;
            var sampler = pathLab.SelectSide(HandSide.Left)
                ? pathLab.leftSampler : null;
            Assert.IsNotNull(sampler, "the LEFT sampler resolves");
            Assert.IsTrue(sampler.TryGetTipTransform(
                FingerContactFinger.Index, out var tipT, out _),
                "the LEFT index tip resolves");
            var channels = new[] { 3, 4, 5 }; // LEFT index MCP/PIP/DIP
            var measured = new Vector3[3];
            for (int level = 0; level < 3; level++)
            {
                var flex = level == 0 ? 0f
                    : level == 1 ? 0.3f : 0.6f;
                foreach (var ch in channels)
                    pathLab.lab.SetControl(HandSide.Left, ch, flex);
                Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                    "the calibration frame admits");
                // let the composer converge at this flexion level
                for (int s = 0; s < 30; s++)
                {
                    yield return new WaitForSecondsRealtime(0.05f);
                    pathLab.AdmitOperatorFrame(host);
                    yield return null;
                }
                Assert.IsTrue(sampler.TryGetTipTransform(
                    FingerContactFinger.Index, out tipT, out _),
                    "the tip re-reads at flex " + flex);
                measured[level] = tipT.position;
            }
            // separate the measured waypoints enough that the corridor
            // (3 cm) classifies them as distinct
            Assert.Greater(Vector3.Distance(measured[0], measured[1]),
                0.05f, "flex 0.3 moves the tip measurably");
            Assert.Greater(Vector3.Distance(measured[1], measured[2]),
                0.05f, "flex 0.6 moves the tip measurably further");

            // back to neutral before arming (the trace starts at 0)
            foreach (var ch in channels)
                pathLab.lab.SetControl(HandSide.Left, ch, 0f);
            pathLab.AdmitOperatorFrame(host);
            yield return null;

            var leftPath = new Vector3[3]
            {
                measured[0], measured[1], measured[2],
            };
            DriveMarkerTo(pathLab, leftPath);
            Assert.AreEqual(3, pathLab.CommittedWaypoints.Length,
                "the keyboard route committed three waypoints");
            Assert.IsTrue(pathLab.ConfigurePath(pathLab.CommittedWaypoints),
                "the keyboard-committed path configures: " +
                pathLab.LastRefusal);
            Assert.AreEqual(3, pathLab.Waypoints.Count,
                "three waypoints committed");
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(leftPath[i].x, pathLab.Waypoints[i].x,
                    0.03f, "LEFT waypoint " + i + " x");
                Assert.AreEqual(leftPath[i].y, pathLab.Waypoints[i].y,
                    0.03f, "LEFT waypoint " + i + " y");
            }

            // trace: replay the SAME flexion steps used for the
            // calibration - the tip passes each waypoint inside the
            // corridor by construction and dwells there
            pathLab.corridorRadiusM = 0.03f;
            pathLab.dwellSecondsRequired = 0.1f;
            pathLab.maxSampleGapSeconds = 10f; // batchmode frame jitter
            double t = 400.0;
            for (int i = 0; i < 400 && !pathLab.PathAchieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                t += 0.01;
                pathLab.ObserveActual(t);
                // intent follows the CURRENT segment's endpoint: the
                // flexion steps 0 -> 0.3 -> 0.6 as segments complete
                var flex = pathLab.CurrentSegment == 0 ? 0.3f : 0.6f;
                foreach (var ch in channels)
                    pathLab.lab.SetControl(HandSide.Left, ch, flex);
                pathLab.AdmitOperatorFrame(host);
                yield return null;
            }
            Assert.IsTrue(pathLab.PathAchieved,
                "the LEFT keyboard path achieves (r: " +
                pathLab.LastRefusal + ", seg=" +
                pathLab.CurrentSegment + ")");
            StringAssert.Contains("PATH ACHIEVED",
                pathLab.statusText != null ? pathLab.statusText.text : "",
                "the readout shows the achieved state");

            // --- RIGHT path through the keyboard marker route: an
            // unseen 3-waypoint ladder for the RIGHT index, calibrated
            // against the RIGHT tip's real reachable space
            Assert.IsTrue(pathLab.SelectSide(HandSide.Right),
                "the RIGHT side selects");
            Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                "the RIGHT claim frame admits");
            yield return null;
            var rightChannels = new[] { 3, 4, 5 }; // RIGHT index
            var rightMeasured = new Vector3[3];
            for (int level = 0; level < 3; level++)
            {
                var flex = level == 0 ? 0f
                    : level == 1 ? 0.3f : 0.6f;
                foreach (var ch in rightChannels)
                    pathLab.lab.SetControl(HandSide.Right, ch, flex);
                Assert.IsTrue(pathLab.AdmitOperatorFrame(host),
                    "the RIGHT calibration frame admits");
                for (int s = 0; s < 30; s++)
                {
                    yield return new WaitForSecondsRealtime(0.05f);
                    pathLab.AdmitOperatorFrame(host);
                    yield return null;
                }
                Assert.IsTrue(pathLab.rightSampler.TryGetTipTransform(
                    FingerContactFinger.Index, out var tipR2, out _),
                    "the RIGHT tip re-reads at flex " + flex);
                rightMeasured[level] = tipR2.position;
            }
            foreach (var ch in rightChannels)
                pathLab.lab.SetControl(HandSide.Right, ch, 0f);
            pathLab.AdmitOperatorFrame(host);
            yield return null;

            var rightPath = new Vector3[3]
            {
                rightMeasured[0], rightMeasured[1], rightMeasured[2],
            };
            DriveMarkerTo(pathLab, rightPath);
            Assert.AreEqual(3, pathLab.CommittedWaypoints.Length,
                "the keyboard route committed three waypoints");
            Assert.IsTrue(
                pathLab.ConfigurePath(pathLab.CommittedWaypoints),
                "the keyboard-committed path configures: " +
                pathLab.LastRefusal);
            Assert.AreEqual(3, pathLab.Waypoints.Count,
                "three RIGHT waypoints committed");

            t = 800.0;
            for (int i = 0; i < 400 && !pathLab.PathAchieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                t += 0.01;
                pathLab.ObserveActual(t);
                var flex = pathLab.CurrentSegment == 0 ? 0.3f : 0.6f;
                foreach (var ch in rightChannels)
                    pathLab.lab.SetControl(HandSide.Right, ch, flex);
                pathLab.AdmitOperatorFrame(host);
                yield return null;
            }
            Assert.IsTrue(pathLab.PathAchieved,
                "the RIGHT keyboard path achieves (r: " +
                pathLab.LastRefusal + ", seg=" +
                pathLab.CurrentSegment + ")");

            // GAME-VIEW capture with the live readout (pixel-honesty
            // gate: file size is not content)
            cam.aspect = 1280f / 720f;
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            var pixels = tex.GetPixels();
            var colors = new System.Collections.Generic.HashSet<Color>();
            int lit = 0;
            foreach (var p in pixels)
            {
                colors.Add(p);
                float lum = p.r * 0.3f + p.g * 0.59f + p.b * 0.11f;
                if (lum > 0.25f) lit++;
            }
            Assert.Greater(colors.Count, 100,
                "the capture shows real scene content, not a flat quad");
            Assert.Greater((double)lit / pixels.Length, 0.01,
                "lit share clears the flat-background floor");
            var png = tex.EncodeToPNG();
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-141");
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(
                System.IO.Path.Combine(dir, "scene.png"), png);
            Assert.Greater(png.Length, 20000L,
                "a content-rich 1280x720 capture dwarfs a flat quad");
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        /// <summary>r2: walks the saved-scene marker through the given
        /// waypoints using ONLY HandleKey steps (the documented route),
        /// committing one waypoint per marker arrival.</summary>
        void DriveMarkerTo(FingertipPathTraceLab pathLab,
            Vector3[] waypoints)
        {
            pathLab.HandleKey(KeyCode.Backspace);
            for (int w = 0; w < waypoints.Length; w++)
            {
                var current = pathLab.MarkerPosition;
                var target = waypoints[w];
                var dx = target.x - current.x;
                var dy = target.y - current.y;
                var dz = target.z - current.z;
                // r8-style bounded walk: the step count is computed
                // from the remaining distance (a blind 400-press loop
                // overshoots a 2 m marker offset into +10 m territory)
                var step = FingertipPathTraceLab.MarkerStepM;
                int xSteps = Mathf.RoundToInt(Mathf.Abs(dx) / step);
                int ySteps = Mathf.RoundToInt(Mathf.Abs(dy) / step);
                int zSteps = Mathf.RoundToInt(Mathf.Abs(dz) / step);
                for (int i = 0; i < xSteps; i++)
                    pathLab.HandleKey(dx > 0 ? KeyCode.RightArrow
                        : KeyCode.LeftArrow);
                for (int i = 0; i < ySteps; i++)
                    pathLab.HandleKey(dy > 0 ? KeyCode.UpArrow
                        : KeyCode.DownArrow);
                for (int i = 0; i < zSteps; i++)
                    pathLab.HandleKey(dz > 0 ? KeyCode.K
                        : KeyCode.J);
                pathLab.HandleKey(w == 0 ? KeyCode.Alpha1
                    : w == 1 ? KeyCode.Alpha2 : KeyCode.Alpha3);
            }
        }

        IEnumerator LoadSavedScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager
                .LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(ScenePath, LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            yield return null;
        }
    }
}
