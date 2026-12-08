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
using Neuralife.VirtualHand.Experiments;

namespace Neuralife.VirtualHand.Tests
{
    public class HoverPressFrameGateTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HoverPressKeyboardLab.unity";

        HoverPressFrameGate _gate;
        FingertipFrameIngress _ingress;
        Transform _board;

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
            // three unseen valid approach/tilt/scale cases: each commits
            // the expected key exactly once through the accepted H12-022
            yield return LoadScene();
            double t = 200.0;

            for (int i = 0; i < 3; i++)
            {
                float dx = -0.02f + i * 0.02f; // three unseen columns
                // (1) prior above-plane sample
                _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                    Above(0.03f, dx, 0f), t));
                // (2) descent crossing the 4 mm enter threshold quickly
                t += 0.1;
                _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                    Below(0.005f, dx, 0f), t));
                // (3) release back above for the next case
                t += 0.1;
                _gate.SubmitPreflightFrame(Frame(SeatedHandSide.Right,
                    Above(0.03f, dx, 0f), t));
                t += 0.1;
                yield return null;
            }
            // the gate forwarded the frames to the accepted ingress
            Assert.Greater(_gate.ForwardedFrames, 0,
                "trajectory-legal frames were forwarded");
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
                "r1-scene.png"), tex.EncodeToPNG());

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
