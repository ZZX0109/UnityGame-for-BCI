// Task-owned GLM-H17-139 PlayMode acceptance: the multi-digit
// coactivation lab scores 2-3 operator-selected target digits on ACTUAL
// Elena bones, requires simultaneous validity within the onset window,
// measures and penalizes NON-TARGET angular leakage, and gates every
// sample on the authorized router's read-only snapshot. r3 (review
// MSG-CODEX-H17-139-R2-REWORK-20261208-1521) the provenance is CAUSAL:
// the scored Elena drivers are claimed by the router through the
// production ControllerHandPair wiring at the FIRST admitted frame, and
// from that tick on HandJointLab's own writes are refused by the claimed
// drivers — the bones can only move through authorized frames (stable
// epoch, strictly advancing routed revisions). Measured targets, real
// composer-convergence waits, grant revocation and independent-writer
// negatives all fail closed. Software simulation only — no patient
// measurement.
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Tests
{
    public class MultiDigitCoactivationLabTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/MultiDigitCoactivationLab.unity";

        [Test]
        public void SavedScene_Exists_WithExpectedWiring()
        {
            var yaml = System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "..",
                    ScenePath));
            StringAssert.Contains("MultiDigitCoactivationLab", yaml);
            StringAssert.Contains("ElenaHand_L", yaml);
            StringAssert.Contains("ElenaHand_R", yaml);
            StringAssert.Contains("ProvenanceLabel", yaml);
            StringAssert.Contains("AuthorizedIngress", yaml);
            // r4: the scene is operable — operator + camera + readout
            StringAssert.Contains("MultiDigitCoactivationOperator", yaml);
            StringAssert.Contains("EvidenceCamera", yaml);
            StringAssert.Contains("StatusDisplay", yaml);
        }

        HandJointLab _lab;
        MultiDigitCoactivationLab _co;
        GameObject _root;
        HandInputRouter _router;
        VirtualHandHost _host;
        ControllerHandPair _pair;
        AuthorizedHandInputGrant _grant;
        HandRigDriver _leftDriver, _rightDriver;
        long _revision;  // ONE epoch (1); evidence = advancing revisions
        double _t;       // the lab's monotonic caller-timestamp cursor

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _root = new GameObject("MultiDigitCoactivationLabRoot");
            var labGo = new GameObject("HandJointLab");
            labGo.transform.SetParent(_root.transform, false);
            _lab = labGo.AddComponent<HandJointLab>();
            var left = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.35f, 0.06f, 0f), Quaternion.identity);
            left.name = "ElenaHand_L";
            left.transform.SetParent(_root.transform, false);
            var right = UnityEngine.Object.Instantiate(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.35f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";
            right.transform.SetParent(_root.transform, false);
            _leftDriver = left.GetComponentInChildren<HandRigDriver>();
            _rightDriver = right.GetComponentInChildren<HandRigDriver>();
            _lab.leftDriver = _leftDriver;
            _lab.rightDriver = _rightDriver;
            _co = _root.AddComponent<MultiDigitCoactivationLab>();
            _co.lab = _lab;
            // r3 order: the lab binds BEFORE the router can claim the
            // scored drivers — CacheBones refuses claimed writers
            _lab.Bind();
            BuildIngress();
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        /// <summary>r3: the ingress node carries host + router + an
        /// EMPTY ControllerHandPair — no drivers in the router's subtree
        /// and no hand references, so the router's Awake claims NOTHING
        /// (the r1/r2 dummy rigs are gone; they were the causal
        /// disconnect the review flagged).</summary>
        void BuildIngress()
        {
            var ingressGo = new GameObject("AuthorizedIngress");
            ingressGo.transform.SetParent(_root.transform, false);
            _host = ingressGo.AddComponent<VirtualHandHost>();
            _pair = ingressGo.AddComponent<ControllerHandPair>();
            _router = ingressGo.AddComponent<HandInputRouter>();
            // Host.Awake ran before the router existed — rewire explicitly
            _host.inputRouter = _router;
            _co.authorizedRouter = _router;
        }

        /// <summary>r3 CAUSAL CHAIN: hand the SCORED Elena drivers to the
        /// router through the production ControllerHandPair wiring and
        /// open the authorized MANUAL lane with a neutral frame. The
        /// router claims the Elena drivers at this first admission
        /// (EnsureDrivers); from this tick on HandJointLab's own driver
        /// writes are refused and the bones move ONLY through frames.
        /// All target measurement MUST happen before this.</summary>
        IEnumerator ClaimScoredDrivers()
        {
            _pair.leftHand = _leftDriver;
            _pair.rightHand = _rightDriver;
            Assert.IsTrue(_host.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "coact-test.manual",
                out _grant, out var decision),
                "the MANUAL grant issues (refusal: " + decision.Refusal +
                " " + decision.Detail + ")");
            yield return AdmitAndRoute(SeatedHandSide.Right);
            yield return Settle(60);
        }

        float[] IntentControls(HandSide side)
        {
            // the frame CARRIES the lab's current intent (20-channel
            // frozen contract) — the routed frame and the lab agree
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = _lab.GetControl(side, c);
            return controls;
        }

        bool Admit(SeatedHandSide frameSide)
        {
            // SAME epoch (1), strictly advancing revision — the
            // production lane semantics the review restated
            _revision++;
            var side = frameSide == SeatedHandSide.Left
                ? HandSide.Left : HandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                frameSide, AuthorizedHandInputSource.Manual,
                "coact-test.manual", 1L, _revision,
                Time.realtimeSinceStartupAsDouble, IntentControls(side));
            return _host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
        }

        /// <summary>Admits a fresh same-epoch frame and gives the routed
        /// composer REAL seconds to integrate: the composer is a true
        /// time-domain projector (vmax 8/s, amax 40/s) and batchmode
        /// frames are ~40 microseconds apart, so a single null-yield
        /// moves the rig almost nothing (the r3 diag proved writes>0
        /// with delta≈0). 0.12s covers the full 0→0.5 ramp.</summary>
        IEnumerator AdmitAndRoute(SeatedHandSide side = SeatedHandSide.Right)
        {
            Assert.IsTrue(Admit(side),
                "the frame admits (the MANUAL lane is open)");
            yield return new WaitForSecondsRealtime(0.12f);
        }

        /// <summary>Waits until the SCORED bones stop moving — the
        /// composer lerps in REAL seconds (vmax 8/s), so convergence is
        /// polled on a real-time cadence, not frame counts.</summary>
        IEnumerator Settle(int maxPolls = 20)
        {
            float last = float.NaN;
            int stable = 0;
            for (int i = 0; i < maxPolls; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                float s = SumDeltas(HandSide.Right);
                if (Mathf.Abs(s - last) < 0.05f)
                {
                    if (++stable >= 3) break;
                }
                else stable = 0;
                last = s;
            }
        }

        float SumDeltas(HandSide side)
        {
            float s = 0f;
            for (int ch = 0; ch < HandJointLab.FlexionChannelCount; ch++)
            {
                var r = _lab.ReadDrivenJoint(side, ch);
                if (r.Valid) s += Mathf.Abs(r.DeltaDeg);
            }
            return s;
        }

        /// <summary>A fresh-evidence observation: admit → route tick →
        /// observe. Every scored sample consumes a NEW routed revision.
        /// The caller-timestamp cursor advances monotonically.</summary>
        IEnumerator ObserveSample()
        {
            yield return AdmitAndRoute();
            _t += 0.01;
            Assert.IsTrue(_co.ObserveActual(_t),
                "observe refuses: " + _co.LastRefusal);
        }

        IEnumerator AccrueDwell(int samples, float waitBetween)
        {
            for (int i = 0; i < samples; i++)
            {
                yield return new WaitForSecondsRealtime(waitBetween);
                yield return AdmitAndRoute();
                _t += 0.01;
                Assert.IsTrue(_co.ObserveActual(_t),
                    "observe refuses: " + _co.LastRefusal);
            }
        }

        /// <summary>MEASURED target: command the finger through the lab
        /// (PRE-claim only — the drivers still honor the lab), read the
        /// REAL per-channel deltas, restore neutral, return the deltas
        /// as the hold target (never a command-ratio assumption).</summary>
        float[] MeasureTargetDeg(int firstChannel)
        {
            var targets = new float[3];
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right,
                    firstChannel + i, 0.5f), "curl command refused");
            for (int i = 0; i < 3; i++)
            {
                var reading = _lab.ReadDrivenJoint(HandSide.Right,
                    firstChannel + i);
                Assert.IsTrue(reading.Valid, "bone readback missing");
                targets[i] = reading.DeltaDeg;
            }
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right,
                    firstChannel + i, 0f), "uncurl command refused");
            return targets;
        }

        void SetIntent(HandSide side, int firstChannel, float v)
        {
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(_lab.SetFlexionControl(side,
                    firstChannel + i, v), "intent edit refuses");
        }

        [UnityTest]
        public IEnumerator TwoTargets_ReachSimultaneously_Completes()
        {
            // index + middle to a half-curl target: both reach inside
            // the tolerance in the same onset window and dwell accrues
            var idxTarget = MeasureTargetDeg(3);
            var midTarget = MeasureTargetDeg(6);
            yield return ClaimScoredDrivers();
            _t = 100.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { idxTarget, midTarget },
                8f, 0.04f, 5f), "configure refuses: " + _co.LastRefusal);
            SetIntent(HandSide.Right, 3, 0.5f);
            SetIntent(HandSide.Right, 6, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();

            yield return AccrueDwell(3, 0.05f);
            var report = _co.EvaluateCoactivation();
            Debug.Log("[r3-diag] achieved=" + report.Achieved +
                " dwell=" + report.ValidDwellSeconds.ToString("0.000") +
                " skew=" + report.OnsetSkewSeconds.ToString("0.000") +
                " leak=" + report.NonTargetLeakageDeg.ToString("0.0") +
                " t0r=" + report.Targets[0].Reached +
                " t1r=" + report.Targets[1].Reached +
                " refusal=" + _co.LastRefusal);
            Assert.IsTrue(report.Achieved,
                "the simultaneous hold achieves (leak=" +
                report.NonTargetLeakageDeg.ToString("0.0") + ")");
            Assert.AreEqual(2, report.Targets.Count);
            foreach (var tg in report.Targets)
            {
                Assert.IsTrue(tg.Reached, tg.Finger + " reached");
                Assert.GreaterOrEqual(tg.LastErrorDeg, 0f);
            }
            Assert.GreaterOrEqual(report.OnsetSkewSeconds, 0f);
            // causal chain: the router (not the lab) wrote the rig
            Assert.Greater(_router.ControlWrites(SeatedHandSide.Right), 0L,
                "the authorized router performed the rig writes");
        }

        [UnityTest]
        public IEnumerator ThreeTargets_SameEpochRevisionSequence_Completes()
        {
            // the full three-digit sequence on ONE stable epoch with
            // increasing routed revisions and causal bone readback
            var idxTarget = MeasureTargetDeg(3);
            var midTarget = MeasureTargetDeg(6);
            var ringTarget = MeasureTargetDeg(9);
            yield return ClaimScoredDrivers();
            _t = 150.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle", "ring" },
                new[] { idxTarget, midTarget, ringTarget },
                8f, 0.03f, 5f), "configure refuses: " + _co.LastRefusal);
            SetIntent(HandSide.Right, 3, 0.5f);
            SetIntent(HandSide.Right, 6, 0.5f);
            SetIntent(HandSide.Right, 9, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();

            yield return AccrueDwell(3, 0.05f);
            var report = _co.EvaluateCoactivation();
            Assert.IsTrue(report.Achieved,
                "the three-digit same-epoch hold achieves (r: " +
                _co.LastRefusal + ")");
            Assert.AreEqual(3, report.Targets.Count);
            foreach (var tg in report.Targets)
                Assert.IsTrue(tg.Reached, tg.Finger + " reached");
        }

        [UnityTest]
        public IEnumerator StuckTarget_FailsEvenIfOthersReach()
        {
            // index reaches; middle NEVER moves — the stuck target must
            // block achievement (a mean response cannot mask it)
            var tgtA = MeasureTargetDeg(3);  // index
            var tgtB = MeasureTargetDeg(6);  // middle
            yield return ClaimScoredDrivers();
            _t = 200.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { tgtA, tgtB },
                8f, 0.02f, 5f));
            SetIntent(HandSide.Right, 3, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();

            yield return AccrueDwell(3, 0.02f);
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Achieved,
                "a stuck target digit blocks the coactivation");
            Assert.IsFalse(report.Targets[1].Reached,
                "the stuck middle never reached");
            Assert.IsFalse(report.Penalized,
                "middle is a TARGET, not a non-target leak");
        }

        [UnityTest]
        public IEnumerator WholeHandFist_NonTargetLeakage_Penalized()
        {
            // index+middle reach, but ring/little ALSO curl with the
            // whole-hand fist: the non-target angular leakage is
            // measured and the achievement is penalized away
            yield return ClaimScoredDrivers();
            _t = 300.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            foreach (var ch in new[] { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12,
                13, 14 })
                Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, ch,
                    0.5f), "the fist intent accepts");
            yield return AdmitAndRoute();
            yield return Settle();

            yield return AccrueDwell(2, 0.05f);
            var report = _co.EvaluateCoactivation();
            Assert.IsTrue(report.Penalized,
                "the whole-hand fist is flagged as non-target leakage");
            Assert.Greater(report.NonTargetLeakageDeg,
                _co.nonTargetLeakageToleranceDeg,
                "the measured leakage exceeds the tolerance");
            Assert.IsFalse(report.Achieved,
                "whole-hand synergy cannot fake a coactivation pass");
        }

        [UnityTest]
        public IEnumerator WrongSideFrame_CannotScore()
        {
            yield return ClaimScoredDrivers();
            _t = 400.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            // only LEFT-side motion: a left flexion intent enters through
            // its own lane while the RIGHT lane stays neutral
            SetIntent(HandSide.Left, 3, 0.5f);
            SetIntent(HandSide.Left, 6, 0.5f);

            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(Admit(SeatedHandSide.Left),
                    "the left distractor frame admits");
                yield return AdmitAndRoute(SeatedHandSide.Right);
                _t += 0.01;
                Assert.IsTrue(_co.ObserveActual(_t),
                    "the right-side sample observes: " + _co.LastRefusal);
            }
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Achieved,
                "left-hand motion is not right-side coactivation data");
            Assert.AreEqual(0f, report.ValidDwellSeconds, 1e-6,
                "no dwell for the wrong-side motion");
            yield return null;
        }

        [UnityTest]
        public IEnumerator FreshEvidence_TypedRefusals()
        {
            yield return ClaimScoredDrivers();
            _t = 500.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f));
            yield return ObserveSample();

            // (1) a re-observation WITHOUT a new routed frame is not new
            // evidence: the revision ledger refuses it typed
            _t += 0.01;
            Assert.IsFalse(_co.ObserveActual(_t),
                "a re-observation without a fresh frame refuses");
            StringAssert.Contains("did not advance", _co.LastRefusal);

            // (2) a NEWLY admitted frame that the router has not routed
            // onto the rig yet is not scored evidence either
            Assert.IsTrue(Admit(SeatedHandSide.Right));
            _t += 0.01;
            Assert.IsFalse(_co.ObserveActual(_t),
                "an admitted-but-unrouted frame refuses");
            StringAssert.Contains("routed onto", _co.LastRefusal);

            // (3) after the route tick the same frame becomes evidence
            yield return null;
            _t += 0.01;
            Assert.IsTrue(_co.ObserveActual(_t),
                "the routed frame scores: " + _co.LastRefusal);
        }

        [Test]
        public void InvalidConfigurations_TypedRefusals()
        {
            Assert.IsFalse(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index" },  // one digit is not coactivation
                new[] { new float[] { 10f, 10f, 10f } },
                8f, 1f, 1f));
            StringAssert.Contains("target-set-must-be-2-or-3-digits",
                _co.LastRefusal);

            Assert.IsFalse(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "face", "middle" },
                new[] { new float[] { 10f, 10f, 10f },
                        new float[] { 10f, 10f, 10f } },
                8f, 1f, 1f));
            StringAssert.Contains("unknown-finger", _co.LastRefusal);

            Assert.IsFalse(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "index" },
                new[] { new float[] { 10f, 10f, 10f },
                        new float[] { 10f, 10f, 10f } },
                8f, 1f, 1f));
            StringAssert.Contains("duplicate-target-finger",
                _co.LastRefusal);

            Assert.IsFalse(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 500f, 0f, 0f },
                        new float[] { 10f, 10f, 10f } },
                8f, 1f, 1f));
            StringAssert.Contains("target-out-of-range-deg",
                _co.LastRefusal);

            Assert.IsFalse(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 10f, 10f, 10f },
                        new float[] { 10f, 10f, 10f } },
                -1f, 1f, 1f));
            StringAssert.Contains("invalid-tolerance", _co.LastRefusal);

            Assert.IsNull(_co.EvaluateCoactivation(),
                "evaluation without configuration is a typed null");
            Assert.IsFalse(_co.ObserveActual(1.0));
            StringAssert.Contains("coactivation-not-configured",
                _co.LastRefusal);
        }

        [UnityTest]
        public IEnumerator DropoutThenReentry_NoInstantCompletion()
        {
            // r2 lineage (retained per review): the whole contiguous
            // state resets on dropout — the re-entry window OPENS fresh
            // and no completion can happen on the re-entry sample.
            var tgtA = MeasureTargetDeg(3);  // index
            var tgtB = MeasureTargetDeg(6);  // middle
            yield return ClaimScoredDrivers();
            _t = 100.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { tgtA, tgtB },
                8f, 0.5f, 5f));
            SetIntent(HandSide.Right, 3, 0.5f);
            SetIntent(HandSide.Right, 6, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();
            yield return AccrueDwell(3, 0.12f);
            var midReport = _co.EvaluateCoactivation();
            Assert.Greater(midReport.ValidDwellSeconds, 0f,
                "the contiguous dwell accrued before the dropout");

            // DROPOUT: release BOTH targets far out of the band
            SetIntent(HandSide.Right, 3, 0f);
            SetIntent(HandSide.Right, 6, 0f);
            yield return AdmitAndRoute();
            yield return Settle();
            _t += 0.01;
            Assert.IsTrue(_co.ObserveActual(_t),
                "the dropout sample is a valid observation");
            Assert.AreEqual(0f, _co.EvaluateCoactivation().ValidDwellSeconds,
                1e-6, "the dropout cleared the entire contiguous dwell");

            // RE-ENTRY: both targets back in band — the window OPENS
            // fresh (no receipt-0 jump, no instant completion)
            SetIntent(HandSide.Right, 3, 0.5f);
            SetIntent(HandSide.Right, 6, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();
            yield return ObserveSample();
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Achieved,
                "the re-entry sample cannot instantly complete the hold");
            Assert.LessOrEqual(report.ValidDwellSeconds, 0.06f,
                "only the fresh contiguous window's dwell is credited");
        }

        [UnityTest]
        public IEnumerator StuckThenRecovery_CanComplete()
        {
            // r2 lineage (retained per review): the Stuck verdict re-arms
            // when the digit later actually moves, and the recovered pair
            // completes on its own fresh samples.
            var tgtA = MeasureTargetDeg(3);  // index
            var tgtB = MeasureTargetDeg(6);  // middle
            yield return ClaimScoredDrivers();
            _t = 600.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { tgtA, tgtB },
                8f, 0.02f, 5f));
            SetIntent(HandSide.Right, 3, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();

            // PHASE 1: index moves, middle stuck
            yield return AccrueDwell(2, 0.02f);
            Assert.IsTrue(_co.EvaluateCoactivation().Targets[1].Stuck,
                "the immobile middle is flagged stuck");

            // PHASE 2: middle joins (recovery) — the intent now includes
            // it and the composer drives it to the pose through frames
            SetIntent(HandSide.Right, 6, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();

            // PHASE 3: both in band — the contiguous window opens fresh
            bool achieved = false;
            for (int i = 0; i < 300 && !achieved; i++)
            {
                yield return new WaitForSecondsRealtime(0.02f);
                yield return AdmitAndRoute();
                _t += 0.01;
                Assert.IsTrue(_co.ObserveActual(_t),
                    "observe refuses (r: " + _co.LastRefusal + ")");
                achieved = _co.EvaluateCoactivation().Achieved;
            }
            var report = _co.EvaluateCoactivation();
            Assert.IsFalse(report.Targets[1].Stuck,
                "the stuck flag re-armed when the digit moved");
            Assert.IsTrue(achieved,
                "the recovered pair completes on its own fresh samples");
        }

        [UnityTest]
        public IEnumerator CausalChain_TypedRefusal_AndIndependentWriterRefused()
        {
            // (1) BEFORE the claim the configure refuses typed — the
            // scored driver is not (yet) the router's write target
            Assert.IsFalse(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f),
                "an unclaimed chain refuses to configure");
            StringAssert.Contains("causal-chain-broken", _co.LastRefusal);

            yield return ClaimScoredDrivers();
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f),
                "after the claim the chain validates: " +
                _co.LastRefusal);

            // (2) the independent HandJointLab write is REFUSED by the
            // claimed driver: the intent edit alone moves no bone
            SetIntent(HandSide.Right, 3, 0.5f);
            yield return Settle(60);
            Assert.Less(_lab.ReadDrivenJoint(HandSide.Right, 3).DeltaDeg,
                1f, "claimed bones ignore the independent lab write");

            // (3) the SAME intent, entering through the authorized frame,
            // does move the scored rig — the causal readback
            yield return AdmitAndRoute();
            yield return Settle();
            Assert.Greater(_lab.ReadDrivenJoint(HandSide.Right, 3).DeltaDeg,
                10f, "only the authorized route moves the claimed bones");
        }

        [UnityTest]
        public IEnumerator GrantRevocation_ResetsAndStopsScoring()
        {
            var tgtA = MeasureTargetDeg(3);
            var tgtB = MeasureTargetDeg(6);
            yield return ClaimScoredDrivers();
            _t = 800.0;
            Assert.IsTrue(_co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { tgtA, tgtB },
                8f, 0.3f, 5f));
            SetIntent(HandSide.Right, 3, 0.5f);
            SetIntent(HandSide.Right, 6, 0.5f);
            yield return AdmitAndRoute();
            yield return Settle();
            yield return AccrueDwell(3, 0.05f);
            Assert.Greater(_co.EvaluateCoactivation().ValidDwellSeconds, 0f,
                "the authorized dwell accrued before the revocation");

            // REVOKE: the capability dies, the next sample is not scored
            // evidence and the contiguous state resets (fail closed)
            Assert.IsTrue(_host.RevokeAuthorizedInput(_grant),
                "the host revokes the producer grant");
            Assert.IsFalse(Admit(SeatedHandSide.Right),
                "a revoked grant admits no frames");
            _t += 0.01;
            Assert.IsFalse(_co.ObserveActual(_t),
                "a revoked chain has no scored provenance");
            StringAssert.Contains("no active authorized ingress",
                _co.LastRefusal);
            Assert.AreEqual(0f,
                _co.EvaluateCoactivation().ValidDwellSeconds, 1e-6,
                "the revocation cleared the contiguous dwell");
            yield return null;
        }

        [UnityTest]
        public IEnumerator SavedScene_Operates_AuthorizedFrames()
        {
            // the SAVED scene wires the authorized ingress and can
            // operate a real two-digit coactivation through its own
            // configured lab — with the scored drivers claimed through
            // the ControllerHandPair wiring at the first admitted frame
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var co = rootGo.GetComponent<MultiDigitCoactivationLab>();
            Assert.IsNotNull(co);
            Assert.IsNotNull(co.authorizedRouter,
                "the saved scene wires the authorized router");
            var ingress = rootGo.transform.Find("AuthorizedIngress");
            var sceneHost = ingress.GetComponent<VirtualHandHost>();
            Assert.IsNotNull(sceneHost,
                "the saved scene wires the authorized host");
            var scenePair = ingress.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(scenePair,
                "the saved scene carries the ControllerHandPair wiring");
            if (!co.lab.IsBound) co.lab.Bind();
            Assert.IsTrue(co.lab.IsBound, "the saved lab binds both rigs");

            // the scene pair's hand references are deliberately NULL in
            // the saved scene (production wires them from XR boot) — the
            // test wires the SCORED drivers so the first admitted frame
            // claims them, and only then does the configure pass the
            // causal-chain check
            scenePair.leftHand = co.lab.leftDriver;
            scenePair.rightHand = co.lab.rightDriver;
            Assert.IsTrue(sceneHost.TryAuthorizeSoftwareInput(
                AuthorizedHandInputSource.Manual, "coact-test.scene",
                out var sceneGrant, out var gd),
                "the scene grant issues");
            Assert.IsTrue(AdmitOn(sceneHost, sceneGrant, co.lab),
                "the neutral scene frame admits");
            yield return new WaitForSecondsRealtime(0.12f);

            _t = 700.0;
            Assert.IsTrue(co.ConfigureCoactivation(HandSide.Right,
                new[] { "index", "middle" },
                new[] { new float[] { 40f, 40f, 40f },
                        new float[] { 40f, 40f, 40f } },
                8f, 0.02f, 5f),
                "the saved lab configures (r: " + co.LastRefusal + ")");
            foreach (var ch in new[] { 3, 4, 5, 6, 7, 8 })
                Assert.IsTrue(co.lab.SetFlexionControl(HandSide.Right, ch,
                    0.5f));

            bool observed = false;
            for (int i = 0; i < 12 && !observed; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                Assert.IsTrue(AdmitOn(sceneHost, sceneGrant, co.lab),
                    "the frame admits (refusal in frame)");
                yield return new WaitForSecondsRealtime(0.12f);
                _t += 0.01;
                observed = co.ObserveActual(_t);
            }
            Assert.IsTrue(observed,
                "the saved scene samples through the authorized lane (r: " +
                co.LastRefusal + ")");
            Assert.Greater(
                co.authorizedRouter.ControlWrites(SeatedHandSide.Right), 0L,
                "the authorized router wrote the scored rig");
        }

        bool AdmitOn(VirtualHandHost host, AuthorizedHandInputGrant grant,
                     HandJointLab lab)
        {
            _revision++;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = lab.GetControl(HandSide.Right, c);
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Right, AuthorizedHandInputSource.Manual,
                "coact-test.scene", 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            return host.TrySubmitAuthorizedInput(grant, in frame,
                out var d) && d.Accepted;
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

        [UnityTest]
        public IEnumerator SavedSceneOperator_UnseenChoice_OperatesTracesCaptures()
        {
            // r4 (review MSG-CODEX-H17-139-R3-REWORK-20261208-1624): the
            // saved scene must be OPERABLE — an operator choice of side +
            // an UNSEEN legal finger set (every prior test used the right
            // hand with index/middle(/ring); this trial picks LEFT
            // ring+little) opens the authorized route, drives the
            // coactivation, displays per-digit results with the source,
            // records a per-digit bone trace and leaves a readable
            // screenshot as visual evidence.
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var op = rootGo.GetComponentInChildren<MultiDigitCoactivationOperator>(
                true);
            Assert.IsNotNull(op, "the saved scene carries the operator");
            var cam = rootGo.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam, "the saved scene has an evidence camera");
            var status = op.statusText;
            Assert.IsNotNull(status, "the saved scene has the readout");
            if (!op.lab.IsBound) op.lab.Bind();
            Assert.IsTrue(op.lab.IsBound, "the saved lab binds both rigs");

            // the UNSEEN operator choice: LEFT hand, ring+little
            Assert.IsTrue(op.StartTrial(HandSide.Left,
                new[] { "ring", "little" }), "trial starts (r: " +
                op.LastStartRefusal + ")");

            // wait for the trial to run to completion (real seconds —
            // the routed composer integrates in the time domain)
            float waited = 0f;
            while (op.TrialRunning && waited < 120f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                waited += 0.5f;
            }
            Assert.IsFalse(op.TrialRunning,
                "the trial finished (waited " + waited + "s)");
            Assert.IsTrue(op.observer.Report != null &&
                          op.observer.Report.Achieved,
                "the unseen operator choice achieves (refusal: " +
                op.observer.LastRefusal + ")");

            // the readout shows every target result AND the source
            var text = status.text;
            StringAssert.Contains("ring", text);
            StringAssert.Contains("little", text);
            StringAssert.Contains("REACHED", text);
            StringAssert.Contains("ACHIEVED", text);
            StringAssert.Contains("source=Manual", text);

            // the trace records per-digit actual bone deltas + receipts
            Assert.IsNotEmpty(op.Trace, "the trace recorded samples");
            foreach (var s in op.Trace)
            {
                Assert.AreEqual(2, s.digits.Count);
                foreach (var d in s.digits)
                    Assert.AreEqual(3, d.actualDeg.Length);
            }
            var tracePath = op.WriteTrace();
            Assert.IsNotEmpty(tracePath, "the trace wrote to disk");
            var traceJson = System.IO.File.ReadAllText(tracePath);
            StringAssert.Contains("actualDeg", traceJson);
            StringAssert.Contains("receiptS", traceJson);

            // visual evidence: render the evidence camera to a PNG
            // (explicit Render + ReadPixels — batchmode-safe)
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            var png = tex.EncodeToPNG();
            Assert.IsNotNull(png, "the capture produced pixels");
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-139");
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            var pngPath = System.IO.Path.Combine(dir, "scene.png");
            System.IO.File.WriteAllBytes(pngPath, png);
            Assert.Greater(new System.IO.FileInfo(pngPath).Length, 1000L,
                "the scene.png capture is non-trivial");
            Debug.Log("[r4-diag] captured " + pngPath.Length + " bytes");
        }

        [UnityTest]
        public IEnumerator SavedSceneKeyboardControls_UnseenChoice_GameViewCapture()
        {
            // r5 (review MSG-CODEX-H17-139-R4-REWORK-20261208-1648): a
            // human operator must be able to make the unseen choice IN
            // the saved scene. The documented keyboard scheme (L/R hand,
            // 1-5 toggle fingers, ENTER start, ESC clear) is driven
        // through the ACTUAL key path (HandleKey, the exact method
            // Update() maps Input.GetKeyDown onto) — no direct
            // StartTrial call. The capture comes from the GAME VIEW
            // camera (the scene's own EvidenceCamera renders it).
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var op = rootGo.GetComponentInChildren<MultiDigitCoactivationOperator>(
                true);
            Assert.IsNotNull(op, "the saved scene carries the operator");
            if (!op.lab.IsBound) op.lab.Bind();
            Assert.IsTrue(op.lab.IsBound, "the saved lab binds");
            var cam = rootGo.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam, "the saved scene has a Game-view camera");

            // --- the real key path: pick LEFT hand, toggle ring(4) +
            // little(5), start with ENTER (an unseen choice again:
            // no prior test or capture used LEFT ring+little via KEYS)
            op.HandleKey(KeyCode.L);
            Assert.AreEqual(HandSide.Left, op.SelectedSide,
                "the L key selects the left hand");
            op.HandleKey(KeyCode.Alpha4);
            op.HandleKey(KeyCode.Alpha5);
            Assert.AreEqual(2, op.SelectedFingers.Count,
                "keys 4+5 pick two fingers");
            CollectionAssert.AreEqual(
                new[] { "ring", "little" },
                new List<string>(op.SelectedFingers).ToArray(),
                "keys 4/5 map to ring/little");
            // an early ENTER with an incomplete pick refuses typed
            op.HandleKey(KeyCode.Escape);
            Assert.AreEqual(0, op.SelectedFingers.Count,
                "ESC clears the pick");
            op.HandleKey(KeyCode.Return);
            StringAssert.Contains("pick-2-or-3-fingers", op.LastStartRefusal,
                "an incomplete pick refuses typed");
            op.HandleKey(KeyCode.Alpha4);
            op.HandleKey(KeyCode.Alpha5);
            op.HandleKey(KeyCode.Return);
            Assert.IsFalse(op.LastStartRefusal.Contains(
                "pick-2-or-3-fingers"), "the complete pick starts: " +
                op.LastStartRefusal);
            Assert.IsTrue(op.TrialRunning, "the trial is running");

            // idle readout already shows the control scheme
            var idle = op.statusText.text;
            StringAssert.Contains("keys:", idle);
            StringAssert.Contains("side=Left", idle);

            float waited = 0f;
            while (op.TrialRunning && waited < 120f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                waited += 0.5f;
            }
            Assert.IsFalse(op.TrialRunning, "the trial finished");
            Assert.IsTrue(op.observer.Report.Achieved,
                "the keyboard-driven unseen choice achieves (r: " +
                op.observer.LastRefusal + ")");

            // readable per-digit target/actual/error + source + refusal
            var text = op.statusText.text;
            StringAssert.Contains("tgt=", text);
            StringAssert.Contains("act=", text);
            StringAssert.Contains("err=", text);
            StringAssert.Contains("leak=", text);
            StringAssert.Contains("source=Manual", text);
            StringAssert.Contains("ACHIEVED", text);

            // trace through the key path is recorded
            Assert.IsNotEmpty(op.Trace, "the key-path trial traced");
            Assert.IsNotEmpty(op.WriteTrace(), "the trace wrote");

            // GAME-VIEW capture: render the scene's own camera exactly
            // as the Game view would (aspect from a 1280x720 view)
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

            // r8 (review R7): the capture must show REAL CONTENT — the
            // r7 PNG was 100% flat background (205,205,205) because the
            // suite ran with -nographics, and the old file-size assert
            // could not see it. Assert pixel variety, a lit share well
            // above a flat floor, and bright text/hand pixels so the
            // per-finger target/actual/source readout is provably in
            // frame.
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
                "the capture shows real scene content, not a flat quad " +
                "(a flat render means the GfxDevice is missing — run " +
                "without -nographics)");
            Assert.Greater((double)lit / pixels.Length, 0.01,
                "lit share clears the flat-background floor");
            // r8: the content bar is "hands + readout on the dark rig
            // backdrop" (the scene bg is SUPPOSED to dominate); assert
            // the content pixels exist and the flat-quad failure mode
            // (exactly one color) cannot return
            double bgShare = 0;
            int brightContent = 0;
            foreach (var p in pixels)
            {
                if (Mathf.Abs(p.r - 0.06f) < 0.02f &&
                    Mathf.Abs(p.g - 0.09f) < 0.02f &&
                    Mathf.Abs(p.b - 0.14f) < 0.02f)
                    bgShare++;
                // white readout text + skin-tone hand pixels
                if (p.r > 0.5f && p.g > 0.5f && p.b > 0.5f)
                    brightContent++;
                else if (p.r > 0.15f && p.g > 0.08f && p.b < 0.12f)
                    brightContent++;
            }
            Assert.Less(bgShare / pixels.Length, 0.985,
                "the scene background does not own the whole frame " +
                "(the r7 flat quad was 100% background)");
            Assert.Greater(brightContent, 2000,
                "hand + white-readout pixels are present in the frame");
            StringAssert.Contains("COACTIVATION", op.statusText.text,
                "the readout text carries the exercise header");
            StringAssert.Contains("tgt=", op.statusText.text,
                "the readout text carries the per-finger targets");

            var png = tex.EncodeToPNG();
            var dir = System.IO.Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H17-139");
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(
                System.IO.Path.Combine(dir, "scene.png"), png);
            Assert.Greater(png.Length, 20000L,
                "a content-rich 1280x720 capture dwarfs the flat r7 " +
                "render (13.5 KB)");
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        [UnityTest]
        public IEnumerator ZZ_EscapeMidTrial_CannotScoreOrCommitPostCancel()
        {
            // r7 (review R6): ESC mid-trial is a FULL cancellation — the
            // generation token kills the coroutine, the observer resets,
            // the intent is neutralized through the still-authorized
            // lane (the real bones settle back) and the grant is
            // REVOKED, so post-cancel nothing can move or score
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var op = rootGo.GetComponentInChildren<MultiDigitCoactivationOperator>(
                true);
            Assert.IsNotNull(op, "the saved scene carries the operator");
            if (!op.lab.IsBound) op.lab.Bind();

            // start an unseen LEFT index+middle trial via the key path
            op.HandleKey(KeyCode.L);
            op.HandleKey(KeyCode.Alpha2);
            op.HandleKey(KeyCode.Alpha3);
            op.HandleKey(KeyCode.Return);
            Assert.IsTrue(op.TrialRunning, "the trial is running");
            Assert.IsNotNull(op.ActiveGrant,
                "the running trial holds a live grant");
            var preEscGrant = op.ActiveGrant;

            // ESC mid-trial: everything stops, nothing can score
            op.HandleKey(KeyCode.Escape);
            Assert.IsFalse(op.TrialRunning, "ESC stops the trial");
            Assert.IsNull(op.ActiveGrant,
                "ESC revoked the authorization grant");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.IsFalse(op.TrialRunning,
                "no late completion after ESC (the coroutine is dead)");
            var report = op.observer.Report;
            if (report != null)
                Assert.IsFalse(report.Achieved,
                    "a cancelled trial can never achieve");
            var traceCountAfterEsc = op.Trace.Count;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.AreEqual(traceCountAfterEsc, op.Trace.Count,
                "no new trace samples accumulate after ESC");
            Assert.AreEqual(0, op.SelectedFingers.Count,
                "ESC cleared the pick");

            // r7 (review R6): the revoked grant can no longer admit
            // frames — a forged fresh frame through the OLD grant fails
            var controls = new float[HandJointLab.ControlChannelCount];
            var frame = new AuthorizedHandInputFrame(
                SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                "post-cancel-probe", 7L, 999L,
                Time.realtimeSinceStartupAsDouble, controls);
            var stillAuthorized = op.host.TrySubmitAuthorizedInput(
                preEscGrant, in frame, out var decision);
            Assert.IsFalse(stillAuthorized && decision.Accepted,
                "a revoked grant must not admit post-cancel frames");

            // r7 (review R6): the scored bones are NEUTRALIZED — the
            // intent was driven back through the lane before revoke,
            // so the actual deltas settle near zero instead of being
            // held mid-goal
            yield return new WaitForSecondsRealtime(1.5f);
            foreach (var finger in new[] { "index", "middle" })
            {
                var channels = FingerChannels(finger);
                for (int i = 0; i < channels.Length; i++)
                {
                    var r = op.lab.ReadDrivenJoint(HandSide.Left,
                        channels[i]);
                    if (r.Valid)
                        Assert.Less(Mathf.Abs(r.DeltaDeg), 8f,
                            finger + " joint " + i +
                            " is neutral after ESC (delta " +
                            r.DeltaDeg.ToString("0.0") + " deg)");
                }
            }
        }

        static int[] FingerChannels(string finger)
        {
            switch (finger)
            {
                case "thumb": return new[] { 0, 1, 2 };
                case "index": return new[] { 3, 4, 5 };
                case "middle": return new[] { 6, 7, 8 };
                case "ring": return new[] { 9, 10, 11 };
                default: return new[] { 12, 13, 14 };
            }
        }

        [Test]
        public void OperatorGoalKeys_CycleLegalLevels_PerPickedFinger()
        {
            // r7 (review R6): Q/W/E cycle the LEGAL goal level of the
            // 1st/2nd/3rd picked finger through {0.25, 0.5, 0.75}; the
            // goals are operator choices, not self-measured values
            var opGo = new GameObject("goal-keys-probe");
            var op = opGo.AddComponent<MultiDigitCoactivationOperator>();
            CollectionAssert.AreEqual(
                new[] { 0.25f, 0.5f, 0.75f },
                MultiDigitCoactivationOperator.LegalGoalFlexions,
                "the legal goal set is exactly 25/50/75% of ROM");

            // a goal key with nothing picked refuses typed
            op.HandleKey(KeyCode.Q);
            StringAssert.Contains("no-picked-finger-for-goal-key",
                op.LastStartRefusal,
                "a goal key without a picked finger refuses typed");

            // pick thumb+index: both default to the middle legal level
            op.HandleKey(KeyCode.Alpha1);
            op.HandleKey(KeyCode.Alpha2);
            CollectionAssert.AreEqual(
                new[] { 0.5f, 0.5f },
                new List<float>(op.SelectedGoals),
                "picked fingers default to the 50% legal level");

            // Q bumps the 1st picked finger 0.5 -> 0.75; W bumps the
            // 2nd the same; cycling wraps within the legal set only
            op.HandleKey(KeyCode.Q);
            op.HandleKey(KeyCode.W);
            CollectionAssert.AreEqual(
                new[] { 0.75f, 0.75f },
                new List<float>(op.SelectedGoals),
                "Q/W raise the 1st/2nd picked finger's goal");
            op.HandleKey(KeyCode.Q);
            op.HandleKey(KeyCode.W);
            CollectionAssert.AreEqual(
                new[] { 0.25f, 0.25f },
                new List<float>(op.SelectedGoals),
                "cycling wraps 0.75 -> 0.25 within the legal set");

            // toggling a finger OFF removes exactly its goal entry
            op.HandleKey(KeyCode.Alpha1);
            CollectionAssert.AreEqual(
                new[] { 0.25f }, new List<float>(op.SelectedGoals),
                "unpicking a finger removes its goal entry");
            UnityEngine.Object.DestroyImmediate(opGo);
        }

        [UnityTest]
        public IEnumerator IllegalGoalFlexion_TypedRefusal_NoTrial()
        {
            // r7 (review R6): a goal outside the legal level set is
            // refused typed BEFORE any authorization opens
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            var op = rootGo.GetComponentInChildren<MultiDigitCoactivationOperator>(
                true);
            if (!op.lab.IsBound) op.lab.Bind();

            Assert.IsFalse(op.StartTrial(HandSide.Right,
                new[] { "index", "middle" }, new[] { 0.4f, 0.5f }),
                "a non-legal goal level refuses");
            StringAssert.Contains("goal-not-a-legal-level",
                op.LastStartRefusal,
                "the refusal names the illegal level");
            Assert.IsFalse(op.TrialRunning, "no trial started");
            Assert.IsNull(op.ActiveGrant,
                "no grant was issued for an illegal goal");

            // a goal array shorter than the target set refuses too
            Assert.IsFalse(op.StartTrial(HandSide.Right,
                new[] { "index", "middle" }, new[] { 0.5f }),
                "a mismatched goal array refuses");
            StringAssert.Contains("goal-array-length-mismatch",
                op.LastStartRefusal,
                "the refusal names the goal/finger count mismatch");
        }

        [UnityTest]
        public IEnumerator UnseenThreeFinger_PerFingerGoals_SavedScene()
        {
            // r7 (review R6): an unseen three-finger choice with
            // PER-FINGER legal goals (0.75 / 0.25 / 0.5 — different on
            // purpose) runs to ACHIEVED in the saved scene, and the
            // trace's per-joint readback matches each finger's own
            // target — targets differ per finger exactly as picked
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var op = rootGo.GetComponentInChildren<MultiDigitCoactivationOperator>(
                true);
            Assert.IsNotNull(op, "the saved scene carries the operator");
            if (!op.lab.IsBound) op.lab.Bind();

            // RIGHT thumb(1) + index(2) + middle(3): Q raises the 1st
            // goal to 0.75, W raises the 2nd to 0.75 then again wraps
            // it to 0.25, the 3rd stays at the 0.5 default
            op.HandleKey(KeyCode.R);
            op.HandleKey(KeyCode.Alpha1);
            op.HandleKey(KeyCode.Alpha2);
            op.HandleKey(KeyCode.Alpha3);
            op.HandleKey(KeyCode.Q);
            op.HandleKey(KeyCode.W);
            op.HandleKey(KeyCode.W);
            CollectionAssert.AreEqual(
                new[] { 0.75f, 0.25f, 0.5f },
                new List<float>(op.SelectedGoals),
                "the per-finger goals are 75/25/50%");
            op.HandleKey(KeyCode.Return);
            Assert.IsTrue(op.TrialRunning, "the trial started");

            float waited = 0f;
            while (op.TrialRunning && waited < 150f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                waited += 0.5f;
            }
            Assert.IsFalse(op.TrialRunning, "the trial finished");
            Assert.IsTrue(op.observer.Report.Achieved,
                "the three-finger per-finger-goal trial achieves (r: " +
                op.observer.LastRefusal + ")");

            // the trace carries the per-finger targets and the last
            // sample's actual readback matches its own target
            Assert.IsNotEmpty(op.Trace, "the trial traced");
            var last = op.Trace[op.Trace.Count - 1];
            Assert.AreEqual(3, last.digits.Count,
                "all three targets traced");
            foreach (var dt in last.digits)
                for (int i = 0; i < 3; i++)
                    Assert.Less(Mathf.Abs(
                        dt.actualDeg[i] - dt.targetDeg[i]), 8f,
                        dt.finger + " joint " + i + " readback is at " +
                        "its own per-finger target");

            // r7: the per-finger goals really differ — each finger's
            // configured target is its own calibrated full curl scaled
            // by the FRACTION the operator picked (75% thumb vs 25%
            // index vs 50% middle), verified against the same
            // calibration the scorer used
            var thumbFull = op.GetCalibratedFullCurl(HandSide.Right,
                "thumb");
            var indexFull = op.GetCalibratedFullCurl(HandSide.Right,
                "index");
            var middleFull = op.GetCalibratedFullCurl(HandSide.Right,
                "middle");
            Assert.IsNotNull(thumbFull, "thumb was calibrated");
            Assert.IsNotNull(indexFull, "index was calibrated");
            Assert.IsNotNull(middleFull, "middle was calibrated");
            var thumbT = last.digits[
                last.digits.FindIndex(d => d.finger == "thumb")].targetDeg;
            var indexT = last.digits[
                last.digits.FindIndex(d => d.finger == "index")].targetDeg;
            var middleT = last.digits[
                last.digits.FindIndex(d => d.finger == "middle")].targetDeg;
            for (int i = 0; i < 3; i++)
            {
                Assert.Less(Mathf.Abs(thumbT[i] -
                    0.75f * thumbFull[i]), 2f,
                    "thumb target = 75% of its calibrated curl (joint " +
                    i + ")");
                Assert.Less(Mathf.Abs(indexT[i] -
                    0.25f * indexFull[i]), 2f,
                    "index target = 25% of its calibrated curl (joint " +
                    i + ")");
                Assert.Less(Mathf.Abs(middleT[i] -
                    0.5f * middleFull[i]), 2f,
                    "middle target = 50% of its calibrated curl (joint " +
                    i + ")");
            }
            Assert.IsNotEmpty(op.WriteTrace(), "the trace wrote");
        }

        [UnityTest]
        public IEnumerator ZZ_SelectionsLockedWhileTrialRunning()
        {
            // r6 (review R5): side/finger switches while a trial runs are
            // refused typed — they cannot rewire a running score
            yield return LoadSavedScene();
            var rootGo = GameObject.Find("MultiDigitCoactivationLabRoot");
            Assert.IsNotNull(rootGo, "the saved scene root loads");
            var op = rootGo.GetComponentInChildren<MultiDigitCoactivationOperator>(
                true);
            Assert.IsNotNull(op, "the saved scene carries the operator");
            if (!op.lab.IsBound) op.lab.Bind();

            op.HandleKey(KeyCode.R);
            op.HandleKey(KeyCode.Alpha2);
            op.HandleKey(KeyCode.Alpha3);
            op.HandleKey(KeyCode.Return);
            Assert.IsTrue(op.TrialRunning, "the trial is running");

            var fingersBefore = new List<string>(op.SelectedFingers);
            op.HandleKey(KeyCode.L);
            StringAssert.Contains("trial-running-press-esc-first",
                op.LastStartRefusal,
                "a mid-trial side switch refuses typed");
            op.HandleKey(KeyCode.Alpha5);
            CollectionAssert.AreEqual(fingersBefore,
                new List<string>(op.SelectedFingers),
                "a mid-trial finger switch is ignored");
            Assert.AreEqual(HandSide.Right, op.SelectedSide,
                "the side selection is locked while running");
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.IsTrue(op.TrialRunning,
                "the locked selections did not disturb the running trial");
        }
    }
}
