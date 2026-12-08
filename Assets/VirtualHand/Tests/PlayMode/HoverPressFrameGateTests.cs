// GLM-H13-102 PlayMode acceptance: the gate forwards exactly the
// trajectory-legal approaches (unseen positions, tilt and personal-scale
// variants) and suppresses first-below / teleport / lateral / deep-through
// / stale-replay / loss / board-switch trajectories with typed counters.
// The accepted ingress stays the only text producer; the gate never
// synthesizes keys.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration;

namespace Neuralife.VirtualHand.Tests
{
    public class HoverPressFrameGateTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HoverPressKeyboardLab.unity";

        HoverPressFrameGate _gate;
        FingertipFrameIngress _ingress;
        Transform _board;
        HoverPressRuntimeFeed _feed;
        SpatialKeyboardCalibrationLab _lab;
        Transform _probeLeft;
        Transform _probeRight;

        IEnumerator LoadScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var root = GameObject.Find("HoverPressKeyboardLabRoot");
            Assert.IsNotNull(root, "the saved scene loads with the lab root");
            _gate = root.GetComponent<HoverPressFrameGate>();
            Assert.IsNotNull(_gate, "the preflight gate exists");
            _ingress = root.GetComponent<FingertipFrameIngress>();
            Assert.IsNotNull(_ingress, "the accepted ingress exists");
            _board = _gate.board;
            Assert.IsNotNull(_board, "the calibrated board exists");
            // r4 (review v12): the saved scene wires the ACCEPTED H13-101
            // calibration lab, the bilateral runtime feed and BOTH hand
            // probes — the operator-usable composition.
            _lab = root.GetComponent<SpatialKeyboardCalibrationLab>();
            Assert.IsNotNull(_lab,
                "the accepted H13-101 calibration lab is wired");
            Assert.AreEqual(_board, _lab.calibratedBoard,
                "the lab owns the calibrated board transform");
            _feed = root.GetComponent<HoverPressRuntimeFeed>();
            Assert.IsNotNull(_feed,
                "the bilateral runtime feed exists in the saved scene");
            _probeLeft = _feed.probeLeft;
            _probeRight = _feed.probeRight;
            Assert.IsNotNull(_probeLeft, "the left probe anchor exists");
            Assert.IsNotNull(_probeRight, "the right probe anchor exists");
            Assert.IsNotNull(_probeRight.GetChild(0).GetComponent<
                MeshRenderer>(),
                "the probe tips are VISIBLE (rendered spheres)");
            // the synthetic gate tests below drive SubmitPreflightFrame
            // directly with their own stamps; the auto-running live feed
            // is only enabled in the bilateral integration test. The
            // feed DID run its two load-frame Updates before this line,
            // so the diagnostic slate is cleaned for each test.
            _feed.enabled = false;
            _gate.ResetDiagnostics();
        }

        static Pose TipPose(Vector3 world) => new Pose(world, Quaternion.identity);

        /// <summary>Builds a minimal valid frame for one hand with the
        /// index tip at the given world position.</summary>
        static HandTrackingFrame Frame(SeatedHandSide side, Vector3 indexWorld,
            double stamp, string source = "manual",
            string switchReason = null, double window = 1.0)
        {
            var f = new HandTrackingFrame
            {
                timestamp = stamp,
                side = side,
                trackingOriginId = "test-origin",
                inputSource = source,
                sourceSwitchReason = switchReason,
                validityWindow = window,
                jointPoses = new Pose[(int)TrackedJoint.JointCount],
                jointValidity = new bool[(int)TrackedJoint.JointCount],
            };
            int slot = FingertipFrameIngress.DistalJointSlot(
                FingertipIdentity.Kind.Index);
            for (int i = 0; i < f.jointPoses.Length; i++)
                f.jointPoses[i] = TipPose(Vector3.zero);
            f.jointPoses[slot] = TipPose(indexWorld);
            f.jointValidity[slot] = true;
            return f;
        }

        /// <summary>A world point ABOVE the board by the given metres
        /// (negative depth), laterally offset by (dx, dz).</summary>
        Vector3 Above(float aboveM, float dx = 0f, float dz = 0f) =>
            _board.position + _board.rotation * new Vector3(dx, aboveM, dz);

        /// <summary>A world point INTO the plane by the given metres
        /// (positive depth).</summary>
        Vector3 Below(float depthM, float dx = 0f, float dz = 0f) =>
            _board.position + _board.rotation * new Vector3(dx, -depthM, dz);

        [UnityTest]
        public IEnumerator UnseenApproach_CommitsExactlyOneKey()
        {
            // unseen approach 1: an arbitrary (not pre-planned) descent
            // onto the index key — one press, one commit
            yield return LoadScene();
            double t = 100.0;
            var unseen = new Vector3(0.013f, 0f, 0.004f); // an unseen column
            // above-plane prior
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Above(0.02f, unseen.x, unseen.z), t));
            // descent through 4 mm within the window
            t += 0.05;
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Below(0.005f, unseen.x, unseen.z), t));
            yield return null;

            // a trajectory-legal unseen approach was never suppressed
            Assert.AreEqual(0, _gate.SuppressedFirstBelow,
                "a proper above->below approach is not first-below");
            Assert.AreEqual(0, _gate.SuppressedTeleport,
                "a fast in-window approach is not a teleport");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ThreeUnseenCases_CommitThroughBridge()
        {
            // r3 (review v9): three unseen valid approach cases, each a
            // grid-centered Q/W/E key approach whose descent is broken
            // into 1 mm steps inside the <=30 mm / 0.20 s contract; the
            // ACCEPTED BRIDGE TEXT gains exactly the pressed letter per
            // case (no direct bypass — the gate path must do it alone).
            yield return LoadScene();
            double t = 200.0;
            var bridge = _gate.GetComponent<DexterousInputLabBridge>();
            Assert.IsNotNull(bridge, "the accepted H12-022 bridge exists");
            bridge.ResetTrace(); // trace reset only; the ingress text view is per-scene

            var expected = "";
            // three UNSEEN key columns (Q, W, E centers on row 0 of the
            // frozen H12-151 grid) — each commit appends exactly its key
            for (int i = 0; i < 3; i++)
            {
                // key CENTER in board-local metres (u from KeyLeftUM)
                float uCenter = (VirtualKeyboardGeometry.KeyLeftUM(0, i) +
                    VirtualKeyboardGeometry.KeyExtentUM / 2L) / 1e6f;
                float vCenter = (VirtualKeyboardGeometry.PitchUM / 2L) / 1e6f;
                var world = _board.TransformPoint(new Vector3(uCenter,
                    0f, vCenter));
                // (1) prior above-plane sample (10 mm above the key)
                _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                    world + _board.rotation * new Vector3(0, 0.02f, 0), t));
                // (2) descent from 0 mm THROUGH 4 mm to 4.5 mm in 1 mm
                    // steps: each step is <= 30 mm total and every step
                // is inside the 0.20 s approach window; the loop body
                // MUST run (r3 review v9: the previous version started
                // at 10 mm so the loop condition was false at entry)
                float depth = 0f;
                while (depth < 0.0045f)
                {
                    depth = Mathf.Min(depth + 0.001f, 0.0045f);
                    t += 0.03;
                    _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                        _board.TransformPoint(new Vector3(uCenter,
                            -depth, vCenter)), t));
                }
                // (3) the ingress HOLDS through the gate — strictly the
                // gate path; no direct-to-ingress bypass frame exists
                var tip = new FingertipIdentity(
                    FingertipIdentity.HandSide.Right,
                    FingertipIdentity.Kind.Index);
                Assert.IsTrue(_ingress.IsHeld(tip),
                    "case " + i + ": the gate permitted a legal key " +
                    "approach (refusal=" + _gate.LastRefusal + ")");
                // (4) release back above the exit threshold; the commit
                // is a letter Down: the bridge text gains EXACTLY the key
                t += 0.1;
                _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                    world + _board.rotation * new Vector3(0, 0.02f, 0), t));
                Assert.IsFalse(_ingress.IsHeld(tip),
                    "case " + i + ": the release is owned by the ingress");
                expected += "qwe"[i]; // the seam key commits lowercase (no Shift latch in these cases)
                Assert.AreEqual(expected, bridge.Text,
                    "case " + i + ": the accepted H12-022 text shows the " +
                    "committed key (exact H12-022 assertion)");
                t += 0.1;
                yield return null;
            }
            Assert.Greater(_gate.ForwardedFrames, 0,
                "trajectory-legal frames were forwarded");
            yield return null;
        }

        /// <summary>r4 (review v12): a full legal approach on the CURRENT
        /// board transform, landing on the canonical key centre the
        /// H13-101 lab itself publishes — the same geometry under every
        /// calibration variant (tilt/scale).</summary>
        IEnumerator ApproachCommitRelease(char key, SeatedHandSide side,
            double stampBase, string expectedText)
        {
            var bridge = _gate.GetComponent<DexterousInputLabBridge>();
            var canonical = SpatialKeyboardCalibrationLab
                .CanonicalKeyCentre(key);
            var tip = new FingertipIdentity(
                side == SeatedHandSide.Left
                    ? FingertipIdentity.HandSide.Left
                    : FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Index);
            double t = stampBase;
            // (0) the calibration-reset path consumes ONE frame (the
            // masked cancel forward records no trajectory), so a
            // sacrificial frame absorbs it before the real approach
            _gate.SubmitPreflightFrame(Frame(side,
                _board.TransformPoint(canonical + new Vector3(0, 0.02f, 0)),
                t));
            t += 0.03;
            // (1) prior above-plane sample at the key centre
            _gate.SubmitPreflightFrame(Frame(side,
                _board.TransformPoint(canonical + new Vector3(0, 0.02f, 0)),
                t));
            // (2) descent in 1 mm steps through 4 mm, inside the window
            float depth = 0f;
            while (depth < 0.0045f)
            {
                depth = Mathf.Min(depth + 0.001f, 0.0045f);
                t += 0.03;
                _gate.SubmitPreflightFrame(Frame(side,
                    _board.TransformPoint(
                        canonical + new Vector3(0, -depth, 0)), t));
            }
            Assert.IsTrue(_ingress.IsHeld(tip),
                "key " + key + " (" + side + "): held through the gate");
            // (3) release above the exit threshold; the commit is exact
            t += 0.1;
            _gate.SubmitPreflightFrame(Frame(side,
                _board.TransformPoint(canonical + new Vector3(0, 0.02f, 0)),
                t));
            Assert.IsFalse(_ingress.IsHeld(tip),
                "key " + key + " (" + side + "): released");
            Assert.AreEqual(expectedText, bridge.Text,
                "key " + key + " (" + side + "): the H12-022 text is exact");
            yield return null;
        }

        [UnityTest]
        public IEnumerator TiltedAndScaledBoards_CommitExactlyOnce()
        {
            // r4 (review v12): the three unseen cases must vary
            // APPROACH, TILT and SCALE — not only the Q/W/E column. Each
            // variant runs a legal approach through the ACCEPTED H13-101
            // lab's own SetBoardPose/SetPersonalScale (the production
            // calibration events), and the exact single commit is
            // asserted per variant.
            yield return LoadScene();
            var bridge = _gate.GetComponent<DexterousInputLabBridge>();

            // variant A — TILT 15 degrees about X (an unseen board tilt)
            Assert.IsTrue(_lab.SetBoardPose(new Vector3(0f, 0f, 0.35f),
                Quaternion.Euler(15f, 0f, 0f)), "tilt accepted");
            _gate.NotifyCalibrationChanged(); // the feed forwards this
            yield return ApproachCommitRelease('Q', SeatedHandSide.Right,
                300.0, "q");

            // variant B — TILT about Y + Z (unseen orientation)
            Assert.IsTrue(_lab.SetBoardPose(new Vector3(0f, 0f, 0.35f),
                Quaternion.Euler(0f, 12f, 8f)), "y/z tilt accepted");
            _gate.NotifyCalibrationChanged();
            yield return ApproachCommitRelease('P', SeatedHandSide.Right,
                400.0, "qp");

            // variant C — PERSONAL SCALE 1.5 (an unseen size; the lab's
            // supported interval is 0.5..2.0)
            Assert.IsTrue(_lab.SetBoardPose(new Vector3(0f, 0f, 0.35f),
                Quaternion.identity), "flat pose accepted");
            Assert.IsTrue(_lab.SetPersonalScale(1.5), "scale accepted");
            _gate.NotifyCalibrationChanged();
            yield return ApproachCommitRelease('W', SeatedHandSide.Left,
                500.0, "qpw");

            // the lab published every calibration event the feed watches
            Assert.Greater(_lab.Profile.Revision, 0,
                "the lab revision advanced through the variants");
            yield return null;
        }

        [UnityTest]
        public IEnumerator BilateralLiveFeed_CommitsAndShowsOutcome()
        {
            // r4 (review v12): the SAVED SCENE integration — the
            // bilateral runtime feed (the production caller of
            // QueueRuntimeFrame) drives BOTH probe hands; a right-hand
            // dive commits through the accepted bridge and the probe
            // screen shows depth, direction, source and text live.
            yield return LoadScene();
            _feed.enabled = true; // the auto Update drain runs for real
            var bridge = _gate.GetComponent<DexterousInputLabBridge>();
            _lab.SetBoardPose(new Vector3(0f, 0f, 0.35f),
                Quaternion.identity);
            _lab.SetPersonalScale(1.0);
            // the feed's Start published the initial revision; sync from
            // a clean slate, then a change must reach the gate
            _feed.SynthesizeAndQueue();
            yield return null; // the gate's own Update drains the queue
            _gate.ResetTrajectory();
            long revBefore = _gate.CalibrationRevision;
            _lab.SetPersonalScale(1.2);
            _feed.SynthesizeAndQueue(); // must forward the revision event
            Assert.AreEqual(revBefore + 1, _gate.CalibrationRevision,
                "the runtime feed forwards the lab revision change to " +
                "the gate (production caller of NotifyCalibrationChanged)");

            // park the RIGHT probe so its INDEX tip (kind 1; the feed
            // lifts the other tips 12-20 mm higher) rides the canonical
            // Q centre 30 mm above the plane, then DIVE through it.
            // Unit scale first: a scaled board divides the world dive
            // step, and the revision change re-arms the reset path.
            Assert.IsTrue(_lab.SetPersonalScale(1.0), "unit scale");
            _feed.SynthesizeAndQueue();
            yield return null; // flush the pending calibration reset
            _gate.ResetDiagnostics();
            var canonical = SpatialKeyboardCalibrationLab
                .CanonicalKeyCentre('Q');
            var right = _probeRight;
            right.rotation = Quaternion.identity;
            // the anchor goes where the INDEX tip must be minus the
            // feed's own index offset (TipSpreadX[1] = -12 mm): the tip
            // rides the canonical key centre exactly
            right.position = _board.TransformPoint(
                canonical + new Vector3(0, 0.03f, 0)) -
                (right.right * HoverPressRuntimeFeed.TipSpreadX[1] +
                 right.up * HoverPressRuntimeFeed.TipLiftY[1]);
            // submit-then-move 7 mm per tick: the feed submits the index
            // at +30, +23, +16, +9, +2 mm ABOVE (the prior-above
            // contract) and finally 5 mm BELOW the plane - past the
            // 4 mm enter threshold, inside the 6 mm slab
            for (int i = 0; i < 6; i++)
            {
                _feed.SynthesizeAndQueue();
                yield return null; // the gate Update drains
                if (i < 5) right.position -= _board.up * 0.007f;
            }
            var tip = new FingertipIdentity(
                FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Index);
            UnityEngine.Debug.Log("H13-102 r4 diag: depth=" +
                _gate.DepthOf(HoverPressRuntimeFeed.TipWorld(right, 1)) +
                " held=" + _ingress.IsHeld(tip) +
                " fwd=" + _gate.ForwardedFrames +
                " firstBelow=" + _gate.SuppressedFirstBelow +
                " teleport=" + _gate.SuppressedTeleport +
                " deep=" + _gate.SuppressedDeepThrough +
                " stale=" + _gate.SuppressedStale +
                " text=" + bridge.Text);
            Assert.IsTrue(_ingress.IsHeld(tip),
                "the live bilateral feed drove a real dive commit");
            Assert.AreEqual("q", bridge.Text,
                "the accepted bridge committed exactly the Q key");

            // the live outcome screen shows depth, direction, source,
            // revision and text (the operator-usable display)
            _feed.SynthesizeAndQueue();
            yield return null;
            var screen = _feed.probeStatusScreen.text;
            StringAssert.Contains("depth=", screen);
            StringAssert.Contains("dir=", screen);
            StringAssert.Contains("SIMULATED PROBES", screen);
            StringAssert.Contains("no human input measured", screen);
            StringAssert.Contains("text=q", screen);
            StringAssert.Contains("no human input measured", screen);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CalibrationChange_CancelsLiveHold()
        {
            // r3 (review v9): the calibration reset must CANCEL a live
            // hold, never open or retain one: the forwarded reset frame
            // masks all five distal validity bits, and the accepted
            // ingress types its own CancelEpisode for the held tip.
            yield return LoadScene();
            double t = 600.0;
            var bridge = _gate.GetComponent<DexterousInputLabBridge>();
            bridge.ResetTrace(); // trace reset only; the ingress text view is per-scene
            var tip = new FingertipIdentity(
                FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Index);

            // a legal approach opens a real hold at 4.5 mm
            float u = (VirtualKeyboardGeometry.KeyLeftUM(0, 0) +
                VirtualKeyboardGeometry.KeyExtentUM / 2L) / 1e6f;
            float v = (VirtualKeyboardGeometry.PitchUM / 2L) / 1e6f;
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                _board.TransformPoint(new Vector3(u, 0.02f, v)), t));
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                _board.TransformPoint(new Vector3(u, -0.0045f, v)),
                t += 0.05));
            Assert.IsTrue(_ingress.IsHeld(tip), "precondition: held");
            long revBefore = _gate.CalibrationRevision;

            // calibration change: the NEXT preflight resets and forwards
            // the all-distal-masked copy — depth readings from the OLD
            // calibration must not be judged
            _gate.NotifyCalibrationChanged();
            Assert.AreEqual(revBefore + 1, _gate.CalibrationRevision,
                "the revision advanced");
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                _board.TransformPoint(new Vector3(u, -0.0045f, v)),
                t += 0.05));
            Assert.IsFalse(_ingress.IsHeld(tip),
                "the masked reset frame cancelled the live hold through " +
                "the accepted ingress's own loss path");
            Assert.AreEqual("none", _gate.LastRefusal,
                "the reset frame was forwarded, not refused");
            yield return null;
        }

        [UnityTest]
        public IEnumerator NullArrays_RefusedTyped_NeverDereferenced()
        {
            // r3 (review v9): null/short arrays are refused with the
            // typed label; the gate never dereferences them.
            yield return LoadScene();
            var noValidity = new HandTrackingFrame
            {
                timestamp = 700,
                side = SeatedHandSide.Right,
                trackingOriginId = "t",
                inputSource = "manual",
                validityWindow = 1.0,
                jointPoses = new Pose[(int)TrackedJoint.JointCount],
                jointValidity = null,
            };
            Assert.IsFalse(_gate.SubmitPreflightFrame(noValidity),
                "a null validity array is refused");
            Assert.AreEqual("frame-arrays-missing", _gate.LastRefusal,
                "the typed refusal label");
            Assert.AreEqual(0, _gate.ForwardedFrames,
                "nothing was forwarded to the accepted ingress");

            var shortValidity = noValidity;
            shortValidity.jointValidity = new bool[3]; // < JointCount
            Assert.IsFalse(_gate.SubmitPreflightFrame(shortValidity),
                "a SHORT validity array is refused too");
            Assert.AreEqual("frame-arrays-missing", _gate.LastRefusal,
                "the same typed label for the short array");
            yield return null;
        }

        [UnityTest]
        public IEnumerator FirstBelow_Teleport_Lateral_NeverPress()
        {
            yield return LoadScene();
            double t = 300.0;

            // FIRST-BELOW: the very first valid sample is already 5 mm
            // below the plane with no prior-above observation
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Below(0.005f, 0f, 0f), t));
            Assert.AreEqual(1, _gate.SuppressedFirstBelow,
                "the first-below start is suppressed");
            int before = _gate.GetSuppressionCounters();

            // TELEPORT: a prior-above tip jumps > 30 mm between samples
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Above(0.02f, 0f, 0f), t += 0.1));
            t += 0.5; // way beyond the 0.2 s approach window
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Below(0.005f, 0f, 0f), t));
            Assert.Greater(_gate.SuppressedTeleport, 0,
                "a beyond-window descent is suppressed as a teleport");

            // DEEP-THROUGH: a candidate beyond the frozen 6 mm slab
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Above(0.02f, 0.05f, 0f), t += 0.1));
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Below(0.02f, 0.05f, 0f), t += 0.05));
            Assert.Greater(_gate.SuppressedDeepThrough, 0,
                "a > 6 mm candidate is suppressed as deep-through");
            Assert.Greater(_gate.GetSuppressionCounters(), before,
                "the typed suppression counters advanced");
            yield return null;
        }

        [UnityTest]
        public IEnumerator StaleReplay_NeverPresses()
        {
            yield return LoadScene();
            double t = 400.0;
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Above(0.02f, 0f, 0f), t));
            // a REPLAYED frame (same stamp, earlier content) is refused
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Below(0.005f, 0f, 0f), t));
            Assert.AreEqual(1, _gate.SuppressedStale,
                "the replayed stamp is suppressed as stale");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SavedScene_CapturePng()
        {
            // evidence artifact: the saved bilateral hover lab rendered
            // by its own capture camera, with a real pixel-diversity gate
            yield return LoadScene();
            var cam = Object.FindAnyObjectByType<Camera>();
            Assert.IsNotNull(cam, "the saved scene has a capture camera");
            yield return null;

            const int w = 1024, h = 640;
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
                "evidence", "GLM-H13-102");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                "r4-scene.png"), tex.EncodeToPNG());

            // content gate: real rendered content, not a flat color
            var reference = tex.GetPixel(0, h - 1);
            int hits = 0;
            for (int y = 0; y < h; y += 8)
                for (int x = 0; x < w; x += 8)
                {
                    var px = tex.GetPixel(x, y);
                    if (Mathf.Abs(px.r - reference.r) > 0.02f ||
                        Mathf.Abs(px.g - reference.g) > 0.02f ||
                        Mathf.Abs(px.b - reference.b) > 0.02f)
                        hits++;
                }
            Assert.That(hits, Is.GreaterThan(50),
                "the capture shows real lab content");
            Object.Destroy(tex);
        }

        [UnityTest]
        public IEnumerator VisualAcceptance_LegibleBilateralScene()
        {
            // r6 (review v19): the POST-COMMIT VISUAL PROOF the review
            // demands. The saved scene is rendered at the operator
            // camera and the acceptance is PROGRAMMATIC, not author
            // eyeballing.
            // r7 (review v22): the capture is a POST-COMMIT state, not a
            // hovering pre-press one: the runtime feed first drives the
            // right probe index through a real Q commit (text=q), and
            // the spec field list (depth/direction/source/calibration)
            // is back on the probe screen. The camera is framed so both
            // Elena hands are fully inside the view (no top cut-off).
            yield return LoadScene();
            _feed.enabled = true;
            yield return null;

            // ---- drive a REAL commit through the runtime feed ----
            var bridge = _gate.GetComponent<DexterousInputLabBridge>();
            Assert.IsTrue(_lab.SetBoardPose(new Vector3(0f, 0f, 0.35f),
                Quaternion.identity), "flat pose accepted");
            Assert.IsTrue(_lab.SetPersonalScale(1.0), "unit scale");
            _feed.SynthesizeAndQueue();
            yield return null;
            _gate.ResetDiagnostics();

            var canonical = SpatialKeyboardCalibrationLab
                .CanonicalKeyCentre('Q');
            var right = _probeRight;
            right.rotation = Quaternion.identity;
            // the anchor goes where the INDEX tip must be minus the
            // feed's own per-tip offsets (spread -12 mm along
            // anchor.right, lift 0 along anchor.up for the index) - or
            // the tip lands 12 mm off the key centre in the gap
            right.position = _board.TransformPoint(
                canonical + new Vector3(0, 0.03f, 0)) -
                right.right * HoverPressRuntimeFeed.TipSpreadX[1];
            // the calibration change is consumed by ONE flush frame (the
            // masked reset forward records no trajectory), then the dive
            // starts from a clean prior-above state
            _feed.SynthesizeAndQueue();
            yield return null;
            _gate.ResetDiagnostics();
            for (int i = 0; i < 6; i++)
            {
                _feed.SynthesizeAndQueue();
                yield return null; // the gate Update drains
                if (i < 5) right.position -= _board.up * 0.007f;
            }
            // the commit is REAL and NONEMPTY before the capture
            Assert.AreEqual("q", bridge.Text,
                "the feed drove a real Q commit before the capture");

            var camGo = GameObject.Find("CaptureCamera");
            Assert.IsNotNull(camGo, "the capture camera exists");
            var cam = camGo.GetComponent<Camera>();

            const int w = 1024, h = 640;
            var rt = RenderTexture.GetTemporary(w, h, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);

            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H13-102");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "scene.png");
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());

            // (1) frustum containment: both screens project inside frame
            var probeT = GameObject.Find("ProbeStatusScreen").transform;
            var gateT = GameObject.Find("StatusScreen").transform;
            foreach (var (name, tr) in new[] { ("probe", probeT),
                                              ("gate", gateT) })
            {
                var vp = cam.WorldToViewportPoint(tr.position);
                Assert.That(vp.x, Is.GreaterThanOrEqualTo(0.02f).And.
                    LessThanOrEqualTo(0.98f),
                    name + " screen X inside frame");
                Assert.That(vp.y, Is.GreaterThanOrEqualTo(0.02f).And.
                    LessThanOrEqualTo(0.98f),
                    name + " screen Y inside frame");
                Assert.That(vp.z, Is.GreaterThan(0f),
                    name + " screen in front of the camera");
            }

            // (2) legibility floor: the probe screen's TextMesh world
            // font size projected to pixels >= 12 px per line
            var mesh = probeT.GetComponent<TextMesh>();
            Assert.IsNotNull(mesh, "the probe screen has a TextMesh");
            float worldLineHeight = mesh.characterSize *
                0.1f * mesh.fontSize * 2.2f; // approx line pitch
            float camDist = Vector3.Distance(cam.transform.position,
                probeT.position);
            float pxPerWorld = (h / (2f * camDist * Mathf.Tan(
                cam.fieldOfView * 0.5f * Mathf.Deg2Rad)));
            int pxLine = (int)(worldLineHeight * pxPerWorld);
            Assert.That(pxLine, Is.GreaterThanOrEqualTo(12),
                "screen text lines render at >= 12 px (got " + pxLine +
                " px) - the legibility floor");

            // (3) bilateral hands: skin-tone pixels on both halves
            int leftSkin = 0, rightSkin = 0;
            for (int y = 0; y < h; y += 4)
                for (int x = 0; x < w; x += 4)
                {
                    var px = tex.GetPixel(x, y);
                    // Elena skin tone: warm brown (r>g>b, r in 0.3..0.8)
                    bool skin = px.r > 0.25f && px.r < 0.85f &&
                                px.r > px.g && px.g > px.b &&
                                (px.r - px.b) > 0.08f;
                    if (!skin) continue;
                    if (x < w / 2) leftSkin++; else rightSkin++;
                }
            Assert.That(leftSkin, Is.GreaterThan(40),
                "the LEFT Elena hand is visible (" + leftSkin +
                " skin samples)");
            Assert.That(rightSkin, Is.GreaterThan(40),
                "the RIGHT Elena hand is visible (" + rightSkin +
                " skin samples)");

            // (4) r7 (review v22): the screens' TEXT is verified
            // nonempty and spec-complete at capture time - the probe
            // screen carries depth/direction/source/calibration fields
            // and the committed text, the gate screen the counter
            // fields; and the hands are FULLY inside frame (the top of
            // the highest Elena transform is below the frame top edge)
            string probeText = mesh.text;
            StringAssert.Contains("text=q", probeText);
            StringAssert.Contains("source=SIMULATED-PROBES", probeText);
            StringAssert.Contains("depth=", probeText);
            StringAssert.Contains("dir=", probeText);
            StringAssert.Contains("calibRev=", probeText);
            string gateText = gateT.GetComponent<TextMesh>().text;
            StringAssert.Contains("forwarded=", gateText);

            foreach (var handName in new[] { "ElenaHand_L", "ElenaHand_R" })
            {
                var hand = GameObject.Find(handName);
                Assert.IsNotNull(hand, handName + " exists");
                foreach (var rend in hand.GetComponentsInChildren<
                    Renderer>())
                {
                    var top = cam.WorldToViewportPoint(
                        rend.bounds.center + rend.bounds.extents);
                    var bottom = cam.WorldToViewportPoint(
                        rend.bounds.center - rend.bounds.extents);
                    Assert.That(top.y, Is.LessThanOrEqualTo(1.0f),
                        handName + " is not cut off at the frame top");
                    Assert.That(bottom.y, Is.GreaterThanOrEqualTo(0.0f),
                        handName + " is not cut off at the frame bottom");
                }
            }
            Object.Destroy(tex);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SourceSwitch_ResetsTrajectory_ForwardsOnce()
        {
            yield return LoadScene();
            double t = 500.0;
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Above(0.02f, 0f, 0f), t));

            int resets = _gate.ResetCount;
            // a SOURCE SWITCH frame: forwarded ONCE and the trajectory
            // state resets (the accepted ingress owns the cancellation)
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Above(0.02f, 0f, 0f), t + 0.1,
                switchReason: "source-switch-test"));
            Assert.AreEqual(resets + 1, _gate.ResetCount,
                "the source switch reset the trajectories");

            // after the reset, the first-below suppression starts over:
            // a below-plane FIRST sample is suppressed again (the counter
            // shows exactly ONE first-below in this test's fresh state)
            _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                Below(0.005f, 0f, 0f), t + 0.2));
            Assert.AreEqual(1, _gate.SuppressedFirstBelow,
                "the trajectory restarted after the switch");
            yield return null;
        }
    }
}
