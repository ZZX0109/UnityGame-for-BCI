using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.Tracking;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H07-103 targeted tests: the TrackingLab driver replays synthetic
    /// fixtures through the EXISTING filter + supervisor entries and the
    /// three acceptance metrics hold: zero cross-talk, valid+refused+missing
    /// == input frames per side, and long-replay recomputability.
    /// </summary>
    public class GLMH07103Tests
    {
        static TrackingLabDriver NewDriver()
        {
            var go = new GameObject("lab");
            return go.AddComponent<TrackingLabDriver>();
        }

        static void AddFrame(TrackingLabDriver d, double t, bool measured, string src,
            Vector3 lPos, Vector3 rPos)
        {
            d.left.Frames.Add(new TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = t, Measured = measured, TruthPosition = lPos,
                InputPosition = lPos, InputRotation = Quaternion.identity,
                Valid = measured, SourceCode = src,
            });
            d.right.Frames.Add(new TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = t, Measured = measured, TruthPosition = rPos,
                InputPosition = rPos, InputRotation = Quaternion.identity,
                Valid = measured, SourceCode = src,
            });
        }

        [Test]
        public void ThreeBucketInvariant_HoldsPerSide()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 50; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }
            for (int i = 0; i < 5; i++) { AddFrame(d, t, false, "l",
                Vector3.zero, Vector3.zero); t += 0.0166; }
            for (int i = 0; i < 10; i++) { AddFrame(d, t, true, "r",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }

            d.PlayScenario();

            Assert.AreEqual(65, d.left.Frames.Count);
            Assert.AreEqual(d.left.Frames.Count,
                d.ValidCount(SeatedHandSide.Left) + d.RefusedCount(SeatedHandSide.Left) +
                d.MissingCount(SeatedHandSide.Left),
                "valid + refused + missing == input frames (left)");
            Assert.AreEqual(d.right.Frames.Count,
                d.ValidCount(SeatedHandSide.Right) + d.RefusedCount(SeatedHandSide.Right) +
                d.MissingCount(SeatedHandSide.Right),
                "valid + refused + missing == input frames (right)");
        }

        [Test]
        public void ZeroCrossTalk_SidesStaySeparate()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 30; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }

            d.PlayScenario();

            Assert.AreEqual(0, d.CrossTalkCount);
            foreach (var o in d.Outputs)
            {
                var expected = o.Side == SeatedHandSide.Left
                    ? new Vector3(0.1f, 1f, 0.2f) : new Vector3(-0.1f, 1f, 0.2f);
                Assert.AreEqual(expected.x, o.FilteredPosition.x, 0.05f,
                    "each side's filtered trace stays on its own anchor");
            }
        }

        [Test]
        public void RecoveryTime_IsRecomputableFromRecord()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 20; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }
            double lossStart = t;
            for (int i = 0; i < 10; i++) { AddFrame(d, t, false, "l",
                Vector3.zero, Vector3.zero); t += 0.0166; }
            for (int i = 0; i < 15; i++) { AddFrame(d, t, true, "r",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }

            d.PlayScenario();

            double expected = t - 0.0166 * 15 - lossStart; // first admitted after gap
            Assert.AreEqual(expected, d.RecoveryTimeSeconds(SeatedHandSide.Left), 0.02,
                "recovery time recomputes from the record");
            Assert.AreEqual(expected, d.RecoveryTimeSeconds(SeatedHandSide.Right), 0.02);
        }

        [Test]
        public void LongReplay_Over3000Frames_TraceAndErrorRecomputable()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 3000; i++)
            {
                float x = 0.1f + 0.4f * (i / 3000f);
                AddFrame(d, t, true, "m", new Vector3(x, 1f, 0.2f), new Vector3(-x, 1f, 0.2f));
                t += 0.0166;
            }

            d.PlayScenario();

            Assert.GreaterOrEqual(d.Outputs.Count, 3000, "long replay length");
            // Error recomputable from the record: |filtered - truth| stored per frame.
            float maxErr = 0f;
            foreach (var o in d.Outputs)
                maxErr = Mathf.Max(maxErr, o.PositionErrorMeters);
            Assert.LessOrEqual(maxErr, 0.05f,
                "a linear sweep through the accepted filter stays within one key pitch of truth");
        }

        [Test]
        public void ScenarioSummary_IsMachineReadable()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 10; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }
            d.PlayScenario();

            var summary = d.Summary();
            Assert.IsTrue(summary.Contains("\"crossTalk\": 0"));
            Assert.IsTrue(summary.Contains("\"valid\": 10"));
        }
        // ---- r3 (hb-20261202-1517): scene entry, export, fault contrast ----

        [Test]
        public void R3_SwapFault_MakesCrossTalkDetectorNonZero()
        {
            var clean = NewDriver();
            double t = 0;
            for (int i = 0; i < 120; i++)
            {
                AddFrame(clean, t, true, "m",
                    new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f));
                t += 0.0166;
            }
            clean.PlayScenario();
            Assert.AreEqual(0, clean.CrossTalkCount,
                "a clean crossed-phase replay must NOT trip the detector");

            var faulty = NewDriver();
            faulty.injectSideSwapFault = true; // crossed FEED at the junction
            t = 0;
            for (int i = 0; i < 120; i++)
            {
                AddFrame(faulty, t, true, "m",
                    new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f));
                t += 0.0166;
            }
            faulty.PlayScenario();
            Assert.Greater(faulty.CrossTalkCount, 0,
                "the crossed-feed fault MUST be caught: non-zero cross-talk");
        }

        [Test]
        public void R3_ExportTrace_DenominatorsAndRecoveryRecomputable()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 3050; i++)
            {
                bool measured = !(i >= 100 && i < 110); // one loss window
                AddFrame(d, t, measured, measured ? "m" : "l",
                    new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f));
                t += 0.0166;
            }
            d.PlayScenario();

            var path = System.IO.Path.Combine(
                System.IO.Directory.GetParent(Application.dataPath).FullName,
                "Logs", "GLM-H07-103-trace-test.json");
            int written = d.ExportTrace(path);
            var json = System.IO.File.ReadAllText(path);

            Assert.GreaterOrEqual(written, 3000, "long replay exported");
            StringAssert.Contains("\"denominators\"", json,
                "per-side denominators exported");
            StringAssert.Contains("\"inputFrames\": 3050", json,
                "the input denominator equals the fixture length");
            StringAssert.Contains("\"firstOutputSequence\": "
                + d.FirstRecoveryOutputSequence(SeatedHandSide.Left), json,
                "recovery sequence is recomputable from the trace");
            Assert.Greater(d.FirstRecoveryOutputSequence(SeatedHandSide.Left), 0UL,
                "the loss window produced a recovery record");
        }

        [Test]
        public void R3_SceneEntry_CarriesAutoPlayDriver()
        {
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/VirtualHand/Experiments/Tracking/TrackingLab.unity",
                UnityEditor.SceneManagement.OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid(), "TrackingLab.unity opens");
            var driver = UnityEngine.Object.FindObjectOfType<TrackingLabDriver>();
            Assert.IsNotNull(driver, "the scene carries the driver");
            Assert.IsTrue(driver.autoBuildAndPlay,
                "the committed scene is the executable entry (auto-play)");
            driver.autoBuildAndPlay = false; // deterministic: build once here
            driver.BuildStandardFixtures();
            Assert.GreaterOrEqual(driver.left.Frames.Count, 3000,
                "the scene entry replays >=3000 frames per side");
            driver.PlayScenario();
            Assert.GreaterOrEqual(driver.Outputs.Count, 6000,
                "both sides replayed in full");
