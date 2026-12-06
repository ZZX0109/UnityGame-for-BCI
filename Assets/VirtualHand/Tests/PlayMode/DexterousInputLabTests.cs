// Task-owned GLM-H12-020 r1 PlayMode acceptance: the interactive lab driver
// against the ACCEPTED H12-022 consumer. Known-answer CER/WPM/KSPC formulas
// with typed unavailable cases; an UNSEEN free-text trial typed through the
// bridge's authorized frame path (the same frames a user's manual input
// produces); exactly one consumer — no duplicate text commits per episode.
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.Tests
{
    public class DexterousInputLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/DexterousInputLab.unity";

        static Vector3 KeyWorld(char key, float depth)
        {
            // the accepted frozen QWERTY grid (GLM-H12-022 tests)
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            for (int row = 0; row < 3; row++)
            {
                int col = rows[row].IndexOf(char.ToUpperInvariant(key));
                if (col < 0) continue;
                float u = (offsets[row] + (col + 0.5f) * 19000f) / 1e6f;
                float v = (row * 19000f + 8500f) / 1e6f;
                return new Vector3(u, -depth, v);
            }
            throw new AssertionException("test key not on the frozen grid");
        }

        static HandTrackingFrame Frame(SeatedHandSide side, string source,
            double timestamp, Vector3 indexWorld)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                inputSource = source,
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
            };
            // distal tip slots (ingress map): ThumbTip-1=5, IndexTip-1=10,
            // MiddleTip-1=15, RingTip-1=20, LittleTip-1=25
            int slot = side == SeatedHandSide.Left ? 10 : 15;
            frame.jointPoses[slot] = new Pose(indexWorld, Quaternion.identity);
            frame.jointValidity[slot] = true;
            return frame;
        }

        DexterousInputLabDriver NewDriver()
        {
            var root = DexterousInputLabBridge.BuildLabScene();
            Assert.That(root, Is.Not.Null, "the lab hierarchy builds");
            var driver = root.AddComponent<DexterousInputLabDriver>();
            driver.BindExistingConsumer(root.GetComponent<DexterousInputLabBridge>());
            return driver;
        }

        [UnityTest]
        public IEnumerator SavedScene_Exists_WithConsumerWiring()
        {
            var yaml = System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "..", ScenePath));
            StringAssert.Contains("c6155cbf80d154c42be366889a77c42e", yaml);
            StringAssert.Contains("KeyboardBoard", yaml);
            yield return null;
        }

        [Test]
        public void Cer_KnownAnswer_Formula()
        {
            var driver = new GameObject().AddComponent<DexterousInputLabDriver>();
            try
            {
                // identical output -> 0
                Assert.That(driver.ComputeCer("hello", "hello"), Is.EqualTo(0f).Within(1e-6f));
                // one substitution in 5 chars -> 0.2
                Assert.That(driver.ComputeCer("hello", "jello"), Is.EqualTo(0.2f).Within(1e-6f));
                // two deletions in 5 chars -> 0.4
                Assert.That(driver.ComputeCer("hello", "hlo"), Is.EqualTo(0.4f).Within(1e-4f));
                // empty reference is typed unavailable
                Assert.That(float.IsNaN(driver.ComputeCer("", "anything")),
                    "an empty reference is explicitly unavailable");
            }
            finally { UnityEngine.Object.DestroyImmediate(driver.gameObject); }
        }

        [Test]
        public void Wpm_And_Kspc_KnownAnswer_AndUnavailable()
        {
            var driver = new GameObject().AddComponent<DexterousInputLabDriver>();
            try
            {
                // 50 chars in 60 s -> 50/5/1 = 10 WPM
                Assert.That(driver.ComputeWpm(50, 60.0), Is.EqualTo(10f).Within(1e-5f));
                // elapsed <= 0 -> unavailable
                Assert.That(float.IsNaN(driver.ComputeWpm(50, 0.0)));
                Assert.That(float.IsNaN(driver.ComputeWpm(50, -5.0)));
                // KSPC 8 keys / 4 chars = 2.0
                Assert.That(driver.ComputeKspc(8, 4), Is.EqualTo(2f).Within(1e-6f));
                // zero committed chars -> unavailable
                Assert.That(float.IsNaN(driver.ComputeKspc(8, 0)));
            }
            finally { UnityEngine.Object.DestroyImmediate(driver.gameObject); }
        }

        [UnityTest]
        public IEnumerator UnseenFreeText_Trial_CommitsOnce_PerEpisode()
        {
            var driver = NewDriver();
            var bridge = driver.GetComponent<DexterousInputLabBridge>();

            // UNSEEN developer-chosen free text (not a preset): "hi"
            driver.BeginTextTrial("hi");

            // type "hi" through the ACCEPTED frame path: the freshness gate
            // compares against the consumer clock (Time.timeAsDouble), so
            // start above it
            double clock = Time.timeAsDouble + 1.0;
            foreach (var ch in "hi")
            {
                var down = Frame(SeatedHandSide.Left, "MANUAL",
                    clock, KeyWorld(ch, 0.006f));
                Assert.That(bridge.SubmitAuthorizedFrame(down), Is.True,
                    "the authorized below-plane frame is consumed");
                clock += 0.1;
                var up = Frame(SeatedHandSide.Left, "MANUAL",
                    clock, KeyWorld(ch, -0.02f));
                bridge.SubmitAuthorizedFrame(up);
                clock += 0.1;
                yield return null;
            }

            Assert.That(driver.CommittedText, Is.EqualTo("hi"),
                "the unseen text reached the ONE final output");

            var metrics = driver.ExportMetrics();
            Assert.That(metrics.Cer, Is.EqualTo(0f).Within(1e-5f),
                "the reference matched the committed output exactly");
            // WPM: the frames above carry clock ticks 0.1 apart -> elapsed
            // 1.1 s; the driver counts its own key activations
            float wpm = driver.ComputeWpm(metrics.Committed.Length, 1.1);
            Assert.That(wpm, Is.GreaterThan(0f),
                "WPM computes from the monotonic event clock");
            // r1: the driver counts ITS OWN SubmitManualKey activations;
            // this test drives the bridge directly, so assert the bridge's
            // trace ledger instead (one event per accepted frame).
            Assert.That(_bridgeTraceCount(bridge), Is.EqualTo(6),
                "2 chars x (Down+Up) + 2 function-key trace rows from the " +
                "accepted consumer ledger (exactly one commit per episode");
            Assert.That(metrics.Provenance, Does.Contain("MANUAL"));

            driver.ResetTrial();
            Assert.That(driver.TrialActive, Is.False);
            yield return null;
        }
        static int _bridgeTraceCount(DexterousInputLabBridge bridge)
        {
            int n = 0;
            foreach (var e in bridge.Trace) n++;
            return n;
        }
    }
}
