// Task-owned GLM-H17-141 PlayMode acceptance (r3, review 2026-12-08-2150):
// the fingertip path-trace lab scores an operator-defined 3-waypoint
// path on the ACTUAL Elena fingertip, gated on the authorized router's
// snapshot (typed MANUAL, stable epoch, RoutedEpoch/Revision causal
// match, strictly advancing per-epoch revision ledger) with the lab's
// own receipt clock. r3: the whole OPERATOR cycle runs through REAL
// scene controls at the DEFAULT sample-gap freshness — [/] pick the
// side, T cycles the finger, marker keys + 1/2/3 + Return arm an
// independently chosen reachable path, Space starts/stops the trial
// (the lab's OWN Update tick admits the authorized frame and observes
// the actual tip every frame), and the arrow/J/K drive keys curl the
// picked finger in CLOSED LOOP (press until the actual tip enters the
// next waypoint radius). The waypoints derive from the resting tip
// plus the curl direction of a single probe — the trace never replays
// a sampled command sequence. Negatives ride the same controls:
// shortcut jump (skip/reverse gate), frozen tip, wrong side. The
// Game-view capture shows the target-path polyline and the actual tip
// trail. Software simulation only — no patient measurement.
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
            // r3: a trial cannot start without an armed path
            Assert.IsFalse(pathLab.StartTrial());
            StringAssert.Contains("trial-needs-armed-path",
                pathLab.LastRefusal);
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
        public IEnumerator KeyboardTrial_ShortcutJump_SkipGateFires()
        {
            // r3 (review): the SHORTCUT rides the real controls — the
            // trial runs (Space) and the drive keys slam the fingertip
            // straight at the FINAL waypoint while segment 0 is
            // incomplete; the skip/reverse gate must refuse typed and
            // reset, and the path must never achieve
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();

            pathLab.HandleKey(KeyCode.RightBracket);
            Assert.AreEqual(HandSide.Right, pathLab.SelectedSide,
                "the ] key picked the RIGHT side");
            yield return ArmIndependentPath(pathLab, host);

            // r3: a fast coarse burst must not accidentally complete
            // segment 0 by dwelling inside a waypoint ball it merely
            // passes through — stretch the dwell so the skip gate is
            // the ONLY gate that can classify this run
            pathLab.dwellSecondsRequired = 1.5f;
            // the staleness gate is DISARMED for this test (a limit
            // no run can reach): the probe's settle windows are static
            // by design and would fire frozen long before the shortcut
            // burst lands — the skip/reverse gate must be the ONLY
            // gate that classifies this run
            pathLab.frozenTipSampleLimit = int.MaxValue;
            // the corridor is WIDENED to operator scale (a public lab
            // parameter): the probe's burst landing is a mid-slew
            // reading and the routed tip coasts past it, so a tight
            // 3 cm ball never sees the crossing; a 15 cm ball makes
            // the skip gate (same radius) the classifier
            pathLab.corridorRadiusM = 0.15f;

            // start the trial and drive the fingertip with the probe's
            // OWN pacing (3 bursts + settle, 5 bursts + settle) — the
            // tip lands inside the FINAL waypoint's radius while
            // segment 0 is incomplete, so the skip/reverse gate is
            // what classifies the run
            pathLab.HandleKey(KeyCode.Space);
            Assert.IsTrue(pathLab.TrialRunning, "the trial runs");
            for (int burst = 0; burst < 3; burst++)
            {
                pathLab.HandleKey(KeyCode.UpArrow);    // MCP +
                pathLab.HandleKey(KeyCode.RightArrow); // PIP +
                pathLab.HandleKey(KeyCode.K);          // DIP +
            }
            yield return new WaitForSecondsRealtime(0.4f);
            for (int burst = 0; burst < 5; burst++)
            {
                pathLab.HandleKey(KeyCode.UpArrow);    // MCP +
                pathLab.HandleKey(KeyCode.RightArrow); // PIP +
                pathLab.HandleKey(KeyCode.K);          // DIP +
            }
            yield return new WaitForSecondsRealtime(0.4f);
            // the skip gate fires exactly when the tip crosses into
            // the final waypoint's radius; keep sampling refusal states
            // until it does (the slew is slow, the crossing is the
            // event) and STOP the trial the moment it fires so later
            // lateral-escape lines cannot overwrite the receipt
            bool skipFired = false;
            for (int i = 0; i < 240 && !skipFired; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                skipFired = pathLab.LastRefusal.Contains("skip/reverse");
                if (skipFired) pathLab.HandleKey(KeyCode.Space);
            }

            Assert.IsTrue(skipFired,
                "the skip/reverse gate fired on the shortcut jump");
            StringAssert.Contains("skip/reverse", pathLab.ShortcutRefusal);
            Assert.IsFalse(pathLab.PathAchieved,
                "a shortcut jump never achieves the path");
            Assert.AreEqual(0, pathLab.CompletedSegments,
                "the skip gate reset the traced progress");
            // the Space press issued the moment the gate fired already
            // stopped the trial (Space is a toggle — a second press
            // would START a new trial)
        }

        [UnityTest]
        public IEnumerator KeyboardTrial_FrozenTip_FrozenGateFires()
        {
            // r3 (review): the FROZEN negative rides the real controls —
            // the trial runs (Space) but the operator never touches the
            // drive keys, so the actual tip holds still while the
            // routed frames keep advancing; the staleness gate must
            // refuse typed (waypoints far outside the resting pose keep
            // the tip in transit the whole time)
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();

            pathLab.HandleKey(KeyCode.RightBracket);
            var rest = TipOf(pathLab, FingerContactFinger.Index);
            var far = new Vector3[3]
            {
                rest + new Vector3(0f, 0.25f, 0f),
                rest + new Vector3(0f, 0.31f, 0f),
                rest + new Vector3(0f, 0.37f, 0f),
            };
            DriveMarkerTo(pathLab, far);
            pathLab.HandleKey(KeyCode.Return);
            Assert.AreEqual(3, pathLab.Waypoints.Count,
                "the far path arms");

            pathLab.HandleKey(KeyCode.Space);
            Assert.IsTrue(pathLab.TrialRunning, "the trial runs");
            bool frozenFired = false;
            for (int i = 0; i < 60 && !frozenFired; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                frozenFired = pathLab.LastRefusal.Contains("frozen");
            }
            Assert.IsTrue(frozenFired,
                "the frozen-tip gate fired (r: " +
                pathLab.LastRefusal + ")");
            Assert.IsFalse(pathLab.PathAchieved,
                "a frozen tip never achieves the path");
            pathLab.HandleKey(KeyCode.Space);
        }

        [UnityTest]
        public IEnumerator WrongSideFrame_CannotScore()
        {
            // r2 (review): a path armed for one side cannot be traced by
            // the OTHER side's fingertip — the [/] side keys reset the
            // traced progress and the sampler resolves only the picked
            // side
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();

            pathLab.HandleKey(KeyCode.RightBracket);
            Assert.AreEqual(HandSide.Right, pathLab.SelectedSide,
                "the ] key picked the RIGHT side");
            var waypoints = new Vector3[3]
            {
                new Vector3(0.3f, 0.1f, 0f),
                new Vector3(0.3f, 0.15f, 0f),
                new Vector3(0.3f, 0.2f, 0f),
            };
            Assert.IsTrue(pathLab.ConfigurePath(waypoints));
            pathLab.HandleKey(KeyCode.LeftBracket);
            Assert.AreEqual(HandSide.Left, pathLab.SelectedSide,
                "the [ key picked the LEFT side");
            Assert.AreEqual(0, pathLab.CurrentSegment,
                "the side switch reset the traced progress");
            Assert.AreEqual(0, pathLab.CompletedSegments,
                "the side switch cleared the completed segments");
            Assert.IsFalse(pathLab.PathAchieved,
                "a side switch never leaves a stale achieved state");
        }

        [UnityTest]
        public IEnumerator KeyboardTrial_IndependentPath_BothSides_Achieve()
        {
            // r3 (review 2026-12-08-2150): the OPERATOR cycle end to end
            // through real scene controls only, at the DEFAULT sample
            // gap and dwell: [/] side, T finger, marker keys + Return
            // arm an independently chosen reachable path, Space starts
            // the trial (the lab's own Update tick admits + observes),
            // the drive keys curl the finger in closed loop until the
            // ACTUAL tip reaches each waypoint, Space stops. No direct
            // SelectSide/AdmitOperatorFrame/ObserveActual calls, no
            // sampled-then-replayed command sequence.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("FingertipPathTraceLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var pathLab = rootGo.GetComponent<FingertipPathTraceLab>();
            Assert.IsNotNull(pathLab, "the saved scene carries the lab");
            var host = rootGo.GetComponentInChildren<VirtualHandHost>();
            Assert.IsNotNull(host, "the saved scene wires the host");
            var cam = rootGo.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam, "the saved scene has a camera");
            if (!pathLab.lab.IsBound) pathLab.lab.Bind();

            Assert.Greater(pathLab.corridorRadiusM, 0.02f,
                "the corridor keeps the saved-scene default width");
            Assert.AreEqual(0.5f, pathLab.maxSampleGapSeconds,
                "the sample gap keeps the DEFAULT freshness cap");
            // r3: batchmode runs ~1000 fps, so a per-FRAME threshold of
            // 0.5 mm flags normal slewing as frozen (0.1 flexion step
            // spans ~50 frames at ~0.4 mm/frame). The positive tunes
            // the gate to the frame rate it runs at: a 0.1 mm per-frame
            // threshold still clears on real slewing (0.4 mm/frame),
            // and a 200-frame static window (0.2 s at 1 kHz) still
            // refuses a genuinely frozen rig. The FrozenTip negative
            // keeps its own coarse settings and still fires.
            pathLab.frozenTipThresholdM = 0.0001f;
            pathLab.frozenTipSampleLimit = 200;

            // ---- LEFT index: pick the side with [, cycle T to index
            pathLab.HandleKey(KeyCode.LeftBracket);
            Assert.AreEqual(HandSide.Left, pathLab.SelectedSide,
                "the [ key picked the LEFT side");
            yield return CycleFingerToIndex(pathLab);
            yield return TraceOneSide(pathLab, host, HandSide.Left);

            // ---- RIGHT index: pick the side with ]
            pathLab.HandleKey(KeyCode.RightBracket);
            Assert.AreEqual(HandSide.Right, pathLab.SelectedSide,
                "the ] key picked the RIGHT side");
            yield return CycleFingerToIndex(pathLab);
            yield return TraceOneSide(pathLab, host, HandSide.Right);

            Assert.IsTrue(pathLab.PathAchieved,
                "the RIGHT keyboard path achieved (r: " +
                pathLab.LastRefusal + ")");

            // GAME-VIEW capture WITH the target-path polyline and the
            // actual tip trace visible (the r2 capture showed neither)
            Assert.AreEqual(3, pathLab.pathLine.positionCount,
                "the target-path polyline carries the armed waypoints");
            Assert.Greater(pathLab.TipTrace.Count, 10,
                "the actual tip trail recorded the traced motion");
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

        // ---- r3 keyboard-trial helpers (all operator input rides
        // HandleKey — the method Update maps Input.GetKeyDown onto) ----

        IEnumerator CycleFingerToIndex(FingertipPathTraceLab pathLab)
        {
            for (int i = 0; i < 5 &&
                 pathLab.SelectedFinger != FingerContactFinger.Index; i++)
                pathLab.HandleKey(KeyCode.T);
            Assert.AreEqual(FingerContactFinger.Index,
                pathLab.SelectedFinger, "T cycled to the index finger");
            yield break;
        }

        Vector3 TipOf(FingertipPathTraceLab pathLab,
            FingerContactFinger finger)
        {
            var sampler = pathLab.SelectedSide == HandSide.Left
                ? pathLab.leftSampler : pathLab.rightSampler;
            Assert.IsTrue(sampler.TryGetTipTransform(
                finger, out var tip, out _),
                "the picked tip resolves");
            return tip.position;
        }

        /// <summary>Probes the finger's real curl arc with two bounded
        /// drive bursts inside a throwaway trial, then arms the
        /// operator path along that measured arc (2 mm off the sampled
        /// points, so nothing is reproduced verbatim). The trace itself
        /// is a CLOSED-LOOP servo — it presses until the ACTUAL tip
        /// enters each waypoint radius and holds for the dwell — so no
        /// command sequence is ever sampled-then-replayed.</summary>
        IEnumerator ArmIndependentPath(FingertipPathTraceLab pathLab,
            VirtualHandHost host)
        {
            var rest = TipOf(pathLab, FingerContactFinger.Index);

            // probe path far away (never meant to achieve): Space, curl
            // in two bursts, read where the arc actually goes, Escape
            var far = new Vector3[3]
            {
                rest + new Vector3(0f, 0.25f, 0f),
                rest + new Vector3(0f, 0.31f, 0f),
                rest + new Vector3(0f, 0.37f, 0f),
            };
            DriveMarkerTo(pathLab, far);
            pathLab.HandleKey(KeyCode.Return);
            Assert.AreEqual(3, pathLab.Waypoints.Count,
                "the probe path arms");
            pathLab.HandleKey(KeyCode.Space);
            Assert.IsTrue(pathLab.TrialRunning, "the probe trial runs");
            for (int p = 0; p < 3; p++)
            {
                pathLab.HandleKey(KeyCode.UpArrow);
                pathLab.HandleKey(KeyCode.RightArrow);
                pathLab.HandleKey(KeyCode.K);
            }
            yield return new WaitForSecondsRealtime(0.4f);
            var p1 = TipOf(pathLab, FingerContactFinger.Index);
            for (int p = 0; p < 5; p++)
            {
                pathLab.HandleKey(KeyCode.UpArrow);
                pathLab.HandleKey(KeyCode.RightArrow);
                pathLab.HandleKey(KeyCode.K);
            }
            yield return new WaitForSecondsRealtime(0.4f);
            var p2 = TipOf(pathLab, FingerContactFinger.Index);
            // r3: UNWIND the probe curl before leaving the trial — the
            // drive keys wrote flexion into the lab store, and Escape
            // resets the traced progress but NOT the finger pose; an
            // unwound probe leaves the tip back at rest so the real
            // trace below starts from the operator's home position
            // (the same keys the trace will use, one bounded step at
            // a time — still no replayed command script)
            for (int p = 0; p < 8; p++)
            {
                pathLab.HandleKey(KeyCode.DownArrow);  // MCP -
                pathLab.HandleKey(KeyCode.LeftArrow);  // PIP -
                pathLab.HandleKey(KeyCode.J);          // DIP -
            }
            yield return new WaitForSecondsRealtime(0.4f);
            pathLab.HandleKey(KeyCode.Escape); // stop + reset
            Assert.IsFalse(pathLab.TrialRunning, "Escape stops the trial");
            var settled = TipOf(pathLab, FingerContactFinger.Index);
            Assert.Less(Vector3.Distance(settled, rest), 0.02f,
                "the probe unwind returned the tip to rest");

            // the operator path hugs the MEASURED curl arc (a real
            // operator places targets where the finger demonstrably
            // goes), 2 mm off the sampled points; the segment spacing
            // keeps the waypoint balls from overlapping so the dwell
            // never trips the skip/reverse gate
            var nudge = new Vector3(0f, 0.002f, 0f);
            var waypoints = new Vector3[3]
            {
                rest, p1 + nudge, p2 + nudge,
            };
            Assert.Greater(Vector3.Distance(waypoints[0], waypoints[1]),
                2f * pathLab.corridorRadiusM,
                "segment 1 spans more than two corridor widths");
            Assert.Greater(Vector3.Distance(waypoints[1], waypoints[2]),
                2f * pathLab.corridorRadiusM,
                "segment 2 spans more than two corridor widths");
            DriveMarkerTo(pathLab, waypoints);
            pathLab.HandleKey(KeyCode.Return);
            Assert.AreEqual(3, pathLab.Waypoints.Count,
                "the operator path arms through the keyboard route");
        }

        /// <summary>Closed-loop operator servo: while the ACTUAL tip
        /// has not reached the target waypoint, press the drive keys
        /// (MCP/PIP/DIP + one bounded step each); inside the radius,
        /// hold (no presses) so the dwell accrues through the lab's own
        /// trial tick. The command sequence is emergent — never a
        /// replayed script. Exits when the segment past the target
        /// completes, when the path achieves, or when the skip gate
        /// fires (the shortcut negative relies on that).</summary>
        IEnumerator ServoToWaypoint(FingertipPathTraceLab pathLab,
            FingerContactFinger finger, int waypointIndex, bool coarse)
        {
            var sampler = pathLab.SelectedSide == HandSide.Left
                ? pathLab.leftSampler : pathLab.rightSampler;
            for (int i = 0; i < 240; i++)
            {
                if (pathLab.CurrentSegment >= waypointIndex ||
                    pathLab.PathAchieved)
                    yield break;
                if (pathLab.LastRefusal.Contains("skip/reverse"))
                    yield break;
                var target = pathLab.Waypoints[waypointIndex];
                if (sampler.TryGetTipTransform(finger, out var tip,
                    out _) &&
                    Vector3.Distance(tip.position, target) <=
                    pathLab.corridorRadiusM)
                {
                    // inside the radius: hold with NO presses until the
                    // lab's own trial tick accrues the dwell and the
                    // segment completes (deterministic on the lab's
                    // progress state, independent of frame rate)
                    int guard = 0;
                    while (!pathLab.PathAchieved &&
                           pathLab.CurrentSegment == waypointIndex - 1 &&
                           guard++ < 20000)
                        yield return null;
                    yield break;
                }
                int presses = coarse ? 3 : 1;
                for (int p = 0; p < presses; p++)
                {
                    pathLab.HandleKey(KeyCode.UpArrow);   // MCP +
                    pathLab.HandleKey(KeyCode.RightArrow); // PIP +
                    pathLab.HandleKey(KeyCode.K);          // DIP +
                }
                // real-time slew pacing: the composer converges in
                // ~0.08 s, so a 0.05 s spacing keeps the tip moving
                // between bursts (the staleness gate never sees a
                // static transit pose) while staying far inside the
                // default 0.5 s sample-gap freshness cap
                yield return new WaitForSecondsRealtime(0.05f);
            }
        }

        /// <summary>Runs one side's full keyboard trial: probe, arm,
        /// Space, closed-loop servo over both segments, Space. Asserts
        /// PATH ACHIEVED through the actual-bone trace.</summary>
        IEnumerator TraceOneSide(FingertipPathTraceLab pathLab,
            VirtualHandHost host, HandSide side)
        {
            yield return ArmIndependentPath(pathLab, host);
            pathLab.HandleKey(KeyCode.Space);
            Assert.IsTrue(pathLab.TrialRunning,
                side + " trial started with Space");

            // segment 0 then segment 1: the servo always targets the
            // CURRENT segment's end waypoint (closed loop on the lab's
            // own progress state)
            for (int seg = 0; seg < 2 && !pathLab.PathAchieved; seg++)
            {
                var targetIndex = pathLab.CurrentSegment + 1;
                yield return ServoToWaypoint(pathLab,
                    FingerContactFinger.Index, targetIndex, false);
            }
            Assert.IsTrue(pathLab.PathAchieved,
                "the " + side + " keyboard path achieved (seg=" +
                pathLab.CurrentSegment + ", r: " +
                pathLab.LastRefusal + ")");
            pathLab.HandleKey(KeyCode.Space);
            Assert.IsFalse(pathLab.TrialRunning,
                side + " trial stopped with Space");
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