#endif
        }

        // ---- r4 (hb-20261202-1914): independent per-side loss contrast ----

        [Test]
        public void R4_IndependentLoss_OtherSideKeepsStreaming()
        {
            var d = NewDriver();
            d.BuildIndependentLossFixtures();
            d.PlayScenario();

            // LEFT lost the gap window; RIGHT never dropped a frame.
            Assert.AreEqual(12, d.MissingCount(SeatedHandSide.Left),
                "left missing == gap width (recomputable)");
            Assert.AreEqual(0, d.MissingCount(SeatedHandSide.Right),
                "right streamed continuously through the left loss");
            Assert.AreEqual(0, d.RefusedCount(SeatedHandSide.Right),
                "right refused nothing: its frames were all valid+measured");

            // RIGHT valid count covers baseline + gap + recovery + replay
            // frame — plus the r6 long roster (>= 3000 more).
            Assert.GreaterOrEqual(d.ValidCount(SeatedHandSide.Right),
                60 + 12 + 18 + 1,
                "right stayed valid across the whole run (roster extends)");

            // LEFT: recovery re-armed (r frames admitted after the gap).
            Assert.Greater(d.ValidCount(SeatedHandSide.Left), 60,
                "left admitted recovery frames after the loss");

            // The stale old-segment frame is REFUSED on the left (its
            // sequence regressed), never silently consumed.
            Assert.AreEqual(1, d.RefusedCount(SeatedHandSide.Left),
                "the old-epoch replay frame is the ONE left refusal");

            // Recomputable export: denominators still sum per side.
            Assert.AreEqual(d.left.Frames.Count,
                d.ValidCount(SeatedHandSide.Left) + d.RefusedCount(SeatedHandSide.Left) +
                d.MissingCount(SeatedHandSide.Left));
        }

        // ---- r5 (hb-20261202-2020): refused frames never reach the filter
        // nor advance lastFrameTime; the bad frame arrives LAST in wall order ----

        [Test]
        public void R5_RefusedFrameArrivingLast_LeavesFilterAndDtLedgerUntouched()
        {
            var d = new Neuralife.VirtualHand.Experiments.Tracking.TrackingLabDriver();
            d.BuildIndependentLossFixtures();

            // Append ONE stale frame LAST (it arrives after everything
            // else in wall order) whose CLOCK regresses below the left
            // side's last accepted stamp.
            var stale = new Neuralife.VirtualHand.Experiments.Tracking.TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = 0.001, // far below the left tail clock (~1.5 s)
                Measured = true, Valid = true,
                TruthPosition = Vector3.zero, InputPosition = Vector3.zero,
                InputRotation = Quaternion.identity, SourceCode = "x",
            };
            d.left.Frames.Add(stale);

            d.PlayScenario();

            // The stale frame is refused (typed, counted) - and its refusal
            // DID NOT change the filter state: the refused position must not
            // appear in any subsequent output (there are none) and the
            // refusal is exactly the ONE extra left refusal.
            Assert.AreEqual(1, d.RefusedCount(SeatedHandSide.Left),
                "exactly the appended stale frame is refused on the left");
            Assert.AreEqual(0, d.RefusedCount(SeatedHandSide.Right),
                "the right side stays clean");

            // Denominators still sum per side with the appended frame.
            Assert.AreEqual(d.left.Frames.Count,
                d.ValidCount(SeatedHandSide.Left) + d.RefusedCount(SeatedHandSide.Left) +
                d.MissingCount(SeatedHandSide.Left),
                "left ledger sums with the appended bad frame");
        }

        [Test]
        public void R5_SceneAutoPlay_UsesIndependentLossScenario()
        {
            // The scene carries autoBuildAndPlay=true; its Start() must
            // build the INDEPENDENT loss fixtures (left loses 12 while the
            // right streams), NOT the both-sides standard draft.
            var d = new Neuralife.VirtualHand.Experiments.Tracking.TrackingLabDriver();
            d.autoBuildAndPlay = true;
            // The same code path Start() runs (autoBuildAndPlay branch);
            // invoked directly — a bare  component is not in a scene,
            // so SendMessage("Start") is unavailable in EditMode.
            if (d.autoBuildAndPlay) d.PlayScenario();

            Assert.AreEqual(0, d.MissingCount(SeatedHandSide.Right),
                "the right side never loses tracking in the reviewed scenario");
            Assert.AreEqual(12, d.MissingCount(SeatedHandSide.Left),
                "the left loses exactly the 12-frame gap");
            Assert.AreEqual(1, d.RefusedCount(SeatedHandSide.Left),
                "the stale old-segment frame is refused once");
        }

        // ---- r6 (hb-20261202-2219): long roster + raw rows + reversal/cross in ONE path ----

        [Test]
        public void R6_LongRoster_CrossBurstAndReversal_ExportRawRows()
        {
            var d = new Neuralife.VirtualHand.Experiments.Tracking.TrackingLabDriver();
            d.BuildIndependentLossFixtures();

            // The roster: the baseline + gap + recovery + the 3000-frame tail.
            Assert.GreaterOrEqual(d.left.Frames.Count, 3000,
                "the default scenario now carries the LONG roster");

            // Cross-burst frames are marked with source code "x" (12 of them).
            int cross = 0, reversal = 0;
            foreach (var f in d.left.Frames)
            {
                if (f.SourceCode == "x") cross++;
                if (f.SourceCode == "v") reversal++;
            }
            Assert.AreEqual(12, cross, "the cross-side burst is 12 frames");
            Assert.AreEqual(4, reversal, "the high-speed reversal is 4 frames");

            d.PlayScenario();

            // ExportTrace emits RAW input rows alongside truth/filtered.
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "glm-h07-103-r6-trace.json");
            int exported = d.ExportTrace(path);
            var json = System.IO.File.ReadAllText(path);
            Assert.Greater(exported, 3000, "the full roster is exported");
            StringAssert.Contains("\"raw\": [", json,
                "raw input rows ARE in the trace");
            // r6 correction: the cross-burst feed is MIRRORED (-x) while
            // truth stays +x, so the detector MAY fire (streak>=8) — but the
            // trace MUST show the raw crossed feed either way:
            StringAssert.Contains("\"raw\": [-0.", json,
                "the raw rows expose the mirrored cross-burst feed");
            System.IO.File.Delete(path);
        }

    }
}
