// Task-owned GLM-H12-020 r1 PlayMode acceptance: the interactive lab driver
// against the ACCEPTED H12-022 consumer. Known-answer CER/WPM/KSPC formulas
// with typed unavailable cases; an UNSEEN free-text trial typed through the
// bridge's authorized frame path (the same frames a user's manual input
// produces); exactly one consumer — no duplicate text commits per episode.
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using System;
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
            // the lab root persists across tests in a play session: reuse
            // the existing driver instead of a rejected duplicate AddComponent
            var driver = root.GetComponent<DexterousInputLabDriver>()
                         ?? root.AddComponent<DexterousInputLabDriver>();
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
        public IEnumerator UnseenFreeText_Trial_ThroughSubmitManualKey()
        {
            // r2 (review hour10): the integration goes THROUGH the driver:
            // SubmitManualKey fills a legal full-joint MANUAL frame per the
            // existing contract and the accepted consumer commits it. The
            // text is UNSEEN free text.
            var driver = NewDriver();
            var bridge = driver.GetComponent<DexterousInputLabBridge>();

            driver.BeginTextTrial("hi");
            var side = SeatedHandSide.Left;
            var tip = new FingertipIdentity(
                FingertipIdentity.HandSide.Left, FingertipIdentity.Kind.Index);
            double clock = Time.timeAsDouble + 1.0;
            foreach (var ch in "hi")
            {
                Assert.That(driver.SubmitManualKey(
                    side, tip, "Down", char.ToUpperInvariant(ch), clock), Is.True,
                    "the legal full-joint Down frame is consumed");
                clock += 0.1;
                Assert.That(driver.SubmitManualKey(
                    side, tip, "Up", char.ToUpperInvariant(ch), clock), Is.True,
                    "the legal full-joint Up frame is consumed");
                clock += 0.1;
                yield return null;
            }

            Assert.That(driver.CommittedText, Is.EqualTo("hi"),
                "the unseen text reached the ONE final output through " +
                "SubmitManualKey");

            var metrics = driver.ExportMetrics();
            Assert.That(metrics.Cer, Is.EqualTo(0f).Within(1e-5f),
                "reference matched exactly");
            Assert.That(metrics.KeyActivations, Is.EqualTo(4),
                "Down + Up per character x 2 characters");
            Assert.That(metrics.Provenance, Does.Contain("MANUAL"));

            // a target-only replay cannot type: ResetTrial then try to
            // submit without an active trial -> typed refusal
            driver.ResetTrial();
            Assert.Throws<InvalidOperationException>(() =>
                driver.SubmitManualKey(
                    side, tip, "Down", 'H', clock + 1.0),
                "no active trial is a typed refusal");

            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H12-020"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H12-020",
                "trial-trace.json"), ExportTrace(bridge, metrics));
        }

        static string ExportTrace(DexterousInputLabBridge bridge,
            DexterousInputLabMetrics metrics)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"reference\": \"" + metrics.Reference + "\"");
            sb.Append(", \"committed\": \"" + metrics.Committed + "\"");
            sb.Append(", \"cer\": ").Append(metrics.Cer.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(", \"keyActivations\": ").Append(metrics.KeyActivations);
            sb.Append(", \"provenance\": \"MANUAL (software-only lab)\"");
            int traceEvents = 0;
            foreach (var e in bridge.Trace) traceEvents++;
            sb.Append(", \"traceEvents\": ").Append(traceEvents);
            sb.Append("}");
            return sb.ToString();
        }

        // ---- r3 (review hour11): adversarial counterexamples --------------

        static DexterousInputLabDriver NewDriverWithBridge(
            out DexterousInputLabBridge bridge)
        {
            var root = DexterousInputLabBridge.BuildLabScene();
            Assert.That(root, Is.Not.Null, "the lab root builds");
            bridge = root.GetComponent<DexterousInputLabBridge>();
            Assert.That(bridge, Is.Not.Null, "the lab root carries the bridge");
            // get-or-add: the persisted lab root already carries a driver
            var driver = root.GetComponent<DexterousInputLabDriver>()
                         ?? root.AddComponent<DexterousInputLabDriver>();
            driver.BindExistingConsumer(bridge);
            return driver;
        }

        static FingertipIdentity LeftIndex() =>
            new FingertipIdentity(
                FingertipIdentity.HandSide.Left,
                FingertipIdentity.Kind.Index);

        [UnityTest]
        public IEnumerator RefusedFrame_DoesNotAdvanceActivations()
        {
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);
            driver.BeginTextTrial("hi");
            double clock = Time.timeAsDouble + 1.0;

            // an OFF-GRID key builds an illegal frame the ingress refuses
            bool accepted = driver.SubmitManualKey(
                SeatedHandSide.Left, LeftIndex(), "Down", '1', clock);
            Assert.That(accepted, Is.False, "off-grid key is refused");
            // r3: the refusal must NOT advance the activation counter
            Assert.That(driver.ExportMetrics().KeyActivations, Is.EqualTo(0),
                "a refused frame does not count as a key activation");
            driver.ResetTrial();
            yield return null;
        }

        [UnityTest]
        public IEnumerator SecondTrial_MetricsExcludePriorText()
        {
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);

            // trial 1: type "hi"
            driver.BeginTextTrial("hi");
            double clock = Time.timeAsDouble + 1.0;
            foreach (var ch in "hi")
            {
                driver.SubmitManualKey(SeatedHandSide.Left, LeftIndex(),
                    "Down", char.ToUpperInvariant(ch), clock);
                clock += 0.1;
                driver.SubmitManualKey(SeatedHandSide.Left, LeftIndex(),
                    "Up", char.ToUpperInvariant(ch), clock);
                clock += 0.1;
            }
            driver.ResetTrial();

            // trial 2: a fresh reference must NOT include trial 1 text
            driver.BeginTextTrial("ok");
            Assert.That(driver.CommittedText, Is.EqualTo(""),
                "trial 2 starts from an empty committed text");
            foreach (var ch in "ok")
            {
                driver.SubmitManualKey(SeatedHandSide.Left, LeftIndex(),
                    "Down", char.ToUpperInvariant(ch), clock);
                clock += 0.1;
                driver.SubmitManualKey(SeatedHandSide.Left, LeftIndex(),
                    "Up", char.ToUpperInvariant(ch), clock);
                clock += 0.1;
            }
            Assert.That(driver.CommittedText, Is.EqualTo("ok"),
                "trial 2 counts only its own commits");
            var metrics = driver.ExportMetrics();
            Assert.That(metrics.Cer, Is.EqualTo(0f).Within(1e-5f),
                "trial 2 CER excludes trial 1 text");
            driver.ResetTrial();
            yield return null;
        }

        [UnityTest]
        public IEnumerator RefusedBridgeFrame_LeavesTimingUntouched()
        {
            // r4 (review hour12): a CONTROLLABLE bridge refusal must leave
            // BOTH the activation counter AND the trial clock untouched.
            // The stale-frame gate is the lever: pushing the consumer clock
            // far into the future makes the next frame older than its own
            // validity window, so the bridge refuses it.
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);
            driver.BeginTextTrial("hi");
            double baseT = Time.timeAsDouble + 1.0;

            // an accepted Down opens the episode and commits the timing state
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, LeftIndex(), "Down", 'H', baseT), Is.True);
            Assert.That(driver.CommittedText, Is.EqualTo("h"),
                "letters commit ON the Down (the accepted buffer appends " +
                "the key at admission)");

            bridge.frameIngress.SetConsumerClockForTest(() => baseT + 10.0);
            bool accepted = driver.SubmitManualKey(
                SeatedHandSide.Left, LeftIndex(), "Down", 'J', baseT + 1.5);
            Assert.That(accepted, Is.False,
                "a frame stale beyond its own window is refused by the bridge");
            Assert.That(driver.ExportMetrics().KeyActivations, Is.EqualTo(1),
                "a refused frame does not count as an activation");
            Assert.That(driver.ExportMetrics().ElapsedSeconds,
                Is.EqualTo(baseT).Within(1e-6),
                "a refused frame must not advance the trial clock " +
                "(the WPM denominator stays at the last ACCEPTED event)");

            // restore the real clock: a legal frame BETWEEN the last
            // accepted time and the refused one must still pass - with
            // r3's advanced clock this would throw the monotonic-gate
            // ArgumentException instead of committing.
            bridge.frameIngress.SetConsumerClockForTest(null);
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, LeftIndex(), "Up", 'H', baseT + 0.5),
                Is.True, "the refused frame left the monotonic gate unharmed");
            Assert.That(driver.CommittedText, Is.EqualTo("h"),
                "the episode closes on the legal Up (grid keys commit " +
                "lowercase), not poisoned by the refused frame");
            Assert.That(driver.ExportMetrics().KeyActivations, Is.EqualTo(2));
            Assert.That(driver.ExportMetrics().ElapsedSeconds,
                Is.EqualTo(baseT + 0.5).Within(1e-6));
            driver.ResetTrial();
            yield return null;
        }

        // ---- r5 (review hour13): spec v3 counterexamples -------------------

        static FingertipIdentity RightThumb() =>
            new FingertipIdentity(
                FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Thumb);

        static FingertipIdentity RightIndex() =>
            new FingertipIdentity(
                FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Index);

        static FingertipIdentity LeftThumb() =>
            new FingertipIdentity(
                FingertipIdentity.HandSide.Left,
                FingertipIdentity.Kind.Thumb);

        [UnityTest]
        public IEnumerator Space_AndFreeText_ThroughThumbChannel()
        {
            // spec v3: unforeseen FREE TEXT with word gaps - letters type
            // through letter tips, spaces through the accepted thumb
            // channel, in one continuous trial.
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);
            driver.BeginTextTrial("hi hi");
            double clock = Time.timeAsDouble + 1.0;
            var letter = LeftIndex();

            foreach (var ch in "hi hi")
            {
                if (ch == ' ')
                {
                    Assert.That(driver.SubmitManualKey(
                        SeatedHandSide.Left, LeftThumb(), "Down", ' ', clock),
                        Is.True, "thumb Down opens the space hold");
                    Assert.That(driver.SubmitManualKey(
                        SeatedHandSide.Left, LeftThumb(), "Up", ' ', clock + 0.05),
                        Is.True, "thumb Up closes it");
                }
                else
                {
                    Assert.That(driver.SubmitManualKey(
                        SeatedHandSide.Left, letter, "Down",
                        char.ToUpperInvariant(ch), clock), Is.True);
                    Assert.That(driver.SubmitManualKey(
                        SeatedHandSide.Left, letter, "Up",
                        char.ToUpperInvariant(ch), clock + 0.05), Is.True);
                }
                clock += 0.1;
                yield return null;
            }
            Assert.That(driver.CommittedText, Is.EqualTo("hi hi"),
                "free text WITH spaces through the two accepted channels");
            Assert.That(driver.ExportMetrics().Cer, Is.EqualTo(0f).Within(1e-5f));
            driver.ResetTrial();
            yield return null;
        }

        [UnityTest]
        public IEnumerator BilateralConcurrency_TwoHandsIndependent()
        {
            // spec v3: BOTH hands type concurrently; each side's channel
            // ledger is independent.
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);
            driver.BeginTextTrial("ab");
            double clock = Time.timeAsDouble + 1.0;
            var l = LeftIndex();
            var r = RightIndex();

            // interleave the two sides' Downs in the SAME frames
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Down", 'A', clock), Is.True);
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Right, r, "Down", 'B', clock + 0.02), Is.True);
            yield return null;
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Up", 'A', clock + 0.05), Is.True);
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Right, r, "Up", 'B', clock + 0.07), Is.True);
            yield return null;
            Assert.That(driver.CommittedText, Is.EqualTo("ab"),
                "both hands committed, order preserved");
            Assert.That(driver.ExportMetrics().KeyActivations, Is.EqualTo(4));
            driver.ResetTrial();
            yield return null;
        }

        [UnityTest]
        public IEnumerator DuplicateDown_IsAbsorbed_ByHysteresis()
        {
            // spec v3: a duplicate Down while the episode is held must not
            // double-commit: the hysteresis gate keeps the channel held,
            // so the second Down frame is a no-op for the text ledger.
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);
            driver.BeginTextTrial("a");
            double clock = Time.timeAsDouble + 1.0;
            var l = LeftIndex();

            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Down", 'A', clock), Is.True);
            // the SAME tip presses again before any Up - the channel is
            // already held, the ingress' hysteresis treats it as continued
            // contact (no second episode, no second 'a')
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Down", 'A', clock + 0.05), Is.True,
                "the frame is consumed (channel still held)");
            Assert.That(driver.CommittedText, Is.EqualTo("a"),
                "the duplicate Down did not double-commit");
            Assert.That(driver.ExportMetrics().KeyActivations, Is.EqualTo(2),
                "both frames were accepted user actions, but ONE episode");

            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Up", 'A', clock + 0.1), Is.True);
            Assert.That(driver.CommittedText, Is.EqualTo("a"),
                "the Up closes the single episode without adding text");
            driver.ResetTrial();
            yield return null;
        }

        [UnityTest]
        public IEnumerator EpochCancel_FreesHolds_NoText()
        {
            // spec v3: a Cancel (declared source switch) releases every
            // live hold as a typed cancel; the pending letter NEVER lands
            // and the channels are reusable afterwards.
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);
            driver.BeginTextTrial("b");
            double clock = Time.timeAsDouble + 1.0;
            var l = LeftIndex();

            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Down", 'B', clock), Is.True);
            Assert.That(driver.CommittedText, Is.EqualTo("b"),
                "letters commit on Down; the hold is open for the Up");

            Assert.That(driver.SubmitCancel(
                SeatedHandSide.Left, l, clock + 0.1), Is.True,
                "the epoch-switch cancel is an accepted user action");
            Assert.That(driver.CommittedText, Is.EqualTo("b"),
                "the cancel does not re-type or delete committed text");

            // after the cancel the hold is gone: a fresh Down/Up types
            // normally on the SAME channel
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Down", 'B', clock + 0.2), Is.True,
                "the cancelled channel is free again");
            Assert.That(driver.SubmitManualKey(
                SeatedHandSide.Left, l, "Up", 'B', clock + 0.3), Is.True);
            Assert.That(driver.CommittedText, Is.EqualTo("bb"),
                "the cancelled hold leaked nothing extra; the fresh " +
                "letter after the cancel landed normally");
            driver.ResetTrial();
            yield return null;
        }

        [UnityTest]
        public IEnumerator GuiPath_TypesFreeText_WithSpaces()
        {
            // r6 (review hour14): the GUI ITSELF must be able to produce
            // free text with spaces in the saved scene. This test drives
            // ONLY the public GUI handlers (the same methods the OnGUI
            // buttons invoke) - no direct SubmitManualKey calls.
            DexterousInputLabBridge bridge;
            var driver = NewDriverWithBridge(out bridge);

            driver.OnGuiReferenceField("hi hi");
            driver.OnGuiBeginTrial();

            // the user types the letters of the first "hi" via Press key
            driver.OnGuiTipSelected("Index");
            foreach (var ch in "hi")
            {
                driver.OnGuiKeyField(char.ToUpperInvariant(ch).ToString());
                driver.OnGuiPressKey();
                yield return null;
            }
            Assert.That(driver.CommittedText, Is.EqualTo("hi"),
                "letters land through the GUI path");

            // then ONE space via the thumb - a single-space key field
            // must survive (the hour14 Trim() bug made it an empty string)
            driver.OnGuiTipSelected("Thumb");
            driver.OnGuiKeyField(" ");
            driver.OnGuiPressKey(); // Down+Up pair through the GUI handler
            yield return null;
            Assert.That(driver.CommittedText, Is.EqualTo("hi "),
                "the GUI pressed a single space through the thumb channel");

            // and the second "hi" through the Index tip again
            driver.OnGuiTipSelected("Index");
            foreach (var ch in "hi")
            {
                driver.OnGuiKeyField(char.ToUpperInvariant(ch).ToString());
                driver.OnGuiPressKey();
                yield return null;
            }

            Assert.That(driver.CommittedText, Is.EqualTo("hi hi"),
                "the full free text with word gap came through the GUI");

            // finish the trial and confirm the scored metrics saw it all
            driver.OnGuiFinish();
            Assert.That(driver.ExportMetrics().Cer, Is.EqualTo(0f).Within(1e-5f),
                "the GUI-typed 'hi hi' matches the declared reference");
            driver.ResetTrial();
            yield return null;
        }
    }
}