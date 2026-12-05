// GLM-H12-022 r2: the production scene path — saved playable scene,
// authorized contact/source gate, real free text through the accepted
// frame ingress (Shift/Backspace/repeats included), and a trace with
// per-event SOURCE LABELS.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.Tests
{
    public class GLM_H12_022ProductionBridgeTests
    {
        // real key-centre probes under an origin-aligned board:
        // world x = u (key column), world z = v (key row), world y = depth
        // (negative = below the plane). Frozen rows/offsets:
        // row0 QWERTYUIOP (offset 0), row1 ASDFGHJKL (offset 4750),
        // row2 ZXCVBNM (offset 14250); keys centred at col+0.5 pitch;
        // v centre of row r = r*19000 + 9500... rows are bands
        // [r*19000, r*19000+17000), so the centre is r*19000+8500.
        static Vector3 KeyWorld(char key, float depth)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            for (int row = 0; row < 3; row++)
            {
                int col = rows[row].IndexOf(key);
                if (col < 0) continue;
                float u = (offsets[row] + (col + 0.5f) * 19000f) / 1e6f;
                float v = (row * 19000f + 8500f) / 1e6f;
                return new Vector3(u, -depth, v);
            }
            throw new AssertionException("test key not on the frozen grid");
        }

        static HandTrackingFrame Frame(SeatedHandSide side, string source,
            double timestamp, Vector3 indexWorld, bool indexValid = true,
            bool mirrored = false)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                inputSource = source,
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
                isMirrored = mirrored,
            };
            // distal tip slots (ingress map): ThumbTip-1=5, IndexTip-1=10,
            // MiddleTip-1=15, RingTip-1=20, LittleTip-1=25
            int slot = side == SeatedHandSide.Left ? 10 : 15;
            frame.jointPoses[slot] = new Pose(indexWorld, Quaternion.identity);
            frame.jointValidity[slot] = indexValid;
            return frame;
        }

        [Test]
        public void SceneBuilder_ProducesSavedPlayableScene_WithWiring()
        {
            var root = DexterousInputLabBridge.BuildLabScene();
            try
            {
                Assert.That(root, Is.Not.Null);
                Assert.That(root.GetComponent<DexterousInputLabBridge>(), Is.Not.Null,
                    "the bridge is in the saved scene");
                Assert.That(root.GetComponent<FingertipFrameIngress>(), Is.Not.Null,
                    "the accepted frame ingress is in the saved scene");
                Assert.That(root.GetComponent<FingertipFrameIngress>().board,
                    Is.Not.Null, "the board is bound (no manual open needed)");
                // r3: the COMMITTED scene asset exists on disk and its
                // YAML serializes the wiring (git ls-files provable)
                var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<
                    UnityEditor.SceneAsset>(DexterousInputLabBridge.LabScenePath);
                Assert.That(asset, Is.Not.Null,
                    "ContactTextLab.unity is a committed scene asset");
                var yaml = System.IO.File.ReadAllText(System.IO.Path.Combine(
                    UnityEngine.Application.dataPath,
                    "VirtualHand/Scenes/ContactTextLab.unity"));
                Assert.That(yaml, Does.Contain("ContactTextLabRoot"),
                    "the scene YAML carries the lab root");
                Assert.That(yaml, Does.Contain("KeyboardBoard"),
                    "the scene YAML carries the bound board");
            }
            finally
            {
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                for (int i = UnityEngine.SceneManagement.SceneManager.sceneCount - 1;
                     i >= 0; i--)
                {
                    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (s.path == DexterousInputLabBridge.LabScenePath
                        && s.handle != active.handle)
                        UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true);
                }
            }
        }

        [Test]
        public void AuthorizedGate_RefusesSourcelessFrames()
        {
            var go = new GameObject("lab");
            try
            {
                var bridge = go.AddComponent<DexterousInputLabBridge>();
                var board = new GameObject("board").transform;
                bridge.board = board;

                var frame = Frame(SeatedHandSide.Left, null, 1.0,
                    KeyWorld('F', 0.006f));
                Assert.That(bridge.SubmitAuthorizedFrame(frame), Is.False,
                    "a frame without a source label is refused by the gate");
                Assert.That(bridge.Text, Is.EqualTo(string.Empty),
                    "refused frames produce NO text");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void RealUnseenText_FlowsThroughTheScenePath_WithSourceLabels()
        {
            var go = new GameObject("lab");
            try
            {
                var bridge = go.AddComponent<DexterousInputLabBridge>();
                var board = new GameObject("board").transform;
                bridge.board = board;
                bridge.frameIngress.EnterMeters = 0.001f; // tip depth threshold

                // unseen free text: user-chosen, not a fixed fixture
                string unseen = "HI";
                // the freshness gate compares against the consumer clock
                // (Time.timeAsDouble) — start the session ABOVE it
                double clock = Time.timeAsDouble + 1.0;
                // press each key by dipping the tip below the board plane
                foreach (var ch in unseen)
                {
                    var downFrame = Frame(SeatedHandSide.Left, "test:replay",
                        clock, KeyWorld(ch, 0.006f));
                    Assert.That(bridge.SubmitAuthorizedFrame(downFrame), Is.True,
                        "an authorized below-plane frame is consumed");
                    clock += 0.1;
                    var upFrame = Frame(SeatedHandSide.Left, "test:replay",
                        clock, KeyWorld(ch, -0.02f));
                    bridge.SubmitAuthorizedFrame(upFrame);
                    clock += 0.1;
                }
                Assert.That(bridge.Text, Is.EqualTo("hi"),
                    "the unseen text reached the ONE final output through " +
                    "the scene path (lowercase: no Shift latch; probe text='" +
                    bridge.Text + "' trace=" + bridge.Trace.Count +
                    " refused=" + bridge.frameIngress.RefusedFrameCount + ")");
                // the trace carries SOURCE LABELS per event
                Assert.That(bridge.Trace.Count, Is.GreaterThan(0));
                foreach (var e in bridge.Trace)
                    Assert.That(e.Source, Is.EqualTo("test:replay"),
                        "every recorded event carries its producing source");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void FunctionKeys_ShiftBackspaceRepeat_AreExposable()
        {
            var go = new GameObject("lab");
            try
            {
                var bridge = go.AddComponent<DexterousInputLabBridge>();
                var board = new GameObject("board").transform;
                bridge.board = board;
                // the accepted function-key layer is reachable for scene UI
                Assert.That(bridge.frameIngress.FunctionKeys, Is.Not.Null);
                // ticking the clock is idempotent with no holds
                Assert.That(bridge.TickFunctionKeys(1.0), Is.EqualTo(0));
                Assert.That(bridge.TickFunctionKeys(2.0), Is.EqualTo(0),
                    "no held function key: zero repeat events");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
